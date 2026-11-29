-- Track outline sampled from the sim's spline, fitted to a rectangle of the window.
local Track = {}

local pts = {}          -- raw world points { x, z }
local rotCache = nil    -- { rot, xs, zs, minX, minZ, w, h }
local startLine = nil   -- { cx, cz, dx, dz } world-space start/finish marker
local built = false
local mirror = 1        -- -1 when world (x, z) is mirrored relative to the driver's left/right

local function build()
  built = true
  local okLen, len = pcall(function() return ac.getSim().trackLengthM end)
  local n = math.max(400, math.min(1600, math.floor((okLen and len or 5000) / 8)))
  local v = vec3()
  for i = 0, n - 1 do
    v:set(0, 0, i / n)
    local p = ac.trackCoordinateToWorld(v)
    pts[#pts + 1] = { p.x, p.z }
  end
  local c = ac.trackCoordinateToWorld(vec3(0, 0, 0))
  local r = ac.trackCoordinateToWorld(vec3(1, 0, 0))
  local l = ac.trackCoordinateToWorld(vec3(-1, 0, 0))
  startLine = { c.x, c.z, r.x - l.x, r.z - l.z }
  -- Spline x = +1 is the right edge: with forward mapped to "up", that edge must land on the right.
  if #pts >= 2 then
    local fx, fz = pts[2][1] - pts[1][1], pts[2][2] - pts[1][2]
    local rx, rz = startLine[3], startLine[4]
    mirror = (-fz * rx + fx * rz) < 0 and -1 or 1
  end
end

local function rotated(rot)
  if rotCache and rotCache.rot == rot then return rotCache end
  local a = rot * math.pi / 2
  local ca, sa = math.cos(a), math.sin(a)
  local xs, zs = {}, {}
  local minX, minZ, maxX, maxZ = math.huge, math.huge, -math.huge, -math.huge
  for i, p in ipairs(pts) do
    local x, z = p[1] * ca - p[2] * sa, p[1] * sa + p[2] * ca
    xs[i], zs[i] = x, z
    if x < minX then minX = x end
    if x > maxX then maxX = x end
    if z < minZ then minZ = z end
    if z > maxZ then maxZ = z end
  end
  rotCache = { rot = rot, ca = ca, sa = sa, xs = xs, zs = zs, minX = minX, minZ = minZ,
               w = math.max(maxX - minX, 1), h = math.max(maxZ - minZ, 1) }
  return rotCache
end

-- Returns a view: world(x, z) -> screen vec2, plus the polyline helper. nil when the track is unavailable.
function Track.View(rot, topLeft, size)
  if not built then
    local ok = pcall(build)
    if not ok then pts = {} end
  end
  if #pts < 3 then return nil end
  local r = rotated(rot)
  local scale = math.min(size.x / r.w, size.y / r.h)
  local ox = topLeft.x + (size.x - r.w * scale) / 2
  local oz = topLeft.y + (size.y - r.h * scale) / 2
  local view = { scale = scale }
  local tmp = vec2()

  function view.project(x, z)
    local rx, rz = x * r.ca - z * r.sa, x * r.sa + z * r.ca
    return vec2(ox + (rx - r.minX) * scale, oz + (rz - r.minZ) * scale)
  end

  function view.path(color, width)
    ui.pathClear()
    for i = 1, #r.xs do
      tmp.x, tmp.y = ox + (r.xs[i] - r.minX) * scale, oz + (r.zs[i] - r.minZ) * scale
      ui.pathLineTo(tmp)
    end
    ui.pathStroke(color, true, width)
  end

  function view.startLine(color, width, half)
    local s = startLine
    local a = view.project(s[1], s[2])
    local dx, dz = s[3] * r.ca - s[4] * r.sa, s[3] * r.sa + s[4] * r.ca
    local len = math.sqrt(dx * dx + dz * dz)
    if len < 1e-6 then return end
    local d = vec2(dx / len, dz / len) * half
    ui.drawLine(a - d, a + d, color, width)
  end

  return view
end

-- Follow view: world(x, z) -> screen vec2 centred on (cx, cz) with the heading (hx, hz) pointing up.
-- scale is pixels per meter; anchor is where the followed point lands on screen.
function Track.FollowView(cx, cz, hx, hz, anchor, scale)
  if not built then
    local ok = pcall(build)
    if not ok then pts = {} end
  end
  if #pts < 3 then return nil end
  local hl = math.sqrt(hx * hx + hz * hz)
  if hl < 1e-6 then hx, hz = 0, 1 else hx, hz = hx / hl, hz / hl end
  -- Rotation that maps the heading to screen up; mirrored if needed so turns read the way they
  -- are driven (a right-hander bends to the right).
  local ax, ay = anchor.x, anchor.y
  local view = { scale = scale }
  local tmp = vec2()

  local function sx(dx, dz) return ax + (-hz * dx + hx * dz) * mirror * scale end
  local function sy(dx, dz) return ay + (-hx * dx - hz * dz) * scale end

  function view.project(x, z)
    local dx, dz = x - cx, z - cz
    return vec2(sx(dx, dz), sy(dx, dz))
  end

  -- fade(p) -> 0..1 alpha for a screen point (soft edges); segments with no alpha are skipped.
  -- Drawn per segment so the alpha can vary along the road; round joints only where fully opaque
  -- (overlapping translucent joints would show as darker/brighter spots).
  function view.path(color, width, fade)
    local n = #pts
    local px, py = sx(pts[n][1] - cx, pts[n][2] - cz), sy(pts[n][1] - cx, pts[n][2] - cz)
    local a, b = vec2(), vec2()
    local col = rgbm(color.r, color.g, color.b, color.mult)
    local half = width / 2
    for i = 1, n do
      local dx, dz = pts[i][1] - cx, pts[i][2] - cz
      local x, y = sx(dx, dz), sy(dx, dz)
      a.x, a.y, b.x, b.y = px, py, x, y
      local f = fade(a) * 0.5 + fade(b) * 0.5
      if f > 0.003 then
        col.mult = color.mult * f
        ui.drawLine(a, b, col, width)
        if f > 0.99 then ui.drawCircleFilled(b, half, col, 12) end
      end
      px, py = x, y
    end
  end

  function view.startLine(color, width, half, fade)
    local s = startLine
    local a = view.project(s[1], s[2])
    local b = view.project(s[1] + s[3], s[2] + s[4])
    local d = b - a
    local len = d:length()
    if len < 1e-6 then return end
    d = d / len * half
    local f = fade and fade(a) or 1
    if f <= 0.01 then return end
    ui.drawLine(a - d, a + d, rgbm(color.r, color.g, color.b, color.mult * f), width)
  end

  return view
end

return Track

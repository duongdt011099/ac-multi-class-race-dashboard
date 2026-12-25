-- Rolling start: formation gap guide for the human car, shown from the moment it enters the double
-- file until its class goes green, whether the autopilot is still driving or not. The player's slot
-- is painted on the track behind the car they follow, in the style of Le Mans Ultimate: a rounded
-- box, open at the back, with a bright front edge, and lines across the whole lane from the player's
-- nose to the car ahead. Too close, a red barrier stands across the lane behind that car instead of
-- the box: at that distance the road itself is hidden by the player's own nose.
-- The box is the gap window itself: its front edge is as far forward as the nose may go, its open end
-- the furthest back it may be, so the nose inside the box is the right gap. The colour says the same:
--   red    - too close (closer than the AI lane guard keeps cars): back off
--   green  - in the slot the AI rows settle at: hold it
--   yellow - too far back: catch up (a trailing row keeps the class from taking green)
-- A panel at the top of the screen gives the hint and the gap in metres.
--
-- The car followed is the one physically ahead in the player's own lane (formation.lua's
-- BuildLaneOrder). A front-row car of its class has none and gets no guide: the banner is only for
-- holding the slot behind the car ahead in the same class, never the gap to the previous class.
-- Gaps are centre to centre along the track, the same measure the AI spacing uses (constants
-- GAP_GUIDE_*). Switched by S.showFormationGuide (config window, "General").
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local T = require("src/i18n")
local Hud = require("src/hud")

local getCar = ac.getCar
local sFormat = string.format
local min, max, sqrt = math.min, math.max, math.sqrt

local M = {}

local RED = rgbm(1.00, 0.10, 0.10, 1)
local YELLOW = rgbm(1.00, 0.70, 0.05, 1)
local GREEN = rgbm(0.10, 0.90, 0.30, 1)
local DEFAULT_HALF_LENGTH = 2.3

local hasDWrite = type(ui.pushDWriteFont) == "function" and type(ui.dwriteDrawText) == "function"
    and type(ui.measureDWriteText) == "function"
local FONT = "Segoe UI;Weight=Bold"

-- Per-frame result of Refresh(), read by both the 3D slot and the HUD panel.
local guide = {
  active = false,
  aheadIndex = nil,
  gap = 0,          -- centre-to-centre metres to the car followed
  minGap = 0, maxGap = 0,
  state = "green",  -- "red" | "green" | "yellow"
  alpha = 0,        -- eased 0..1 visibility
  barrier = 0,      -- eased 0..1 visibility of the red barrier
  color = rgbm(GREEN.r, GREEN.g, GREEN.b, 1), -- eased colour
}
local lastClock = nil

local function wrap(d)
  if d > 0.5 then return d - 1.0 elseif d < -0.5 then return d + 1.0 end
  return d
end

local function halfLength(car)
  local size = car and car.aabbSize
  if size and U.IsFinite(size.z) and size.z > 2.0 and size.z < 8.0 then return size.z * 0.5 end
  return DEFAULT_HALF_LENGTH
end

local function shouldShow(sim, st)
  if not S.showFormationGuide then return false end
  if S.rollingStartState ~= "staged" and S.rollingStartState ~= "rolling" then return false end
  if not (st and st.enteredPhase2 and not st.green and not st.dropped) then return false end
  if not sim or sim.isInMainMenu or sim.isReplayActive or sim.focusedCar ~= 0 then return false end
  return true
end

local function lerpColor(c, target, t)
  c.r = c.r + (target.r - c.r) * t
  c.g = c.g + (target.g - c.g) * t
  c.b = c.b + (target.b - c.b) * t
end

-- Works out what to show this frame; called from the render callback (once per frame).
local function Refresh()
  local now = os.clock()
  local dt = lastClock and min(0.1, max(0, now - lastClock)) or 0
  lastClock = now

  local sim = ac.getSim()
  local st = S.rollingStartCars and S.rollingStartCars[0]
  local trackLength = sim and sim.trackLengthM or 0
  local car = getCar(0)
  local want = trackLength > 0 and car and type(car.splinePosition) == "number" and shouldShow(sim, st)

  -- Only a car with a car ahead in its own lane (second row or further back) is guided; a front-row
  -- car has no laneAheadIndex and shows nothing.
  local aheadIndex, gap
  local minGap, maxGap = C.GAP_GUIDE_LANE_MIN_M, C.GAP_GUIDE_LANE_MAX_M
  if want then
    aheadIndex = st.laneAheadIndex
    local aheadCar = aheadIndex and getCar(aheadIndex)
    if aheadCar and type(aheadCar.splinePosition) == "number" then
      gap = wrap(aheadCar.splinePosition - car.splinePosition) * trackLength
    end
    if not gap or gap <= 0 then aheadIndex = nil end
  end

  local fade = dt / C.GAP_GUIDE_FADE_SECONDS
  if aheadIndex then
    guide.aheadIndex, guide.gap, guide.minGap, guide.maxGap = aheadIndex, gap, minGap, maxGap
    guide.state = gap < minGap and "red" or (gap <= maxGap and "green" or "yellow")
    if not guide.active then
      -- Appearing: start in the right colour instead of blending from the last one.
      local c = guide.state == "red" and RED or (guide.state == "green" and GREEN or YELLOW)
      guide.color.r, guide.color.g, guide.color.b = c.r, c.g, c.b
    end
    guide.active = true
    guide.alpha = min(1, guide.alpha + fade)
  else
    guide.alpha = max(0, guide.alpha - fade)
    if guide.alpha <= 0 then guide.active, guide.aheadIndex = false, nil end
  end
  local barrierStep = dt / C.GAP_GUIDE_BARRIER_FADE_SECONDS
  if guide.active and guide.state == "red" then
    guide.barrier = min(1, guide.barrier + barrierStep)
  else
    guide.barrier = max(0, guide.barrier - barrierStep)
  end
  if guide.active then
    local target = guide.state == "red" and RED or (guide.state == "green" and GREEN or YELLOW)
    lerpColor(guide.color, target, min(1, fade * 1.5))
  end
end

-- ---------------------------------------------------------------------------------------------
-- 3D slot

local toWorld = ac.trackProgressToWorldCoordinate
local hasRaycast = physics and type(physics.raycastTrack) == "function"
local DOWN = vec3(0, -1, 0)
local tmp, tmpGround = vec3(), vec3()

-- AI line point and a unit sideways vector (horizontal) at a progress. The forward vector is the
-- sideways one turned a quarter: (sz, -sx).
local function frameAt(progress, trackLength)
  local a = toWorld(progress % 1.0)
  local b = toWorld((progress + 1.0 / trackLength) % 1.0)
  local fx, fz = b.x - a.x, b.z - a.z
  local len = sqrt(fx * fx + fz * fz)
  if len < 1e-4 then return a, 0, 0 end
  return a, -fz / len, fx / len
end

-- Sideways offset of a car from the AI line, in the frame frameAt gives at its progress.
local function lateralOffset(car, trackLength)
  local c, sx, sz = frameAt(car.splinePosition, trackLength)
  return (car.position.x - c.x) * sx + (car.position.z - c.z) * sz
end

-- Puts (x, z) on the road surface: raycast down when the build supports it, else the spline height.
local function onRoad(out, x, y, z)
  out:set(x, y, z)
  if hasRaycast then
    tmp:set(x, y + 1.5, z)
    local ok, d = pcall(physics.raycastTrack, tmp, DOWN, 4.0)
    if ok and type(d) == "number" and d >= 0 then out.y = y + 1.5 - d end
  end
  out.y = out.y + C.GAP_GUIDE_LIFT_M
  return out
end

-- Reused point buffers: the two edges of the ribbon being drawn.
local edgeA, edgeB = {}, {}
local function point(list, k)
  local p = list[k]
  if not p then p = vec3(); list[k] = p end
  return p
end

-- The lane this frame: from the player's nose (along = 0) to the tail of the car ahead (along =
-- length), and the sideways offset from the AI line at both ends.
local lane = { nose = 0, length = 1, offFrom = 0, offTo = 0, trackLength = 1 }

-- AI line frame at `along`, moved sideways onto the lane's centre: x, y, z, sideways x, z.
local function laneAt(along)
  local c, sx, sz = frameAt(lane.nose + along / lane.trackLength, lane.trackLength)
  local t = max(0, min(1, along / lane.length))
  local off = lane.offFrom + (lane.offTo - lane.offFrom) * t
  return c.x + sx * off, c.y, c.z + sz * off, sx, sz
end

local quadColor = rgbm(1, 1, 1, 1)

-- The last argument scales the colour by the scene's white point: without it the paint turns into a
-- dull, muddy tint in daylight. The scene is lit in linear colour, so the screen colour is converted
-- (squared, close enough to gamma 2.2): used as it is, it comes out pale and washed out.
local function drawQuad(p1, p2, p3, p4, alpha, color)
  local c = color or guide.color
  quadColor.r, quadColor.g, quadColor.b, quadColor.mult = c.r * c.r, c.g * c.g, c.b * c.b, min(1, alpha)
  render.quad(p1, p2, p3, p4, quadColor, nil, true)
end

-- The visible road is not the surface the raycast hits: its mesh can be some centimetres higher and
-- would cover the paint in patches. So the paint is pulled towards the camera along the line of sight:
-- it stays at the same place on screen but passes the depth test in front of the road.
local pulled = { vec3(), vec3(), vec3(), vec3() }
local cameraPos = nil

local function pull(k, p)
  if not cameraPos then return p end
  local t = 1 - C.GAP_GUIDE_CAMERA_PULL
  return pulled[k]:set(cameraPos.x + (p.x - cameraPos.x) * t, cameraPos.y + (p.y - cameraPos.y) * t,
      cameraPos.z + (p.z - cameraPos.z) * t)
end

local function drawRoadQuad(p1, p2, p3, p4, alpha)
  drawQuad(pull(1, p1), pull(2, p2), pull(3, p3), pull(4, p4), alpha)
end

-- Outline of the slot, from the left arm's open end round the front edge to the right one. `back` is
-- metres behind the front edge, `side` metres from the lane's centre, `nx`, `ns` the direction to the
-- inner edge of the line (forward, sideways).
local outline = {}
do
  local half, r = C.GAP_GUIDE_WIDTH_M * 0.5, C.GAP_GUIDE_CORNER_M
  local depth = C.GAP_GUIDE_LANE_MAX_M - C.GAP_GUIDE_LANE_MIN_M
  local left = {}
  local armSteps = max(1, math.ceil((depth - r) / C.GAP_GUIDE_STEP_M))
  for k = 0, armSteps - 1 do
    left[#left + 1] = { back = depth + (r - depth) * k / armSteps, side = half, nx = 0, ns = -1 }
  end
  for k = 0, 5 do
    local a = math.pi * 0.5 * k / 5
    left[#left + 1] = { back = r - r * math.sin(a), side = half - r + r * math.cos(a),
                        nx = -math.sin(a), ns = -math.cos(a) }
  end
  for k = 1, #left do outline[k] = left[k] end
  for k = #left, 1, -1 do
    local p = left[k]
    outline[#outline + 1] = { back = p.back, side = -p.side, nx = p.nx, ns = -p.ns }
  end
  outline.depth = depth
end

local function drawOutline(front, base)
  local line = C.GAP_GUIDE_LINE_M
  for k, o in ipairs(outline) do
    local x, y, z, sx, sz = laneAt(front - o.back)
    local a = onRoad(point(edgeA, k), x + sx * o.side, y, z + sz * o.side)
    -- The line is thin: its inner edge takes the height found for the outer one.
    point(edgeB, k):set(a.x + (sz * o.nx + sx * o.ns) * line, a.y, a.z + (-sx * o.nx + sz * o.ns) * line)
  end
  for k = 1, #outline - 1 do
    -- The arms fade out towards the open end.
    local back = (outline[k].back + outline[k + 1].back) * 0.5
    local fade = 1 - 0.6 * back / outline.depth
    drawRoadQuad(edgeA[k], edgeA[k + 1], edgeB[k + 1], edgeB[k], base * fade)
  end
end

-- The glow behind the front edge, inside the rounded corners.
local GLOW_STEPS = 6
local function drawGlow(front, base)
  local half, r, line = C.GAP_GUIDE_WIDTH_M * 0.5, C.GAP_GUIDE_CORNER_M, C.GAP_GUIDE_LINE_M
  for k = 0, GLOW_STEPS do
    local back = line + C.GAP_GUIDE_GLOW_M * k / GLOW_STEPS
    local w = half - line
    if back < r then
      local inner = r - line
      w = half - r + sqrt(max(0, inner * inner - (r - back) * (r - back)))
    end
    local x, y, z, sx, sz = laneAt(front - back)
    onRoad(point(edgeA, k + 1), x + sx * w, y, z + sz * w)
    onRoad(point(edgeB, k + 1), x - sx * w, y, z - sz * w)
  end
  for k = 1, GLOW_STEPS do
    local t = 1 - (k - 0.5) / GLOW_STEPS
    drawRoadQuad(edgeA[k], edgeA[k + 1], edgeB[k + 1], edgeB[k], base * C.GAP_GUIDE_GLOW_ALPHA * t)
  end
end

-- Lines across the whole lane, from the tail of the car ahead back to the player's nose. They are
-- spaced from the car ahead, so they move with it.
local function drawLaneLines(base)
  local half, d = C.GAP_GUIDE_RUNG_WIDTH_M * 0.5, C.GAP_GUIDE_RUNG_DEPTH_M
  local along = lane.length - 0.5
  while along > 0.3 do
    if along < C.GAP_GUIDE_MAX_LENGTH_M then
      local x, y, z, sx, sz = laneAt(along)
      local l = onRoad(point(edgeA, 1), x + sx * half, y, z + sz * half)
      local r = onRoad(point(edgeB, 1), x - sx * half, y, z - sz * half)
      local fx, fz = sz * d, -sx * d
      local l2, r2 = point(edgeA, 2):set(l.x + fx, l.y, l.z + fz), point(edgeB, 2):set(r.x + fx, r.y, r.z + fz)
      drawRoadQuad(l, l2, r2, r, base * C.GAP_GUIDE_RUNG_ALPHA)
    end
    along = along - C.GAP_GUIDE_RUNG_STEP_M
  end
end

-- Fills `lane` for this frame. Returns the metres from the player's nose to the tail of the car
-- ahead, or nil when there is nothing to draw.
local function setupLane()
  if not guide.active or guide.alpha <= 0.01 or not toWorld then return nil end
  local sim = ac.getSim()
  local trackLength = sim and sim.trackLengthM or 0
  local car, aheadCar = getCar(0), guide.aheadIndex and getCar(guide.aheadIndex)
  if trackLength <= 0 or not (car and aheadCar) then return nil end

  local playerHalf = halfLength(car)
  local length = guide.gap - playerHalf - halfLength(aheadCar)
  -- Run from the player's line to the car ahead's line (it is in the same lane).
  lane.trackLength, lane.length = trackLength, max(0.5, length)
  lane.nose = car.splinePosition + playerHalf / trackLength
  lane.offFrom = lateralOffset(car, trackLength)
  lane.offTo = lateralOffset(aheadCar, trackLength)
  return length
end

local function setRenderState()
  render.setBlendMode(render.BlendMode.AlphaBlend)
  render.setDepthMode(render.DepthMode.ReadOnlyLessEqual)
  render.setCullMode(render.CullMode.None)
end

local function drawSlot()
  local length = setupLane()
  if not length or length < 0.5 then return end
  setRenderState()
  cameraPos = ac.getSim().cameraPosition

  local base = C.GAP_GUIDE_ALPHA * guide.alpha
  drawLaneLines(base)
  -- Front edge: where the nose is when the gap equals minGap. The barrier takes over from the box.
  local front = max(guide.gap - guide.minGap, min(1.5, length - 0.2))
  local box = base * (1 - guide.barrier)
  if box > 0.01 and front < C.GAP_GUIDE_MAX_LENGTH_M then
    drawGlow(front, box)
    drawOutline(front, box)
  end
end

-- The red barrier: an upright, see-through panel with rounded top corners and a solid frame.
local BARRIER_ROWS, BARRIER_ARC = 6, 5
local function drawBarrier()
  if guide.barrier <= 0.01 then return end
  local length = setupLane()
  if not length then return end
  setRenderState()

  -- Just behind the car ahead, never behind the player's own nose.
  local x, y, z, sx, sz = laneAt(max(0.15, length - 0.3))
  local ground = onRoad(tmpGround, x, y, z).y
  local half, height = C.GAP_GUIDE_BARRIER_WIDTH_M * 0.5, C.GAP_GUIDE_BARRIER_HEIGHT_M
  local r, line = C.GAP_GUIDE_BARRIER_CORNER_M, C.GAP_GUIDE_BARRIER_LINE_M
  -- Pulses so it is noticed out of the corner of the eye.
  local base = guide.alpha * guide.barrier * (0.8 + 0.2 * math.sin(os.clock() * 12.0))

  local function put(list, k, side, up) return point(list, k):set(x + sx * side, ground + up, z + sz * side) end

  -- Fill, bottom to top: straight sides up to the corners, then narrowing with them.
  for k = 0, BARRIER_ROWS do
    local up = k == 0 and 0 or (height - r) + r * (k - 1) / (BARRIER_ROWS - 1)
    local over = max(0, up - (height - r))
    local w = half - r + sqrt(max(0, r * r - over * over))
    put(edgeA, k + 1, w, up)
    put(edgeB, k + 1, -w, up)
  end
  for k = 1, BARRIER_ROWS do
    drawQuad(edgeA[k], edgeA[k + 1], edgeB[k + 1], edgeB[k], base * C.GAP_GUIDE_BARRIER_ALPHA, RED)
  end

  -- Frame: up the left side, round both corners and down the right side.
  local n = 0
  local function frame(side, up, inSide, inUp)
    n = n + 1
    put(edgeA, n, side, up)
    put(edgeB, n, inSide, inUp)
  end
  frame(half, 0, half - line, 0)
  for k = 0, BARRIER_ARC do
    local a = math.pi * 0.5 * k / BARRIER_ARC
    local ca, sa = math.cos(a), math.sin(a)
    frame(half - r + r * ca, height - r + r * sa, half - r + (r - line) * ca, height - r + (r - line) * sa)
  end
  for k = BARRIER_ARC, 0, -1 do
    local a = math.pi * 0.5 * k / BARRIER_ARC
    local ca, sa = math.cos(a), math.sin(a)
    frame(-(half - r + r * ca), height - r + r * sa, -(half - r + (r - line) * ca), height - r + (r - line) * sa)
  end
  frame(-half, 0, -(half - line), 0)
  for k = 1, n - 1 do drawQuad(edgeA[k], edgeA[k + 1], edgeB[k + 1], edgeB[k], base, RED) end
end

-- ---------------------------------------------------------------------------------------------
-- HUD panel: a dark title bar over a lighter row with the hint and the gap

local function measure(text, size)
  if hasDWrite then return ui.measureDWriteText(text, size) end
  return ui.measureText(text)
end

local function drawText(text, size, pos, color)
  if hasDWrite then ui.dwriteDrawText(text, size, pos, color) else ui.drawText(text, pos, color) end
end

local TITLE_BG = rgbm(0.045, 0.055, 0.095, 0.94)
local BODY_BG = rgbm(0.13, 0.145, 0.20, 0.88)
local CORNERS = ui.CornerFlags or {}

local function fill(x0, y0, x1, y1, c, a, rounding, corners)
  ui.drawRectFilled(vec2(x0, y0), vec2(x1, y1), rgbm(c.r, c.g, c.b, c.mult * a), rounding or 0, corners)
end

local function drawPanel()
  if not guide.active or guide.alpha <= 0.05 then return end
  local screen = ac.getUI().windowSize
  if not (screen and screen.x > 0 and screen.y > 0) then return end

  local key = guide.state == "red" and "guide.backOff" or (guide.state == "green" and "guide.hold" or "guide.closeUp")
  local title, hint, gapText = T.t("guide.title"), T.t(key), sFormat("%.1f m", guide.gap)
  local a = guide.alpha
  local k = max(0.7, min(2.0, screen.y / 1080))
  local titleSize, bodySize = 15 * k, 22 * k
  local titleH, bodyH, pad, line = 28 * k, 42 * k, 16 * k, 3 * k

  if hasDWrite then ui.pushDWriteFont(FONT) end
  local ts, hs, gs = measure(title, titleSize), measure(hint, bodySize), measure(gapText, bodySize)
  -- The gap keeps a fixed column on the right, so the hint does not shift as the digits change.
  local gapW = max(gs.x, measure("88.8 m", bodySize).x)
  local w = max(300 * k, hs.x + gapW + pad * 3, ts.x + pad * 2)
  local x0, y0 = math.floor((screen.x - w) * 0.5), math.floor(screen.y * C.GAP_GUIDE_PANEL_Y)
  local x1, yBody = x0 + w, y0 + titleH
  local y1 = yBody + bodyH

  fill(x0, y0, x1, yBody, TITLE_BG, a, 3 * k, CORNERS.Top)
  fill(x0, yBody, x1, y1, BODY_BG, a)
  fill(x0, y1, x1, y1 + line, guide.color, a)
  drawText(title, titleSize, vec2(x0 + (w - ts.x) * 0.5, y0 + (titleH - ts.y) * 0.5), rgbm(1, 1, 1, a))
  drawText(hint, bodySize, vec2(x0 + pad, yBody + (bodyH - hs.y) * 0.5), rgbm(1, 1, 1, a))
  drawText(gapText, bodySize, vec2(x1 - pad - gs.x, yBody + (bodyH - gs.y) * 0.5),
      rgbm(guide.color.r, guide.color.g, guide.color.b, a))
  if hasDWrite then ui.popDWriteFont() end
end

-- ---------------------------------------------------------------------------------------------

local initialised, slotFailed = false, false

-- Registers the render and HUD callbacks once. Needs a CSP build with render.on / render.quad;
-- without them the guide simply never shows.
function M.Init()
  if initialised then return end
  initialised = true
  if type(render) ~= "table" or type(render.on) ~= "function" or type(render.quad) ~= "function" then
    U.Log("GAPGUIDE: this CSP build cannot draw on the track, formation gap guide disabled")
    return
  end
  local ok, err = pcall(render.on, "main.track.transparent", function()
    local okRefresh, refreshErr = pcall(Refresh)
    if not okRefresh then
      if not slotFailed then U.Log("GAPGUIDE: refresh failed: " .. tostring(refreshErr)) end
      slotFailed = true
      return
    end
    if slotFailed then return end
    local okDraw, drawErr = pcall(drawSlot)
    if not okDraw then
      slotFailed = true
      U.Log("GAPGUIDE: slot draw failed: " .. tostring(drawErr))
    end
  end)
  if not ok then
    U.Log("GAPGUIDE: failed to register the render callback: " .. tostring(err))
    return
  end
  -- The barrier stands in front of the car ahead, so it is drawn after the cars; drawn with the track
  -- they would be painted over it.
  local barrierFailed = false
  local okBarrier, barrierErr = pcall(render.on, "main.root.transparent", function()
    if slotFailed or barrierFailed then return end
    local okDraw, drawErr = pcall(drawBarrier)
    if not okDraw then
      barrierFailed = true
      U.Log("GAPGUIDE: barrier draw failed: " .. tostring(drawErr))
    end
  end)
  if not okBarrier then U.Log("GAPGUIDE: failed to register the barrier callback: " .. tostring(barrierErr)) end
  Hud.Add("gap guide", drawPanel)
end

return M

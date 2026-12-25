-- Field snapshot for the AI layer (a light track monitor). A few times a
-- second every car in the race gets: track progress and lateral position (-1..1 across the track),
-- the next turn ahead, the nearest car ahead / behind on the same line with its distance, the
-- nearest car of any kind, whether it is side by side with another car, and whether it is in trouble
-- (spinning, sliding sideways, going backwards, or losing speed faster than braking can: a crash
-- starting), latched for TROUBLE_HOLD_SECONDS so the cars behind can react before it has stopped.
local S = require("src/state")
local C = require("src/constants")

local getCar = ac.getCar
local sqrt, abs = math.sqrt, math.abs

local F = {}

local data = {}        -- [carIndex] = per-car table, reused between scans
local lastScanAt = -1000.0
local clock = 0.0

local function inPit(car)
  return car.isInPitlane == true or car.isInPit == true
end

function F.Get(i)
  local d = data[i]
  if d and d.valid then return d end
  return nil
end

function F.Reset()
  data = {}
  lastScanAt = -1000.0
  clock = 0.0
end

-- Half the track width (m) at lap fraction p, to turn lat differences into metres.
local function halfWidth(p)
  if not ac.getTrackAISplineSides then return nil end
  local ok, s = pcall(ac.getTrackAISplineSides, p % 1.0)
  if ok and s and type(s.x) == "number" and type(s.y) == "number" and s.x + s.y >= 4 then return (s.x + s.y) * 0.5 end
  return nil
end

-- On the same line: the cars would touch if one ran up to the other. 0.3 of lat is only 1.1-1.5 m on
-- a normal track, less than a car's width, so the gap is measured in metres where it can be.
local function sameLine(da, db, latDiff)
  if latDiff < 0.3 then return true end
  local half = da.half or db.half
  return half ~= nil and latDiff * half < C.AI_SAME_LINE_M
end

local function fresh(d)
  d.carAhead, d.gapAhead = -1, 999.0
  d.carBehind, d.gapBehind = -1, 999.0
  d.nearest = 999.0
  d.sbs, d.sbsRole = nil, nil
end

-- Refreshes the snapshot when it is older than FIELD_SCAN_SECONDS. Returns true when it rescanned.
function F.Update(dt)
  clock = clock + dt
  if clock - lastScanAt < C.AI_FIELD_SCAN_SECONDS then return false end
  lastScanAt = clock

  local n = S.driverCount
  for i = 0, n - 1 do
    local d = data[i]
    if not d then d = {}; data[i] = d end
    fresh(d)
    if not d.valid then d.lastSpeed, d.decelS = nil, 0 end
    d.valid = false
    local car = getCar(i)
    if car and car.position and i ~= S.safetyCarIndex and not inPit(car) then
      local ok, coords = pcall(ac.worldCoordinateToTrack, car.position)
      if ok and coords then
        d.valid = true
        d.prog, d.lat = coords.z, coords.x
        d.half = halfWidth(d.prog)
        d.px, d.py, d.pz = car.position.x, car.position.y, car.position.z
        d.speed = car.speedKmh or 0
        d.accel = (car.acceleration and car.acceleration.z) or 0
        d.turnDist, d.turnAngle = 999.0, 0.0
        -- Trouble: heading against direction of travel, or a deceleration no brake gives (impact).
        local trouble = false
        local look, vel = car.look, car.velocity
        if look and vel and d.speed > C.HAI_TROUBLE_MIN_KMH then
          local lh = sqrt(look.x * look.x + look.z * look.z)
          local vh = sqrt(vel.x * vel.x + vel.z * vel.z)
          if lh > 0.01 and vh > 0.01 then
            local cosA = (look.x * vel.x + look.z * vel.z) / (lh * vh)
            if cosA < C.HAI_TROUBLE_SLIP_COS then trouble = true end
          end
        end
        local dtScan = clock - (d.scanAt or clock)
        if d.lastSpeed and dtScan > 0 then
          local decel = (d.lastSpeed - d.speed) / dtScan
          d.decelS = (d.decelS or 0) * 0.6 + decel * 0.4
          if d.decelS > C.HAI_TROUBLE_DECEL_KMHS then trouble = true end
        end
        d.lastSpeed, d.scanAt = d.speed, clock
        if trouble then d.troubleUntil = clock + C.HAI_TROUBLE_HOLD_SECONDS end
        d.trouble = (d.troubleUntil or -1) > clock
        local okT, turn = pcall(ac.getTrackUpcomingTurn, i)
        if okT and turn then d.turnDist, d.turnAngle = turn.x or 999.0, turn.y or 0.0 end
      end
    end
  end

  for a = 0, n - 2 do
    local da = data[a]
    if da.valid then
      for b = a + 1, n - 1 do
        local db = data[b]
        if db.valid then
          local dp = db.prog - da.prog
          if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
          if dp < 0.1 and dp > -0.1 then
            local dx, dy, dz = da.px - db.px, da.py - db.py, da.pz - db.pz
            local dist = sqrt(dx * dx + dy * dy + dz * dz)
            local latDiff = abs(da.lat - db.lat)
            if dist < da.nearest then da.nearest = dist end
            if dist < db.nearest then db.nearest = dist end
            if sameLine(da, db, latDiff) then
              if dp > 0 then   -- b is ahead of a
                if dist < da.gapAhead then da.carAhead, da.gapAhead = b, dist end
                if dist < db.gapBehind then db.carBehind, db.gapBehind = a, dist end
              elseif dp < 0 then
                if dist < da.gapBehind then da.carBehind, da.gapBehind = b, dist end
                if dist < db.gapAhead then db.carAhead, db.gapAhead = a, dist end
              end
            end
            -- Side by side: the same spot along the track on different lines, within 8 m.
            if abs(dp) < 0.01 and latDiff > 0.3 and dist < 8 then
              local aAhead = da.prog > db.prog
              da.sbs, da.sbsRole = b, aAhead and "defense" or "attack"
              db.sbs, db.sbsRole = a, aAhead and "attack" or "defense"
            end
          end
        end
      end
    end
  end
  return true
end

return F

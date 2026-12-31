-- Rolling start without the formation lap ("Enable Formation Lap" off).
--
-- The field is moved from the grid to the double-file point (TrackShape.BasePoint) and released from
-- there one car at a time; the double file, the green and everything after them are the normal ones.
--
--   staged (or the race start) -> the mode is locked for this attempt as soon as the player is out of
--             the setup menu, so the setting can still be changed there; every car is put in its slot
--             and checked, again and again until the start: AC can respawn the grid after a restart
--   ready  -> Finalize marks the cars as being on their flying lap; the formation takes over
--   racing -> the first car over the line shows whether AC counted that crossing as a lap
--
-- Laps: the dashboard adds a lap to the race for the formation lap. A car that never drove one may
-- cross the line for the first time without AC counting it, exactly like a car starting from the grid.
-- AC's own finish is then a lap too far, so timed_race.lua ends the race on S.shortStartFinishLaps.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local RCtl = require("src/rolling/control")
local TrackShape = require("src/rolling/track_shape")

local sFormat = string.format
local getCar = ac.getCar

local M = {}

local slots = nil          -- [carIndex] = { p, offset, side, double, pos, back, tries, at, flip, ok }
local ready = false        -- Finalize has run
local clock = 0.0
local startedAt = nil      -- clock when the session was first seen started without the field in place
local lastProgress = {}    -- lap measurement: car index -> progress last frame
local crossed = {}         -- car index -> true once it went over the line

function M.Reset()
  slots, ready, clock, startedAt = nil, false, 0.0, nil
  lastProgress, crossed = {}, {}
  S.rollingShortStart = false
  S.rollingLapOffset = nil
  S.shortStartFinishLaps = nil
  S.shortStartPreLine = {}
end

local function worldAt(p)
  local ok, w = pcall(ac.trackProgressToWorldCoordinate, p % 1.0)
  if ok and w and U.IsFinite(w.x) and U.IsFinite(w.z) then return w end
  return nil
end

-- Lane offset of a column at progress p: either side of the track centre when the track has side data
-- (a positive offset is to the right of the racing line), pulled in on a narrow track.
local function laneOffset(p, side)
  local lane, shift = C.ROLLING_START_LANE_METERS, 0.0
  local ok, sides = pcall(ac.getTrackAISplineSides, p % 1.0)
  if ok and sides and U.IsFinite(sides.x) and U.IsFinite(sides.y) and sides.x > 0 and sides.y > 0 then
    lane = math.max(C.ROLLING_START_CENTRE_MIN_LANE_M,
        math.min(lane, (sides.x + sides.y) * 0.5 - C.ROLLING_START_CENTRE_EDGE_MARGIN_M))
    shift = math.max(-C.ROLLING_START_CENTRE_MAX_SHIFT_M,
        math.min(C.ROLLING_START_CENTRE_MAX_SHIFT_M, (sides.y - sides.x) * 0.5))
  end
  return shift + side * lane
end

-- Slots from the front of the first class backwards. Two columns where cars may already run in double
-- file; single file on the racing line further back, and everywhere when a hairpin is still to come.
local function buildSlots(trackLength)
  local base = TrackShape.BasePoint(trackLength)
  local short = TrackShape.IsShortZone(trackLength)
  local entry = TrackShape.EarliestEntry(trackLength)
  local built = {}
  local back = -C.SHORT_START_LEAD_M   -- metres behind the double-file point
  for _, group in ipairs(S.rollingStartGroups) do
    local poleState = S.rollingStartCars[group.cars[1]]
    local poleSide = poleState and poleState.startSide or 1
    local k = 1
    while k <= #group.cars do
      local p = base - back / trackLength
      local double = not short and p >= entry
      for n = k, math.min(#group.cars, double and k + 1 or k) do
        local side = (n % 2 == 1) and poleSide or -poleSide
        local offset = double and laneOffset(p, side) or 0.0
        local a, b = worldAt(p), worldAt(p + 2.0 / trackLength)
        if not (a and b) then return nil end
        local fx, fz = b.x - a.x, b.z - a.z
        local len = math.sqrt(fx * fx + fz * fz)
        if len < 1e-3 then return nil end
        fx, fz = fx / len, fz / len
        built[group.cars[n]] = {
          p = p % 1.0, offset = offset, side = side, double = double, tries = 0, at = -1000.0, flip = 1,
          pos = vec3(a.x - fz * offset, a.y + C.SHORT_START_LIFT_M, a.z + fx * offset),
          fx = fx, fz = fz,
        }
      end
      k = k + (double and 2 or 1)
      back = back + C.SHORT_START_ROW_M
    end
    back = back - C.SHORT_START_ROW_M + C.SHORT_START_CLASS_GAP_M
  end
  return built
end

local function hold(carIndex)
  if carIndex ~= 0 or S.playerAutopilotOn == true then
    RCtl.HoldRollingCar(carIndex)
  elseif physics.forceUserBrakesFor then
    pcall(physics.forceUserBrakesFor, C.SHORT_START_BRAKE_SECONDS, 1.0)
  end
end

-- True when the car stands in its slot, facing down the track. Moves it there otherwise.
local function ensurePlaced(carIndex, slot)
  local car = getCar(carIndex)
  if not (car and car.position and car.look) then return false end
  local dx, dz = car.position.x - slot.pos.x, car.position.z - slot.pos.z
  local near = dx * dx + dz * dz <= C.SHORT_START_TOLERANCE_M * C.SHORT_START_TOLERANCE_M
  local forward = car.look.x * slot.fx + car.look.z * slot.fz > 0
  if near and forward then return true end
  if clock - slot.at < C.SHORT_START_RETRY_SECONDS then return false end
  if near and slot.tries > 0 then slot.flip = -slot.flip end
  slot.at, slot.tries = clock, slot.tries + 1
  -- setCarPosition's direction points out of the back of the car (see safetycar.lua).
  local ok, err = pcall(physics.setCarPosition, carIndex, slot.pos, vec3(-slot.fx * slot.flip, 0, -slot.fz * slot.flip))
  if not ok and slot.tries == 1 then U.Log("SHORT: setCarPosition failed: " .. tostring(err)) end
  if physics.setCarVelocity then pcall(physics.setCarVelocity, carIndex, vec3(0, 0, 0)) end
  return false
end

-- Hands the placed field to the formation. A car that could not be moved is still on the grid, ahead of
-- the field: it goes to the pits and sits the start out.
local function finalize()
  ready = true
  for _, group in ipairs(S.rollingStartGroups) do
    for _, carIndex in ipairs(group.cars) do
      local state, slot = S.rollingStartCars[carIndex], slots[carIndex]
      if state and slot and slot.ok then
        state.startSide = slot.side
        state.currentSplineOffset = slot.offset
        state.hasRolledOver = true
        state.travelled = 1.0
        state.lastProgress, state.gridProgress = slot.p, slot.p
        if slot.double then group.formingUp = true end
        S.shortStartPreLine[carIndex] = true
      elseif state and carIndex ~= 0 then
        state.retired, state.dropped = true, true
        if physics.teleportCarTo and ac.SpawnSet then pcall(physics.teleportCarTo, carIndex, ac.SpawnSet.Pits) end
        U.Log(sFormat("SHORT: car %d could not be placed; sent to the pits", carIndex))
      end
    end
  end
  U.Log("SHORT: field in place at the double-file point")
end

local function giveUp(reason)
  slots, ready = nil, true
  S.rollingShortStart = false
  U.Log("SHORT: " .. reason .. "; driving the formation lap instead")
end

-- Called every frame while the rolling start is staged. Returns true when the formation may begin.
function M.Stage(sim, dt)
  clock = clock + dt
  local started = sim.isSessionStarted == true
  if not S.rollingShortStart then
    if ready or S.formationLapEnabled then return true end
    if sim.isInMainMenu == true and not started then return false end
    if not (physics.setCarPosition and ac.trackProgressToWorldCoordinate) then
      giveUp("cars cannot be moved with this CSP version")
      return true
    end
    slots = buildSlots(sim.trackLengthM)
    if not slots then
      giveUp("no track position for the cars")
      return true
    end
    S.rollingShortStart = true
    U.Log("SHORT: formation lap off; moving the field to the double-file point")
  end

  local placed, total = 0, 0
  for carIndex, slot in pairs(slots) do
    total = total + 1
    hold(carIndex)
    slot.ok = ensurePlaced(carIndex, slot)
    if slot.ok then placed = placed + 1 end
  end
  if not started then return false end
  startedAt = startedAt or clock
  if placed < total and clock - startedAt < C.SHORT_START_PLACE_MAX_SECONDS then return false end
  local first = S.rollingStartQueue[1]
  local player = slots[0]
  -- Nothing to form up on (or the human left behind on the grid): the cars that did move are on the
  -- same lap as the rest, so a normal formation lap still sorts the field out.
  if not (first and slots[first] and slots[first].ok) or (player and not player.ok) then
    giveUp(sFormat("only %d of %d cars could be placed", placed, total))
    return true
  end
  finalize()
  return true
end

-- Keeps the human car on the brakes until its turn to go (there is no autopilot in this mode).
function M.HoldPlayer()
  local state = S.rollingStartCars[0]
  if S.rollingShortStart and state and not state.released and S.playerAutopilotOn ~= true then hold(0) end
end

-- What the start banner tells the human driver (green_lights.lua), nil when there is nothing to tell:
--   { key = "ready" }                                    in place, nobody has left yet
--   { key = "otherClass", leaving = label, own = label }  another class is leaving; the car stays locked
--   { key = "ownClass", ahead = n }                       own class is leaving, n cars go first; still locked
--   { key = "go", frontRow = bool }                       the car has just been let go; the front row of
--                                                        its class has no car ahead to follow
function M.PlayerStatus()
  if not S.rollingShortStart then return nil end
  local player = S.rollingStartCars[0]
  if not player or player.green or player.retired then return nil end
  if S.rollingStartState == "staged" then return { key = "ready" } end
  if S.rollingStartState ~= "rolling" then return nil end
  if player.released then
    local since = (S.rollingStartSessionTime or 0) - (player.releasedAt or -1000)
    return since < C.SHORT_START_GO_BANNER_SECONDS and { key = "go", frontRow = (player.classPosition or 1) <= 2 } or nil
  end
  -- The class leaving now is the first one with a car still waiting.
  for groupIndex, group in ipairs(S.rollingStartGroups) do
    local ahead = 0
    for _, carIndex in ipairs(group.cars) do
      if carIndex == 0 then return { key = "ownClass", ahead = ahead } end
      local state = S.rollingStartCars[carIndex]
      if state and not state.released and not state.dropped then
        if groupIndex ~= player.groupIndex then
          local own = S.rollingStartGroups[player.groupIndex]
          return { key = "otherClass", leaving = group.label, own = own and own.label or "" }
        end
        ahead = ahead + 1
      end
    end
  end
  return nil
end

local function onLapOffsetKnown(sim, carIndex, laps)
  S.rollingLapOffset = laps >= 1 and 1 or 0
  U.Log(sFormat("SHORT: car %d over the line on lap count %d: lap offset %d", carIndex, laps, S.rollingLapOffset))
  if S.rollingLapOffset ~= 0 then return end
  S.liveRollingStartLapOffset = 0
  if (S.timedRaceMinutes or 0) > 0 or Sess.ReadRollingStartLapOffset() ~= 1 then return end
  local ok, sessionLaps = pcall(function() return ac.getSession(sim.currentSessionIndex).laps end)
  if ok and type(sessionLaps) == "number" and sessionLaps > 1 then
    S.shortStartFinishLaps = sessionLaps - 1
    U.Log(sFormat("SHORT: the race ends at lap count %d", S.shortStartFinishLaps))
  end
end

-- Every live frame: which cars have crossed the line, and whether AC counted it as a lap.
function M.Update(sim)
  if not (S.rollingShortStart and ready) then return end
  local trackLength = sim.trackLengthM
  if not U.IsFinite(trackLength) or trackLength <= 0 then return end
  for carIndex in pairs(S.rollingStartCars) do
    local car = getCar(carIndex)
    local p = car and type(car.splinePosition) == "number" and U.NormalizeTrackProgress(car.splinePosition)
    if p then
      local last = lastProgress[carIndex]
      lastProgress[carIndex] = p
      if last and last > 0.9 and p < 0.1 and not crossed[carIndex] then
        crossed[carIndex] = true
        S.shortStartPreLine[carIndex] = nil
      end
      -- Read a little past the line: AC's lap count and the spline are out of step right at it.
      if crossed[carIndex] and S.rollingLapOffset == nil and p < 0.5
          and p * trackLength > C.SHORT_START_LAP_CHECK_M and car.isInPitlane ~= true then
        onLapOffsetKnown(sim, carIndex, car.lapCount or 0)
      end
    end
  end
end

return M

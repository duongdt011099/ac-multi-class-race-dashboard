-- Where each car is in its lap, shared by the flags (blue_flag.lua, chequered_flag.lua): its progress,
-- whether it is in the pits, and whether its lap count can be trusted right now.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")

local getCar = ac.getCar

local M = {}

local clock = 0.0
local lapCounts = {}      -- car index -> lap count at the last scan
local lapChangedAt = {}   -- car index -> clock of its last lap count change
local preStart = {}       -- car index -> true while it is on the grid behind the line (lap 0)

function M.Progress(car)
  if type(car.splinePosition) ~= "number" then return nil end
  return U.NormalizeTrackProgress(car.splinePosition)
end

-- True when the car is not out on the racing track: in the pit lane or its pit box. AC's own pit
-- flags miss the pit lane on some tracks (its "pits area" is not always marked), so the pit-lane
-- surface under the wheels and the distance from the racing line count too: a pit lane running
-- beside the main straight is further from the AI spline than the track is wide. Cars in the pits
-- are left out by every flag.
function M.InPit(car, p)
  if car.isInPitlane == true or car.isInPit == true then return true end
  local wheels = U.SafeGet(car, "wheels")
  if wheels then
    for w = 0, 3 do
      local wheel = wheels[w]
      if wheel and U.SafeGet(wheel, "surfacePitlane") == true then return true end
    end
  end
  if p and car.position and ac.getTrackAISplineSides and ac.trackProgressToWorldCoordinate then
    local ok, off = pcall(function()
      local sides = ac.getTrackAISplineSides(p)
      if math.max(sides.x, sides.y) < 1.0 then return nil end   -- no track width data
      local centre = ac.trackProgressToWorldCoordinate(p)
      local dx, dz = car.position.x - centre.x, car.position.z - centre.z
      return math.sqrt(dx * dx + dz * dz) - math.max(sides.x, sides.y)
    end)
    if ok and U.IsFinite(off) and off > C.BLUE_PIT_LANE_OFFSET_M then return true end
  end
  return false
end

-- Remembers when each car's lap count last changed and which cars are still on the grid behind the
-- line. Runs for every car at every scan, before the flags are decided.
function M.Scan(now)
  clock = now
  for i = 0, S.driverCount - 1 do
    local car = getCar(i)
    local p = car and M.Progress(car)
    if p then
      local laps = car.lapCount or 0
      if lapCounts[i] ~= nil and lapCounts[i] ~= laps then lapChangedAt[i] = clock end
      lapCounts[i] = laps
      -- A car first seen on the grid (lap count 0, just behind the line) has not started its lap:
      -- its race distance is p - 1 until it crosses the line, or it would look a lap ahead of the
      -- cars already past it.
      if preStart[i] == nil then preStart[i] = laps == 0 and p > C.BLUE_GRID_PROGRESS end
      if preStart[i] and (laps > 0 or p < 0.5) then preStart[i] = false end
    end
  end
end

-- True when the car's lap count has been steady for a moment. Around the start/finish line AC's lap
-- count and spline position are briefly out of step, which puts a car a whole lap up or down.
function M.IsSettled(i)
  return clock - (lapChangedAt[i] or -1000.0) >= C.BLUE_LINE_SETTLE_SECONDS
end

function M.IsPreStart(i)
  -- Started from the double-file point: only when AC did not count the first crossing as a lap.
  if S.rollingShortStart then return S.rollingLapOffset == 0 and S.shortStartPreLine[i] == true end
  return preStart[i] == true
end

-- Lap count at the last scan (0 for a car not seen yet).
function M.LapCount(i)
  return lapCounts[i] or 0
end

function M.Reset()
  lapCounts, lapChangedAt, preStart = {}, {}, {}
  clock = 0.0
end

return M

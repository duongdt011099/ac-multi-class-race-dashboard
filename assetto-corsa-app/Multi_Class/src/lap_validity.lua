-- Best lap of every car, counting only the laps that should count. AC's car.bestLapTimeMs counts
-- every lap, so this module watches each car's laps and keeps its own best:
--   * a lap that touched the pit lane does not count: the out lap of a car that started from the
--     pits (timed from the pit exit, so it can look quick) and the in lap. A car leaving the pits
--     sets its first time on the lap after its out lap;
--   * with penalties on, a cut (invalid) lap of the player does not count. Lap validity is
--     physics-only, so it is only checked for the player's car.
local U = require("src/util")
local S = require("src/state")

local M = {}

-- How long to wait, after the lap count goes up, for previousLapTimeMs / isLastLapValid to catch
-- up before the completed lap is judged anyway.
local SETTLE_SECONDS = 1.0

local sessionIndex = nil
local cars = {}   -- car index -> per-car tracking, see newTrack

local function newTrack()
  return {
    lapCount = nil,      -- lap count when last seen
    lapValid = true,     -- current lap has stayed valid so far (player only)
    lapInPit = false,    -- current lap touched the pit lane
    pending = nil,       -- completed lap waiting to be judged: { valid, inPit, prevMs, since }
    bestMs = nil,        -- best counted lap of this session
  }
end

function M.Reset()
  sessionIndex = nil
  cars = {}
end

local function penaltiesOn(sim)
  local ok, on = pcall(function() return sim.penaltiesEnabled end)
  return ok and on == true
end

local function num(v)
  return type(v) == "number" and v or 0
end

local function inPits(car)
  return car.isInPitlane == true or car.isInPit == true
end

local function judgePending(i, t, car, force, checkValidity)
  local p = t.pending
  if not p then return end
  local prevMs = num(car.previousLapTimeMs)
  if not force and prevMs == p.prevMs and os.clock() - p.since < SETTLE_SECONDS then return end
  t.pending = nil
  if prevMs <= 0 then return end
  if p.inPit then
    if i == 0 then U.Log(string.format("LAP: player lap %d touched the pits (%d ms) - not counted", t.lapCount or 0, prevMs)) end
    return
  end
  if checkValidity and not (p.valid and car.isLastLapValid ~= false) then
    U.Log(string.format("LAP: player lap %d invalid (%d ms) - not counted", t.lapCount or 0, prevMs))
    return
  end
  if t.bestMs == nil or prevMs < t.bestMs then t.bestMs = prevMs end
end

local function updateCar(i, car, checkValidity, now)
  local t = cars[i]
  if not t then t = newTrack(); cars[i] = t end
  local lc = num(car.lapCount)
  if t.lapCount and lc < t.lapCount then t = newTrack(); cars[i] = t end

  if t.lapCount == nil then
    -- First look at this car (app loaded mid-session): AC's best is all there is to go on.
    t.lapCount = lc
    if lc >= 2 and not checkValidity then
      local acBest = num(car.bestLapTimeMs)
      if acBest > 0 then t.bestMs = acBest end
    end
    t.lapInPit = inPits(car)
    return
  elseif lc > t.lapCount then
    judgePending(i, t, car, true, checkValidity)
    -- A car crossing the line inside the pit lane is still on a pit lap.
    -- Started from the double-file point: the stretch up to the line is no lap, even when AC counts it.
    local partial = S.rollingShortStart and t.lapCount == 0 and S.rollingLapOffset ~= 0
    t.pending = { valid = t.lapValid, inPit = t.lapInPit or partial, prevMs = num(car.previousLapTimeMs), since = now }
    t.lapCount = lc
    t.lapValid = true
    t.lapInPit = false
  end

  if t.pending then judgePending(i, t, car, false, checkValidity) end
  if inPits(car) then t.lapInPit = true end
  if checkValidity and car.isLapValid == false then t.lapValid = false end
end

-- Called every live frame.
function M.Update(sim)
  if sessionIndex ~= sim.currentSessionIndex then
    M.Reset()
    sessionIndex = sim.currentSessionIndex
  end
  local penalties = penaltiesOn(sim)
  local now = os.clock()
  local count = S.driverCount or 0
  for i = 0, count - 1 do
    local ok, car = pcall(ac.getCar, i)
    if ok and car then
      local okU, err = pcall(updateCar, i, car, i == 0 and penalties, now)
      if not okU then U.Log("LAP: update failed for car " .. i .. ": " .. tostring(err)) end
    end
  end
end

-- Best counted lap of car idx in ms, or nil when it has none yet.
function M.BestLapMs(idx, car)
  local t = cars[idx]
  if t then return t.bestMs end
  -- Not tracked (the safety car, or before the first update): AC's own value.
  if not car then
    local ok, c = pcall(ac.getCar, idx)
    if not ok or not c then return nil end
    car = c
  end
  local bt = num(car.bestLapTimeMs)
  if bt > 0 then return bt end
  return nil
end

return M

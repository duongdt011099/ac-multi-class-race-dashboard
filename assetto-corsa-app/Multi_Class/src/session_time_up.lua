-- End of a practice / qualifying session. When AC's session clock runs out, every car may finish
-- the lap it is on; after that it has taken the flag. AC itself lets the AI keep lapping, so this
-- module does what the timed race does at its end: a car that has taken the flag (crossed the line
-- after the time ran out) is sent to the pits a few seconds later and the AI is held there.
-- An AI car stuck on track (crashed, stopped) would never take the flag, so it goes to the pits too.
-- The hold is released as soon as the session changes, so the next session starts normally.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")

local M = {}

local getCar = ac.getCar
local sFormat = string.format

-- An AI car stopped on track this long after the time ran out is taken to the pits.
local STUCK_SECONDS = 5.0

local sessionKey = nil
local qualiPractice = nil   -- latched per session: AC clears the session name once the result is up
local seenClock = false     -- the session clock was seen running (> 0) in this session
local timeUp = false
local expiryLaps = {}       -- car index -> lap count when the time ran out
local finishedAt = {}       -- car index -> clock when it took the flag
local inPitsDone = {}       -- car index -> sent to / found in the pits
local held = {}             -- AI car index -> held in the pits by this module
local teleportAt = {}
local stillSince = {}       -- AI car index -> clock since it has been stopped on track
local clock, nextHoldAt, nextStatusAt = 0.0, 0.0, 0.0

local function carInPits(car)
  return U.SafeBool(car, "isInPit") == true or U.SafeBool(car, "isInPitlane") == true
end

local function lapCountOf(car)
  local ok, lc = pcall(function() return car.lapCount end)
  return (ok and type(lc) == "number") and lc or 0
end

local function release()
  for i in pairs(held) do
    pcall(physics.setGentleStop, i, false)
    pcall(physics.setAITopSpeed, i, 1e9)
    pcall(physics.setAIThrottleLimit, i, 1.0)
    pcall(physics.setAIStopCounter, i, 0.0)
  end
end

function M.Reset()
  release()
  sessionKey, qualiPractice, seenClock, timeUp = nil, nil, false, false
  expiryLaps, finishedAt, inPitsDone, held, teleportAt, stillSince = {}, {}, {}, {}, {}, {}
  clock, nextHoldAt, nextStatusAt = 0.0, 0.0, 0.0
end

-- True once the practice / qualifying clock has run out.
function M.IsTimeUp()
  return timeUp
end

local function holdAI(i, car)
  held[i] = true
  pcall(physics.setGentleStop, i, true)
  pcall(physics.setAITopSpeed, i, 0.0)
  pcall(physics.setAIThrottleLimit, i, 0.0)
  pcall(physics.setAIStopCounter, i, C.ROLLING_START_STOP_COUNTER_HELD)
  -- The AI drives back out of the pits on its own; send it back.
  if not carInPits(car) and clock - (teleportAt[i] or -1000.0) >= 2.0 then
    teleportAt[i] = clock
    pcall(physics.teleportCarTo, i, ac.SpawnSet.Pits)
    U.Log(sFormat("SESSION: car %d left the pits after the flag; sent back", i))
  end
end

local function onTimeUp()
  timeUp = true
  for i = 0, S.driverCount - 1 do
    local ok, car = pcall(getCar, i)
    expiryLaps[i] = (ok and car) and lapCountOf(car) or 0
  end
  U.Log("SESSION: time up; cars finish their current lap and go to the pits")
end

-- True once AI car i has been stopped on track for STUCK_SECONDS.
local function stuckOnTrack(i, car)
  if i == 0 or carInPits(car) then
    stillSince[i] = nil
    return false
  end
  local ok, speed = pcall(function() return car.speedKmh end)
  if not ok or type(speed) ~= "number" or speed >= 5.0 then
    stillSince[i] = nil
    return false
  end
  stillSince[i] = stillSince[i] or clock
  return clock - stillSince[i] >= STUCK_SECONDS
end

local function updateCar(i, car)
  if inPitsDone[i] then
    if i ~= 0 then holdAI(i, car) end
    return
  end
  if stuckOnTrack(i, car) then
    finishedAt[i], inPitsDone[i] = finishedAt[i] or clock, true
    local ok, err = pcall(physics.teleportCarTo, i, ac.SpawnSet.Pits)
    teleportAt[i] = clock
    U.Log(sFormat("SESSION: car %d stuck on track after time up, teleport to pits ok=%s %s", i, tostring(ok), ok and "" or tostring(err)))
    return
  end
  if finishedAt[i] == nil then
    if carInPits(car) then
      -- Already in the pits when the time ran out (or went in afterwards): its session is over.
      finishedAt[i], inPitsDone[i] = clock, true
    elseif lapCountOf(car) > (expiryLaps[i] or 0) then
      finishedAt[i] = clock
      if i ~= 0 then pcall(physics.setGentleStop, i, true) end
      U.Log(sFormat("SESSION: car %d took the flag", i))
    end
  elseif clock - finishedAt[i] >= C.TIMED_RACE_PIT_DELAY_SECONDS then
    inPitsDone[i] = true
    local ok, err = pcall(physics.teleportCarTo, i, ac.SpawnSet.Pits)
    teleportAt[i] = clock
    U.Log(sFormat("SESSION: car %d finished, teleport to pits ok=%s %s", i, tostring(ok), ok and "" or tostring(err)))
  end
end

-- Practice / qualifying (hotlap too) from the session type enum, the display name as a fallback.
-- Latched once known: the name is gone, and the session no longer counts as valid, once AC has
-- put the result up, but the cars still have to be brought in after that.
local function readQualiPractice(sim)
  if qualiPractice ~= nil then return qualiPractice end
  local folder = Sess.SessionTypeToFolder(Sess.ReadLiveSessionType(sim))
  if folder ~= nil then
    qualiPractice = folder ~= C.SUBFOLDER_RACE
  elseif Sess.GetSessionNameLower(sim) ~= "" then
    qualiPractice = Sess.IsQualiPracticeMode(sim)
  end
  return qualiPractice == true
end

-- Runs every live frame, also after the session has ended (the result screen).
function M.Update(sim, dt)
  -- Keyed on the index only: the session name (part of Sess.GetCurrentSessionKey) disappears at the end.
  local key = sim.currentSessionIndex
  if key ~= sessionKey then
    M.Reset()
    sessionKey = key
  end
  if not readQualiPractice(sim) then return end

  if not timeUp then
    if sim.isSessionStarted ~= true then return end
    local ok, left = pcall(function() return sim.sessionTimeLeft end)
    if not ok or type(left) ~= "number" then return end
    if left > 0 then
      seenClock = true
    elseif seenClock then
      onTimeUp()
    end
    return
  end

  if not physics.teleportCarTo or not ac.SpawnSet then return end
  clock = clock + dt
  if clock < nextHoldAt then return end
  nextHoldAt = clock + 0.25
  local logStatus = clock >= nextStatusAt
  if logStatus then nextStatusAt = clock + 10.0 end
  local running, finished, inPits, onTrack = {}, 0, 0, {}
  for i = 0, S.driverCount - 1 do
    local ok, car = pcall(getCar, i)
    if ok and car and i ~= S.safetyCarIndex then
      updateCar(i, car)
      if logStatus then
        if carInPits(car) then inPits = inPits + 1 end
        if inPitsDone[i] then
          finished = finished + 1
          -- Sent to the pits but not there: the teleport did not take.
          if not carInPits(car) then onTrack[#onTrack + 1] = sFormat("%d(%.0fkm/h)", i, car.speedKmh or 0) end
        elseif finishedAt[i] == nil then
          running[#running + 1] = sFormat("%d(%.0fkm/h)", i, car.speedKmh or 0)
        end
      end
    end
  end
  if logStatus then
    U.Log(sFormat("SESSION: status after time up: done=%d inPits=%d stillRunning=[%s] doneButOnTrack=[%s]",
        finished, inPits, table.concat(running, " "), table.concat(onTrack, " ")))
  end
end

return M

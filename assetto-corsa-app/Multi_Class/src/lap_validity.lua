-- Best lap of the player's car counting valid laps only.
--
-- With penalties on, AC still records a cut (invalid) lap in car.bestLapTimeMs, so a player who
-- cuts the track in qualifying would top the leaderboard with a lap that should not count. This
-- module watches the player's laps and keeps the best of the valid ones; BestLapMs() hands that
-- out for the player car and AC's own value for every other car (AI never cut, and lap validity
-- is physics-only so it is not reliable for them).
local U = require("src/util")

local M = {}

-- How long to wait, after the lap count goes up, for previousLapTimeMs / isLastLapValid to catch
-- up before the completed lap is judged anyway.
local SETTLE_SECONDS = 1.0

local track

function M.Reset()
  track = {
    sessionIndex = nil,
    lapCount = nil,      -- player's lap count when last seen
    lapValid = true,     -- current lap has stayed valid so far
    pending = nil,       -- completed lap waiting to be judged: { valid, prevMs, since }
    bestMs = nil,        -- best valid lap of this session
  }
end
M.Reset()

local function penaltiesOn(sim)
  local ok, on = pcall(function() return sim.penaltiesEnabled end)
  return ok and on == true
end

local function num(car, field)
  local ok, v = pcall(function() return car[field] end)
  if ok and type(v) == "number" then return v end
  return 0
end

local function bool(car, field)
  local ok, v = pcall(function() return car[field] end)
  if ok and type(v) == "boolean" then return v end
  return nil
end

local function judgePending(car, force)
  local p = track.pending
  if not p then return end
  local prevMs = num(car, "previousLapTimeMs")
  if not force and prevMs == p.prevMs and os.clock() - p.since < SETTLE_SECONDS then return end
  track.pending = nil
  local valid = p.valid and bool(car, "isLastLapValid") ~= false
  -- AC's best covers every counted lap, valid or not: a lap faster than it is not a counted lap
  -- (an out lap from the pits, for example), so it never becomes the best.
  local acBest = num(car, "bestLapTimeMs")
  local counted = prevMs > 0 and acBest > 0 and prevMs >= acBest
  if valid and counted and (track.bestMs == nil or prevMs < track.bestMs) then
    track.bestMs = prevMs
  end
  if not valid and prevMs > 0 then
    U.Log(string.format("LAP: player lap %d invalid (%d ms) - not counted", track.lapCount or 0, prevMs))
  end
end

-- Called every live frame.
function M.Update(sim)
  local okCar, car = pcall(ac.getCar, 0)
  if not okCar or not car then return end
  local lc = num(car, "lapCount")

  if track.sessionIndex ~= sim.currentSessionIndex or (track.lapCount and lc < track.lapCount) then
    M.Reset()
    track.sessionIndex = sim.currentSessionIndex
  end

  if track.lapCount == nil then
    -- First look at this session (app loaded mid-session): only the last lap can be judged.
    track.lapCount = lc
    local prevMs = num(car, "previousLapTimeMs")
    if lc > 0 and prevMs > 0 and bool(car, "isLastLapValid") == true then track.bestMs = prevMs end
  elseif lc > track.lapCount then
    judgePending(car, true)
    track.pending = { valid = track.lapValid, prevMs = num(car, "previousLapTimeMs"), since = os.clock() }
    track.lapCount = lc
    track.lapValid = true
  end

  judgePending(car, false)
  if bool(car, "isLapValid") == false then track.lapValid = false end
end

-- Best lap of car idx in ms, or nil when it has none. The player's car counts valid laps only
-- while penalties are on.
function M.BestLapMs(idx, car)
  if idx == 0 and penaltiesOn(ac.getSim()) then
    return track.bestMs
  end
  if not car then
    local ok, c = pcall(ac.getCar, idx)
    if not ok or not c then return nil end
    car = c
  end
  local bt = num(car, "bestLapTimeMs")
  if bt > 0 then return bt end
  return nil
end

return M

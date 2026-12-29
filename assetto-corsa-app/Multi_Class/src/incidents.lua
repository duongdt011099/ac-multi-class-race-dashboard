-- Counts what the player did wrong in a race: contacts with other cars, hits against walls and
-- track cuts. Exported with the race result, where the dashboard's career mode turns them into the
-- safety rating. Nothing is counted during the formation lap, in the pits or after the finish.
local S = require("src/state")
local U = require("src/util")

local M = {}

-- One touch lasts several frames and often bounces: the same opponent counts once in this time.
local REPEAT_SECONDS = 3.0
-- collidedWith is also 0 when the floor scrapes a kerb, so a wall only counts with a real jolt.
local WALL_MIN_G = 7.0
local MIN_SPEED_KMH = 15

local totals = { contacts = 0, walls = 0, cuts = 0 }
local lastHitAt = {}
local lastCuts = nil

function M.Reset()
  totals = { contacts = 0, walls = 0, cuts = 0 }
  lastHitAt = {}
  lastCuts = nil
end

-- A copy, so the result snapshot keeps its values when a new session resets the counters.
function M.Totals()
  return { contacts = totals.contacts, walls = totals.walls, cuts = totals.cuts }
end

local function count(key, target, now)
  if now - (lastHitAt[target] or -1000) >= REPEAT_SECONDS then
    totals[key] = totals[key] + 1
    U.Log(string.format("INCIDENT: %s (target %d), now %d", key, target, totals[key]))
  end
  lastHitAt[target] = now
end

local function horizontalG(car)
  local a = car.acceleration
  if not a then return 0 end
  return math.sqrt(a.x * a.x + a.z * a.z)
end

-- racing: the race is under way (green flag), as decided by frame.lua. Called every live frame.
function M.Update(racing)
  if not racing then
    lastCuts = nil
    return
  end
  local car = ac.getCar(0)
  if not car or car.isRaceFinished == true or car.isInPitlane == true or car.isInPit == true then
    lastCuts = nil
    return
  end

  local now = os.clock()
  -- collidedWith: 0 = the track, else the car index PLUS ONE, -1 = nothing.
  local hit = car.collidedWith
  if type(hit) == "number" and (car.speedKmh or 0) >= MIN_SPEED_KMH then
    if hit > 0 then
      count("contacts", hit, now)
    elseif hit == 0 and horizontalG(car) >= WALL_MIN_G then
      count("walls", 0, now)
    end
  end

  -- Cuts of the current lap: the counter starts again at 0 on every lap.
  local cuts = car.lapCutsCount
  if type(cuts) == "number" then
    if lastCuts ~= nil and cuts > lastCuts then
      totals.cuts = totals.cuts + (cuts - lastCuts)
      U.Log("INCIDENT: track cut, now " .. totals.cuts)
    end
    lastCuts = cuts
  end
end

return M

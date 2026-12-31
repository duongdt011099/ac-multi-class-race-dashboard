-- Driver changes in a race. The dashboard sends the crew of every car and the longest stint one driver
-- may do (WEC / IMSA: four hours at a time and the whole crew has to drive, shortened with the race).
--   * The stint runs on the race clock. It stands still under a yellow flag or safety car, when stopping
--     is no use, and while the crash guard repairs the car.
--   * AI cars plan every stint so that the crew lasts to the flag, at a different length for each car so
--     they do not all pit at once, and call a stop in time. A stop for fuel or tyres is used as well.
--   * The human is warned C.DRIVER_WARN_LAPS before the limit and chooses in the pits who takes over
--     (drivers/choice.lua). A change that is due goes ahead by itself when nothing is chosen.
--   * A change takes C.DRIVER_CHANGE_SECONDS in the box. An AI car is held for the rest of it once its service is
--     over; the human's car stays on the jacks (pit/pit_stop.lua asks M.Busy). The human's car is never
--     touched during its service: that makes the game reset it.
--   * Past the limit a car gets C.DRIVER_PENALTY_SECONDS, and again for each further lap. The time is
--     added to its race time in the result (export/json.lua).
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local Crew = require("src/drivers/crew")
local TimedRace = require("src/timed_race")

local sFormat = string.format
local max, min, ceil, random = math.max, math.min, math.ceil, math.random
local getCar = ac.getCar

local M = {}

local cars = {}           -- car index -> { plan, visit, job, requested, missed, countedLaps }
local notices = {}        -- changes to show: { car, from, to, at }
local clock = 0.0         -- seconds of live running
local lastRace = 0.0      -- S.timedRaceSeconds at the last update
local active = false
local human = { open = false, pick = nil, due = false }   -- pick: driver number, 0 = keep driving
local penaltyShownAt = -100.0

local function stateOf(i)
  local s = cars[i]
  if not s then
    s = { requested = false, missed = 0 }
    cars[i] = s
  end
  return s
end

local function inLane(car) return car.isInPitlane == true or car.isInPit == true end

local function flagOn(car, key)
  local v = U.SafeGet(car, key)
  return v == true or (type(v) == "string" and v ~= "" and v ~= "false")
end

local function beingServiced(car)
  return flagOn(car, "isChangingTyres") or flagOn(car, "isRefueling") or flagOn(car, "isRepairing")
end

local function lapSeconds(car)
  local t = car.bestLapTimeMs or 0
  if t <= 0 then t = car.previousLapTimeMs or 0 end
  return t > 0 and t / 1000 or C.DRIVER_FALLBACK_LAP_SECONDS
end

-- The driver of crew c cannot stay in the car until the flag.
local function changeNeeded(c)
  return Crew.MaxStint() - c.stint < (TimedRace.SecondsLeft() or 0)
end

-- How long the driver now in car i should stay, or nil when they can finish the race.
local function planStint(car)
  local limit, left = Crew.MaxStint(), TimedRace.SecondsLeft() or 0
  local last = limit * 0.97
  if left <= last then return nil end
  -- Called up to a lap before the car reaches the pits, and it must get there before the limit.
  local longest = max(limit * 0.5, limit - 1.6 * lapSeconds(car))
  local others = ceil((left - last) / longest) - 1
  local shortest = max(longest * 0.6, min(longest, left - last - others * longest))
  return shortest + random() * (longest - shortest)
end

local function humanDrives() return not S.playerAutopilotOn and not S.developerMode end

-- ---------------------------------------------------------------------------------------------
-- AI stops
local function setRequest(i, s, on)
  if s.requested == on then return end
  s.requested = on
  -- The strategy also asks for the right fuel; without it the game's own AI decides on that.
  if on and require("src/ai/strategy").CallStop(i) then return end
  if not on and require("src/ai/strategy").Manages(i) then return end
  pcall(physics.setAIPitStopRequest, i, on)
end

local function release(i, s)
  if s.held then
    s.held = false
    pcall(physics.setAITopSpeed, i, 1e9)
    pcall(physics.setAIStopCounter, i, 0.0)
  end
end

-- ---------------------------------------------------------------------------------------------
-- The change itself
local function complete(i, c, s, car, to, how)
  local from = c.current
  U.Log(sFormat("CREW: car %d %s -> %s after %.1f min (%s)", i, c.drivers[from].name, c.drivers[to].name, c.stint / 60, how))
  local old, new = c.drivers[from].level, c.drivers[to].level
  if i ~= 0 and old and new and old > 0 then require("src/ai/tuning").ScaleLevel(i, new / old) end
  c.current, c.stint = to, 0.0
  s.job, s.countedLaps, s.missed = nil, nil, 0
  if s.visit then s.visit.done = true end
  s.plan = i ~= 0 and planStint(car) or nil
  s.planned = true
  release(i, s)
  notices[#notices + 1] = { car = i, from = c.drivers[from], to = c.drivers[to], at = clock }
end

local function startJob(i, s, car, to, seconds)
  s.job = { to = to, left = seconds, at = vec3(car.position.x, car.position.y, car.position.z) }
  U.Log(sFormat("CREW: car %d starts a driver change (%.0f s)", i, seconds))
end

local function updateJob(i, c, s, car, dt)
  local job = s.job
  job.left = job.left - dt
  local moved = car.position:distance(job.at) > 3.0 and (car.speedKmh or 0) > 3.0
  if i == 0 and humanDrives() then
    if moved then
      U.Log(sFormat("CREW: the player drove off %.1f s early; no driver change", max(0, job.left)))
      s.job = nil
      human.pick, human.cancelledAt = nil, clock
      return
    end
  elseif moved then
    complete(i, c, s, car, job.to, "drove off early")
    return
  elseif not S.crashHeldUntil[i] and not beingServiced(car) then
    s.held = true
    pcall(physics.setAITopSpeed, i, 0.0)
    pcall(physics.setAIStopCounter, i, 0.5)
  end
  if job.left <= 0 then complete(i, c, s, car, job.to, "in the box") end
end

-- ---------------------------------------------------------------------------------------------
local function updateAI(i, c, s, car, dt)
  if not s.planned then s.plan, s.planned = planStint(car), true end
  local limit, left, lap = Crew.MaxStint(), TimedRace.SecondsLeft() or 0, lapSeconds(car)
  local needed = changeNeeded(c)
  if inLane(car) then
    if not s.visit then s.visit = { still = 0.0, due = s.requested } end
    local v = s.visit
    if (car.speedKmh or 0) < 1.0 then
      v.still = v.still + dt
      -- Not in the last laps, unless the rules ask for it.
      local worth = needed or (c.stint >= limit * C.DRIVER_EARLY_SHARE and left > 3 * lap)
      if not v.done and worth and (car.isInPit == true or beingServiced(car)) then
        startJob(i, s, car, Crew.Next(i), C.DRIVER_CHANGE_SECONDS + random() * C.DRIVER_CHANGE_SPREAD)
      end
    end
    return
  end
  if s.visit then
    local v = s.visit
    s.visit = nil
    setRequest(i, s, false)
    if v.due and not v.done then
      s.missed = s.missed + 1
      U.Log(sFormat("CREW: car %d left the pits without a driver change (stood %.0f s, time %d)", i, v.still, s.missed))
      -- The game did not stop the car in its box. Not worth ruining its race over.
      if s.missed >= 2 then complete(i, c, s, car, Crew.Next(i), "without a stop") end
    end
    return
  end
  if s.plan and not s.requested and S.fcy == "green" and needed and left > lap * 0.5
      and c.stint + 0.6 * lap >= min(s.plan, limit - 1.6 * lap) then
    U.Log(sFormat("CREW: car %d calls a driver change after %.1f of %.1f min", i, c.stint / 60, limit / 60))
    setRequest(i, s, true)
  end
end

local function lapsInStint(c, car) return (Crew.MaxStint() - c.stint) / lapSeconds(car) end

local function updateHuman(c, s, car, dt)
  local due = changeNeeded(c) and lapsInStint(c, car) <= C.DRIVER_WARN_LAPS
  human.due = due
  if not inLane(car) then
    human.open, human.pick, s.visit = false, nil, nil
    return
  end
  if not s.visit then
    s.visit = { still = 0.0 }
    human.pick = nil
    U.Log(sFormat("CREW: player in the pits, change %s, %.1f min driven", due and "due" or "optional", c.stint / 60))
  end
  local v = s.visit
  human.open = not v.done and human.pick ~= 0
  if v.done or (car.speedKmh or 0) >= 1.0 then return end
  v.still = v.still + dt
  if beingServiced(car) then v.serviced = true end
  local pick = human.pick
  if due and (pick == nil or pick == 0) and v.still >= C.DRIVER_CHOICE_SECONDS then pick = Crew.Next(0) end
  if pick and pick > 0 and (car.isInPit == true or v.serviced) then
    startJob(0, s, car, pick, C.DRIVER_CHANGE_SECONDS)
  end
end

-- Past the limit: a penalty at once and one more for every further lap.
local function updatePenalty(i, c, s, car)
  if c.stint <= Crew.MaxStint() or inLane(car) or c.penalty >= C.DRIVER_PENALTY_MAX then return end
  local laps = car.lapCount or 0
  if s.countedLaps and laps <= s.countedLaps then return end
  s.countedLaps = laps
  c.penalty = min(C.DRIVER_PENALTY_MAX, c.penalty + C.DRIVER_PENALTY_SECONDS)
  if i == 0 then penaltyShownAt = clock end
  U.Log(sFormat("CREW: car %d (%s) is over the limit: penalty now %d s", i, Crew.Name(i), c.penalty))
end

local function updateCar(i, c, dt, elapsed)
  local car = getCar(i)
  if not car or S.crashLocked[i] or TimedRace.HasTakenFlag(i) then return end
  local s = stateOf(i)
  if not S.crashHeldUntil[i] then
    c.stint = c.stint + elapsed
    c.drivers[c.current].total = c.drivers[c.current].total + elapsed
  end
  if s.job then
    updateJob(i, c, s, car, dt)
    if s.job then return end
  end
  if i == 0 and humanDrives() then updateHuman(c, s, car, dt) else updateAI(i, c, s, car, dt) end
  updatePenalty(i, c, s, car)
end

local function noteFlags()
  if not S.raceLeaderFinished then return end
  for i, c in pairs(Crew.All()) do
    if not c.flagAt and TimedRace.HasTakenFlag(i) then c.flagAt = clock end
  end
end

-- Lets go of every car but keeps the drivers and their times (a replay, the app switched off).
function M.Release()
  for i, s in pairs(cars) do
    if i ~= 0 then
      release(i, s)
      setRequest(i, s, false)
    end
    s.job, s.visit = nil, nil
  end
  active, human.open, human.due = false, false, false
end

function M.Reset()
  M.Release()
  cars, notices, clock, lastRace, penaltyShownAt = {}, {}, 0.0, 0.0, -100.0
  human = { open = false, pick = nil, due = false }
  Crew.Reset()
end

function M.Update(sim, dt)
  Crew.Update(sim)
  clock = clock + dt
  local race = S.timedRaceSeconds or 0.0
  local elapsed = race - lastRace
  lastRace = race
  if elapsed < 0 or elapsed > 1.0 or S.fcy ~= "green" then elapsed = 0.0 end

  local running = Sess.IsRaceMode(sim) and sim.isSessionStarted == true and TimedRace.IsTimedRace()
      and Crew.MaxStint() ~= nil and race > 0 and S.rollingStartState ~= "staged" and S.rollingStartState ~= "rolling"
  if running then noteFlags() end
  -- Once the time is up nobody has to stop any more.
  if not running or S.timedRaceTimeUp or S.raceLeaderFinished then
    if active then M.Release() end
    return
  end
  active = true
  for i, c in pairs(Crew.All()) do
    if i < S.driverCount and i ~= S.safetyCarIndex and not (i == 0 and S.playerRetired) then updateCar(i, c, dt, elapsed) end
  end
end

-- True while the human's car has to stay in its box for the change.
function M.Busy(i)
  local s = cars[i]
  if not active or not s then return false end
  if s.job then return true end
  -- A change that is due waits for the choice, which has a time limit.
  return i == 0 and human.due and human.open and s.visit ~= nil and s.visit.still < C.DRIVER_CHOICE_SECONDS + 0.5
end

-- ---------------------------------------------------------------------------------------------
-- For the screens (drivers/screen.lua, drivers/choice.lua)
function M.Notices()
  while notices[1] and clock - notices[1].at > 60.0 do table.remove(notices, 1) end
  return notices, clock
end

-- What to tell the human now: a key of the "crew." texts and its values, or nil.
function M.Warning()
  if not active or not humanDrives() then return nil end
  local c, car, s = Crew.Get(0), getCar(0), cars[0]
  if not c or not car or not s then return nil end
  if s.job then return "changing", ceil(max(0, s.job.left)) end
  if human.cancelledAt and clock - human.cancelledAt < 5.0 then return "cancelled" end
  if clock - penaltyShownAt < 8.0 then return "penalty", C.DRIVER_PENALTY_SECONDS end
  if not human.due or inLane(car) then return nil end
  if c.stint > Crew.MaxStint() then return "over" end
  return lapsInStint(c, car) > 1.0 and "pitNextLap" or "pitThisLap", Crew.MaxStint() - c.stint
end

function M.ChoiceOpen()
  return active and human.open
end

function M.Choice()
  local s = cars[0]
  return { crew = Crew.Get(0), due = human.due, pick = human.pick, suggested = Crew.Next(0),
    job = s and s.job, wait = s and s.visit and max(0, C.DRIVER_CHOICE_SECONDS - s.visit.still) or 0 }
end

-- k: driver number, 0 = the driver stays.
function M.Pick(k)
  local s = cars[0]
  if s and s.job then return end
  human.pick = k
end

return M

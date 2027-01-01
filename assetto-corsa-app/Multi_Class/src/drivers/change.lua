-- Driver changes in a race. The dashboard sends the crew of every car and the longest stint one driver
-- may do (WEC / IMSA: four hours at a time and the whole crew has to drive, shortened with the race).
--   * The stint runs on the race clock. It stands still under a yellow flag or safety car, when stopping
--     is no use, and while the crash guard repairs the car.
--   * AI cars plan every stint so that the crew lasts to the flag, and call a stop in time. The first stops are
--     spread evenly over the time they can be made in, and only a few cars are called in at once (stopsAllowed);
--     only a car about to break the limit does not wait. A stop for fuel or tyres is used as well.
--   * The human is warned C.DRIVER_WARN_LAPS before the limit and chooses in the pits who takes over
--     (drivers/choice.lua); nobody is ever chosen for them. A car with a change due waits for the choice on its
--     jacks for C.DRIVER_CHOICE_SECONDS at most, so it can always drive on.
--   * A change takes C.DRIVER_CHANGE_SECONDS in the box. An AI car is held for the rest of it once its service is
--     over; the human's car stays on the jacks (pit/pit_stop.lua asks M.Busy). The human's car is never
--     touched during its service: that makes the game reset it.
--   * Past the limit a car gets C.DRIVER_PENALTY_SECONDS, and again for each further lap. The time is
--     added to its race time in the result (export/json.lua).
--   * In the last C.DRIVER_FINISH_FREE_SECONDS of the race the limit no longer counts: the human is not warned, no
--     AI car is called in and nobody gets a penalty. The human can still change by choice.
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
local shares = nil        -- car index -> 0..1: where in the possible time its first stop falls
-- pick: driver number, 0 = keep driving. called: the autopilot brings the car in and the human chooses
-- (only dev/pit_call.lua does that).
local human = { open = false, pick = nil, due = false, called = false }
local CALL_SECONDS = 180.0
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

-- Seconds until the end of the race is so close that the limit no longer counts.
local function limitCountsFor()
  return max(0, (TimedRace.SecondsLeft() or 0) - C.DRIVER_FINISH_FREE_SECONDS)
end

-- The driver of crew c would pass the limit while it still counts.
local function changeNeeded(c)
  local left = limitCountsFor()
  return left > 0 and Crew.MaxStint() - c.stint < left
end

-- One place each in a shuffled queue, so the first stops are spread over the field.
local function firstShare(i)
  if not shares then
    shares = {}
    local order = {}
    for k in pairs(Crew.All()) do
      if k ~= 0 then order[#order + 1] = k end
    end
    table.sort(order)
    for k = #order, 2, -1 do
      local other = random(k)
      order[k], order[other] = order[other], order[k]
    end
    for k, index in ipairs(order) do shares[index] = (k - random()) / #order end
  end
  return shares[i] or random()
end

-- How long the driver now in the car should stay, or nil when they can finish the race. share: 0 = as short
-- as the rest of the crew allows, 1 = as long as possible.
local function planStint(car, share)
  local limit, left = Crew.MaxStint(), limitCountsFor()
  local last = limit * 0.97
  if left <= last then return nil end
  -- Called up to a lap before the car reaches the pits, and it must get there before the limit.
  local longest = max(limit * 0.5, limit - 1.6 * lapSeconds(car))
  local others = ceil((left - last) / longest) - 1
  local shortest = max(longest * 0.5, min(longest, left - last - others * longest))
  return shortest + share * (longest - shortest)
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

-- Room for one more car on its way to a driver change. In a short race the whole field has only a few laps for
-- it: too few at a time would leave the rest to come in together at the limit.
local function stopsAllowed(lap)
  local called, field = 0, 0
  for i in pairs(Crew.All()) do
    field = field + 1
    local s = cars[i]
    if s and (s.requested or s.job) then called = called + 1 end
  end
  local rush = ceil(1.2 * field * lap / (Crew.MaxStint() * 0.5))
  return called < max(C.DRIVER_STOPS_MIN, math.floor(field * C.DRIVER_STOPS_SHARE + 0.5), rush)
end

-- Keeps a car that the AI drives in its box, once the game is done with it.
local function hold(i, s, car)
  if S.crashHeldUntil[i] or beingServiced(car) then return end
  s.held = true
  pcall(physics.setAITopSpeed, i, 0.0)
  pcall(physics.setAIStopCounter, i, 0.5)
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
  c.current, c.last, c.stint = to, from, 0.0
  s.job, s.countedLaps, s.missed = nil, nil, 0
  if s.visit then s.visit.done = true end
  s.plan = not (i == 0 and humanDrives()) and planStint(car, random()) or nil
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
  else
    hold(i, s, car)
  end
  if job.left <= 0 then complete(i, c, s, car, job.to, "in the box") end
end

-- ---------------------------------------------------------------------------------------------
local function updateAI(i, c, s, car, dt)
  if not s.planned then s.plan, s.planned = planStint(car, firstShare(i)), true end
  local limit, left, lap = Crew.MaxStint(), TimedRace.SecondsLeft() or 0, lapSeconds(car)
  local needed = changeNeeded(c)
  if inLane(car) then
    if not s.visit then s.visit = { still = 0.0, time = 0.0, due = s.requested } end
    local v = s.visit
    v.time = v.time + dt
    if (car.speedKmh or 0) < 1.0 then
      v.still = v.still + dt
      -- A stop that was not called for a change is used when the driver has done a good part of the stint, but
      -- not near the end of the race.
      local worth = v.due or (c.stint >= limit * C.DRIVER_EARLY_SHARE and limitCountsFor() > 0
          and (needed or left > 3 * lap))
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
  local latest = limit - 1.6 * lap
  -- It needs up to a lap to reach the pits, and has to be there before the end of the race comes close.
  if s.plan and not s.requested and S.fcy == "green" and needed and limitCountsFor() > lap
      and c.stint + 0.6 * lap >= min(s.plan, latest) and (c.stint + 0.6 * lap >= latest or stopsAllowed(lap)) then
    U.Log(sFormat("CREW: car %d calls a driver change after %.1f of %.1f min", i, c.stint / 60, limit / 60))
    setRequest(i, s, true)
  end
end

local function lapsInStint(c, car) return (Crew.MaxStint() - c.stint) / lapSeconds(car) end

local function updateHuman(c, s, car, dt)
  local due = changeNeeded(c) and lapsInStint(c, car) <= C.DRIVER_WARN_LAPS
  human.due = due and not Crew.Disqualified(0)
  if not inLane(car) then
    if human.called and s.visit then
      U.Log(sFormat("CREW: the player's car left the pits, driver change %s (stood %.0f s)",
          s.visit.done and "made" or "NOT made", s.visit.still))
      human.called = false
      setRequest(0, s, false)
    end
    human.open, human.pick, s.visit = false, nil, nil
    return
  end
  if not s.visit then
    s.visit = { still = 0.0, time = 0.0 }
    human.pick = nil
    U.Log(sFormat("CREW: player in the pits, change %s, %.1f min driven", due and "due" or "optional", c.stint / 60))
  end
  local v = s.visit
  v.time = v.time + dt
  human.open = not v.done and human.pick ~= 0
  if v.done or (car.speedKmh or 0) >= 1.0 then return end
  v.still = v.still + dt
  if beingServiced(car) then v.serviced = true end
  local pick = human.pick
  local inBox = car.isInPit == true or v.serviced
  if pick and pick > 0 and inBox then
    startJob(0, s, car, pick, C.DRIVER_CHANGE_SECONDS)
  elseif human.called and human.open and inBox and v.still < C.DRIVER_CHOICE_SECONDS then
    hold(0, s, car)
  else
    release(0, s)
  end
end

-- Past the limit: a penalty at once and one more for every further lap.
local function updatePenalty(i, c, s, car)
  if limitCountsFor() <= 0 then return end
  if c.stint <= Crew.MaxStint() or inLane(car) or c.penalty >= C.DRIVER_PENALTY_MAX then return end
  local laps = car.lapCount or 0
  if s.countedLaps and laps <= s.countedLaps then return end
  s.countedLaps = laps
  c.penalty = min(C.DRIVER_PENALTY_MAX, c.penalty + C.DRIVER_PENALTY_SECONDS)
  if i == 0 then penaltyShownAt = clock end
  U.Log(sFormat("CREW: car %d (%s) is over the limit: %s", i, Crew.Name(i),
      Crew.Disqualified(i) and "disqualified" or sFormat("penalty now %d s", c.penalty)))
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
  if i == 0 and (humanDrives() or human.called) then updateHuman(c, s, car, dt) else updateAI(i, c, s, car, dt) end
  updatePenalty(i, c, s, car)
end

-- Every car, also one without a crew: a penalty can drop a car behind any of them.
local function noteLaps()
  for i = 0, S.driverCount - 1 do
    local car = getCar(i)
    if car then Crew.NoteLap(i, car.lapCount or 0, clock, TimedRace.HasTakenFlag(i)) end
  end
end

-- Lets go of every car but keeps the drivers and their times (a replay, the app switched off).
function M.Release()
  for i, s in pairs(cars) do
    release(i, s)
    setRequest(i, s, false)
    s.job, s.visit = nil, nil
  end
  active, human.open, human.due, human.called = false, false, false, false
end

function M.Reset()
  M.Release()
  cars, notices, clock, lastRace, penaltyShownAt = {}, {}, 0.0, 0.0, -100.0
  shares = nil
  human = { open = false, pick = nil, due = false, called = false }
  Crew.Reset()
end

function M.Update(sim, dt)
  Crew.Update(sim)
  clock = clock + dt
  local race = S.timedRaceSeconds or 0.0
  local elapsed = race - lastRace
  lastRace = race
  if elapsed < 0 or elapsed > 1.0 or S.fcy ~= "green" then elapsed = 0.0 end

  -- Never in practice or qualifying: the session has to be a race by its name and by the game's own type.
  local kind = Sess.ReadLiveSessionType(sim)
  local running = Sess.IsRaceMode(sim) and (kind == nil or kind == C.SESSION_TYPE_RACE) and sim.isSessionStarted == true and TimedRace.IsTimedRace()
      and Crew.MaxStint() ~= nil and race > 0 and S.rollingStartState ~= "staged" and S.rollingStartState ~= "rolling"
  if running then noteLaps() end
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

function M.Running() return active end

-- Calls a car that the AI drives in for a driver change now, whatever its plan says; for car 0 the human then
-- chooses the driver. False when it cannot come in.
function M.CallIn(i)
  local car, s = getCar(i), cars[i]
  if not active or (i == 0 and humanDrives()) or not car or not s or s.requested or s.job or s.visit or inLane(car)
      or S.crashLocked[i] or S.crashHeldUntil[i] or TimedRace.HasTakenFlag(i) then return false end
  if i == 0 then human.called = true end
  setRequest(i, s, true)
  return true
end

-- The human's car is on its way to a change with the autopilot at the wheel, or in the pits for it. Not
-- longer than CALL_SECONDS, so a car that gets stuck there can be helped (dev/recovery.lua).
function M.PlayerCalled()
  local s = cars[0]
  return active and s ~= nil and s.requested and (s.visit == nil or s.visit.time < CALL_SECONDS)
end

-- True while the human's car has to stay in its box for the change.
function M.Busy(i)
  local s = cars[i]
  if not active or not s then return false end
  if s.job then return true end
  -- A change that is due waits for the choice, which has a time limit.
  return i == 0 and (human.due or human.called) and human.open and s.visit ~= nil and s.visit.still < C.DRIVER_CHOICE_SECONDS
end

-- ---------------------------------------------------------------------------------------------
-- For the screens (drivers/screen.lua, drivers/choice.lua)
function M.Notices()
  while notices[1] and clock - notices[1].at > 60.0 do table.remove(notices, 1) end
  return notices, clock
end

-- What to tell the human now: a key of the "crew." texts and its values, or nil.
function M.Warning()
  if not active or not (humanDrives() or human.called) then return nil end
  local c, car, s = Crew.Get(0), getCar(0), cars[0]
  if not c or not car or not s then return nil end
  if s.job then return "changing", ceil(max(0, s.job.left)) end
  if human.cancelledAt and clock - human.cancelledAt < 5.0 then return "cancelled" end
  if Crew.Disqualified(0) then return clock - penaltyShownAt < 12.0 and "disqualified" or nil end
  if clock - penaltyShownAt < 8.0 then return "penalty", C.DRIVER_PENALTY_SECONDS end
  if not human.due or inLane(car) then return nil end
  if c.stint > Crew.MaxStint() then
    return "over", c.penalty + C.DRIVER_PENALTY_SECONDS >= C.DRIVER_PENALTY_MAX and "last" or nil
  end
  return lapsInStint(c, car) > 1.0 and "pitNextLap" or "pitThisLap", Crew.MaxStint() - c.stint
end

function M.ChoiceOpen()
  return active and human.open
end

function M.Choice()
  local s = cars[0]
  return { crew = Crew.Get(0), due = human.due, pick = human.pick, suggested = Crew.Next(0),
    job = s and s.job }
end

-- k: driver number, 0 = the driver stays.
function M.Pick(k)
  local s = cars[0]
  if s and s.job or k ~= 0 and not Crew.CanTakeOver(0, k) then return end
  human.pick = k
end

return M

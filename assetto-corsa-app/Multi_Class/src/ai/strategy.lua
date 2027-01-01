-- Pit strategy for the enhanced AI (race only). Every AI car measures its own fuel use and front
-- tyre wear per lap and works out how many laps each will last; it stops (setAIPitStopRequest) when
-- one of them will not last the next lap and the race will not end first. Its strategist character
-- (ai/persona.lua) shifts the call:
--   early   stops HAI_EARLY_LAPS sooner and undercuts a class rival within HAI_UNDERCUT_GAP_S ahead
--   normal  stops on the lap it has to
--   late    stretches worn tyres HAI_LATE_LAPS longer (never fuel)
-- Before the stop the fuel asked for (overrideAIRequestedFuel) is what the rest of the race needs,
-- capped by the tank. No stop on the first lap, in the last HAI_NO_STOP_LAPS laps, under a yellow
-- or safety car, or once the leader has finished -- unless the car is about to run dry.
-- The request stays on until the car has left the pits: setAIPitStopRequest(i, false) also blocks the
-- AI from pitting for a short time, so clearing it at pit entry made the car drive through unserviced.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Persona = require("src/ai/persona")
local TimedRace = require("src/timed_race")

local sFormat = string.format
local abs, min, max, floor = math.abs, math.min, math.max, math.floor
local random = math.random
local getCar = ac.getCar

local M = {}

local cars = {}   -- [i] = { lap, fuelAt, wearAt, perLap, wearRate, requested, fuelSet, inPit, stops, logLap }

local function inPit(car)
  return car.isInPitlane == true or car.isInPit == true
end

local function frontWear(car)
  local ok, w = pcall(function()
    local a, b = car.wheels[0].tyreWear, car.wheels[1].tyreWear
    if type(a) ~= "number" or type(b) ~= "number" then return nil end
    return max(a, b)
  end)
  return ok and w or nil
end

local function lapTime(car)
  local t = car.bestLapTimeMs or 0
  if t <= 0 then t = car.previousLapTimeMs or 0 end
  return t > 0 and t / 1000 or nil
end

-- Laps the race still has for car i (decided by the leader), or nil when not known yet.
local function lapsLeft(i, car, leaderLaps)
  local total = S.liveTotalLaps or 0
  if total > 0 then
    return max(0, total - leaderLaps)
  end
  local secs = TimedRace.SecondsLeft()
  local lt = lapTime(car)
  if secs and lt then return secs / lt + 1 end
  return nil
end

local function leaderLaps()
  local best = 0
  for j = 0, S.driverCount - 1 do
    local c = getCar(j)
    if c and j ~= S.safetyCarIndex then
      local laps = (c.lapCount or 0) + (c.splinePosition or 0)
      if laps > best then best = laps end
    end
  end
  return best
end

local function setRequest(i, s, on)
  if s.requested == on then return end
  s.requested = on
  pcall(physics.setAIPitStopRequest, i, on)
end

local function requestFuel(i, s, car, left)
  if type(physics.overrideAIRequestedFuel) ~= "function" then return end
  local maxFuel = car.maxFuel or 0
  if s.perLap <= 0 or maxFuel <= 0 then return end
  local liters = min(maxFuel, (left * C.HAI_FUEL_MARGIN + C.HAI_FUEL_RESERVE_LAPS) * s.perLap)
  liters = max(liters, car.fuel or 0)
  if pcall(physics.overrideAIRequestedFuel, i, floor(liters + 0.5)) then s.fuelSet = true end
  return liters
end

-- A class rival within UNDERCUT_GAP_S ahead.
local function rivalAhead(i, car)
  local key = S.driverClass[i]
  local speed = max((car.speedKmh or 0) / 3.6, 10)
  for j = 0, S.driverCount - 1 do
    local o = j ~= i and getCar(j)
    if o and S.driverClass[j] == key and not inPit(o) and abs((o.lapCount or 0) - (car.lapCount or 0)) <= 1 then
      local ok, d = pcall(function() return car.position:distance(o.position) end)
      local ahead = ((o.lapCount or 0) + (o.splinePosition or 0)) > ((car.lapCount or 0) + (car.splinePosition or 0))
      if ok and ahead and d / speed < C.HAI_UNDERCUT_GAP_S then return j end
    end
  end
  return nil
end

local function decide(i, car, s, p, lead)
  local left = lapsLeft(i, car, lead)
  if not left then return end
  local fuel = car.fuel or -1
  local fuelLaps = (s.perLap > 0 and fuel >= 0) and (fuel / s.perLap - C.HAI_FUEL_RESERVE_LAPS) or math.huge
  local wear = frontWear(car)
  local stopWear = C.HAI_TYRE_STOP_WEAR[p.strategist] or C.HAI_TYRE_STOP_WEAR.normal
  local tyreLaps = (wear and s.wearRate > 0) and ((stopWear - wear) / s.wearRate) or math.huge
  if p.strategist == "late" then tyreLaps = tyreLaps + C.HAI_LATE_LAPS end
  local need = min(fuelLaps, tyreLaps)
  local cause = fuelLaps <= tyreLaps and "fuel" or "tyres"

  if s.logLap ~= car.lapCount and (car.lapCount or 0) % 5 == 0 then
    s.logLap = car.lapCount
    U.Log(sFormat("STRAT: car %d lap %d: fuel %.1f laps (%.2f L/lap), tyres %.1f laps (wear %s), %.1f laps to go, %s strategist",
        i, car.lapCount or 0, fuelLaps, s.perLap, tyreLaps, wear and sFormat("%.0f%%", wear * 100) or "?", left, p.strategist))
  end

  if left <= need then return end                                -- makes it to the flag
  local critical = fuelLaps < 1.0
  if not critical then
    if (car.lapCount or 0) < U.OpeningLapCount() or left < C.HAI_NO_STOP_LAPS then return end
    if S.fcy ~= "green" then return end
  end
  local due = need < 1.0 + (p.strategist == "early" and C.HAI_EARLY_LAPS or 0)
  local why = cause
  if not due and p.strategist == "early" and need < 1.0 + C.HAI_UNDERCUT_LAPS and s.undercutLap ~= car.lapCount then
    s.undercutLap = car.lapCount
    local rival = rivalAhead(i, car)
    if rival and random() < 0.6 then due, why = true, sFormat("undercut on car %d", rival) end
  end
  if not due then return end

  setRequest(i, s, true)
  local liters = requestFuel(i, s, car, left)
  s.stops = s.stops + 1
  U.Log(sFormat("STRAT: car %d calls stop %d on lap %d (%s): fuel %.1f laps, tyres %.1f laps, %.1f laps to go%s",
      i, s.stops, car.lapCount or 0, why, fuelLaps, tyreLaps, left,
      liters and sFormat(", asks %.0f L", liters) or ""))
end

-- Pit log: one line when a car enters the pit lane and one when it leaves, with fuel, front tyre wear and
-- how long it stood still, so a stop that did nothing shows up. Stops the game's AI chose are logged too.
local function wearText(w) return w and sFormat("%.0f%%", w * 100) or "?" end

local function notePitStop(i, car, s, dt)
  local v = s.visit
  if not v then
    v = { fuel = car.fuel or 0, wear = frontWear(car), called = s.requested, time = 0.0, still = 0.0 }
    s.visit = v
    U.Log(sFormat("STRAT: car %d enters the pit lane on lap %d (%s): fuel %.1f L, tyre wear %s",
        i, car.lapCount or 0, v.called and "called by the app" or "the game's own stop", v.fuel, wearText(v.wear)))
  end
  v.time = v.time + dt
  if (car.speedKmh or 0) < 1.0 then v.still = v.still + dt end
end

local function logPitExit(i, car, s)
  local v = s.visit
  s.visit = nil
  if not v then return end
  local fuel, wear = car.fuel or 0, frontWear(car)
  local fuelled = fuel > v.fuel + 0.5
  local tyres = wear ~= nil and v.wear ~= nil and wear < v.wear - 0.005
  U.Log(sFormat("STRAT: car %d leaves the pits after %.0f s (stood still %.0f s, %s): fuel %.1f -> %.1f L, tyre wear %s -> %s%s",
      i, v.time, v.still, v.called and "called by the app" or "the game's own stop", v.fuel, fuel,
      wearText(v.wear), wearText(wear), (fuelled or tyres) and "" or " | NOT SERVICED"))
end

-- Measures and decides; called every apply tick in a race with the enhanced AI on.
function M.Update(dt)
  if S.raceLeaderFinished then
    for i, s in pairs(cars) do M.Release(i) end
    return
  end
  local lead = leaderLaps()
  for i = 1, S.driverCount - 1 do
    local car = getCar(i)
    if car and i ~= S.safetyCarIndex and not S.crashLocked[i] and not S.crashHeldUntil[i] then
      local s = cars[i]
      if not s then
        s = { lap = car.lapCount or 0, fuelAt = car.fuel, wearAt = frontWear(car), perLap = 0, wearRate = 0,
              requested = false, stops = 0 }
        cars[i] = s
      end
      local pit = inPit(car)
      if pit then
        s.inPit = true
        notePitStop(i, car, s, dt)
      elseif s.inPit then
        -- Out of the pits: new tank and tyres; measure from here.
        s.inPit = false
        logPitExit(i, car, s)
        setRequest(i, s, false)
        if s.fuelSet then pcall(physics.overrideAIRequestedFuel, i, math.huge); s.fuelSet = false end
        s.fuelAt, s.wearAt, s.lap = car.fuel, frontWear(car), car.lapCount or 0
        s.skipLap = true
      end
      local lap = car.lapCount or 0
      if lap ~= s.lap and not pit then
        -- Lap done: fuel and wear used on it (the out-lap is skipped; it starts mid-lap).
        if not s.skipLap then
          local maxFuel = car.maxFuel or 0
          if type(car.fuel) == "number" and type(s.fuelAt) == "number" then
            local used = s.fuelAt - car.fuel
            if used > 0 and (maxFuel <= 0 or used < maxFuel * 0.5) then
              s.perLap = s.perLap > 0 and s.perLap + (used - s.perLap) * 0.4 or used
            end
          end
          local w = frontWear(car)
          if w and s.wearAt and w > s.wearAt then
            local rate = w - s.wearAt
            s.wearRate = s.wearRate > 0 and s.wearRate + (rate - s.wearRate) * 0.4 or rate
          end
        end
        s.skipLap = false
        s.lap, s.fuelAt, s.wearAt = lap, car.fuel, frontWear(car)
        if s.perLap <= 0 and (car.fuelPerLap or 0) > 0 then s.perLap = car.fuelPerLap end
        if not s.requested then decide(i, car, s, Persona.Get(i), lead) end
      elseif not s.requested and not pit and s.perLap > 0 and (car.fuel or 1e9) / s.perLap < 1.0 + C.HAI_FUEL_RESERVE_LAPS then
        decide(i, car, s, Persona.Get(i), lead)   -- running dry mid-lap
      end
    elseif cars[i] then
      -- Teleported to the pits after a crash: that is no pit stop, and an open request must not
      -- bring the car straight back in when it rejoins.
      setRequest(i, cars[i], false)
      cars[i].visit = nil
    end
  end
end

-- A stop for a driver change (drivers/change.lua). False when this module does not run car i.
function M.CallStop(i)
  local s, car = cars[i], getCar(i)
  if not s or not car then return false end
  if s.requested then return true end
  setRequest(i, s, true)
  local left = lapsLeft(i, car, leaderLaps())
  local liters = left and requestFuel(i, s, car, left)
  s.stops = s.stops + 1
  U.Log(sFormat("STRAT: car %d calls stop %d on lap %d (driver change)%s", i, s.stops, car.lapCount or 0,
      liters and sFormat(", asks %.0f L", liters) or ""))
  return true
end

function M.Manages(i) return cars[i] ~= nil end

function M.Release(i)
  local s = cars[i]
  if not s then return end
  if s.requested then setRequest(i, s, false) end
  if s.fuelSet then pcall(physics.overrideAIRequestedFuel, i, math.huge); s.fuelSet = false end
end

-- Hands every car back (keeps the measurements, which belong to the session).
function M.ReleaseAll()
  for i in pairs(cars) do M.Release(i) end
end

function M.Reset()
  M.ReleaseAll()
  cars = {}
end

return M

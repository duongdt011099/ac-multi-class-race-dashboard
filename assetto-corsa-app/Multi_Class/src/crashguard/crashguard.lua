-- Crash guard: an AI car that crashes and is taken to the pits (CSP's "teleport to pit on damage")
-- is held there for CRASH_PIT_HOLD_SECONDS while it is repaired, then gets one more chance. If it
-- crashes into the pits a second time it is locked in the pit lane for the rest of the race, like the safety car. With CSP's AI rejoin setting off
-- (and developer mode off) there is no second chance: the first crash into the pits locks it there.
--
-- A "crash" is a yellow-flag hazard (a car stopped or slow on track) that ends with the car in the
-- pit lane after at least CRASH_MIN_HAZARD_SECONDS; yellow.lua reports that in S.crashPitEvents.
-- Any other teleport to the pits (CSP's own within a few seconds, the stuck-car check in
-- ai/tuning.lua) is held for the repair as well, but does not count as a crash. A normal pit stop is
-- driven in, so it is never held.
--
-- A released car is watched until it is out of the pits (watchExit): some stayed in their box for the
-- rest of the race after a single release.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local CspSettings = require("src/csp_settings")
local RCtl = require("src/rolling/control")
local DriverChange = require("src/drivers/change")

local M = {}

local sFormat = string.format
local getCar = ac.getCar

local clock = 0.0
local nextScanAt = 0.0
local lastScanAt = 0.0
local fullLife = {}       -- the engine life each car started with (the "fixed" value)
local lastTeleportAt = {} -- locked / held car -> clock of its last forced teleport
local lastSeen = {}       -- AI car -> { x, z, pit } at the previous scan
local leaving = {}        -- released car still in the pits -> { at, still, service, tries }

local function inPit(car)
  return car.isInPitlane == true or car.isInPit == true
end

local function hold(i)
  pcall(physics.setAITopSpeed, i, 0.0)
  pcall(physics.setAIThrottleLimit, i, 0.0)
  pcall(physics.setAICaution, i, 1.0)
  pcall(physics.setAIStopCounter, i, C.ROLLING_START_STOP_COUNTER_HELD)
end

-- Keeps car i in the pits for the repair. Does nothing for a car already held (the timer is not
-- restarted) or locked, or when CSP's rejoin setting is off (such a car does not go back out at all).
function M.HoldForRepair(i)
  if not C.CRASH_GUARD_ENABLED or S.crashLocked[i] or S.crashHeldUntil[i] then return end
  if not CspSettings.AIRejoinAllowed() then return end
  S.crashHeldUntil[i] = clock + C.CRASH_PIT_HOLD_SECONDS
  hold(i)
  U.Log(sFormat("CRASH: car %d is held in the pits for repairs for %.0f s", i, C.CRASH_PIT_HOLD_SECONDS))
end

-- True when car i has just been teleported into the pits (it did not drive in).
local function teleportedToPits(i, car)
  local pos = car.position
  if not pos then return false end
  local was, pit = lastSeen[i], inPit(car)
  lastSeen[i] = { x = pos.x, z = pos.z, pit = pit }
  if not was or was.pit or not pit then return false end
  local dx, dz = pos.x - was.x, pos.z - was.z
  return dx * dx + dz * dz >= C.CRASH_TELEPORT_M * C.CRASH_TELEPORT_M
end

-- Gives the car back full body and engine health. Which calls this CSP build honours is logged.
local function repair(i, car)
  local before = U.SafeGet(car, "engineLifeLeft")
  local okBody = type(physics.setCarBodyDamage) == "function"
      and pcall(physics.setCarBodyDamage, i, vec4(0, 0, 0, 0))
  local okEngine = false
  if fullLife[i] and type(physics.setCarEngineLife) == "function" then
    okEngine = pcall(physics.setCarEngineLife, i, fullLife[i])
  end
  U.Log(sFormat("CRASH: car %d repaired in the pits (body=%s engine=%s, engine life %s -> %s of %s)",
      i, tostring(okBody), tostring(okEngine), tostring(before),
      tostring(U.SafeGet(car, "engineLifeLeft")), tostring(fullLife[i])))
end

-- The repair time is over: fixes the car and sends it back out.
local function release(i, car)
  S.crashHeldUntil[i] = nil
  if not CspSettings.AIRejoinAllowed() then
    -- CSP's rejoin setting was switched off meanwhile.
    S.crashLocked[i] = true
    U.Log(sFormat("CRASH: car %d stays in the pits after its repair (CSP rejoin off)", i))
    return
  end
  repair(i, car)
  RCtl.SendOut(i)
  leaving[i] = { at = clock, still = 0.0, service = 0.0, tries = 0 }
  U.Log(sFormat("CRASH: car %d rejoins the race (retired=%s)", i, tostring(U.SafeGet(car, "isRetired"))))
end

local function flagOn(car, key)
  local v = U.SafeGet(car, key)
  return v == true or (type(v) == "string" and v ~= "" and v ~= "false")
end

-- Makes sure a released car really leaves the pits, and sends it out again when it just stands there.
local function watchExit(i, car, dt)
  local w = leaving[i]
  if not w then return end
  if S.crashLocked[i] or S.crashHeldUntil[i] then leaving[i] = nil return end
  if not inPit(car) then
    leaving[i] = nil
    U.Log(sFormat("CRASH: car %d is out of the pits %.0f s after its release (%d retries)", i, clock - w.at, w.tries))
    return
  end
  RCtl.KeepFromRetiring(i)
  if (car.speedKmh or 0) >= C.CRASH_EXIT_STILL_KMH or DriverChange.Busy(i) then w.still = 0.0 return end
  if flagOn(car, "isChangingTyres") or flagOn(car, "isRefueling") or flagOn(car, "isRepairing") then
    w.service = w.service + dt
    if w.service < C.CRASH_EXIT_SERVICE_SECONDS then w.still = 0.0 return end
  end
  w.still = w.still + dt
  if w.still < C.CRASH_EXIT_STILL_SECONDS then return end

  w.still, w.tries = 0.0, w.tries + 1
  local reset = w.tries % C.CRASH_EXIT_RESET_EVERY == 0
  if w.tries <= 6 or w.tries % 10 == 0 then
    U.Log(sFormat("CRASH: car %d still stands in the pits %.0f s after its release; try %d%s | retired=%s inPit=%s fuel=%s tyres=%s refuel=%s repair=%s %s",
        i, clock - w.at, w.tries, reset and " (new teleport)" or "", tostring(U.SafeGet(car, "isRetired")),
        tostring(car.isInPit), tostring(U.SafeGet(car, "fuel")), tostring(U.SafeGet(car, "isChangingTyres")),
        tostring(U.SafeGet(car, "isRefueling")), tostring(U.SafeGet(car, "isRepairing")), U.CarDiag(car)))
  end
  if reset and physics.teleportCarTo and ac.SpawnSet then
    w.service = 0.0
    pcall(physics.teleportCarTo, i, ac.SpawnSet.Pits)
  end
  pcall(physics.setGentleStop, i, false)
  pcall(physics.setAINoInput, i, false)
  RCtl.SendOut(i)
end

local function shouldRun(sim)
  if not C.CRASH_GUARD_ENABLED then return false end
  if sim.isSessionStarted ~= true or not Sess.IsRaceMode(sim) then return false end
  if S.rollingStartState == "staged" or S.rollingStartState == "rolling" then return false end
  -- Once the leader has finished the pits are closed: no repairs, no rejoining.
  if S.raceLeaderFinished then return false end
  return not Sess.IsSessionFinished(sim)
end

function M.Reset()
  for i in pairs(S.crashHeldUntil) do RCtl.RestoreAIControl(i, false) end
  clock, nextScanAt, lastScanAt = 0.0, 0.0, 0.0
  fullLife, lastTeleportAt, lastSeen, leaving = {}, {}, {}, {}
  S.crashHeldUntil = {}
  S.crashStrikes, S.crashLocked, S.crashPitEvents = {}, {}, {}
end

function M.Update(sim, dt)
  if not shouldRun(sim) then
    S.crashPitEvents = {}
    lastSeen, leaving = {}, {}
    return
  end
  clock = clock + dt
  if clock < nextScanAt then return end
  nextScanAt = clock + C.CRASH_SCAN_SECONDS
  local elapsed = clock - lastScanAt
  lastScanAt = clock

  for i = 1, S.driverCount - 1 do
    local car = getCar(i)
    if car then
      local life = U.SafeGet(car, "engineLifeLeft")
      if type(life) == "number" and life > (fullLife[i] or 0) then fullLife[i] = life end

      if teleportedToPits(i, car) then M.HoldForRepair(i) end

      local held = S.crashPitEvents[i]
      if held then
        S.crashPitEvents[i] = nil
        if held >= C.CRASH_MIN_HAZARD_SECONDS and not S.crashLocked[i] then
          local strikes = (S.crashStrikes[i] or 0) + 1
          S.crashStrikes[i] = strikes
          if not CspSettings.AIRejoinAllowed() then
            -- CSP's "rejoin after going to pits" is off: no repair and no second chance.
            S.crashLocked[i] = true
            U.Log(sFormat("CRASH: car %d crashed and went to the pits (stopped %.0f s); retired there (CSP rejoin off)",
                i, held))
          elseif strikes >= C.CRASH_MAX_PIT_TRIPS then
            S.crashLocked[i] = true
            U.Log(sFormat("CRASH: car %d crashed again (strike %d, stopped %.0f s); locked in the pits for good",
                i, strikes, held))
          else
            U.Log(sFormat("CRASH: car %d crashed and went to the pits (strike %d, stopped %.0f s)", i, strikes, held))
            M.HoldForRepair(i)
          end
        end
      end

      if S.crashLocked[i] then
        S.crashHeldUntil[i] = nil
      elseif S.crashHeldUntil[i] and clock >= S.crashHeldUntil[i] then
        release(i, car)
      end
      watchExit(i, car, elapsed)

      if S.crashLocked[i] or S.crashHeldUntil[i] then
        hold(i)
        if S.crashHeldUntil[i] then RCtl.KeepFromRetiring(i) end
        if not inPit(car) and physics.teleportCarTo and ac.SpawnSet
            and clock - (lastTeleportAt[i] or -1000.0) >= 2.0 then
          lastTeleportAt[i] = clock
          pcall(physics.teleportCarTo, i, ac.SpawnSet.Pits)
          U.Log(sFormat("CRASH: car %d was back on track; sent to the pits again", i))
        end
      end
    end
  end
end

return M

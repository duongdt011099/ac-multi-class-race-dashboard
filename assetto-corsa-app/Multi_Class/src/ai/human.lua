-- Human behaviour for the enhanced AI: what makes one driver differ from another lap after lap.
--   pace drift  a slow wander of a few tenths of a percent (ai/persona.lua)
--   lapses      now and then a driver loses a few percent for 1-3 s
--   fatigue     slowly slower and more error-prone over a long stint; reset at every pit stop
--   out-lap     slower after a pit stop until the tyres are up to temperature
--   mistakes    a lock-up under hard braking or wheelspin out of a corner, through CSP's
--               setAIBrakeMistake / setAITractionMistake; the car may run wide, spin or crash, and
--               the yellow flag / safety car take it from there
-- Step() returns level / caution offsets that tuning.lua adds to the car's values.
local C = require("src/constants")
local U = require("src/util")
local Persona = require("src/ai/persona")
local Slide = require("src/ai/slide")

local sFormat = string.format
local random = math.random
local abs, min, max = math.abs, math.min, math.max
local getCar = ac.getCar

local M = {}

local cars = {}               -- [i] = per-car state for this session
local lastMistakeAt = -1e9    -- one mistake on track at a time

local function between(lo, hi) return lo + (hi - lo) * random() end

local function stateOf(i, now)
  local s = cars[i]
  if not s then
    local p = Persona.Get(i)
    s = {
      stintStart = now,
      nextLapseAt = now + between(C.HAI_LAPSE_INTERVAL_MIN, C.HAI_LAPSE_INTERVAL_MAX) * (0.6 + 0.8 * p.focus),
      lapseUntil = -1, lapseDrop = 0,
      nextCheckAt = now + 1, armedUntil = -1, lastMistakeAt = -1e9,
      outLapUntil = -1, pitSeen = false,
    }
    cars[i] = s
  end
  return s
end

-- Fatigue 0..1 (times the driver's stamina) after the time spent in this stint.
local function fatigue(s, p, now)
  return min(1.0, max(0, now - s.stintStart) / C.HAI_FATIGUE_SECONDS) * p.stamina
end

local function tyresWarm(car)
  local ok, warm = pcall(function()
    local w = car.wheels
    for k = 0, 1 do   -- the fronts decide grip into the turns
      local core, opt = w[k].tyreCoreTemperature, w[k].tyreOptimumTemperature
      if type(core) ~= "number" or type(opt) ~= "number" or opt <= 0 then return nil end
      if core < opt - C.HAI_OUTLAP_TEMP_MARGIN then return false end
    end
    return true
  end)
  if ok then return warm end
  return nil
end

local function cornering(car)
  local ok, yaw = pcall(function() return car.localAngularVelocity.y end)
  return ok and type(yaw) == "number" and abs(yaw) > 0.2
end

local function nearPlayer(car)
  local player = getCar(0)
  if not (player and player.position and car.position) then return false end
  local ok, dist = pcall(function() return car.position:distance(player.position) end)
  return ok and dist < C.HAI_MISTAKE_PLAYER_GAP_M
end

local function fireMistake(i, car, s, p, now, kind, cause)
  local ok
  if kind == "brake" then
    local t = between(C.HAI_MISTAKE_BRAKE_TIME[1], C.HAI_MISTAKE_BRAKE_TIME[2])
    ok = type(physics.setAIBrakeMistake) == "function" and pcall(physics.setAIBrakeMistake, i, t)
  else
    local t = between(C.HAI_MISTAKE_TRACTION_TIME[1], C.HAI_MISTAKE_TRACTION_TIME[2])
    ok = type(physics.setAITractionMistake) == "function"
        and pcall(physics.setAITractionMistake, i, t, C.HAI_MISTAKE_TRACTION_SEV)
  end
  Slide.Suspend(i, C.SLIDE_MISTAKE_SECONDS)
  s.armedUntil, s.lastMistakeAt, lastMistakeAt = -1, now, now
  U.Log(sFormat("HAI: car %d makes a mistake (%s, %s) at %.0f km/h%s", i, kind, cause,
      car.speedKmh or 0, ok and "" or " -- CSP call not available"))
end

-- ctx: race (bool), raceTime (s since green), busy (side by side / defending / yielding: no lapse,
-- no mistake). Returns level, caution offsets.
function M.Step(i, car, now, ctx)
  local p = Persona.Get(i)
  local s = stateOf(i, now)
  local level, caution = Persona.Drift(i, now), 0.0

  -- Back from the pits: new stint, out-lap on cold tyres.
  if s.pitSeen then
    s.pitSeen = false
    if ctx.raceTime > 20 then
      s.stintStart = now
      s.outLapUntil = now + C.HAI_OUTLAP_MAX_SECONDS
      U.Log(sFormat("HAI: car %d out of the pits: out-lap on cold tyres, new stint", i))
    end
  end
  if s.outLapUntil > now then
    if tyresWarm(car) == true and now > s.outLapUntil - C.HAI_OUTLAP_MAX_SECONDS + 15 then
      s.outLapUntil = -1
    else
      level = level - C.HAI_OUTLAP_LEVEL
    end
  end

  local f = fatigue(s, p, now)
  level = level - C.HAI_FATIGUE_LEVEL * f

  -- Lapse in focus (ended at once when traffic arrives).
  if ctx.busy then s.lapseUntil = -1 end
  if s.lapseUntil > now then
    level = level - s.lapseDrop
  elseif now >= s.nextLapseAt then
    s.nextLapseAt = now + between(C.HAI_LAPSE_INTERVAL_MIN, C.HAI_LAPSE_INTERVAL_MAX) * (0.6 + 0.8 * p.focus) / (1 + f)
    if not ctx.busy then
      s.lapseUntil = now + between(C.HAI_LAPSE_DUR_MIN, C.HAI_LAPSE_DUR_MAX)
      s.lapseDrop = between(C.HAI_LAPSE_DROP_MIN, C.HAI_LAPSE_DROP_MAX)
      level = level - s.lapseDrop
    end
  end
  local lapsing = s.lapseUntil > now

  -- Mistakes: draw once a second, then wait for a braking zone or a corner exit.
  local allowed = not ctx.busy and (not ctx.race or ctx.raceTime >= C.HAI_MISTAKE_START_SECONDS)
      and (car.speedKmh or 0) > 50
  if not allowed then
    s.armedUntil = -1
  else
    if now >= s.nextCheckAt then
      s.nextCheckAt = now + 1
      if s.armedUntil < now and now - s.lastMistakeAt >= C.HAI_MISTAKE_COOLDOWN then
        local risk = p.errors * (1 + C.HAI_FATIGUE_MISTAKES * f) * (lapsing and 4 or 1)
        if random() < C.HAI_MISTAKE_RATE_PER_HOUR / 3600 * risk then
          s.armedUntil = now + C.HAI_MISTAKE_ARM_SECONDS
          s.cause = lapsing and "lapse in focus" or f > 0.5 and "fatigue" or p.errors > 1.2 and "weaker driver" or "one-off"
        end
      end
    end
    if s.armedUntil >= now and now - lastMistakeAt >= C.HAI_MISTAKE_GAP_SECONDS and not nearPlayer(car) then
      local speed = car.speedKmh or 0
      if (car.brake or 0) >= C.HAI_MISTAKE_BRAKE_PEDAL and speed >= C.HAI_MISTAKE_BRAKE_KMH then
        fireMistake(i, car, s, p, now, "brake", s.cause or "")
      elseif (car.gas or 0) >= C.HAI_MISTAKE_GAS_PEDAL and speed <= C.HAI_MISTAKE_TRACTION_KMH and cornering(car) then
        fireMistake(i, car, s, p, now, "traction", s.cause or "")
      end
    end
  end

  return level, caution, lapsing
end

-- The car is in the pit lane (tuning.lua does not steer it there).
function M.SeenInPit(i, now)
  local s = stateOf(i, now)
  s.pitSeen = true
  s.lapseUntil, s.armedUntil = -1, -1
end

-- On its out-lap after a pit stop or a rejoin (until the tyres are warm).
-- Front tyres measurably under temperature (any session, any lap: the opening lap after a slow
-- formation lap too). False when warm or when the car does not report temperatures.
function M.TyresCold(car)
  return tyresWarm(car) == false
end

function M.IsOutLap(i, now)
  local s = cars[i]
  return s ~= nil and (s.pitSeen or s.outLapUntil > now)
end

function M.IsLapsing(i, now)
  local s = cars[i]
  return s ~= nil and s.lapseUntil > now
end

function M.Reset()
  cars = {}
  lastMistakeAt = -1e9
end

return M

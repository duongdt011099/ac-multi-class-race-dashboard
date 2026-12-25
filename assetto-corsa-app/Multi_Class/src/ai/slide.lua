-- AI grip: the one place that sends physics.setExtraAIGrip, plus slide catching.
--   base     every AI car's grip as set by its owner (ai/tuning.lua in a race, the formation launch on
--            a rolling start). CSP's own default is AI_BASE_GRIP (1.2), not 1.0.
--   slides   a driver catches the rear before it goes; the game's AI does not. When the angle between
--            where the car points and where it goes passes SLIDE_ON_DEG while still growing by
--            SLIDE_RATE_DEGS (past SLIDE_DEEP_DEG: SLIDE_DEEP_RATE_DEGS is enough), its grip is raised by SLIDE_GRIP for SLIDE_HOLD_SECONDS, then faded out.
--            A car past SLIDE_SPIN_DEG is spinning: it is left to spin. (Idea: AdvancedIA 2.1.0.)
-- A deliberate mistake (ai/human.lua) suspends the catching, or it would undo it.
-- The place where a slide began is kept, so ai/danger.lua marks the corner that caught the car and not
-- the gravel trap where it stopped.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")

local sFormat = string.format
local sqrt, acos, deg, min, max, abs = math.sqrt, math.acos, math.deg, math.min, math.max, math.abs
local getCar = ac.getCar

local M = {}

local cars = {}     -- [i] = { base, sent, slip, rate, untilT, onsetAt, onsetProg, suspended }
local clock = 0.0

local function stateOf(i)
  local st = cars[i]
  if not st then
    st = { base = C.AI_BASE_GRIP, sent = nil, slip = 0.0, rate = 0.0, untilT = -1e9, onsetAt = -1e9, suspended = -1e9 }
    cars[i] = st
  end
  return st
end

local function factor(st)
  if clock < st.untilT then return C.SLIDE_GRIP end
  local x = (clock - st.untilT) / C.SLIDE_FADE_SECONDS
  if x < 1 then return 1 + (C.SLIDE_GRIP - 1) * (1 - x) end
  return 1.0
end

local function apply(i, st)
  local value = st.base * factor(st)
  if st.sent == nil or abs(st.sent - value) > 0.002 then
    st.sent = value
    pcall(physics.setExtraAIGrip, i, value)
  end
end

-- The grip car i should have when it is not sliding.
function M.SetGrip(i, value)
  if i == 0 then return end
  local st = stateOf(i)
  st.base = value
  apply(i, st)
end

-- Degrees between the car's heading and its direction of travel.
local function slipAngle(car)
  local look, vel = car.look, car.velocity
  if not (look and vel) then return 0.0 end
  local lh = sqrt(look.x * look.x + look.z * look.z)
  local vh = sqrt(vel.x * vel.x + vel.z * vel.z)
  if lh < 0.01 or vh < 1.0 then return 0.0 end
  return deg(acos(max(-1, min(1, (look.x * vel.x + look.z * vel.z) / (lh * vh)))))
end

-- Every frame. formation: the rolling start is running (slides are caught from a lower speed: cold
-- tyres, first gear). Off when the enhanced AI is off, except on the formation lap.
function M.Update(dt, formation)
  if not (dt > 0) then return end
  clock = clock + dt
  local enabled = C.SLIDE_ENABLED and (formation or S.enhancedAIEnabled)
  local minKmh = formation and C.SLIDE_FORMATION_MIN_KMH or C.SLIDE_MIN_KMH
  for i = 1, S.driverCount - 1 do
    local car = getCar(i)
    if car and i ~= S.safetyCarIndex then
      local st = stateOf(i)
      local slip = slipAngle(car)
      local k = min(1.0, dt / C.SLIDE_RATE_TAU)
      st.rate = st.rate + ((slip - st.slip) / dt - st.rate) * k
      st.slip = slip
      local ok = enabled and clock >= st.suspended and (car.speedKmh or 0) >= minKmh
          and slip < C.SLIDE_SPIN_DEG and car.isInPitlane ~= true and car.isInPit ~= true
      if not ok then
        st.untilT = -1e9
      elseif (slip >= C.SLIDE_ON_DEG and st.rate >= C.SLIDE_RATE_DEGS)
          or (slip >= C.SLIDE_DEEP_DEG and st.rate >= C.SLIDE_DEEP_RATE_DEGS) then
        if clock >= st.untilT then
          st.onsetAt, st.onsetProg = clock, car.splinePosition
          U.Log(sFormat("SLIDE: car %d rear steps out %.0f deg at %.0f deg/s, %.0f km/h, spline %.3f%s",
              i, slip, st.rate, car.speedKmh or 0, car.splinePosition or -1, formation and " (formation)" or ""))
        end
        st.untilT = clock + C.SLIDE_HOLD_SECONDS
      end
      if st.sent ~= nil or factor(st) ~= 1.0 then apply(i, st) end
    end
  end
end

-- Car i is being caught right now (the formation lifts its throttle meanwhile).
function M.Catching(i)
  local st = cars[i]
  return st ~= nil and clock < st.untilT
end

-- Let car i slide for a while (a deliberate mistake).
function M.Suspend(i, seconds)
  local st = stateOf(i)
  st.suspended = clock + seconds
end

-- Lap fraction where car i's slide began, when it began moments ago; nil otherwise.
function M.OnsetProg(i)
  local st = cars[i]
  if st and clock - st.onsetAt < C.SLIDE_ONSET_MEMORY_SECONDS then return st.onsetProg end
  return nil
end

-- Every car back to CSP's own grip.
function M.Reset()
  for i in pairs(cars) do pcall(physics.setExtraAIGrip, i, C.AI_BASE_GRIP) end
  cars = {}
end

return M

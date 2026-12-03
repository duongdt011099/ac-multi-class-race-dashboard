-- Launch boost: full throttle away from every green.
-- AC's AI never presses the throttle further than its AI level (a 0.80 car runs out of a corner and
-- down a straight on 80% gas), so at the green a field of 80% cars crawls away. For a few seconds
-- after each car's green -- its rolling-start green, the lights of a standing start, the green after a
-- full course yellow / safety car -- its AI level is set to LAUNCH_LEVEL, so it goes flat out. The boost
-- ends after LAUNCH_SECONDS or as soon as a real turn is within LAUNCH_TURN_M, and the level then eases
-- back to the car's own over LAUNCH_EASE_SECONDS, so it brakes for the first corner at its own pace.
-- While a car is owned here ai/tuning.lua does not send it a level of its own.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")

local sFormat = string.format
local getCar = ac.getCar
local abs, min = math.abs, math.min

local M = {}

local cars = {}        -- [i] = { base, age, ease (nil = boosting, else seconds easing), sent }
local baseLevel = {}   -- [i] = the car's own AI level, read before it was ever boosted
local launched = {}    -- [i] = true once its rolling-start green has been boosted
local prevStarted = nil
local prevFcy = nil

local function inPit(car)
  return car.isInPitlane == true or car.isInPit == true
end

local function setLevel(i, st, value)
  if st.sent == nil or abs(st.sent - value) > 0.002 then
    st.sent = value
    pcall(physics.setAILevel, i, value)
  end
end

local function start(i, why)
  if i == 0 or i == S.safetyCarIndex or cars[i] then return end
  local car = getCar(i)
  if not car or inPit(car) then return end
  if not baseLevel[i] then
    baseLevel[i] = (type(car.aiLevel) == "number" and car.aiLevel > 0) and car.aiLevel or nil
  end
  local base = baseLevel[i]
  if not base or base >= C.AI_LAUNCH_LEVEL then return end   -- nothing to gain
  cars[i] = { base = base, age = 0.0 }
  U.Log(sFormat("LAUNCH: car %d boosted (%s), level %.3f -> %.2f", i, why, base, C.AI_LAUNCH_LEVEL))
end

local function startAll(why)
  for i = 1, S.driverCount - 1 do start(i, why) end
end

local function turnNear(i)
  local ok, turn = pcall(ac.getTrackUpcomingTurn, i)
  if not (ok and turn) then return false end
  return (turn.x or 999) < C.AI_LAUNCH_TURN_M and abs(turn.y or 0) > 25
end

-- Every frame, race or not (it only acts in a race).
function M.Update(sim, dt, raceMode)
  if not C.AI_LAUNCH_ENABLED then return end
  local started = sim.isSessionStarted == true

  if raceMode and started then
    local rs = S.rollingStartState
    local rolling = rs == "staged" or rs == "rolling" or rs == "complete"
    -- Standing start: the lights went out just now (the session was seen not started).
    if prevStarted == false and not rolling then startAll("start") end
    -- Rolling start: each car at its own green.
    if rs == "rolling" or rs == "complete" then
      for i, st in pairs(S.rollingStartCars or {}) do
        if st.green and not launched[i] then
          launched[i] = true
          start(i, "rolling green")
        end
      end
    end
    -- Back to green after a full course yellow / safety car.
    if S.fcy == "green" and prevFcy ~= nil and prevFcy ~= "green" then startAll("restart") end
  end
  prevStarted = started
  prevFcy = S.fcy

  for i, st in pairs(cars) do
    local car = getCar(i)
    if not car or not raceMode or inPit(car) then
      setLevel(i, st, st.base)
      cars[i] = nil
    else
      st.age = st.age + dt
      if not st.ease and (st.age >= C.AI_LAUNCH_SECONDS or turnNear(i)) then
        st.ease = 0.0
        U.Log(sFormat("LAUNCH: car %d boost over after %.1f s at %.0f km/h", i, st.age, car.speedKmh or 0))
      end
      if st.ease then
        st.ease = st.ease + dt
        local t = min(1.0, st.ease / C.AI_LAUNCH_EASE_SECONDS)
        setLevel(i, st, C.AI_LAUNCH_LEVEL + (st.base - C.AI_LAUNCH_LEVEL) * t)
        if t >= 1.0 then cars[i] = nil end
      else
        setLevel(i, st, C.AI_LAUNCH_LEVEL)
      end
    end
  end
end

-- The launch boost sets this car's AI level right now.
function M.Owns(i)
  return cars[i] ~= nil
end

-- The car's own AI level, as it was before any boost (nil when never seen here).
function M.BaseLevel(i)
  return baseLevel[i]
end

function M.Reset()
  for i, st in pairs(cars) do setLevel(i, st, st.base) end
  cars, baseLevel, launched = {}, {}, {}
  prevStarted, prevFcy = nil, nil
end

return M

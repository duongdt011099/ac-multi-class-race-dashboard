-- Passing: an AI car that catches a car on its line steers out to the open side and goes round it,
-- instead of sitting behind it waiting for the AI to find a gap.
--   class pass   a faster-class car closing on a slower-class car (always on)
--   same class   with the enhanced AI on: a car held up behind a car of its own (or a faster) class
--                for HAI_PASS_HELD_SECONDS, or closing clearly, goes for it with its personality's
--                bravery; a try that does not come off waits HAI_PASS_RETRY_SECONDS
-- The side is the open one: away from the car ahead's line, and away from a defender that has moved
-- across; a new try on the same car within AI_PASS_SIDE_MEMORY_S keeps the side of the last one.
-- A class pass needs a real speed advantage and time to get out of line, and is not dropped for a
-- corner or the time limit while the cars are still alongside. The car being passed edges the other
-- way (RoomFor). Want() returns the side (-1/+1, 0 = none) and true while the car is attacking, so the
-- modifiers can make it more committed (less caution, more aggression). ai/lateral.lua moves it.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Field = require("src/ai/field")
local Persona = require("src/ai/persona")
local Lateral = require("src/ai/lateral")
local Racecraft = require("src/ai/racecraft")

local sFormat = string.format
local abs = math.abs
local random = math.random

local M = {}

local state = {}      -- [i] = { side, target, age, sameClass }
local lastSide = {}   -- [i] = { target, side, untilClock } of the last pass, to never switch sides
local held = {}       -- [i] = { behind = car index, t = seconds held up }
local retryAt = {}    -- [i] = clock before which no same-class try is drawn
local clock = 0.0
local calm = false    -- the start: no same-class tries

local function classRank(i)
  local key = S.driverClass[i]
  if not key then return nil end
  for r, k in ipairs(S.classOrder) do
    if k == key then return r end   -- 1 = fastest class
  end
  return nil
end

-- Another car beside the one at i (within SIDE_CHECK_M) on the side we want to move to.
local function sideBlocked(i, d, side)
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj then
      local dp = dj.prog - d.prog
      if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
      if abs(dp) < 0.01 then
        local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
        if dx * dx + dy * dy + dz * dz < C.AI_PASS_SIDE_CHECK_M * C.AI_PASS_SIDE_CHECK_M then
          local dl = (dj.lat - d.lat) * side
          if dl > 0.02 and dl < 0.9 then return true end
        end
      end
    end
  end
  return false
end

-- A same-class try also needs the side clear of any car within HAI_PASS_SIDE_CLEAR_M (beside it,
-- just ahead, or coming up behind): pulling out in a pack is what puts cars into each other.
local function sideBusy(i, d, side)
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj then
      local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
      if dx * dx + dy * dy + dz * dz < C.HAI_PASS_SIDE_CLEAR_M * C.HAI_PASS_SIDE_CLEAR_M then
        local dl = (dj.lat - d.lat) * side
        if dl > 0.05 and dl < 0.9 then return true end
      end
    end
  end
  return false
end

-- The open side to pass car j: away from its line, and away from where it has moved to defend.
local function openSide(i, d, j, ad, strict)
  local function blocked(s) return sideBlocked(i, d, s) or (strict and sideBusy(i, d, s)) end
  local ls = lastSide[i]
  if ls and ls.target == j and clock < ls.untilClock then
    -- Same car again: same side or nothing (switching sides on it is how cars get hit).
    if blocked(ls.side) then return 0 end
    return ls.side
  end
  local lean = ad.lat + Lateral.Offset(j) * 0.05
  local side = lean <= 0 and 1 or -1
  if blocked(side) then side = -side end
  if blocked(side) then return 0 end
  return side
end

local function forget(i)
  local st = state[i]
  if st then lastSide[i] = { target = st.target, side = st.side, untilClock = clock + C.AI_PASS_SIDE_MEMORY_S } end
  state[i] = nil
end

function M.Release(i)
  forget(i)
  held[i] = nil
end

function M.Reset()
  state, held, retryAt, lastSide = {}, {}, {}, {}
  clock = 0.0
end

-- Is the target still worth passing: ahead, or just beside / only just behind?
local function targetStatus(d, td)
  local dp = td.prog - d.prog
  if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
  local dx, dy, dz = d.px - td.px, d.py - td.py, d.pz - td.pz
  return dp, math.sqrt(dx * dx + dy * dy + dz * dz)
end

-- Same-class (or faster-class ahead) try: held up long enough, or closing clearly; bravery decides.
local function sameClassTry(i, d, ad, myRank, theirRank, dt)
  if not S.enhancedAIEnabled or calm then return false end
  if theirRank and myRank and theirRank > myRank then return false end   -- the class pass handles it
  -- Never pull out with a faster class (blue flag) or a fast car coming up behind.
  local _, lapper = Racecraft.TrafficBehind(i, d)
  if lapper then held[i] = nil; return false end
  local h = held[i]
  if d.gapAhead < C.HAI_PASS_HELD_M and abs(d.speed - ad.speed) < 8 then
    if not h or h.behind ~= d.carAhead then h = { behind = d.carAhead, t = 0.0 }; held[i] = h end
    h.t = h.t + dt
  else
    held[i] = nil
    h = nil
  end
  local heldUp = h and h.t >= C.HAI_PASS_HELD_SECONDS
  local closing = d.gapAhead < C.HAI_PASS_RANGE_M and d.speed > ad.speed + C.HAI_PASS_CLOSING_KMH
  if not (heldUp or closing) then return false end
  if clock < (retryAt[i] or 0) then return false end
  retryAt[i] = clock + C.HAI_PASS_RETRY_SECONDS
  held[i] = nil
  return random() < Persona.Get(i).bravery
end

-- Once per apply tick (not per car).
function M.Tick(dt, startCalm)
  clock = clock + dt
  calm = startCalm == true
end

-- Called every apply tick for a free AI car in a race. Returns side (0 = leave the line) and true
-- while the car is attacking.
function M.Want(i, car, d, dt)
  local st = state[i]
  local myRank = classRank(i)

  if st then
    -- Latched: keep the side until the target is clearly behind, the turn is near, or time is up
    -- (but never while still alongside it).
    st.age = st.age + dt
    local td = Field.Get(st.target)
    if td and st.age < C.AI_PASS_MAX_SECONDS + C.AI_PASS_HOLD_EXTRA_S then
      local dp, dist = targetStatus(d, td)
      local behindClear = dp < 0 and dist > C.AI_PASS_CLEAR_M
      -- Alongside: hold the side through the corner / past the time limit; letting go now would
      -- steer the car back onto the line, into the side of the car it is passing.
      local alongside = dist < C.AI_PASS_HOLD_OVERLAP_M
      local turnSoon = d.turnDist < 60 and abs(d.turnAngle) > 25
      local timeUp = st.age >= C.AI_PASS_MAX_SECONDS
      -- A try that is not gaining (still behind, not alongside) is given up after half the time.
      local stalled = st.age > C.AI_PASS_MAX_SECONDS * 0.5 and dp > 0 and dist > 10
      if not behindClear and (alongside or (not turnSoon and not timeUp and not stalled)) then
        return st.side, not st.sameClass
      end
    end
    forget(i)
    return 0, false
  end

  if d.carAhead < 0 or d.gapAhead <= 6.0 or d.gapAhead >= C.AI_PASS_ATTACK_M then
    held[i] = nil
    return 0, false
  end
  local ad = Field.Get(d.carAhead)
  if not ad then return 0, false end
  local turnSoon = d.turnDist < 80 and abs(d.turnAngle) > 25
  if turnSoon then return 0, false end

  local theirRank = classRank(d.carAhead)
  local closingKmh = d.speed - ad.speed
  local classPass = myRank and theirRank and theirRank > myRank and closingKmh >= C.AI_PASS_CLASS_CLOSING_KMH
  local sameClass = not classPass and sameClassTry(i, d, ad, myRank, theirRank, dt)
  if not (classPass or sameClass) then return 0, false end
  -- Too late to get out of line before reaching it: leave it to the brakes (front radar, caution).
  if closingKmh > 0 and math.max(d.gapAhead - 5.0, 0.0) / (closingKmh / 3.6) < C.AI_PASS_START_TTC_S then
    return 0, false
  end

  local side = openSide(i, d, d.carAhead, ad, sameClass)
  if side == 0 then return 0, false end
  state[i] = { side = side, target = d.carAhead, age = 0.0, sameClass = sameClass }
  U.Log(sFormat("AI: car %d (%s) %s car %d: %.0f m ahead, closing %.0f km/h, side %d",
      i, tostring(S.driverClass[i]), classPass and "passes slower-class" or "goes for a pass on",
      d.carAhead, d.gapAhead, d.speed - ad.speed, side))
  return side, classPass == true
end

-- The car i is being passed by right now (another car latched on it as a target), or nil.
function M.AttackerOf(i)
  for j, st in pairs(state) do
    if st.target == i then return j end
  end
  return nil
end

-- Car i is being passed by a faster class: the side (-1/+1) it should edge to, away from the
-- attacker(s), so it does not drift into them; 0 when nobody passes it, attackers are on both sides,
-- or that side is taken.
function M.RoomFor(i, d)
  local side = 0
  for _, st in pairs(state) do
    if st.target == i and not st.sameClass then
      if side ~= 0 and side ~= -st.side then return 0 end
      side = -st.side
    end
  end
  if side ~= 0 and d and sideBlocked(i, d, side) then return 0 end
  return side
end

return M

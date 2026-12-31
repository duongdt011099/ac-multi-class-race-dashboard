-- Passing: an AI car that catches a car on its line steers out to the open side and goes round it,
-- instead of sitting behind it waiting for the AI to find a gap.
--   class pass   a faster-class car closing on a slower-class car (always on)
--   stuck        a faster-class car that has slowed to the speed of the slower car ahead (no closing
--                speed left) goes for it after AI_PASS_HELD_SECONDS, when the straight ahead is long
--                enough for the pass at its speed and the passing side is clear ahead, beside and behind
--   open lane    the car ahead is off the racing line and leaves it free (the player moving over, a
--                car running wide): the car behind keeps its line and drives by, at full attack
--   same class   with the enhanced AI on: a car held up behind a car of its own (or a faster) class
--                for HAI_PASS_HELD_SECONDS, or closing clearly, goes for it with its personality's
--                bravery; a try that does not come off waits HAI_PASS_RETRY_SECONDS. Held up but too
--                far back, or not gaining, it stays in the tow at full attack until it is in reach
-- The side is the one with room: the offset is measured from the racing line, so what counts is how
-- far the racing line is from each track edge (ac.getTrackAISplineSides) over the stretch the pass
-- takes. The side where the car can get AI_PASS_MIN_SEP_M clear of the car it passes, without going
-- closer than AI_PASS_EDGE_MARGIN_M to the edge, is taken (the roomier one when both fit); when
-- neither fits there is no pass. The offset is cut to the room, and a pass whose side runs out of room
-- before the cars are alongside is called off. A new try on the same car within
-- AI_PASS_SIDE_MEMORY_S keeps the side of the last one.
-- A class pass needs a real speed advantage and time to get out of line, and is not dropped for a
-- corner or the time limit while the cars are still alongside. The car being passed edges the other
-- way (RoomFor). A pass is paused before a fast corner (ai/fast_corner.lua): the car takes it on its
-- line, unless it is already alongside, and carries on after it. Want() returns the side (-1/+1, 0 = none) and true while the car is attacking, so the
-- modifiers can make it more committed (less caution, more aggression). ai/lateral.lua moves it.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Field = require("src/ai/field")
local Persona = require("src/ai/persona")
local Lateral = require("src/ai/lateral")
local Racecraft = require("src/ai/racecraft")
local FastCorner = require("src/ai/fast_corner")

local sFormat = string.format
local abs = math.abs
local random = math.random

local M = {}

local state = {}      -- [i] = { side, target, age, sameClass }
local lastSide = {}   -- [i] = { target, side, untilClock } of the last pass, to never switch sides
local held = {}       -- [i] = { behind = car index, t = seconds held up, seen = clock it was last close }
local classHeld = {}  -- [i] = { behind = car index, t = seconds stuck behind a slower class }
local diagAt = {}     -- [i] = clock before which no "why no pass" line is logged for car i
local makeWay = {}   -- [i] = { from = faster car, side, lastSeen } (MakeWay, below)
local retryAt = {}    -- [i] = clock before which no same-class try is drawn
local openSeen = {}   -- [i] = { target, t }: how long the lane past that car has been open
local lastContact = {}   -- [i] = { j, at }
local reason = {}     -- [i] = what Want() decided for car i on its last call (pass trace)
local overdue = {}    -- [i] = { behind = slower-class car, t = seconds right behind it, seen }
local letBy = {}      -- [j] = { from = faster car, side, t, seen }: slower car j must let it by now
local letByCool = {}  -- [j] = clock before which it is not asked again
local clock = 0.0
local calm = false    -- the start: no same-class tries
-- How far past the AI spline's side data the drivable track goes (m): on many tracks that data is
-- narrower than the tarmac. Learned from where the cars actually drive: the EDGE_PERCENTILE of how far
-- cars above EDGE_MIN_KMH, not in trouble, run past it, at most EDGE_MAX_OVER_M.
local EDGE_BIN = 0.05
local edgeHist, edgeCount = {}, 0
local edgeOver = 0.0
local edgeNextAt = 0.0

local function feedEdge()
  for j = 0, S.driverCount - 1 do
    local dj = Field.Get(j)
    if dj and dj.off and dj.speed > C.AI_PASS_EDGE_MIN_KMH and not dj.trouble then
      local over = math.max(0, abs(dj.off) - (dj.off > 0 and dj.sidePos or dj.sideNeg))
      local b = math.floor(math.min(over, C.AI_PASS_EDGE_MAX_OVER_M) / EDGE_BIN)
      edgeHist[b] = (edgeHist[b] or 0) + 1
      edgeCount = edgeCount + 1
    end
  end
  if edgeCount < C.AI_PASS_EDGE_MIN_SAMPLES or clock < edgeNextAt then return end
  edgeNextAt = clock + 5.0
  local want, acc = edgeCount * C.AI_PASS_EDGE_PERCENTILE, 0
  for b = 0, math.floor(C.AI_PASS_EDGE_MAX_OVER_M / EDGE_BIN) do
    acc = acc + (edgeHist[b] or 0)
    if acc >= want then
      local e = b * EDGE_BIN
      if abs(e - edgeOver) >= 0.1 then
        U.Log(sFormat("AI: drivable track goes %.2f m past the AI spline sides, from %d samples", e, edgeCount))
      end
      edgeOver = e
      return
    end
  end
end

-- Room (m) to move to side s (-1/+1, lat terms) away from the racing line, the smallest over the
-- stretch from the car being passed to PASS_ROOM_AHEAD_M beyond it. nil without track side data.
local function roomOn(s, prog, reach)
  local len = ac.getSim().trackLengthM
  if not (type(len) == "number" and len > 100) then return nil end
  local best = nil
  local steps = 4
  for k = 0, steps do
    local pos, neg = Field.Sides(prog + (reach or C.AI_PASS_ROOM_AHEAD_M) * k / steps / len)
    if pos then
      local room = (s > 0 and pos or neg) + edgeOver
      if not best or room < best then best = room end
    end
  end
  return best
end

-- Where car j really is across the track, in metres from the racing line towards +lat (it may run
-- off the line: its own AI line, making room, defending). Measured, not assumed; nil without data.
local function offLine(ad) return ad.off end

-- Offset (m) car i can take on side s to pass car j, and the gap it leaves to j; nil without data.
local function fit(j, ad, s)
  -- Only the road up to the next turn counts: the pass is over, or alongside, by then. Looking through
  -- the turn (the line swings from edge to edge there) found "no room" on every straight's end.
  local reach = C.AI_PASS_ROOM_AHEAD_M
  if abs(ad.turnAngle or 0) > 25 then
    reach = math.max(C.AI_PASS_ROOM_MIN_M, math.min(reach, (ad.turnDist or 999) - C.AI_PASS_ROOM_MIN_M))
  end
  local room = roomOn(s, ad.prog, reach)
  if not room then return nil end
  -- Car j off the line towards s cuts the gap (it is assumed to keep that distance from the line): go
  -- out further round it where the track is wide enough.
  local jOff = offLine(ad) or Lateral.Offset(j)
  local want = math.max(C.AI_PASS_OFFSET_M, math.min(C.AI_PASS_OFFSET_MAX_M, s * jOff + C.AI_PASS_MIN_SEP_M + 0.3))
  local meters = math.min(want, room - C.AI_PASS_EDGE_MARGIN_M)
  return meters, meters - s * jOff
end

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
          -- Really beside that side, not just ahead / behind on its own line (a queue).
          local across = Field.Across(d, dj, side)
          if across > C.AI_SIDE_BY_SIDE_M and across < C.AI_PASS_SIDE_REACH_M then return true end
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
        local across = Field.Across(d, dj, side)
        if across > C.HAI_PASS_SIDE_BUSY_M and across < C.AI_PASS_SIDE_REACH_M then return true end
      end
    end
  end
  return false
end

-- Car dj is in the lane car i would pass in: `lane` metres from the racing line (towards +lat). A queue
-- on the racing line, ahead of or behind car i, is not in it: counting those cars as "in the way" kept a
-- faster car behind a train of slower ones (and at the head of a train of faster ones) for good.
local function inLane(d, dj, side, lane)
  if dj.off then return abs(dj.off - lane) < C.AI_SAME_LINE_M end
  local across = Field.Across(d, dj, side)
  return across > C.AI_SIDE_BY_SIDE_M and across < C.AI_PASS_SIDE_REACH_M
end

-- The passing lane is clear for LANE_AHEAD_M ahead: no car in it (other than the one being passed),
-- bar one that is going faster than car i.
local function laneClearAhead(i, d, side, target, lane)
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and j ~= target and Field.Get(j)
    if dj then
      local dp = dj.prog - d.prog
      if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
      if dp > 0 and dp < 0.1 and dj.speed < d.speed + 5 then
        local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
        if dx * dx + dy * dy + dz * dz < C.AI_PASS_LANE_AHEAD_M * C.AI_PASS_LANE_AHEAD_M
            and inLane(d, dj, side, lane) then
          return false
        end
      end
    end
  end
  return true
end

-- No car in the passing lane close behind car i, nor coming down it fast enough to reach it within
-- REAR_TTC_S, nor beside it within PASS_SIDE_CLEAR_M: pulling out then cuts nobody off.
local function sideAndRearClear(i, d, side, target, lane)
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and j ~= target and Field.Get(j)
    if dj and inLane(d, dj, side, lane) then
      local dp = dj.prog - d.prog
      if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
      local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
      local dist = math.sqrt(dx * dx + dy * dy + dz * dz)
      if dist < C.AI_PASS_SIDE_CLEAR_M then return false end
      if dp < 0 and dp > -0.1 then
        if dist < C.AI_PASS_REAR_CLOSE_M then return false end
        local closing = (dj.speed - d.speed) / 3.6
        if dist < C.AI_PASS_REAR_CHECK_M and closing > 0 and dist / closing < C.AI_PASS_REAR_TTC_S then
          return false
        end
      end
    end
  end
  return true
end

-- A long straight ahead: the next real turn is at least AI_PASS_STRAIGHT_M away (or a gentle one).
local function onStraight(d)
  return d.turnDist >= C.AI_PASS_STRAIGHT_M or abs(d.turnAngle) <= 25
end

-- Does the pass on a car GAP metres ahead fit before the next real turn? It takes the time to get
-- clear (gap + AI_PASS_CLEAR_M ahead of it): the closing speed it has now, plus what it gains once out
-- of line accelerating AI_PASS_REL_ACCEL harder than the slower car -- plus PULL_OUT_S to get out of
-- line, and has to be done BRAKE_MARGIN_S before the turn. A gentle next turn needs no straight.
-- Returns whether it fits and the distance it needs.
local function passFits(d, gap, closingKmh)
  local v = math.max(d.speed, 30) / 3.6
  local gain = gap + C.AI_PASS_CLEAR_M
  local c = closingKmh / 3.6
  -- gain = c t + a t^2 / 2  ->  t
  local acc = C.AI_PASS_REL_ACCEL
  local cc = math.max(c, 0)
  local t = (-cc + math.sqrt(cc * cc + 2 * acc * gain)) / acc
  local need = v * (t + C.AI_PASS_PULL_OUT_S + C.AI_PASS_BRAKE_MARGIN_S)
  if abs(d.turnAngle) <= 25 then return true, need end
  return d.turnDist >= need, need
end

-- The open side to pass car j: away from its line, and away from where it has moved to defend.
-- laneCheck: the side also needs a clear lane ahead, beside and behind (a pass started from behind,
-- without speed).
local function openSide(i, d, j, ad, strict, laneCheck)
  local function blocked(s, meters)
    return sideBlocked(i, d, s) or (strict and sideBusy(i, d, s))
        or (laneCheck and not (laneClearAhead(i, d, s, j, s * meters) and sideAndRearClear(i, d, s, j, s * meters)))
  end
  -- Returns the side and its offset (m) when it fits, else nil.
  local function try(s)
    local meters, sep = fit(j, ad, s)
    if sep and sep < C.AI_PASS_MIN_SEP_M then return nil end
    if blocked(s, meters or C.AI_PASS_OFFSET_M) then return nil end
    return s, meters or C.AI_PASS_OFFSET_M, sep   -- no track data: the full offset, sep nil
  end
  local ls = lastSide[i]
  if ls and ls.target == j and clock < ls.untilClock and abs(Lateral.Offset(i)) > C.AI_PASS_SIDE_FREE_M then
    -- Same car again while still out of line: same side or nothing (switching sides on it is how cars
    -- get hit). Back on its line it may pick either side.
    local s, m = try(ls.side)
    return s or 0, m
  end
  if ls and clock - ls.at < C.AI_PASS_SIDE_KEEP_S then
    local s, m = try(ls.side)
    if s then return s, m end
  end
  local aS, aM, aSep = try(1)
  local bS, bM, bSep = try(-1)
  if aS and bS then
    if aSep and bSep then
      if bSep > aSep then return bS, bM end
      return aS, aM
    end
    -- No track data: away from where car j sits.
    local lean = ad.lat + Lateral.Offset(j) * 0.05
    if lean <= 0 then return aS, aM end
    return bS, bM
  end
  if aS then return aS, aM end
  if bS then return bS, bM end
  return 0
end

local function forget(i, why)
  local st = state[i]
  if st then
    lastSide[i] = { target = st.target, side = st.side, at = clock, untilClock = clock + C.AI_PASS_SIDE_MEMORY_S }
    if why then
      -- Outcome of the pass: where the cars are when it ends, to tell a pass that came off from one
      -- given up (and why).
      local d, td = Field.Get(i), Field.Get(st.target)
      local where = "target gone"
      if d and td then
        local dp = td.prog - d.prog
        if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
        local dx, dy, dz = d.px - td.px, d.py - td.py, d.pz - td.pz
        local dist = math.sqrt(dx * dx + dy * dy + dz * dz)
        where = sFormat("%s %.0f m, %.0f vs %.0f km/h, lat %.2f vs %.2f, offset %.1f",
            dp < 0 and "ahead by" or "behind by", dist, d.speed, td.speed, d.lat, td.lat, Lateral.Offset(i))
      end
      U.Log(sFormat("AI: car %d %s pass on car %d ends after %.1f s (%s): %s",
          i, (st.open and "open-lane " or "") .. (st.sameClass and "same-class" or "class"), st.target, st.age, why, where))
    end
  end
  state[i] = nil
end

function M.Release(i)
  forget(i, state[i] and "released (car controlled elsewhere)" or nil)
  reason[i] = nil
  held[i] = nil
  classHeld[i] = nil
  makeWay[i] = nil
  openSeen[i] = nil
end

function M.Reset()
  state, held, retryAt, lastSide, classHeld = {}, {}, {}, {}, {}
  edgeHist, edgeCount, edgeOver, edgeNextAt = {}, 0, 0.0, 0.0
  overdue, letBy, letByCool = {}, {}, {}
  diagAt = {}
  reason = {}
  makeWay = {}
  openSeen = {}
  lastContact = {}
  clock = 0.0
end

-- Is the target still worth passing: ahead, or just beside / only just behind?
local function targetStatus(d, td)
  local dp = td.prog - d.prog
  if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
  local dx, dy, dz = d.px - td.px, d.py - td.py, d.pz - td.pz
  return dp, math.sqrt(dx * dx + dy * dy + dz * dz)
end

-- Passing in a train: a car ahead of car i (within AI_PASS_TRAIN_M) is passing a slower-class car
-- right now. Car i follows it through on the same side -- the slower car is making way on the other
-- -- rather than looking for a lane of its own (the leader sits in that lane, so it would pick the
-- squeezed side or brake into the slower car). Returns side, target, offset, leader, or nil.
local function trainJoin(i, d, myRank)
  if not myRank then return nil end
  local lead, lst, leadDist = nil, nil, nil
  for k, sk in pairs(state) do
    if k ~= i and not sk.sameClass and sk.target ~= i then
      local dk = Field.Get(k)
      local rx = classRank(sk.target)
      if dk and rx and rx > myRank then
        local dpK, distK = targetStatus(d, dk)
        if dpK > 0 and distK < C.AI_PASS_TRAIN_M and (not leadDist or distK < leadDist) then
          lead, lst, leadDist = k, sk, distK
        end
      end
    end
  end
  if not lead then return nil end
  local x, s = lst.target, lst.side
  local dx = Field.Get(x)
  if not dx then return nil end
  local dpX, distX = targetStatus(d, dx)
  if dpX <= 0 or distX < 6 or distX > C.AI_PASS_TRAIN_TARGET_M then return nil end
  -- Same checks as a pass of its own, bar the lane: the leader is in it, going the same way.
  if sideBlocked(i, d, s) then return nil end
  local meters, sep = fit(x, dx, s)
  if sep and sep < C.AI_PASS_MIN_SEP_M then return nil end
  local closing = d.speed - dx.speed
  if not passFits(d, distX, closing) then return nil end
  local out = (d.lat - dx.lat) * s > 0.2
  if not out and closing > 0 and math.max(distX - 5.0, 0.0) / (closing / 3.6) < C.AI_PASS_START_TTC_S then
    return nil
  end
  return s, x, meters or C.AI_PASS_OFFSET_M, lead
end

-- Counts how long car i has been right behind the same car, corners included. By time as well as
-- distance: 11 m in a hairpin is over 35 m at the end of the straight that follows, and the car ahead
-- pulls away for a moment at every corner exit. A short loss (the cars on different lines in a corner)
-- does not end it.
local function noteHeld(i, d, dt)
  local h = held[i]
  local range = math.max(C.HAI_PASS_HELD_M, d.speed / 3.6 * C.HAI_PASS_HELD_GAP_S)
  if d.carAhead >= 0 and d.gapAhead < range then
    if not h or h.behind ~= d.carAhead then h = { behind = d.carAhead, t = 0.0 }; held[i] = h end
    h.t, h.seen = h.t + dt, clock
  elseif h and clock - h.seen > C.HAI_PASS_HELD_GRACE_S then
    held[i] = nil
  end
end

-- Same-class (or faster-class ahead) try: held up long enough, or closing clearly; bravery decides.
-- Returns go, chase. chase: held up on a straight, but too far back or not gaining: pulling out now
-- only loses the tow, so it closes up behind the car first.
local function sameClassTry(i, d, ad, myRank, theirRank)
  if not S.enhancedAIEnabled or calm then return false end
  if theirRank and myRank and theirRank > myRank then return false end   -- the class pass handles it
  -- Never pull out with a faster class (blue flag) or a fast car coming up behind.
  local _, lapper = Racecraft.TrafficBehind(i, d)
  if lapper then return false end
  local h = held[i]
  local heldUp = h ~= nil and h.behind == d.carAhead and h.t >= C.HAI_PASS_HELD_SECONDS
  -- Enough road left before the braking zone: a try started into it never came off, the car ahead was
  -- only "slower" because it braked first.
  if abs(d.turnAngle) > 25 then
    local v = math.max(d.speed, 30) / 3.6
    if d.turnDist - v * v / (2 * C.HAI_PASS_BRAKE_DECEL) < v * C.HAI_PASS_MIN_STRAIGHT_S then return false end
  end
  local gain = d.speed - ad.speed
  local closing = d.gapAhead < C.HAI_PASS_RANGE_M and gain > C.HAI_PASS_CLOSING_KMH
  if not (heldUp or closing) then return false end
  if not closing then
    local reach = math.max(C.HAI_PASS_START_MIN_M, d.speed / 3.6 * C.HAI_PASS_START_GAP_S)
    local tucked = d.gapAhead < C.HAI_PASS_TUCKED_M
    if d.gapAhead > reach or gain < (tucked and -C.HAI_PASS_TUCKED_LOSS_KMH or 0) then
      return false, not tucked
    end
  end
  if clock < (retryAt[i] or 0) then return false end
  -- A driver who hesitates looks again soon; one who goes waits longer before the next try.
  local go = random() < Persona.Get(i).bravery
  retryAt[i] = clock + (go and C.HAI_PASS_RETRY_SECONDS or C.HAI_PASS_HESITATE_SECONDS)
  return go
end

-- Contact between two AI cars: one line with what both were doing, to see who hit whom and why.
local function logContacts()
  for i = 1, S.driverCount - 1 do
    local car = ac.getCar(i)
    -- collidedWith: 0 = the track, else the car index PLUS ONE, -1 = nothing.
    local j = car and type(car.collidedWith) == "number" and car.collidedWith - 1 or -1
    if j >= 0 and j ~= i then
      local lc = lastContact[i]
      if not (lc and lc.j == j and clock - lc.at < 3.0) then
        lastContact[i] = { j = j, at = clock }
        local d, dj = Field.Get(i), Field.Get(j)
        if d and dj then
          local dp = dj.prog - d.prog
          if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
          local st, sj = state[i], state[j]
          local oi, oj = offLine(d), offLine(dj)
          local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
          local sep = math.sqrt(dx * dx + dy * dy + dz * dz)
          U.Log(sFormat("AI: contact car %d (%s, %.0f km/h, lat %.2f, %s m off line, offset %.1f, %s) with car %d (%s, %.0f km/h, lat %.2f, %s m off line, offset %.1f, %s), %s it, %.1f m apart%s, turn %.0f m %.0f deg",
              i, tostring(S.driverClass[i]), d.speed, d.lat, oi and sFormat("%.1f", oi) or "?", Lateral.Offset(i),
              st and sFormat("passing car %d side %d", st.target, st.side) or "not passing",
              j, tostring(S.driverClass[j]), dj.speed, dj.lat, oj and sFormat("%.1f", oj) or "?", Lateral.Offset(j),
              sj and sFormat("passing car %d side %d", sj.target, sj.side) or "not passing",
              dp > 0 and "behind" or "ahead of", sep, sep > 7 and " (too far for a car contact: wall / track object?)" or "",
              d.turnDist, d.turnAngle))
        end
      end
    end
  end
end

-- Once per apply tick (not per car).
function M.Tick(dt, startCalm)
  clock = clock + dt
  calm = startCalm == true
  pcall(logContacts)
  pcall(feedEdge)
  M.UpdateLetBy(dt)
end

-- Open lane: the nearest car ahead sits clear of car i's path (the racing line). Returns it, its data,
-- the side to lean to (away from it) and the metres needed for a full car's width between them.
local function openLane(i, d, only)
  local best, bd, bestDist = nil, nil, C.AI_OPEN_LANE_MAX_M
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and j ~= S.safetyCarIndex and (not only or j == only) and Field.Get(j)
    if dj then
      local dp, dist = targetStatus(d, dj)
      if dp > 0 and dp < 0.1 and dist < bestDist then best, bd, bestDist = j, dj, dist end
    end
  end
  if not best then return nil end
  -- Looks further ahead the faster it closes: the game's AI brakes long before 70 m.
  if not only and bestDist > math.max(C.AI_OPEN_LANE_M, (d.speed - bd.speed) / 3.6 * C.AI_OPEN_LANE_TTC_S) then
    return nil
  end
  local off = offLine(bd)
  if not off or abs(off) < (only and C.AI_OPEN_LANE_KEEP_M or C.AI_OPEN_LANE_OFF_M) then return nil end
  local side = off > 0 and -1 or 1
  local meters = math.max(0, C.AI_PASS_MIN_SEP_M - abs(off))
  local room = roomOn(side, bd.prog, C.AI_PASS_ROOM_MIN_M)
  if room then meters = math.max(0, math.min(meters, room - C.AI_PASS_EDGE_MARGIN_M)) end
  return best, bd, side, meters, bestDist
end

local function openLaneTry(i, d, myRank, dt)
  local j, dj, side, meters, dist = openLane(i, d)
  local ok = j ~= nil and not dj.trouble
      and (dj.speed > C.AI_OPEN_LANE_MIN_KMH or abs(offLine(dj) or 0) >= C.AI_OPEN_LANE_STOPPED_OFF_M)
      and d.speed > dj.speed - C.AI_OPEN_LANE_SLOWER_KMH
      and not (d.turnDist < 60 and abs(d.turnAngle) > 25)
  if ok then
    local r = classRank(j)
    if r and myRank and r < myRank and d.speed < dj.speed + 10 then ok = false end   -- a faster class
  end
  -- Its own car must be on the line (not still coming back from the other side of the target).
  if ok then
    local mine = offLine(d)
    if mine and (mine - offLine(dj)) * side < C.AI_SAME_LINE_M then ok = false end
  end
  if not ok then openSeen[i] = nil; return nil end
  local seen = openSeen[i]
  if not seen or seen.target ~= j then seen = { target = j, t = 0.0 }; openSeen[i] = seen end
  seen.t = seen.t + dt
  if seen.t < C.AI_OPEN_LANE_SECONDS then return nil end
  openSeen[i] = nil
  local r = classRank(j)
  state[i] = { side = side, target = j, age = 0.0, open = true, meters = meters,
      sameClass = not (r and myRank and r > myRank) }
  reason[i] = "start: open lane"
  U.Log(sFormat("AI: car %d (%s) has an open lane past car %d (%.1f m off the line): %.0f m ahead, closing %.0f km/h, side %d, offset %.1f m",
      i, tostring(S.driverClass[i]), j, abs(offLine(dj) or 0), dist, d.speed - dj.speed, side, meters))
  return side, true, meters
end

-- Car i is attacking and already clear of its target's path: nothing in front to be careful for.
function M.LaneClear(i)
  local st, d = state[i], Field.Get(i)
  local td = st and Field.Get(st.target)
  if not (d and td) or d.carAhead == st.target then return false end
  if d.carAhead < 0 then return true end
  local ad = Field.Get(d.carAhead)
  local closing = ad and (d.speed - ad.speed) / 3.6 or 0
  return d.gapAhead > math.max(C.HAI_PLAYER_CLEAR_AHEAD_M, closing * C.AI_LANE_CLEAR_TTC_S)
end

-- ...and there is a full car's width to EVERY car near it, measured now, with no corner close: the
-- game's own avoidance may be switched off (Lateral.SetStrict). A car moving back into the lane ends it
-- on the next tick.
function M.LaneSafe(i)
  local d = Field.Get(i)
  if not d or not d.off or not M.LaneClear(i) then return false end
  if d.turnDist < C.AI_LANE_SAFE_TURN_M and abs(d.turnAngle) > 25 then return false end
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj then
      local dp, dist = targetStatus(d, dj)
      if dp < 0.1 and dp > -0.1 and dist < C.AI_LANE_SAFE_NEAR_M and (dp > 0 or dist < C.AI_PASS_HOLD_OVERLAP_M)
          and abs(Field.Across(d, dj, 1)) < C.AI_OPEN_LANE_OFF_M then
        return false
      end
    end
  end
  return true
end

-- Behind the player and not passing: say why, every AI_PASS_DIAG_EVERY_S per car.
local function playerDiag(i, d)
  local pd = Field.Get(0)
  if not pd or state[i] or clock < (diagAt[i] or 0) then return end
  local dp, dist = targetStatus(d, pd)
  if dp <= 0 or dist > C.AI_PLAYER_DIAG_M then return end
  diagAt[i] = clock + C.AI_PASS_DIAG_EVERY_S
  U.Log(sFormat("AI: car %d behind the player (%.0f m, %.0f vs %.0f km/h, player %.1f m off the line, turn %.0f m %.0f deg), no pass: %s",
      i, dist, d.speed, pd.speed, offLine(pd) or 0, d.turnDist, d.turnAngle, tostring(reason[i])))
end

-- Called every apply tick for a free AI car in a race. Returns side (0 = stay on the line) and true
-- while the car is attacking (on the line too: closing up in the tow of a car it is held up by). openOnly (the careful opening lap): only past a car that leaves the
-- racing line free, never pulling out.
local want
function M.Want(i, car, d, dt, openOnly)
  local side, attack, meters = want(i, car, d, dt, openOnly)
  if side == 0 then playerDiag(i, d) end
  return side, attack, meters
end

function want(i, car, d, dt, openOnly)
  if openOnly and state[i] and not state[i].open then forget(i, "careful phase") end
  local st = state[i]
  local myRank = classRank(i)

  if st and st.open then
    st.age = st.age + dt
    local td = Field.Get(st.target)
    local dp, dist = 0, 0
    if td then dp, dist = targetStatus(d, td) end
    local why
    if not td then why = "target gone"
    elseif dp < 0 and dist > C.AI_PASS_CLEAR_M then why = "DONE"
    elseif dist < C.AI_PASS_HOLD_OVERLAP_M then
      reason[i] = sFormat("passing %d on the open lane", st.target)
      return st.side, true, st.meters   -- alongside: hold
    elseif dp > 0 then
      local j, _, side, meters = openLane(i, d, st.target)
      if j and side == st.side then
        st.closedT, st.meters = nil, meters
      else
        st.closedT = (st.closedT or 0) + dt
      end
      if (st.closedT or 0) > C.AI_PASS_ABORT_SECONDS then why = "lane closed"
      elseif dist > C.AI_OPEN_LANE_MAX_M then why = "out of reach"
      elseif d.turnDist < 60 and abs(d.turnAngle) > 25 then why = "turn soon" end
    end
    if not why then
      reason[i] = sFormat("passing %d on the open lane", st.target)
      return st.side, st.closedT == nil, st.meters
    end
    forget(i, why)
    reason[i] = "ended: " .. why
    return 0, false
  end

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
      -- A class pass on a straight keeps going: the faster car gets by before the next turn.
      local straightClass = not st.sameClass and onStraight(d)
      -- So does any pass that is still gaining there.
      local gaining = onStraight(d) and d.speed > td.speed + C.AI_PASS_GAINING_KMH
      local timeUp = st.age >= C.AI_PASS_MAX_SECONDS and not straightClass and not gaining
      -- A try that is not gaining (still behind, not alongside) is given up after half the time.
      local stalled = st.age > C.AI_PASS_MAX_SECONDS * 0.5 and dp > 0 and dist > 10 and not straightClass
          and not gaining
      -- The side has to keep its room: the racing line swings towards that edge (a corner coming),
      -- so call the pass off while still behind rather than squeeze into the car being passed.
      local meters, sep = fit(st.target, td, st.side)
      if meters then st.meters = math.max(meters, 0.5) end
      -- Below the starting gap by a margin, and for a moment: a try used to end 0.1 s after it began.
      local tight = sep ~= nil and sep < C.AI_PASS_ABORT_SEP_M and not alongside and dp > 0
      st.tightT = tight and (st.tightT or 0) + dt or 0
      local noRoom = tight and st.tightT >= C.AI_PASS_ABORT_SECONDS
      local lost = dp > 0 and dist > C.AI_PASS_ATTACK_MAX_M + 20   -- it drove away: back to the line
      if noRoom then
        U.Log(sFormat("AI: car %d calls off its pass on car %d: no room on side %d (%.1f m)", i, st.target, st.side, meters))
      end
      -- A fast corner coming and still behind: back to the line for it, the pass goes on after it.
      if dp > 0 and not alongside and not noRoom then
        if FastCorner.Ahead(d) then st.pausedUntil = clock + C.FAST_CORNER_AFTER_SECONDS end
        if clock < (st.pausedUntil or -1) then
          st.age = st.age - dt
          reason[i] = sFormat("passing %d: on the line for a fast corner", st.target)
          return st.side, false, 0
        end
      end
      if not behindClear and not noRoom and not lost and (alongside or (not turnSoon and not timeUp and not stalled)) then
        reason[i] = sFormat("passing %d side %d", st.target, st.side)
        return st.side, true, st.meters
      end
      local why = behindClear and "DONE" or noRoom and "no room" or lost and "out of reach" or turnSoon and "turn soon"
          or timeUp and "time up" or stalled and "stalled (not gaining)" or "?"
      forget(i, why)
      reason[i] = "ended: " .. why
      return 0, false
    end
    local why = td and "too long" or "target gone"
    forget(i, why)
    reason[i] = "ended: " .. why
    return 0, false
  end

  noteHeld(i, d, dt)

  -- The car ahead leaves the racing line free: no need to pull out, just go by.
  do
    local os, oa, om = openLaneTry(i, d, myRank, dt)
    if os then return os, oa, om end
  end
  if openOnly then reason[i] = "careful phase: only past a car off the line"; return 0, false end

  -- Not off the line into a fast corner: look again after it.
  if d.carAhead >= 0 and d.gapAhead < C.AI_PASS_ATTACK_MAX_M and FastCorner.Ahead(d) then
    reason[i] = "fast corner ahead"
    return 0, false
  end

  -- Another faster car just ahead is going by a slower one: follow it through on its side.
  do
    local ts, tx, tm, lead = trainJoin(i, d, myRank)
    if ts then
      classHeld[i] = nil
      state[i] = { side = ts, target = tx, age = 0.0, sameClass = false, meters = math.max(tm, 0.5), train = lead }
      U.Log(sFormat("AI: car %d (%s) follows car %d through past slower-class car %d: side %d, offset %.1f m",
          i, tostring(S.driverClass[i]), lead, tx, ts, tm))
      reason[i] = "start: train"
      return ts, true, state[i].meters
    end
  end

  -- Look further ahead the faster it closes (it needs the time to get out of line).
  local attackM = C.AI_PASS_ATTACK_M
  local adPre = d.carAhead >= 0 and Field.Get(d.carAhead)
  if adPre then
    attackM = math.min(C.AI_PASS_ATTACK_MAX_M,
        math.max(attackM, (d.speed - adPre.speed) / 3.6 * C.AI_PASS_ATTACK_TTC_S))
  end
  if d.carAhead < 0 or d.gapAhead >= attackM then
    classHeld[i] = nil
    reason[i] = d.carAhead < 0 and "no car ahead on line" or sFormat("out of attack range (%.0f m)", attackM)
    return 0, false
  end
  if d.gapAhead <= 6.0 then
    reason[i] = "within 6 m"
    return 0, false
  end
  local ad = Field.Get(d.carAhead)
  if not ad then reason[i] = "no data on car ahead"; return 0, false end

  local theirRank = classRank(d.carAhead)
  local closingKmh = d.speed - ad.speed
  local slowerClass = myRank and theirRank and theirRank > myRank

  -- Stuck behind a slower class: count the time spent right behind it (corners included).
  local stuck = false
  if slowerClass and d.gapAhead < C.AI_PASS_HELD_M and closingKmh < C.AI_PASS_CLASS_CLOSING_KMH then
    local ch = classHeld[i]
    if not ch or ch.behind ~= d.carAhead then ch = { behind = d.carAhead, t = 0.0 }; classHeld[i] = ch end
    ch.t = ch.t + dt
    stuck = ch.t >= C.AI_PASS_HELD_SECONDS
  else
    classHeld[i] = nil
  end

  -- A faster class behind a slower one and not passing: say why (once every DIAG_EVERY_S per car).
  local ch = classHeld[i]
  local fits, need = passFits(d, d.gapAhead, closingKmh)
  local function why(r)
    reason[i] = r
    if slowerClass and clock >= (diagAt[i] or 0) then
      diagAt[i] = clock + C.AI_PASS_DIAG_EVERY_S
      U.Log(sFormat("AI: car %d no pass on slower-class car %d (%.0f m, %.0f vs %.0f km/h, %s, turn %.0f m %.0f deg, needs %.0f m): %s",
          i, d.carAhead, d.gapAhead, d.speed, ad.speed, ch and sFormat("stuck %.1f s", ch.t) or "closing",
          d.turnDist, d.turnAngle, need, r))
    end
  end

  local classPass = false
  local closingPass = slowerClass and closingKmh >= C.AI_PASS_CLASS_CLOSING_KMH
  if slowerClass and (closingPass or stuck) then
    if not fits then why("not enough straight before the turn"); return 0, false end
    classPass = true
  end
  local sameClass, chase = false, false
  if not classPass then
    local turnSoon = d.turnDist < 80 and abs(d.turnAngle) > 25
    if turnSoon then reason[i] = "turn soon (no class pass yet)"; return 0, false end
    sameClass, chase = sameClassTry(i, d, ad, myRank, theirRank)
  end
  if not (classPass or sameClass) then
    if slowerClass then
      reason[i] = sFormat("class: closing %.0f < %d km/h, held %.1f s (gap %.0f m)", closingKmh,
          C.AI_PASS_CLASS_CLOSING_KMH, ch and ch.t or 0, d.gapAhead)
    else
      reason[i] = chase and "same class: closing up in the tow" or "same class: no try"
    end
    return 0, chase == true
  end
  -- Too late to get out of line before reaching it: leave it to the brakes (front radar, caution).
  if closingKmh > 0 and math.max(d.gapAhead - 5.0, 0.0) / (closingKmh / 3.6) < C.AI_PASS_START_TTC_S then
    why("too close to pull out")
    if sameClass then retryAt[i] = clock + C.HAI_PASS_BLOCKED_SECONDS end
    return 0, false
  end

  local fromBehind = classPass and not closingPass
  local side, meters = openSide(i, d, d.carAhead, ad, sameClass, fromBehind)
  if side == 0 then
    why("no side with room (track edge or traffic beside, ahead or behind)")
    -- It never pulled out: look again soon instead of waiting as after a failed try.
    if sameClass then retryAt[i] = clock + C.HAI_PASS_BLOCKED_SECONDS end
    return 0, false
  end
  classHeld[i], held[i] = nil, nil
  state[i] = { side = side, target = d.carAhead, age = 0.0, sameClass = sameClass, meters = meters }
  reason[i] = "start"
  U.Log(sFormat("AI: car %d (%s) %s car %d: %.0f m ahead, closing %.0f km/h, side %d, offset %.1f m",
      i, tostring(S.driverClass[i]),
      fromBehind and "pulls out from behind slower-class" or (classPass and "passes slower-class" or "goes for a pass on"),
      d.carAhead, d.gapAhead, d.speed - ad.speed, side, meters))
  return side, true, meters
end

-- What Want() decided for car i on its last call, and its pass now (nil when none): pass trace.
function M.Reason(i) return reason[i] end
function M.State(i) return state[i] end
function M.EdgeOver() return edgeOver end

-- The car i is being passed by right now (another car latched on it as a target), or nil.
function M.AttackerOf(i)
  for j, st in pairs(state) do
    if st.target == i then return j end
  end
  return nil
end

-- Making way for a faster class (the slower car's side of a class pass):
--   warned   a faster-class car within MAKE_WAY_RANGE_M behind, closing (or already close), with no
--            real turn within MAKE_WAY_TURN_M: the slower car moves MAKE_WAY_EARLY_M to one side and
--            holds it -- away from the side the faster car is on, else to the roomier side -- so the
--            faster car (which measures where it really is) gets the other side as a clear lane
--   passed   a faster-class car has pulled out to pass it: it moves MAKE_WAY_M away from that side,
--            corners included
-- Never closer than AI_PASS_EDGE_MARGIN_M to the track edge, and not into a car beside it.
-- Only a car on its own moves: one racing a car of its own (or a slower) class -- within
-- MAKE_WAY_BATTLE_M ahead, behind or beside -- holds its racing line instead, since moving over there
-- squeezes its rival, and the faster car picks its own way through (it checks the traffic on each
-- side). A car that had already moved over when the fight started stays where it is (going back to
-- the line would be the squeeze).

local function fasterBehind(i, d, myRank)
  local best, bestDist = nil, nil
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj then
      local theirRank = classRank(j)
      if theirRank and theirRank < myRank then
        local dp = d.prog - dj.prog
        if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
        if dp > 0 and dp < 0.05 then
          local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
          local dist = math.sqrt(dx * dx + dy * dy + dz * dz)
          local closing = dj.speed - d.speed
          if dist < C.AI_MAKE_WAY_RANGE_M and (closing >= C.AI_MAKE_WAY_CLOSING_KMH or dist < C.AI_MAKE_WAY_CLOSE_M)
              and (not bestDist or dist < bestDist) then
            best, bestDist = j, dist
          end
        end
      end
    end
  end
  return best
end

-- Car i is fighting a car of its own or a slower class (not one of the faster cars it lets by).
local function battling(i, d, myRank)
  if d.sbs ~= nil then
    local r = classRank(d.sbs)
    if not (r and myRank and r < myRank) then return true end
  end
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj then
      local r = classRank(j)
      if not (r and myRank and r < myRank) then
        local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
        if dx * dx + dy * dy + dz * dz < C.AI_MAKE_WAY_BATTLE_M * C.AI_MAKE_WAY_BATTLE_M then return true end
      end
    end
  end
  return false
end

-- Offset (m) car i can take to side s within the track, capped at want.
local function wayRoom(i, d, s, want)
  if sideBlocked(i, d, s) then return 0 end
  local room = roomOn(s, d.prog)
  if not room then return want end
  -- The car may already sit off the line; room is counted from the line.
  return math.max(0, math.min(want, room - C.AI_PASS_EDGE_MARGIN_M))
end

-- Track geometry for ai/racecraft.lua's obstacle avoidance (nil without track side data):
-- RoomOn(s, prog) = metres from the racing line to the edge on side s over the stretch ahead of prog;
-- OffLine(d) = metres the car of Field data d sits off the racing line, towards +lat.
M.RoomOn = roomOn
M.OffLine = offLine

-- Time limit on being held up by a slower class. A faster car (the player too) within LET_BY_RANGE_M of
-- the same slower-class car for LET_BY_AFTER_S has not found its own way past: the slower car then has
-- to let it by, whatever it is doing -- racing its own class included -- by moving LET_BY_M off the line
-- (to the wide side, or away from the side the faster car is on) and, once the two are clear of each
-- other sideways, lifting until the faster car is past. The next slower car in a queue gets half the
-- time, so a train is cleared car by car. At most LET_BY_MAX_S, then LET_BY_COOL_S of peace.
function M.UpdateLetBy(dt)
  if calm or S.fcy ~= "green" then overdue, letBy = {}, {}; return end
  for i = 0, S.driverCount - 1 do
    local d, myRank = i ~= S.safetyCarIndex and Field.Get(i), classRank(i)
    local best, bestDist = nil, C.AI_LET_BY_RANGE_M
    if d and myRank and not d.trouble and d.speed > C.AI_LET_BY_MIN_KMH then
      for j = 0, S.driverCount - 1 do
        local dj = j ~= i and Field.Get(j)
        local r = dj and classRank(j)
        if r and r > myRank then
          local dp, dist = targetStatus(d, dj)
          if dp > 0 and dp < 0.1 and dist < bestDist then best, bestDist = j, dist end
        end
      end
    end
    local o = overdue[i]
    if best then
      if not o then o = { behind = best, t = 0.0 }; overdue[i] = o end
      if o.behind ~= best then
        local old = Field.Get(o.behind)
        if not old or targetStatus(d, old) <= 0 then o.t = math.min(o.t, C.AI_LET_BY_AFTER_S * 0.5) end
        o.behind = best
      end
      o.t, o.seen = o.t + dt, clock
      local bd = Field.Get(best)
      if o.t >= C.AI_LET_BY_AFTER_S and best ~= 0 and not bd.trouble and clock >= (letByCool[best] or 0) then
        local lb = letBy[best]
        if not lb then
          lb = { from = i, t = 0.0 }
          letBy[best] = lb
          U.Log(sFormat("AI: car %d (%s) must let car %d (%s) by: held up %.1f s, %.0f m behind, %.0f vs %.0f km/h",
              best, tostring(S.driverClass[best]), i, tostring(S.driverClass[i]), o.t, bestDist, d.speed, bd.speed))
        end
        -- The nearest one waiting is the one it looks at.
        if lb.seen ~= clock or bestDist < lb.dist then lb.from, lb.dist = i, bestDist end
        lb.seen = clock
      end
    elseif o and clock - o.seen > C.AI_LET_BY_FORGET_S then
      overdue[i] = nil
    end
  end
  for j, lb in pairs(letBy) do
    lb.t = lb.t + dt
    local dj, df = Field.Get(j), Field.Get(lb.from)
    local dp, dist
    if dj and df then dp, dist = targetStatus(dj, df) end
    local goingBy = dist ~= nil and dp > 0 and dist < C.AI_PASS_CLEAR_M   -- past, not clear yet
    if not dj or lb.t > C.AI_LET_BY_MAX_S or (lb.seen ~= clock and not goingBy) then
      U.Log(sFormat("AI: car %d let-by over after %.1f s: car %d %s", j, lb.t, lb.from,
          not dist and "gone" or sFormat("%s by %.0f m", dp > 0 and "past" or "still behind", dist)))
      if lb.t > C.AI_LET_BY_MAX_S then letByCool[j] = clock + C.AI_LET_BY_COOL_S end
      letBy[j] = nil
    end
  end
end

-- For slower car i when it has to let a faster car by: side (0 = stay on the line for now), offset (m)
-- and throttle limit (nil = none). nil when it does not have to.
function M.LetBy(i, d)
  local lb = letBy[i]
  local df = lb and Field.Get(lb.from)
  if not df then return nil end
  local own = state[i]
  if own then
    -- Beside the car it is passing itself: finish that first, moving over would hit it.
    local td = Field.Get(own.target)
    if td and select(2, targetStatus(d, td)) < C.AI_PASS_HOLD_OVERLAP_M then return nil end
    forget(i, "lets a faster car by")
  end

  local across = Field.Across(d, df, 1)
  local attacked = nil
  for _, st in pairs(state) do
    if st.target == i and not st.sameClass and not st.open then
      if attacked and attacked ~= st.side then attacked = 0 else attacked = st.side end
    end
  end
  if attacked == 0 then
    lb.side = 0   -- one on each side: straight on
  elseif attacked then
    lb.side = -attacked
  elseif not lb.side or lb.side == 0 then
    -- Never off the line into a braking zone: it picks its side after the corner.
    if not (d.turnDist < C.AI_LET_BY_TURN_M and abs(d.turnAngle) > 25) then
      if abs(across) > C.AI_SIDE_BY_SIDE_M and lb.dist < C.AI_PASS_CLEAR_M then
        lb.side = across > 0 and -1 or 1
      else
        local a, b = wayRoom(i, d, 1, C.AI_LET_BY_M), wayRoom(i, d, -1, C.AI_LET_BY_M)
        if math.max(a, b) >= 0.5 then lb.side = b > a and -1 or 1 end
      end
    end
  end
  local side = lb.side or 0
  local meters = side ~= 0 and wayRoom(i, d, side, C.AI_LET_BY_M) or 0
  -- Lift only with the faster car clear sideways (never in front of its nose), and not to a crawl.
  local lift = nil
  if abs(across) >= C.AI_LET_BY_LIFT_SEP_M and d.speed > C.AI_LET_BY_FLOOR_KMH
      and d.speed > df.speed - C.AI_LET_BY_SLOWER_KMH then
    lift = C.AI_LET_BY_THROTTLE
  end
  return side, meters, lift
end

-- Side (-1/+1, 0 = none) and offset (m) for car i to make way for a faster class.
function M.MakeWay(i, d)
  local myRank = classRank(i)
  local mw = makeWay[i]
  -- In a fight with its own class: hold the line, or hold the side it already moved to.
  if battling(i, d, myRank) then
    if mw and not mw.battle then
      mw.battle = true
      U.Log(sFormat("AI: car %d racing its own class: holds side %d, no further moving over", i, mw.side))
    end
    -- Held only while a faster car is still behind it or going by; then back to the line gently.
    local stillComing = myRank and fasterBehind(i, d, myRank)
    if not stillComing then
      for _, st in pairs(state) do
        if st.target == i and not st.sameClass then stillComing = true; break end
      end
    end
    if mw and stillComing and Lateral.Offset(i) ~= 0 then return mw.side, abs(Lateral.Offset(i)) end
    if mw and not stillComing then makeWay[i] = nil end
    return 0, 0
  end
  if mw then mw.battle = nil end

  -- A faster car is passing it right now: away from its side.
  local side = 0
  for _, st in pairs(state) do
    if st.target == i and not st.sameClass then
      if side ~= 0 and side ~= -st.side then return 0, 0 end   -- attackers on both sides: hold the line
      side = -st.side
    end
  end
  if side ~= 0 then
    -- Remembered, so it stays on this side for the faster cars following the one going by.
    if mw then mw.side = side else mw = { side = side }; makeWay[i] = mw end
    mw.lastSeen = clock
    return side, wayRoom(i, d, side, C.AI_MAKE_WAY_M)
  end

  -- Warned: a faster class coming up behind.
  -- Warned only: never off the racing line into a braking zone or through a turn (that is what made
  -- a lapped car lose seconds a lap). It keeps racing there; the faster car finds its own way by.
  local turnSoon = d.turnDist < C.AI_MAKE_WAY_TURN_M and abs(d.turnAngle) > 25
  local j = myRank and fasterBehind(i, d, myRank)
  if not j then
    if mw and clock - mw.lastSeen > 2.0 then makeWay[i] = nil; mw = nil end
    if not mw or turnSoon then return 0, 0 end
    return mw.side, wayRoom(i, d, mw.side, C.AI_MAKE_WAY_EARLY_M)
  end
  if mw and mw.from ~= j then
    -- The next faster car of a group: stay on the side already taken (crossing back over now is what
    -- puts the slower car into the path of the cars following through), and let it pass there too.
    mw.from = j
    U.Log(sFormat("AI: car %d (%s) stays on side %d for the next faster car %d (%s)",
        i, tostring(S.driverClass[i]), mw.side, j, tostring(S.driverClass[j])))
  end
  if not mw then
    if turnSoon then return 0, 0 end   -- not off the line into a braking zone: pick the side after it
    local dj = Field.Get(j)
    local s
    local dl = dj.lat - d.lat
    if abs(dl) > 0.1 then
      s = dl > 0 and -1 or 1   -- the faster car is already to one side: leave it that side
    else
      local a = wayRoom(i, d, 1, C.AI_MAKE_WAY_M)
      local b = wayRoom(i, d, -1, C.AI_MAKE_WAY_M)
      s = (b > a) and -1 or 1
    end
    if wayRoom(i, d, s, C.AI_MAKE_WAY_EARLY_M) < 0.3 then return 0, 0 end
    mw = { from = j, side = s }
    makeWay[i] = mw
    U.Log(sFormat("AI: car %d (%s) makes way for faster car %d (%s): moves to side %d",
        i, tostring(S.driverClass[i]), j, tostring(S.driverClass[j]), s))
  end
  mw.lastSeen = clock
  if turnSoon then return 0, 0 end
  return mw.side, wayRoom(i, d, mw.side, C.AI_MAKE_WAY_EARLY_M)
end

return M

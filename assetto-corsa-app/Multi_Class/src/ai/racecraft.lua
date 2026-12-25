-- Racecraft for the enhanced AI (on top of ai/passing.lua):
--   Avoid()   a stopped / crashing car on the line ahead is gone round on the side with room, at any
--             speed (also from a standstill behind it), with extra caution
--   PlayerBattle() race: more aggression, less caution wheel to wheel with the player
--   Yield()   practice / qualifying: a car with a faster car closing behind moves aside and lifts
--   Defend()  race: an attacker pulling out of line behind is covered once per attacker per lap
--             (by default only the player's moves: HAI_DEFEND_ENABLED / HAI_DEFEND_PLAYER)
--             (personality's defend chance, more often in the final laps); never against a faster
--             class or a car lapping it, never under braking, never weaving
--   Mods()    slipstream (less caution in the tow on a straight), dirty air (a little slower and
--             more careful following close through a turn), final laps (more aggression against a
--             class rival), front radar (lift off before running into the car ahead)
--   HazardCap() a stopped car ahead, or one in trouble (spinning / just hit something): the car coming
--             up to it gets a top speed it can still brake from in the distance left, like a driver
--             lifting for a local yellow
-- Sides are -1 / +1 in Field's lateral terms; ai/lateral.lua moves the car.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Field = require("src/ai/field")
local Persona = require("src/ai/persona")
local Lateral = require("src/ai/lateral")

local sFormat = string.format
local abs, min, max, sqrt = math.abs, math.min, math.max, math.sqrt
local random = math.random
local getCar = ac.getCar

local M = {}

local avoiding = {}    -- [i] = { obstacle, side }
local yielding = {}    -- [i] = { follower, side, age }
local defending = {}   -- [i] = { attacker, side, age }
local covered = {}     -- [i] = { [attacker] = lap the decision was drawn on }
local tow = {}         -- [i] = seconds in the tow
local hazardSeen = {}  -- [i] = the stopped car the cap was last logged for

local function classRank(i)
  local key = S.driverClass[i]
  if not key then return nil end
  for r, k in ipairs(S.classOrder) do
    if k == key then return r end
  end
  return nil
end

local function progDelta(a, b)   -- b ahead of a: > 0
  local dp = b.prog - a.prog
  if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
  return dp
end

local function dist(a, b)
  local dx, dy, dz = a.px - b.px, a.py - b.py, a.pz - b.pz
  return sqrt(dx * dx + dy * dy + dz * dz)
end

local function lapsOf(j, dj)
  local car = getCar(j)
  return ((car and car.lapCount) or 0) + (dj and dj.prog or 0)
end

-- ---------------------------------------------------------------------------------------------
-- Obstacle avoidance: a crashed / stopped car on the line ahead is gone round, at any speed (a car
-- that has already slowed behind the wreck, or stopped nose to tail with it, steers round it too --
-- before, avoidance switched off under 60 km/h and the queue kept punting the wreck). The side is the
-- one with room past the wreck, measured from the racing line; cars avoiding the same wreck all take
-- the same side so the queue does not cross itself. Returns side (0 = none), extra caution, offset (m).
local Passing     -- passing.lua requires this module: fetched on first use
local function geo()
  Passing = Passing or require("src/ai/passing")
  return Passing
end

local clock = 0.0     -- seconds, ticked by tuning.lua
function M.Tick(dt) clock = clock + dt end

local waiting = {}    -- [i] = seconds spent crawling right behind a crawling car

-- Car od sits across car i's path: measured against the racing line at the wreck when the track has
-- side data (car i follows the line plus its own offset), else against car i's current lateral.
local function blocksPath(i, d, od, dd)
  local off = geo().OffLine(od)
  if off then
    if abs(off - Lateral.Offset(i)) < C.HAI_AVOID_BLOCK_M then return true end
    -- Right in front: what counts is where the car is now, not where its line goes.
    return dd < 40 and abs(od.lat - d.lat) < C.HAI_OBSTACLE_LAT
  end
  return abs(od.lat - d.lat) < C.HAI_OBSTACLE_LAT
end

-- Side and offset (m) to clear car od: the preferred side when it has room, else the roomier one.
-- keep: stay on the preferred side whatever the room (a car already moving over does not switch).
local function avoidPlan(d, od, preferred, keep)
  local P = geo()
  local off = P.OffLine(od)
  if not off then
    local side = preferred
    if not side then
      if od.lat > 0.55 then side = -1
      elseif od.lat < -0.55 then side = 1
      else side = od.lat >= d.lat and -1 or 1 end
    end
    return side, C.HAI_AVOID_OFFSET_M
  end
  local first = preferred or (off >= 0 and -1 or 1)
  local bestSide, bestMargin, bestMeters
  for _, s in ipairs(keep and { first } or { first, -first }) do
    -- Centre-to-centre clearance from the wreck, wherever it sits across the track.
    local need = max(C.HAI_AVOID_MIN_M, s * off + C.HAI_AVOID_CLEAR_M)
    local room = P.RoomOn(s, od.prog)
    local can = room and (room - C.HAI_AVOID_EDGE_MARGIN_M) or C.HAI_AVOID_MAX_M
    if can >= need then return s, min(need, C.HAI_AVOID_MAX_M) end
    if not bestMargin or can - need > bestMargin then
      bestSide, bestMargin, bestMeters = s, can - need, max(C.HAI_AVOID_MIN_M, min(can, C.HAI_AVOID_MAX_M))
    end
  end
  return bestSide, bestMeters
end

-- Metres to spare when going round car od on side s (< 0 = does not fit); nil without track data.
local function sideMargin(od, s)
  local P = geo()
  local off, room = P.OffLine(od), P.RoomOn(s, od.prog)
  if not (off and room) then return nil end
  return room - C.HAI_AVOID_EDGE_MARGIN_M - max(C.HAI_AVOID_MIN_M, s * off + C.HAI_AVOID_CLEAR_M)
end

-- A car crawling round a slow corner, or in a queue of slow cars, is traffic, not a wreck: the cars
-- behind brake for it as for the corner. (Monza, lap 1: a Hypercar at 25 km/h in the first chicane
-- sent the whole GT3 pack 3.4 m sideways under braking, into each other.) A stopped car or one in
-- trouble is always a wreck.
local function crawlingInTraffic(j, dj)
  if dj.trouble or dj.speed < C.HAI_OBSTACLE_STOPPED_KMH then return false end
  if dj.turnDist < C.HAI_OBSTACLE_CORNER_M and abs(dj.turnAngle) > C.HAI_OBSTACLE_CORNER_DEG then
    return true
  end
  for k = 0, S.driverCount - 1 do
    local dk = k ~= j and Field.Get(k)
    if dk and dk.speed < C.HAI_OBSTACLE_KMH + 15 and dist(dj, dk) < C.HAI_OBSTACLE_QUEUE_M then
      return true
    end
  end
  return false
end

-- A car beside car i on that side: moving over would put it into that car (a pack under braking).
local function carAlongside(i, d, side)
  for k = 0, S.driverCount - 1 do
    local dk = k ~= i and Field.Get(k)
    if dk and side * (dk.lat - d.lat) > 0.1 and dist(d, dk) < C.HAI_AVOID_ALONGSIDE_M then
      return true
    end
  end
  return false
end

function M.Avoid(i, car, d, calm)
  local a = avoiding[i]
  if a then
    local od = Field.Get(a.obstacle)
    if od and (od.speed < C.HAI_OBSTACLE_KMH + 15 or od.trouble) then
      local dp, dd = progDelta(d, od), dist(d, od)
      -- Held until the car is past it (its tail clear), not just level with it.
      if dd < C.HAI_OBSTACLE_M and (dp > 0 or dd < C.HAI_AVOID_PAST_M) then
        -- The wreck slid across to the side being taken: go the other way while there is time (or
        -- when stopped behind it). Monza, lap 1: four GT3s followed a spinning car to where it stopped.
        if dp > 0 and (dd > C.HAI_AVOID_SWITCH_M or d.speed < C.HAI_OBSTACLE_STOPPED_KMH)
            and clock - (a.switchedAt or -1e9) > C.HAI_AVOID_SWITCH_SECONDS then
          local here, there = sideMargin(od, a.side), sideMargin(od, -a.side)
          if here and there and here < 0 and there >= 0 and not carAlongside(i, d, -a.side) then
            a.side, a.switchedAt = -a.side, clock
            U.Log(sFormat("HAI: car %d goes round car %d on the other side (%d): it has moved across", i, a.obstacle, a.side))
          end
        end
        local _, meters = avoidPlan(d, od, a.side, true)
        return a.side, C.HAI_AVOID_CAUTION, meters
      end
    end
    avoiding[i] = nil
    U.Log(sFormat("HAI: car %d is past car %d, back to its line", i, a.obstacle))
    return 0, 0, 0
  end

  -- Stopped nose to tail behind a crawling car (outside the pack start): after a moment that car is
  -- an obstacle too, whatever the closing speed (there is none left).
  local waitedOn = nil
  if not calm and d.speed < C.HAI_OBSTACLE_STOPPED_KMH and d.carAhead >= 0 and d.gapAhead < 25 then
    local ad = Field.Get(d.carAhead)
    if ad and ad.speed < C.HAI_OBSTACLE_STOPPED_KMH then
      waiting[i] = (waiting[i] or 0) + C.AI_APPLY_SECONDS
      if waiting[i] >= C.HAI_AVOID_WAIT_SECONDS then waitedOn = d.carAhead end
    else
      waiting[i] = nil
    end
  else
    waiting[i] = nil
  end

  local slowKmh = calm and C.HAI_START_OBSTACLE_KMH or C.HAI_OBSTACLE_KMH
  local best, bestDist
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj then
      local closing = d.speed - dj.speed
      local obstacle
      if calm then
        obstacle = dj.speed < slowKmh and closing >= C.HAI_OBSTACLE_CLOSING_KMH
      else
        obstacle = j == waitedOn
            or (dj.speed < slowKmh and (closing >= C.HAI_OBSTACLE_CLOSING_KMH
                or (dj.speed < C.HAI_OBSTACLE_STOPPED_KMH and closing > 3))
                and not crawlingInTraffic(j, dj))
            or (dj.trouble and closing > C.HAI_AVOID_TROUBLE_CLOSING_KMH)
      end
      if obstacle then
        local dp = progDelta(d, dj)
        if dp > 0 and dp < 0.1 then
          local dd = dist(d, dj)
          if dd < C.HAI_OBSTACLE_M and (not bestDist or dd < bestDist) and blocksPath(i, d, dj, dd) then
            best, bestDist = j, dd
          end
        end
      end
    end
  end
  if not best then return 0, 0, 0 end
  local od = Field.Get(best)
  -- Follow the cars already going round this wreck (or the wreck's own avoidance, for a queued car).
  local preferred = avoiding[best] and avoiding[best].side or nil
  for _, other in pairs(avoiding) do
    if other.obstacle == best then preferred = other.side; break end
  end
  local side, meters = avoidPlan(d, od, preferred)
  -- Not into a car alongside: stay in line (HazardCap slows the car) and look again next tick.
  if carAlongside(i, d, side) then return 0, 0, 0 end
  avoiding[i] = { obstacle = best, side = side }
  waiting[i] = nil
  U.Log(sFormat("HAI: car %d avoids car %d (%.0f km/h%s, %.0f m ahead, own %.0f km/h), side %d, %.1f m",
      i, best, od.speed, od.trouble and ", in trouble" or "", bestDist, d.speed, side, meters))
  return side, C.HAI_AVOID_CAUTION, meters
end

-- ---------------------------------------------------------------------------------------------
-- Practice / qualifying yield. Returns side (0 = none) and a level offset.
function M.Yield(i, car, d, dt)
  local y = yielding[i]
  if y then
    y.age = y.age + dt
    local fd = Field.Get(y.follower)
    if fd and y.age < C.HAI_YIELD_MAX_SECONDS then
      local dp = progDelta(d, fd)
      if dp < 0 and dist(d, fd) < C.HAI_YIELD_GAP_M + 20 then return y.side, -C.HAI_YIELD_LEVEL end
      if dp >= 0 and dist(d, fd) < 15 then return y.side, -C.HAI_YIELD_LEVEL end   -- alongside / just by
    end
    yielding[i] = nil
    return 0, 0
  end
  if d.turnDist < 50 and abs(d.turnAngle) > 30 then return 0, 0 end   -- not in the braking zone
  for j = 0, S.driverCount - 1 do
    local fj = j ~= i and Field.Get(j)
    if fj then
      local dp = progDelta(d, fj)
      if dp < 0 and dp > -0.1 and fj.speed > d.speed + C.HAI_YIELD_CLOSING_KMH
          and dist(d, fj) < C.HAI_YIELD_GAP_M then
        local side = fj.lat >= d.lat and -1 or 1
        if abs(d.lat) > 0.6 then side = d.lat > 0 and 1 or -1 end   -- already near an edge: stay there
        yielding[i] = { follower = j, side = side, age = 0.0 }
        U.Log(sFormat("HAI: car %d lets faster car %d by (closing %.0f km/h), side %d", i, j, fj.speed - d.speed, side))
        return side, -C.HAI_YIELD_LEVEL
      end
    end
  end
  return 0, 0
end

-- ---------------------------------------------------------------------------------------------
-- Defending. Returns side (0 = none) and the current offset size to hold.
-- playerOnly: only the player's moves are covered (the player reacts to a covering move; the AI
-- behind does not, which is why AI-vs-AI defending is off by default).
function M.Defend(i, car, d, dt, finalLaps, playerOnly)
  if not C.HAI_DEFEND_ENABLED then
    if not C.HAI_DEFEND_PLAYER then return 0, 0 end
    playerOnly = true
  end
  local df = defending[i]
  if df then
    df.age = df.age + dt
    local ad = Field.Get(df.attacker)
    if ad and df.age < C.HAI_DEFEND_MAX_SECONDS and (car.brake or 0) < 0.3 then
      local dp, dd = progDelta(d, ad), dist(d, ad)
      if dp < 0 and dd < C.HAI_DEFEND_GAP_M + 8 then
        -- Alongside: hold where we are, never squeeze across.
        local meters = dd < 7 and abs(Lateral.Offset(i)) or C.HAI_DEFEND_OFFSET_M
        return df.side, meters
      end
    end
    defending[i] = nil
    return 0, 0
  end
  if (car.brake or 0) > 0.2 then return 0, 0 end
  if d.turnDist < C.HAI_DEFEND_TURN_M and abs(d.turnAngle) > 20 then return 0, 0 end
  local myRank = classRank(i)
  local myLaps = lapsOf(i, d)
  local lap = (car.lapCount or 0)
  for j = 0, playerOnly and 0 or S.driverCount - 1 do
    local aj = j ~= i and j ~= S.safetyCarIndex and Field.Get(j)
    if aj then
      local dp = progDelta(d, aj)
      local gap = j == 0 and C.HAI_DEFEND_PLAYER_GAP_M or C.HAI_DEFEND_GAP_M
      if dp < 0 and dp > -0.05 and dist(d, aj) < gap then
        local theirRank = classRank(j)
        local fasterClass = myRank and theirRank and theirRank < myRank
        local lapping = lapsOf(j, aj) - myLaps > 0.5
        local pulling = abs(aj.lat - d.lat) > C.HAI_DEFEND_PULL_LAT and aj.speed > d.speed + C.HAI_DEFEND_CLOSING_KMH
        local overlapping = dist(d, aj) < 7
        if pulling and not fasterClass and not lapping and not overlapping then
          covered[i] = covered[i] or {}
          if covered[i][j] ~= lap then
            covered[i][j] = lap
            local chance = Persona.Get(i).defend * (finalLaps and C.HAI_FINAL_DEFEND_MULT or 1)
                * (j == 0 and C.HAI_DEFEND_PLAYER_MULT or 1)
            if random() < chance then
              local side = aj.lat > d.lat and 1 or -1
              defending[i] = { attacker = j, side = side, age = 0.0 }
              U.Log(sFormat("HAI: car %d covers the move of car %d, side %d%s", i, j, side,
                  finalLaps and " (final laps)" or ""))
              return side, C.HAI_DEFEND_OFFSET_M
            end
          end
        end
      end
    end
  end
  return 0, 0
end

function M.IsDefending(i) return defending[i] ~= nil end

-- Racing the player: the player (car 0) of the same or a slower class, on the same lap, within
-- PLAYER_BATTLE_M behind, beside or ahead. AC's AI is timid wheel to wheel with the player (it lifts
-- and gives the corner away), so the car gets PLAYER_AGGRESSION more aggression and, with nobody
-- close in front of it, PLAYER_CAUTION less caution: it brakes as late as it does alone.
-- Flat out: AC's AI never presses the throttle further than its AI level, so a 0.95 car runs every
-- straight on 95% gas and the player drives past it whatever its aggression. With the player within
-- PLAYER_FLAT_M behind / beside / just ahead and no turn within PLAYER_FLAT_TURN_M, the car is flagged
-- flat (tuning.lua runs it at PLAYER_FLAT_LEVEL until the turn comes near).
-- Returns aggression, caution offsets (0, 0 = no battle) and flat.
local flatLogged = {}
function M.PlayerBattle(i, d)
  if S.safetyCarIndex == 0 then return 0, 0, false end
  local pd = Field.Get(0)
  if not pd then return 0, 0, false end
  local dp = progDelta(d, pd)
  local dd = dist(d, pd)
  local myRank, theirRank = classRank(i), classRank(0)
  if dp > 0.05 or dp < -0.05 or dd > max(C.HAI_PLAYER_BATTLE_M, C.HAI_PLAYER_FLAT_M)
      or abs(lapsOf(0, pd) - lapsOf(i, d)) > 0.5                     -- lapping / being lapped
      or (myRank and theirRank and theirRank < myRank) then          -- a faster class: let it by
    flatLogged[i] = nil
    return 0, 0, false
  end
  local straight = d.turnDist > C.HAI_PLAYER_FLAT_TURN_M or abs(d.turnAngle) < 12
  local flat = straight and dd < C.HAI_PLAYER_FLAT_M and (dp < 0 or dd < C.HAI_PLAYER_FLAT_AHEAD_M)
  if flat ~= (flatLogged[i] or false) then
    flatLogged[i] = flat or nil
    if flat then U.Log(sFormat("HAI: car %d flat out on the straight, player %.0f m %s", i, dd, dp < 0 and "behind" or "ahead")) end
  end
  if dd > C.HAI_PLAYER_BATTLE_M then return 0, 0, flat end
  local caution = 0
  local clearAhead = d.carAhead < 0 or d.carAhead == 0 or d.gapAhead > C.HAI_PLAYER_CLEAR_AHEAD_M
  if clearAhead then caution = -C.HAI_PLAYER_CAUTION end
  return C.HAI_PLAYER_AGGRESSION, caution, flat
end

-- Traffic behind car i (any line): `close` = a car within HAI_REAR_CLOSE_M; `lapper` = a faster-class
-- car within HAI_LAPPER_CHECK_M, or any car closing by HAI_REAR_CLOSING_KMH within HAI_LAPPER_CHECK_M.
-- A car with traffic like this must not suddenly slow (lapse, mistake) or pull out of line.
function M.TrafficBehind(i, d)
  local close, lapper = false, false
  local myRank = classRank(i)
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj then
      local dp = progDelta(d, dj)
      if dp < 0 and dp > -0.1 then
        local dd = dist(d, dj)
        if dd < C.HAI_REAR_CLOSE_M then close = true end
        if dd < C.HAI_LAPPER_CHECK_M then
          local theirRank = classRank(j)
          if (myRank and theirRank and theirRank < myRank) or dj.speed > d.speed + C.HAI_REAR_CLOSING_KMH then
            lapper = true
          end
        end
      end
    end
  end
  return close, lapper
end
function M.IsYielding(i) return yielding[i] ~= nil end

-- ---------------------------------------------------------------------------------------------
-- Slipstream, dirty air, final laps, front radar. Returns a table of offsets:
-- { caution, aggression, level, throttle (limit, nil = none) }.
function M.Mods(i, car, d, dt, ctx)
  local m = { caution = 0, aggression = 0, level = 0 }
  local ahead = d.carAhead >= 0 and Field.Get(d.carAhead)

  if ahead then
    local straight = d.turnDist > C.HAI_TOW_STRAIGHT_M or abs(d.turnAngle) < 10
    -- Slipstream (race only).
    if ctx.race and d.gapAhead > C.HAI_TOW_MIN_M and d.gapAhead < C.HAI_TOW_MAX_M
        and d.speed > C.HAI_TOW_KMH and straight then
      tow[i] = (tow[i] or 0) + dt
      if tow[i] >= C.HAI_TOW_SECONDS then m.caution = m.caution - C.HAI_TOW_CAUTION end
    else
      tow[i] = nil
    end
    -- Dirty air.
    if d.gapAhead < C.HAI_DIRTY_GAP_M and d.turnDist < C.HAI_DIRTY_TURN_M and abs(d.turnAngle) > C.HAI_DIRTY_TURN_DEG then
      m.level = m.level - C.HAI_DIRTY_LEVEL
      m.caution = m.caution + C.HAI_DIRTY_CAUTION
    end
    -- Following into a braking zone: with less than BRAKE_GAP_S to the car ahead there is no time to
    -- react when it brakes (Monza, first chicane: car 3 went into car 2 from behind, both out).
    local v = d.speed / 3.6
    if ctx.race and abs(d.turnAngle) > 25 and d.speed > C.HAI_BRAKE_GAP_MIN_KMH
        and d.turnDist < v * v / (2 * C.HAI_EXIT_BRAKE_DECEL) and d.gapAhead < v * C.HAI_BRAKE_GAP_S then
      m.caution = m.caution + C.HAI_BRAKE_GAP_CAUTION * (1 - d.gapAhead / (v * C.HAI_BRAKE_GAP_S))
    end
    -- Front radar, attacking or not: the car ahead is on this car's own line, so a pass that has not
    -- got out of line yet would otherwise go straight into its back.
    if d.gapAhead < C.HAI_RADAR_RANGE_M then
      local closing = (d.speed - ahead.speed) / 3.6
      if closing > 1.0 then
        local ttc = max(d.gapAhead - 5.0, 0.0) / closing
        if ttc < C.HAI_RADAR_WARN_TTC then
          m.caution = m.caution + C.HAI_RADAR_CAUTION * (1 - ttc / C.HAI_RADAR_WARN_TTC)
        end
        if ttc < C.HAI_RADAR_LIFT_TTC and closing * 3.6 >= C.HAI_RADAR_LIFT_CLOSING_KMH then
          m.throttle = C.HAI_RADAR_LIFT_THROTTLE
        end
      end
    end
  else
    tow[i] = nil
  end

  -- Final laps: a class rival close ahead or behind.
  if ctx.finalLaps then
    local myRank = classRank(i)
    for _, j in ipairs({ d.carAhead, d.carBehind }) do
      local dj = j >= 0 and Field.Get(j)
      if dj and classRank(j) == myRank and dist(d, dj) < C.HAI_FINAL_RANGE_M
          and abs(lapsOf(j, dj) - lapsOf(i, d)) < 0.5 then
        m.aggression = m.aggression + C.HAI_FINAL_AGGRESSION
        break
      end
    end
  end
  return m
end

-- ---------------------------------------------------------------------------------------------
-- Crash ahead. The game's AI does not see a car stopped round a blind corner until it is on it, and
-- the yellow flag is not armed on the opening lap: the whole pack runs into the first crash. A car
-- under HAZARD_KMH within HAZARD_M ahead gives the car behind a top speed it can brake from at
-- HAZARD_DECEL down to HAZARD_PASS_KMH by the time it gets there. Returns the cap (km/h) or nil.
function M.HazardCap(i, d)
  if d.speed < C.HAI_HAZARD_PASS_KMH then hazardSeen[i] = nil; return nil end
  local best, bestDist
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    local hazard = dj and (dj.speed < C.HAI_HAZARD_KMH or dj.trouble)
    -- Only a car on this car's own line counts (a crash in the gravel or across the track is the
    -- game's local yellow, not ours: the AI races on past it). Lat is -1..1 across the track.
    if hazard and d.speed - dj.speed >= C.HAI_HAZARD_CLOSING_KMH
        and abs((dj.lat or 0) - (d.lat or 0)) < C.HAI_HAZARD_LAT then
      local dp = progDelta(d, dj)
      if dp > 0 and dp < 0.1 then
        local dd = dist(d, dj)
        if dd < C.HAI_HAZARD_M and (not bestDist or dd < bestDist) then best, bestDist = j, dd end
      end
    end
  end
  if not best then hazardSeen[i] = nil; return nil end
  local vMin = C.HAI_HAZARD_PASS_KMH / 3.6
  local cap = sqrt(vMin * vMin + 2 * C.HAI_HAZARD_DECEL * max(0, bestDist - 10)) * 3.6
  if hazardSeen[i] ~= best then
    hazardSeen[i] = best
    local bd = Field.Get(best)
    U.Log(sFormat("HAI: car %d slows for %s car %d (%.0f km/h, %.0f m ahead): top speed %.0f km/h",
        i, bd.trouble and "crashing" or "stopped", best, bd.speed, bestDist, cap))
  end
  return cap
end

-- ---------------------------------------------------------------------------------------------
-- Safe following: never close on the car ahead on the same line faster than the car can take the
-- difference off before it gets there. With the car ahead at vA and the gap g, the top speed is
-- vA + sqrt(2 * FOLLOW_DECEL * (g - FOLLOW_MARGIN_M)). It only bites while closing hard (a queue
-- behind a car slowing for a wreck, a hypercar arriving on a GT3 in its braking zone): the game's AI
-- and the radar lift came too late for those (car 15 hit car 13 at 212 vs 78 km/h, both on the same
-- avoidance line). Returns the cap (km/h) or nil.
function M.FollowCap(i, d)
  if not C.HAI_FOLLOW_ENABLED or d.carAhead < 0 or d.gapAhead > C.HAI_FOLLOW_RANGE_M then return nil end
  local ad = Field.Get(d.carAhead)
  if not ad then return nil end
  local closing = d.speed - ad.speed
  if closing < C.HAI_FOLLOW_MIN_CLOSING_KMH then return nil end
  local vA = ad.speed / 3.6
  local room = max(0, d.gapAhead - C.HAI_FOLLOW_MARGIN_M)
  local cap = (vA + sqrt(2 * C.HAI_FOLLOW_DECEL * room)) * 3.6
  if cap >= d.speed + 5 then return nil end   -- not binding
  return max(cap, ad.speed)
end

-- keepWaiting: the time spent stopped behind a wreck goes on counting (Avoid).
function M.Release(i, keepWaiting)
  avoiding[i], yielding[i], defending[i], tow[i], hazardSeen[i] = nil, nil, nil, nil, nil
  if not keepWaiting then waiting[i] = nil end
end

function M.Reset()
  avoiding, yielding, defending, covered, tow, hazardSeen, waiting = {}, {}, {}, {}, {}, {}, {}
  flatLogged = {}
end

return M

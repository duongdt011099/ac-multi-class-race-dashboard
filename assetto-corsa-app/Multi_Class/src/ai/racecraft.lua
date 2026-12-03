-- Racecraft for the enhanced AI (on top of ai/passing.lua):
--   Avoid()   a stopped or very slow car ahead is gone round on the free side, with extra caution
--   Yield()   practice / qualifying: a car with a faster car closing behind moves aside and lifts
--   Defend()  race: an attacker pulling out of line behind is covered once per attacker per lap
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
-- Obstacle avoidance. Returns side (0 = none) and extra caution.
function M.Avoid(i, car, d, calm)
  if d.speed < 60 then avoiding[i] = nil; return 0, 0 end
  local slowKmh = calm and C.HAI_START_OBSTACLE_KMH or C.HAI_OBSTACLE_KMH
  local a = avoiding[i]
  if a then
    local od = Field.Get(a.obstacle)
    if od and od.speed < C.HAI_OBSTACLE_KMH + 15 then
      local dp = progDelta(d, od)
      if dp > -0.0005 and dist(d, od) < C.HAI_OBSTACLE_M then return a.side, C.HAI_AVOID_CAUTION end
    end
    avoiding[i] = nil
    return 0, 0
  end
  local best, bestDist
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    if dj and dj.speed < slowKmh and d.speed - dj.speed >= C.HAI_OBSTACLE_CLOSING_KMH then
      local dp = progDelta(d, dj)
      if dp > 0 and dp < 0.1 and abs(dj.lat - d.lat) < C.HAI_OBSTACLE_LAT then
        local dd = dist(d, dj)
        if dd < C.HAI_OBSTACLE_M and (not bestDist or dd < bestDist) then best, bestDist = j, dd end
      end
    end
  end
  if not best then return 0, 0 end
  local od = Field.Get(best)
  local side
  if od.lat > 0.55 then side = -1
  elseif od.lat < -0.55 then side = 1
  else side = od.lat >= d.lat and -1 or 1 end
  avoiding[i] = { obstacle = best, side = side }
  U.Log(sFormat("HAI: car %d avoids car %d (%.0f km/h, %.0f m ahead), side %d", i, best, od.speed, bestDist, side))
  return side, C.HAI_AVOID_CAUTION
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
function M.Defend(i, car, d, dt, finalLaps)
  if not C.HAI_DEFEND_ENABLED then return 0, 0 end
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
  for j = 0, S.driverCount - 1 do
    local aj = j ~= i and Field.Get(j)
    if aj then
      local dp = progDelta(d, aj)
      if dp < 0 and dp > -0.05 and dist(d, aj) < C.HAI_DEFEND_GAP_M then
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
    if hazard and d.speed - dj.speed >= C.HAI_HAZARD_CLOSING_KMH then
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

function M.Release(i)
  avoiding[i], yielding[i], defending[i], tow[i], hazardSeen[i] = nil, nil, nil, nil, nil
end

function M.Reset()
  avoiding, yielding, defending, covered, tow, hazardSeen = {}, {}, {}, {}, {}, {}
end

return M

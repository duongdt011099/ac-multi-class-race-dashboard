-- Off the racing line (enhanced AI). The game's AI drives its own line's speeds and steers straight
-- back to it, wherever it happens to be. Two rules on top:
--   Corner()  a car beside its line going into a turn (a pass, a car it had to go round, a wide exit)
--             slows earlier: the turn is tighter on the inside. Monza, Ascari: a car 3 m to the inside
--             braked as on the line, ran wide and took the player with it.
--   Rejoin()  a car that ran off the track stays on its side of it, clear of the racing line, until
--             the cars coming up have gone by (REJOIN_MAX_SECONDS at most).
-- Distances are measured in the world, not from ac.worldCoordinateToTrack's lateral position: in a
-- chicane that one is several times too large.
-- Sides are -1 (left) / +1 (right), as in Field.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Field = require("src/ai/field")

local sFormat = string.format
local abs, min, max, sqrt, floor = math.abs, math.min, math.max, math.sqrt, math.floor
local getCar = ac.getCar

local M = {}

local clock = 0.0
local speeds = {}     -- [car model][bin] = speed (km/h) that model's AI drives there on its own line
local rejoin = {}     -- [i] = { side, held (seconds), at (clock of the last call), waiting, done }
local slowing = {}    -- [i] = true while the corner slowdown of car i has been logged

local function trackLength()
  local len = ac.getSim().trackLengthM
  return type(len) == "number" and len > 100 and len or nil
end

-- Metres from the racing line (> 0 = right of it) and the metres from the line to the left / right
-- track edge there. nil without track data.
local function measure(d)
  local len = trackLength()
  if not (len and ac.worldCoordinateToTrackProgress and ac.trackProgressToWorldCoordinate) then return nil end
  local ok, off, left, right = pcall(function()
    local p = ac.worldCoordinateToTrackProgress(vec3(d.px, d.py, d.pz))
    if type(p) ~= "number" or p < 0 then return nil end
    local a = ac.trackProgressToWorldCoordinate((p - 3 / len) % 1.0)
    local ax, az = a.x, a.z
    local b = ac.trackProgressToWorldCoordinate((p + 3 / len) % 1.0)
    local tx, tz = b.x - ax, b.z - az
    local l = sqrt(tx * tx + tz * tz)
    if l < 0.5 then return nil end
    local s = ac.getTrackAISplineSides and ac.getTrackAISplineSides(p % 1.0)
    return (tx * (d.pz - az) - tz * (d.px - ax)) / l, s and s.x, s and s.y
  end)
  if ok and type(off) == "number" and off == off then return off, left, right end
  return nil
end
M.Measure = measure

-- ---------------------------------------------------------------------------------------------
-- Corner speeds
local function binOf(prog, len) return floor((prog % 1.0) * len / C.OFFLINE_BIN_M) end

local function speedAt(t, b, bins)
  return t[b % bins] or t[(b + 1) % bins] or t[(b - 1) % bins]
end

-- Car i drives its normal speed on its own line with nobody close ahead: remember it.
local function learn(i, d, off, len)
  if abs(off) > C.OFFLINE_LEARN_OFF_M or d.gapAhead < C.OFFLINE_LEARN_GAP_M or d.trouble then return end
  local id = ac.getCarID(i)
  if not id then return end
  local t = speeds[id]
  if not t then t = {}; speeds[id] = t end
  local b = binOf(d.prog, len)
  t[b] = t[b] and t[b] + (d.speed - t[b]) * 0.5 or d.speed
end

-- Returns strength 0..1 (how much slower car i should take the turn coming up) and the top speed for
-- where it is now (nil = none, or this model's normal speeds are not known yet).
-- normal: nothing else is slowing the car, so its speed may be learned from.
function M.Corner(i, d, normal)
  if rejoin[i] and rejoin[i].waiting then slowing[i] = nil; return 0 end
  local len = trackLength()
  local v = d.speed / 3.6
  local turning = abs(d.turnAngle) >= C.OFFLINE_TURN_DEG
      and d.turnDist < max(C.OFFLINE_TURN_MIN_M, v * v / (2 * C.OFFLINE_DECEL))
  if not len or not (turning or normal) then slowing[i] = nil; return 0 end
  local off = measure(d)
  if not off then return 0 end
  if normal then learn(i, d, off, len) end
  if not turning or d.speed < C.OFFLINE_MIN_KMH then slowing[i] = nil; return 0 end

  local k = max(0, min(1, (abs(off) - C.OFFLINE_FROM_M) / (C.OFFLINE_FULL_M - C.OFFLINE_FROM_M)))
  if off * d.turnAngle < 0 then k = k * C.OFFLINE_OUTSIDE end   -- outside: wider, but dirty and longer
  if k <= 0.05 then slowing[i] = nil; return 0 end

  -- Braking as hard as on the line but to a slower corner: the whole braking zone moves back.
  local cap
  local t = speeds[ac.getCarID(i) or ""]
  if t then
    local bins = max(1, floor(len / C.OFFLINE_BIN_M))
    local b0 = binOf(d.prog, len)
    local here, slowest = speedAt(t, b0, bins), nil
    for b = b0, b0 + floor((min(d.turnDist, 400) + C.OFFLINE_CORNER_M) / C.OFFLINE_BIN_M) do
      local s = speedAt(t, b, bins)
      if s and (not slowest or s < slowest) then slowest = s end
    end
    if here and slowest then
      local f = 1 - C.OFFLINE_SLOWER * k
      cap = sqrt(max(0, here * here - slowest * slowest * (1 - f * f)))
    end
  end
  if not slowing[i] and k > 0.4 then
    slowing[i] = true
    U.Log(sFormat("HAI: car %d is %.1f m off its line (%s) with a turn in %.0f m (%.0f deg): brakes earlier, %.0f km/h%s",
        i, abs(off), off * d.turnAngle >= 0 and "inside" or "outside", d.turnDist, d.turnAngle, d.speed,
        cap and sFormat(", top speed %.0f", cap) or ""))
  end
  return k, cap
end

-- ---------------------------------------------------------------------------------------------
-- Coming back onto the track

-- The car on the track that car i would get in the way of: beside it, or close behind and arriving
-- within REJOIN_TTC_S. nil = the road is clear.
local function comingUp(i, d)
  local best, bestDist
  for j = 0, S.driverCount - 1 do
    local dj = j ~= i and Field.Get(j)
    local cj = dj and getCar(j)
    if cj and dj.speed > C.REJOIN_THREAT_KMH and (cj.wheelsOutside or 0) < 3 then
      local dp = dj.prog - d.prog
      if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
      if abs(dp) < 0.1 then
        local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
        local dist = sqrt(dx * dx + dy * dy + dz * dz)
        local closing = (dj.speed - d.speed) / 3.6
        local threat = dist < C.REJOIN_BESIDE_M
            or (dp < 0 and (dist < dj.speed / 3.6 * C.REJOIN_GAP_S
                or (closing > 0 and dist / closing < C.REJOIN_TTC_S)))
        if threat and (not best or dist < bestDist) then best, bestDist = j, dist end
      end
    end
  end
  return best, bestDist
end

-- Returns side (0 = nothing to do), offset (m) and top speed (km/h) while car i has to wait.
function M.Rejoin(i, car, d)
  local st = rejoin[i]
  local outside = (car.wheelsOutside or 0) >= C.REJOIN_WHEELS
  if not st then
    if not outside or d.speed < C.REJOIN_MIN_KMH then return 0 end
    local off, left, right = measure(d)
    if not off or abs(off) < C.REJOIN_MIN_OFF_M then return 0 end
    local e = off > 0 and right or left
    if e and abs(off) < e + C.REJOIN_BEYOND_M then return 0 end
    st = { side = off > 0 and 1 or -1, held = 0.0, at = clock }
    rejoin[i] = st
  end
  if st.done then
    if not outside then rejoin[i] = nil end   -- back on the track: ready for the next time
    return 0
  end
  local off, left, right = measure(d)
  -- Already on the line, or across it: holding it to its old side would send it over the track again.
  if not off or off * st.side < C.REJOIN_CROSSED_M then rejoin[i] = nil; return 0 end
  local j, dist = comingUp(i, d)
  if st.waiting then st.held = st.held + (clock - st.at) end
  st.at = clock
  local waited = st.held
  if not j or waited > C.REJOIN_MAX_SECONDS then
    if st.waiting then
      U.Log(sFormat("HAI: car %d rejoins after %.1f s (%s)", i, waited, j and "waited long enough" or "road clear"))
    end
    -- Road clear: it steers back, but goes on looking until it is on the track again.
    st.waiting = false
    if j then st.done = true elseif not outside then rejoin[i] = nil end
    return 0
  end
  st.waiting = true
  local edge = (st.side > 0 and right or left) or C.REJOIN_OFFSET_M
  local meters = max(C.REJOIN_OFFSET_M, min(edge - C.REJOIN_EDGE_MARGIN_M, C.REJOIN_OFFSET_MAX_M))
  local cap = max(C.REJOIN_KMH, Field.Get(j).speed - C.REJOIN_SLOWER_KMH)
  if not st.logged then
    st.logged = true
    U.Log(sFormat("HAI: car %d ran off the track (side %d, %.0f km/h) and waits for car %d, %.0f m away: keeps %.1f m off the line, top speed %.0f km/h",
        i, st.side, d.speed, j, dist, meters, cap))
  end
  return st.side, meters, cap
end

function M.Tick(dt) clock = clock + dt end

function M.Reset()
  clock = 0.0
  speeds, rejoin, slowing = {}, {}, {}
end

return M

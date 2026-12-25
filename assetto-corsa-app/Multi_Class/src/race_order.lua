-- Live race order. AC's car.racePosition ranks a car by its lap count and spline position, which
-- goes wrong around the pits:
--   * a car in the pits is ranked by where its pit box lies on the lap;
--   * a car teleported to the pits (a crash, the stuck-AI recovery, the pause menu) skips the rest
--     of the lap it was on. When the pit box is before the start/finish line and the pit exit after
--     it, the car crosses the line in the pit lane and AC credits it with a lap it never drove, so
--     a lapped car rejoins on the leader's lap, ahead of him.
-- This module ranks the field by race progress (laps + spline) with these corrections:
--   * a teleport (more progress in one frame than a car can drive) is taken back out: the car keeps
--     the progress it had and goes on from there, so the lap it is credited for crossing the line in
--     the pit lane is not counted;
--   * a car in the pit lane is held at the progress it had when it entered it;
--   * the moment around the start/finish line, where AC's lap count and spline position are briefly
--     out of step (a one-lap jump either way), is smoothed out.
-- It ranks the formation lap too: racePosition is wrong while the app hides cars (car_visibility.lua).
local S = require("src/state")
local U = require("src/util")
local Visibility = require("src/car_visibility")

local M = {}

local getCar = ac.getCar
local sFormat = string.format

-- More progress than a car can cover in one frame: the car was teleported.
local TELEPORT_JUMP = 0.03

local sessionIndex = nil
local cars = {}     -- car index -> { lc, last, prev, frozen, offset }
local ranks = {}    -- car index -> 1-based race position
local progress = {} -- car index -> corrected progress
local active = false       -- the race is live (green flag given)
local phase = nil          -- "formation", "live" or nil (not ranking)
local lastRanks = {}       -- the last ranking of this session, kept after it stopped being updated
local lastPlayerRank = nil

function M.Reset()
  sessionIndex, cars, ranks, progress, active, lastPlayerRank = nil, {}, {}, {}, false, nil
  phase, lastRanks = nil, {}
end

local function inPits(car)
  return car.isInPitlane == true or car.isInPit == true
end

local function progressOf(i, car)
  local lc, sp = car.lapCount or 0, car.splinePosition or 0
  local t = cars[i]
  -- At the line AC raises the lap count a frame before the spline wraps (lap 1, spline 1.000): that
  -- frame is a whole lap too far on. Read it as the line itself. On first sight (tracking starts at
  -- the green, with the rolling start's cars crossing) the same frame would credit the car a lap
  -- (Monza GT3: the class leader ranked behind P2).
  if sp > 0.999 and lc >= 1 and (not t or lc > t.lc) then sp = 0.0 end
  local raw = lc + sp
  -- First sight of the car, or its lap count went backwards (session restarted): start over.
  if not t or lc < t.lc - 1 then
    -- On lap 0 just short of the line (the grid / the rolling start, tracking starts at the green):
    -- the car has not crossed the start line yet. Its first crossing does not add a lap (AC's lap
    -- count stays 0), so it is counted from -1 until then; otherwise the fold below would credit it
    -- with a lap, putting it a lap ahead of the cars that crossed before tracking began.
    local preLine = lc == 0 and sp > 0.9
    t = { lc = lc, last = raw, prev = raw, frozen = nil, offset = 0, preLine = preLine }
    if preLine then t.last, t.prev = raw - 1, raw - 1 end
    cars[i] = t
  end
  if t.preLine then
    if lc == 0 and sp > 0.5 then
      raw = raw - 1
    else
      t.preLine = false
      U.Log(sFormat("ORDER: car %d crossed the start line (lap %d, spline %.3f)", i, lc, sp))
      if lc >= 1 then
        -- AC counted this crossing as a lap (a rolling start: it ends the formation lap), like it
        -- did for the cars that crossed before tracking began: carry on from lc + sp, the same scale
        -- as theirs, instead of one lap behind (or a jump read as a teleport).
        t.last, t.prev = raw, raw + t.offset
      end
    end
  end
  t.lc = lc
  -- Lap count and spline position change on different frames at the line: fold the one-lap
  -- jump back so the progress stays continuous.
  local d = raw - t.last
  if d > 0.9 and d < 1.1 then raw = raw - 1
  elseif d < -0.9 and d > -1.1 then raw = raw + 1 end
  t.last = raw

  local adj = raw + t.offset
  if math.abs(adj - t.prev) > TELEPORT_JUMP then
    -- Teleported: keep the progress it had, whatever the teleport gained or lost.
    t.offset = t.offset + (t.prev - adj)
    U.Log(sFormat("ORDER: car %d teleported (lap %d, spline %.3f, raw %.3f); kept at %.3f, offset %.3f",
        i, lc, sp, raw, t.prev, t.offset))
    adj = t.prev
  end
  t.prev = adj

  if inPits(car) then
    if t.frozen == nil then
      t.frozen = adj
      U.Log(sFormat("ORDER: car %d in the pits, held at %.3f (lap %d, spline %.3f)", i, adj, lc, sp))
    end
    return math.min(adj, t.frozen)
  end
  if t.frozen ~= nil then
    U.Log(sFormat("ORDER: car %d back on track at %.3f (lap %d, spline %.3f)", i, adj, lc, sp))
    t.frozen = nil
  end
  return adj
end

local function logPlayerRankChange(list)
  local r = ranks[0]
  if r == nil or r == lastPlayerRank then return end
  local parts = {}
  for k = math.max(1, r - 1), math.min(#list, r + 1) do
    local c = list[k]
    local car = getCar(c.idx)
    parts[#parts + 1] = sFormat("P%d car %d prog=%.3f lap=%d sp=%.3f pit=%s off=%.3f", k, c.idx, c.prog,
        car and car.lapCount or -1, car and car.splinePosition or -1, tostring(car and inPits(car)),
        cars[c.idx] and cars[c.idx].offset or 0)
  end
  U.Log(sFormat("ORDER: player P%s -> P%d | %s", tostring(lastPlayerRank), r, table.concat(parts, " | ")))
  lastPlayerRank = r
end

-- Called every live frame. live: the race is under way (green flag given, formation over);
-- formation: the field is on its formation lap. Before both, the starting grid is the order.
function M.Update(sim, live, formation)
  if sessionIndex ~= sim.currentSessionIndex then
    M.Reset()
    sessionIndex = sim.currentSessionIndex
  end
  local newPhase = (live and "live") or (formation and "formation") or nil
  -- Start tracking afresh at the start of the formation lap (the grid set-up moves cars around before
  -- it) and at the green flag.
  if newPhase ~= phase then cars = {} end
  phase = newPhase
  local list = {}
  for i = 0, (S.driverCount or 0) - 1 do
    local ok, car = pcall(getCar, i)
    if ok and car then
      local okP, p = pcall(progressOf, i, car)
      if okP then list[#list + 1] = { idx = i, prog = p } end
    end
  end
  active = phase == "live"
  if not phase then
    ranks, progress, lastPlayerRank = {}, {}, nil
    return
  end
  table.sort(list, function(a, b)
    if a.prog ~= b.prog then return a.prog > b.prog end
    return a.idx < b.idx
  end)
  local r, p = {}, {}
  for rank, c in ipairs(list) do r[c.idx] = rank; p[c.idx] = c.prog end
  ranks, progress, lastRanks = r, p, r
  pcall(logPlayerRankChange, list)
end

-- Race position of car idx: this module's order on the formation lap and in the live race, AC's
-- racePosition otherwise (or the last known order while hidden cars make that one wrong). nil when neither is known.
function M.Position(idx, car)
  if ranks[idx] then return ranks[idx] end
  -- Waiting on the starting grid: the recorded grid slots are the order.
  if S.rollingStartState == "staged" and S.rollingStartGridPositions[idx] then
    return S.rollingStartGridPositions[idx]
  end
  if lastRanks[idx] and Visibility.UpsetsRanking() then return lastRanks[idx] end
  if not car then
    local ok, c = pcall(getCar, idx)
    if not ok or not c then return nil end
    car = c
  end
  local p = car.racePosition
  if type(p) == "number" and p > 0 then return p end
  return nil
end

-- Corrected race progress (laps + spline) of car idx while the race is live, else nil.
function M.Progress(idx)
  if active then return progress[idx] end
  return nil
end

return M

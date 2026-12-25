-- Blue flag: the panels ahead of any car about to be lapped, for every car on track (the human car
-- lapping or being lapped, and AI cars lapping each other).
--   - blue: the next panels ahead of the lapped car while a faster car is still behind it, far enough
--     out for its driver to see them coming;
--   - green: those panels for a few seconds once the faster car has passed the lapped car.
-- Decides only when and where; flag_lights.lua weighs it against the other flags and
-- panel_painter.lua draws it.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Laps = require("src/race_control/car_laps")
local Panels = require("src/race_control/panels")
local Visibility = require("src/car_visibility")

local sFormat = string.format
local getCar = ac.getCar

local M = {}

local blueUntil = {}      -- panel -> clock until which it stays blue
local greenUntil = {}     -- panel -> clock until which it shows green (the faster car has passed)
local lastPairs = ""      -- "lapper>lapped" pairs of the last scan (for the log only)
local lappedSince = {}    -- lapped car index -> clock it was first seen being lapped (unbroken)
local pairInfo = {}       -- "lapper>lapped" -> { lapper, lapped, panels, lastSeen } of lit lappings

-- Every car about to be lapped, with the nearest car lapping it: the lapper is physically behind
-- within C.BLUE_LOOKAHEAD_M and at least C.BLUE_LAPPED_MIN_LAPS ahead in race distance. Covers the
-- human car on either side and AI cars lapping each other. When AC itself shows the player the blue
-- flag (sim.raceFlagType), the car that caused it counts too.
-- Around the start/finish line AC's lap count and spline position are briefly out of step, which
-- puts a car a whole lap up or down for a moment; a car is left out until its lap count has been
-- steady for C.BLUE_LINE_SETTLE_SECONDS.
-- Returns { { lapped, lapper, gap (m), pLapper, pLapped }, ... }.
local function findLappingPairs(sim, trackLength, inReplay)
  local cars = {}
  for i = 0, S.driverCount - 1 do
    if i ~= S.safetyCarIndex and not (i == 0 and S.playerRetired == true and not inReplay) then
      local car = getCar(i)
      local p = car and Laps.Progress(car)
      if p and car.isRetired ~= true and Visibility.IsActive(i, car) and not Laps.InPit(car, p) then
        local laps = car.lapCount or 0
        local nearLine = p < C.BLUE_LINE_MARGIN or p > 1.0 - C.BLUE_LINE_MARGIN
        if Laps.IsSettled(i) and not nearLine then
          cars[#cars + 1] = { i = i, p = p, d = laps + p - (Laps.IsPreStart(i) and 1 or 0) }
        end
      end
    end
  end
  local pairs_ = {}
  for _, a in ipairs(cars) do
    local best, bestGap = nil, nil
    local player, playerGap = nil, nil   -- the human car, when it is lapping `a` too (not the nearest)
    for _, b in ipairs(cars) do
      if b ~= a then
        local gap = ((a.p - b.p) % 1.0) * trackLength
        if gap > 1.0 and gap <= C.BLUE_LOOKAHEAD_M and b.d - a.d >= C.BLUE_LAPPED_MIN_LAPS then
          if not bestGap or gap < bestGap then best, bestGap = b, gap end
          if b.i == 0 then player, playerGap = b, gap end
        end
      end
    end
    if best then
      pairs_[#pairs_ + 1] = { lapped = a.i, lapper = best.i, gap = bestGap, pLapper = best.p, pLapped = a.p }
      -- An AI car between the human car and the lapped car: the human car laps it as well, so its
      -- panels (wide groups of boards allowed) get blue too.
      if player and player ~= best then
        pairs_[#pairs_ + 1] = { lapped = a.i, lapper = 0, gap = playerGap, pLapper = player.p, pLapped = a.p }
      end
    elseif a.i == 0 and sim.raceFlagType == ac.FlagType.FasterCar then
      local cause = tonumber(sim.raceFlagCause) or -1
      local car = cause > 0 and getCar(cause) or nil
      local pc = car and Laps.Progress(car)
      if pc then
        pairs_[#pairs_ + 1] = { lapped = 0, lapper = cause, gap = ((a.p - pc) % 1.0) * trackLength, pLapper = pc, pLapped = a.p }
      end
    end
  end
  return pairs_
end

-- The nearest panels ahead of the lapped car (at lap progress p0), from C.BLUE_MIN_AHEAD_M up to
-- C.BLUE_AHEAD_OF_LAPPED_M ahead: the ones its driver is about to see, not the ones it is already
-- passing or has passed. Groups of boards wider than C.BLUE_WIDE_GROUP_M (Le Mans merges boards over a
-- kilometre into one mesh) light only for a lapping that involves the human car (allowWide):
-- lighting them for AI cars would put blue all over the track.
-- Returns the list of panels lit.
local function markBluePanels(p0, clock, trackLength, allowWide)
  local toM = C.BLUE_AHEAD_OF_LAPPED_M
  local candidates = {}
  for _, panel in ipairs(Panels.List()) do
    local ahead
    if panel.group and not allowWide and (panel.size or 0) > C.BLUE_WIDE_GROUP_M then
      ahead = nil
    elseif panel.group then
      ahead = Panels.GroupAhead(panel, p0, C.BLUE_MIN_AHEAD_M, toM, trackLength)
    else
      ahead = ((panel.p - p0) % 1.0) * trackLength
      if ahead < C.BLUE_MIN_AHEAD_M or ahead > toM then ahead = nil end
    end
    if ahead then
      candidates[#candidates + 1] = { panel = panel, ahead = ahead }
    end
  end
  table.sort(candidates, function(a, b) return a.ahead < b.ahead end)
  local lit = {}
  for n = 1, math.min(#candidates, C.BLUE_MAX_PANELS) do
    local panel = candidates[n].panel
    blueUntil[panel] = clock + C.BLUE_HOLD_SECONDS
    greenUntil[panel] = nil
    lit[#lit + 1] = panel
  end
  return lit
end

-- True when the lapping car is now just ahead of the car it was lapping: the pass is done.
local function hasPassed(info, trackLength)
  local lapper, lapped = getCar(info.lapper), getCar(info.lapped)
  local pLapper, pLapped = lapper and Laps.Progress(lapper), lapped and Laps.Progress(lapped)
  if not pLapper or not pLapped then return false end
  local ahead = ((pLapper - pLapped) % 1.0) * trackLength
  return ahead > 0 and ahead <= C.BLUE_PASSED_MAX_M
end

-- suspended: no car is being lapped as far as the lights go (full course yellow, session over).
-- Returns true when the first lapping has just lit some panels.
function M.Update(sim, clock, trackLength, inReplay, suspended)
  local started = false
  local found = suspended and {} or findLappingPairs(sim, trackLength, inReplay)
  local parts, lit, seen, beingLapped = {}, 0, {}, {}
  for _, pair in ipairs(found) do
    seen[sFormat("%d>%d", pair.lapper, pair.lapped)] = true
    beingLapped[pair.lapped] = true
    lappedSince[pair.lapped] = lappedSince[pair.lapped] or clock
  end
  for lapped in pairs(lappedSince) do
    if not beingLapped[lapped] then lappedSince[lapped] = nil end
  end
  -- Lappings that are gone: once the faster car is just ahead of the car it was lapping (and no
  -- other faster car is still behind that car), its blue panels turn green instead of blinking on.
  -- A lapping is watched for a few seconds (side by side, neither car is behind the other).
  if suspended then pairInfo = {} end
  for pairKey, info in pairs(pairInfo) do
    if not seen[pairKey] then
      if not beingLapped[info.lapped] and hasPassed(info, trackLength) then
        for _, panel in ipairs(info.panels) do
          blueUntil[panel] = nil
          greenUntil[panel] = clock + C.BLUE_PASSED_GREEN_SECONDS
        end
        U.Log(sFormat("BLUE: t=%.1f %s passed; %d panel(s) green", clock, pairKey, #info.panels))
        pairInfo[pairKey] = nil
      elseif beingLapped[info.lapped] or clock - info.lastSeen > C.BLUE_PASS_WATCH_SECONDS then
        pairInfo[pairKey] = nil
      end
    end
  end
  for _, pair in ipairs(found) do
    local pairKey = sFormat("%d>%d", pair.lapper, pair.lapped)
    -- Only a lapping that holds for a moment counts (no blue for a one-scan glitch). The moment is
    -- per lapped car, so a second faster car taking over keeps the panels blue without a gap.
    if clock - lappedSince[pair.lapped] >= C.BLUE_CONFIRM_SECONDS then
      local involvesPlayer = pair.lapper == 0 or pair.lapped == 0
      local panels = markBluePanels(pair.pLapped, clock, trackLength, involvesPlayer)
      pairInfo[pairKey] = { lapper = pair.lapper, lapped = pair.lapped, panels = panels, lastSeen = clock }
      lit = lit + #panels
      parts[#parts + 1] = pairKey
    end
  end
  table.sort(parts)
  local key = table.concat(parts, " ")
  if key ~= lastPairs then
    if key ~= "" then
      U.Log(sFormat("BLUE: t=%.1f lapping (lapper>lapped): %s; %d panel(s) blue (AC flag %s)",
          clock, key, lit, tostring(sim.raceFlagType)))
      if lit > 0 and lastPairs == "" then started = true end
    else
      U.Log(sFormat("BLUE: t=%.1f nobody being lapped; blue panels off", clock))
    end
    lastPairs = key
  end
  return started
end

-- What a panel shows for this flag now: "blue", "green" or nil.
function M.ShownOn(panel, clock)
  if (blueUntil[panel] or -1) > clock then return "blue" end
  blueUntil[panel] = nil
  if (greenUntil[panel] or -1) > clock then return "green" end
  greenUntil[panel] = nil
  return nil
end

function M.IsActive()
  return lastPairs ~= ""
end

function M.Reset()
  if lastPairs ~= "" then U.Log("BLUE: lights off (reset)") end
  lastPairs = ""
  blueUntil, greenUntil, lappedSince, pairInfo = {}, {}, {}, {}
end

return M

-- Chequered flag: the panels around the finish line blink while a car on its last lap approaches it
-- (every car taking the flag, lapped cars included, not only the leader). Decides only when and where;
-- flag_lights.lua weighs it against the other flags and panel_painter.lua draws it.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Laps = require("src/race_control/car_laps")
local Panels = require("src/race_control/panels")
local Visibility = require("src/car_visibility")
local TimedRace = require("src/timed_race")

local sFormat = string.format
local getCar = ac.getCar

local M = {}

local shownUntil = -1.0      -- clock until which the finish line panels blink
local finishPanels = nil     -- set of the panels around the finish line (found once: they never move)
local shown = false          -- the flag is out (for the log only)

-- The first car on its last lap within C.CHEQUERED_APPROACH_M of the finish line, or nil. A car on the
-- lead lap is on its last lap once it has one lap left; a lapped car takes the flag the next time it
-- crosses the line after the leader has finished. In a timed race the distance is known once the time
-- is up. A car that has just crossed the line is left out until its lap count and spline position agree.
local function findFinishingCar(trackLength, inReplay)
  local total = TimedRace.TotalLaps(S.liveTotalLaps)
  if total <= 0 then return nil end
  local leaderDone = false
  for i = 0, S.driverCount - 1 do
    if i ~= S.safetyCarIndex and Laps.LapCount(i) >= total then leaderDone = true end
  end
  for i = 0, S.driverCount - 1 do
    if i ~= S.safetyCarIndex and not (i == 0 and S.playerRetired == true and not inReplay) then
      local car = getCar(i)
      local p = car and Laps.Progress(car)
      if p and (1.0 - p) * trackLength <= C.CHEQUERED_APPROACH_M
          and car.isRetired ~= true and Visibility.IsActive(i, car) and not Laps.IsPreStart(i) and Laps.IsSettled(i) then
        local laps = car.lapCount or 0
        local lastLap = laps < total and (laps == total - 1 or leaderDone)
        if lastLap and not TimedRace.HasTakenFlag(i) and not Laps.InPit(car, p) then return i end
      end
    end
  end
  return nil
end

-- The panels around the finish line. A group of boards wider than C.BLUE_WIDE_GROUP_M is left out: it
-- would show the flag far from the line.
local function findFinishPanels(trackLength)
  local before, after = C.CHEQUERED_PANELS_BEFORE_M, C.CHEQUERED_PANELS_AFTER_M
  local from = (1.0 - before / trackLength) % 1.0
  local set, count = {}, 0
  for _, panel in ipairs(Panels.List()) do
    local near
    if panel.group then
      near = (panel.size or 0) <= C.BLUE_WIDE_GROUP_M
          and Panels.GroupAhead(panel, from, 0, before + after, trackLength) ~= nil
    else
      near = ((panel.p - from) % 1.0) * trackLength <= before + after
    end
    if near then
      set[panel] = true
      count = count + 1
    end
  end
  U.Log(sFormat("CHEQUERED: %d panel(s) near the finish line", count))
  return set
end

function M.Update(clock, trackLength, inReplay)
  local finishing = findFinishingCar(trackLength, inReplay)
  if finishing then
    finishPanels = finishPanels or findFinishPanels(trackLength)
    shownUntil = clock + C.BLUE_HOLD_SECONDS
    if not shown then
      U.Log(sFormat("CHEQUERED: t=%.1f car %d is about to finish; flag on", clock, finishing))
    end
    shown = true
  elseif shown and shownUntil <= clock then
    shown = false
    U.Log(sFormat("CHEQUERED: t=%.1f flag off", clock))
  end
end

function M.IsShownOn(panel, clock)
  return shownUntil > clock and finishPanels ~= nil and finishPanels[panel] == true
end

function M.IsActive()
  return shown
end

function M.Reset()
  shownUntil, shown = -1.0, false
end

return M

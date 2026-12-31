-- The rows of the class standings, shared by the class table (extended.lua) and the bottom bar
-- (single_row.lua): the cars of the human driver's class in order, with their gap and fuel.
-- The gap is the best-lap difference to the class leader in practice / qualifying, and the time to the
-- human car in a race: "-" for a car ahead, "+" for one behind.
local S = require("src/state")
local U = require("src/util")
local Positions = require("src/leaderboard/positions")
local Style = require("src/leaderboard/style")
local Roster = require("src/map/roster")
local RaceOrder = require("src/race_order")
local TimedRace = require("src/timed_race")
local LapValidity = require("src/lap_validity")
local T = require("src/i18n")
local Crew = require("src/drivers/crew")

local M = {}

local sFormat = string.format
local REFRESH_SECONDS = 0.5
local NO_LAP = 1e12

-- Race position: once the race is finished the engine rewrites racePosition, so the frozen one is kept.
function M.RacePosition(i, car)
  local p = S.finishedRacePositions[i] or RaceOrder.Position(i, car)
  return (type(p) == "number" and p > 0) and p or nil
end

function M.InPits(car)
  return car.isInPitlane == true or car.isInPit == true
end

-- No gaps during the formation lap / double file: only after every class has gone green.
function M.Forming()
  return S.rollingStartState == "staged" or S.rollingStartState == "rolling"
end

function M.DriverName(i)
  local name = Crew.Name(i)   -- whoever is driving now
  if not name or name == "" then return nil end
  return T.Upper(U.ShortDriverName(name))
end

-- All cars of the player's class (every car when the class is unknown), best first. The safety car is
-- not part of S.driverCount, so it never shows up.
local function collect(qualiMode)
  local playerClass = S.displayClass[0]
  local list = {}
  for i = 0, S.driverCount - 1 do
    local car = ac.getCar(i)
    if car and car.isConnected ~= false and (not playerClass or S.displayClass[i] == playerClass) then
      local name = M.DriverName(i)
      if name then
        local key
        if qualiMode then
          local best = Positions.GetCarBestLapMs(i)
          key = (type(best) == "number" and best > 0) and best or (NO_LAP + i)
        else
          key = M.RacePosition(i, car) or (1e6 + i)
        end
        list[#list + 1] = { idx = i, car = car, name = name, key = key }
      end
    end
  end
  table.sort(list, function(a, b) return a.key < b.key end)
  for rank, e in ipairs(list) do e.rank = rank end
  return list
end

local function qualiGap(e, leader)
  if e.key >= NO_LAP then
    -- No counted lap yet: say so when that is because the player's last one was cut.
    local cutMs = e.idx == 0 and LapValidity.PlayerCutLapMs() or nil
    return cutMs and T.t("lb.cutLap", U.FormatLapMs(cutMs)) or "--"
  end
  if e.rank == 1 then return U.FormatLapMs(e.key) end
  local ms = e.key - leader.key
  return ms >= 60000 and "+" .. U.FormatLapMs(ms) or sFormat("+%.3f", ms / 1000)
end

local function raceGap(e, me, sim)
  if not sim.isSessionStarted or M.Forming() then return "--" end
  local finished = S.finishedRacePositions[e.idx] ~= nil
  -- A car parked in the pits for good is retired ("RET") and one making a stop is "PIT".
  if not finished then
    if Positions.IsRetiredInPit(e.idx) then return T.t("lb.retired") end
    if M.InPits(e.car) then return T.t("lb.pit") end
  end
  if not me or e == me then return "" end
  -- After the flag the cars are sent to the pits and the on-track gap means nothing any more.
  if finished and M.InPits(e.car) then return "--" end
  local seconds, laps = RaceOrder.Gap(me.idx, e.idx)
  if not (seconds or laps) then return "--" end
  return (e.rank < me.rank and "-" or "+") .. Style.FormatGap(seconds, laps)
end

local function fuelPercent(car)
  local full, fuel = car.maxFuel, car.fuel
  if type(full) ~= "number" or full <= 0 or type(fuel) ~= "number" then return nil end
  return math.max(0, math.min(100, fuel / full * 100))
end

local entries, refreshedAt, refreshedQuali = {}, -100, nil

-- The whole class: { idx, car, name, rank, gap, fuel, color, finished }. Worked out again twice a second.
function M.Get(sim, qualiMode)
  local now = os.clock()
  if qualiMode == refreshedQuali and now >= refreshedAt and now - refreshedAt < REFRESH_SECONDS then return entries end
  refreshedAt, refreshedQuali = now, qualiMode
  entries = collect(qualiMode)
  local me = nil
  for _, e in ipairs(entries) do if e.idx == 0 then me = e end end
  for _, e in ipairs(entries) do
    e.finished = not qualiMode and TimedRace.HasTakenFlag(e.idx)
    e.gap = qualiMode and qualiGap(e, entries[1]) or not qualiMode and raceGap(e, me, sim)
    e.fuel = fuelPercent(e.car)
    local penalty = Crew.Penalty(e.idx)
    e.penalty = Crew.Disqualified(e.idx) and T.t("crew.disqualified.tag") or penalty > 0 and sFormat("+%ds", penalty) or nil
    local info = Roster.byIndex[e.idx]
    e.color = info and info.color or Roster.fallbackColor
  end
  return entries
end

-- The player's class name as set in the dashboard, and its colour.
function M.ClassTitle()
  local info = Roster.byIndex[0]
  local color = info and info.color or Roster.fallbackColor
  local key = S.displayClass[0]
  if key then
    for _, name in ipairs(S.releaseClasses) do
      if "class" .. string.lower(name) == key then return T.Upper(name), color end
    end
  end
  return T.t("lb.class"), color
end

-- currentOnly: leave out the total number of laps.
function M.LapText(currentOnly)
  local ok, cur, total, _, formation = pcall(Positions.GetCurrentLapInfo)
  if not ok then return nil end
  local lap = formation and "-" or sFormat("%d", math.max(1, cur or 1))
  if not currentOnly and (total or 0) > 0 then return T.t("lb.lapOf", lap, total) end
  return T.t("lb.lapNumber", lap)
end

return M

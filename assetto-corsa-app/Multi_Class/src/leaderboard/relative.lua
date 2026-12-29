-- Relative table: the cars nearest to the human car on the track, whatever their class or lap, the one
-- furthest ahead on top. Each row shows overall position - flag - driver - class - time to you on the road
-- ("-" ahead, "+" behind). Cars in the pits are left out. It has its own window (cl_relative) and belongs
-- to the class table style.
local S = require("src/state")
local Positions = require("src/leaderboard/positions")
local RaceOrder = require("src/race_order")
local Roster = require("src/map/roster")
local Sess = require("src/session")
local Standings = require("src/leaderboard/standings")
local Style = require("src/leaderboard/style")
local T = require("src/i18n")

local Relative = {}

local floor, max, min = math.floor, math.max, math.min

local SIDE = 4                 -- cars shown ahead and behind
local HEADER_H, ROW_H = 30, 26
local FONT, TAG_FONT = 13, 10.5
local MAX_TAG_W = 76
local REFRESH_SECONDS = 0.25

-- car index -> overall position by best lap; cars without a lap have none.
local function qualiRanks()
  local list, ranks = {}, {}
  for i = 0, S.driverCount - 1 do
    local best = Positions.GetCarBestLapMs(i)
    if type(best) == "number" and best > 0 then list[#list + 1] = { idx = i, best = best } end
  end
  table.sort(list, function(a, b)
    if a.best ~= b.best then return a.best < b.best end
    return a.idx < b.idx
  end)
  for rank, e in ipairs(list) do ranks[e.idx] = rank end
  return ranks
end

-- The part of a lap a car is ahead of the human car on the road (negative: behind), from -0.5 to 0.5.
local function lapPart(car, me)
  local d = (car.splinePosition or 0) - (me.splinePosition or 0)
  return d - floor(d + 0.5)
end

local function newEntry(i, car, part, ranks)
  local info = Roster.byIndex[i]
  return {
    idx = i, part = part, name = Standings.DriverName(i) or "",
    rank = ranks and ranks[i] or not ranks and Standings.RacePosition(i, car) or nil,
    class = info and T.Upper(info.class) or nil, color = info and info.color or Roster.fallbackColor,
  }
end

local function gapTo(e, sim)
  if e.idx == 0 then return "" end
  if not sim.isSessionStarted or S.rollingStartState == "staged" then return "--" end
  local ahead = e.part >= 0
  local seconds = RaceOrder.TrackGap(ahead and e.idx or 0, ahead and 0 or e.idx, math.abs(e.part))
  return seconds and (ahead and "-" or "+") .. Style.FormatGap(seconds) or "--"
end

local rows, refreshedAt, refreshedCount = {}, -100, 0

-- count: how many rows fit, the human car included. It stays in the middle while both sides have cars.
local function collect(sim, count)
  local me = ac.getCar(0)
  if not me then return {} end
  local ranks = Sess.IsQualiPracticeMode(sim) and qualiRanks() or nil
  local ahead, behind = {}, {}
  for i = 1, S.driverCount - 1 do
    local car = ac.getCar(i)
    if car and car.isConnected ~= false and not Standings.InPits(car) then
      local part = lapPart(car, me)
      local side = part >= 0 and ahead or behind
      side[#side + 1] = { idx = i, car = car, part = part }
    end
  end
  local function nearest(a, b)
    if a.part ~= b.part then return math.abs(a.part) < math.abs(b.part) end
    return a.idx < b.idx
  end
  table.sort(ahead, nearest)
  table.sort(behind, nearest)

  local others = count - 1
  local nAhead = min(#ahead, max(math.ceil(others / 2), others - #behind))
  local nBehind = min(#behind, others - nAhead)
  local out = {}
  for k = nAhead, 1, -1 do out[#out + 1] = newEntry(ahead[k].idx, ahead[k].car, ahead[k].part, ranks) end
  out[#out + 1] = newEntry(0, me, 0, ranks)
  for k = 1, nBehind do out[#out + 1] = newEntry(behind[k].idx, behind[k].car, behind[k].part, ranks) end
  for _, e in ipairs(out) do e.gap = gapTo(e, sim) end
  return out
end

-- One width for every tag, so the names and tags line up.
local function tagWidth()
  local w = 0
  for _, c in ipairs(Roster.classes) do w = max(w, Style.TagWidth(T.Upper(c.name), TAG_FONT)) end
  return min(MAX_TAG_W, w)
end

local function drawRow(e, x1, x2, y1, tagW, gapW)
  local y2 = y1 + ROW_H
  local cy = (y1 + y2) / 2
  if e.idx == 0 then Style.Box(x1, y1 + 1, x2, y2 - 1, Style.PLAYER) end
  local x = Style.Position(e.rank, x1 + 4, y1, y2, e.color, FONT) + 7
  Style.Flag(e.idx, x, cy, 24)
  x = x + 30
  local right = x2 - 10
  Style.Text(e.gap, FONT, right, cy, Style.WHITE, 1)
  right = right - gapW - 10
  if e.class then Style.Tag(e.class, TAG_FONT, right, cy, e.color, 1, tagW) end
  right = right - tagW - 8
  Style.Text(Style.Fit(e.name, FONT, max(20, right - x)), FONT, x, cy, Style.WHITE)
end

-- A smaller window shows fewer cars, never smaller text.
function Relative.Draw()
  if not S.showLeaderboard or not S.showRelative or S.leaderboardStyle ~= "extended" or Sess.AppDisabled() then return end
  local sim = ac.getSim()
  Roster.Update(os.clock())
  local x1, x2, top = 12, ui.windowWidth() - 12, 8
  local count = max(3, min(SIDE * 2 + 1, floor((ui.windowHeight() - 2 * top - HEADER_H - 4) / ROW_H)))

  local now = os.clock()
  if count ~= refreshedCount or now < refreshedAt or now - refreshedAt >= REFRESH_SECONDS then
    refreshedAt, refreshedCount = now, count
    rows = collect(sim, count)
  end
  if #rows == 0 then return end

  local rowsTop = top + HEADER_H + 2
  Style.Panel(x1, top, x2, rowsTop + #rows * ROW_H + 2)
  Style.Header(x1, top, x2, HEADER_H, { title = T.t("lb.relative") })
  local tagW, gapW = tagWidth(), Style.Measure("+00.0s", FONT).x
  for i, e in ipairs(rows) do
    gapW = max(gapW, Style.Measure(e.gap, FONT).x)
  end
  for i, e in ipairs(rows) do drawRow(e, x1, x2, rowsTop + (i - 1) * ROW_H, tagW, gapW) end
end

return Relative

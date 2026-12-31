-- Class table: the player's class only, at most 8 rows. The class leader is always on top, over a line, and
-- the rows below it are the ones around the human car. Each row shows
-- position - car badge - driver - gap (a chequered flag once the car has finished) - fuel - tyres.
-- The table of the cars around you on track, all classes, is relative.lua.
local Standings = require("src/leaderboard/standings")
local Style = require("src/leaderboard/style")
local Roster = require("src/map/roster")

local Extended = {}

local MAX_ROWS = 8
local HEADER_H, ROW_H, MESSAGE_H = 34, 29, 28
local FONT, SMALL, CLOCK = 14, 12, 27

-- Leader first, then the rows around the human car, at most maxRows in total (it sits in the middle of the
-- other rows when it can).
local function pickRows(list, maxRows)
  local n = #list
  if n <= maxRows then return list end
  local me = 1
  for i, e in ipairs(list) do
    if e.idx == 0 then me = i break end
  end
  local out = { list[1] }
  local first = math.max(2, math.min(me - math.floor((maxRows - 1) / 2), n - maxRows + 2))
  for i = first, first + maxRows - 2 do out[#out + 1] = list[i] end
  return out
end

local function drawRow(e, x1, x2, y1, fuelW)
  local y2 = y1 + ROW_H
  local cy = (y1 + y2) / 2
  if e.idx == 0 then Style.Box(x1, y1 + 1, x2, y2 - 1, Style.PLAYER) end
  local x = Style.Position(e.rank, x1 + 4, y1, y2, e.color, FONT) + 6
  Style.Badge(e.idx, x, cy, 19)
  x = x + 25

  local right = x2 - 10
  Style.Tyre(e.idx, right - 8, cy, 8.5)
  right = right - 25
  Style.Fuel(e.fuel, SMALL, right, cy)
  right = right - fuelW - 12
  local gapW
  if e.finished then
    Style.Chequered(right, cy)
    gapW = Style.CHEQUERED_W
  else
    gapW = Style.Text(e.gap, FONT - 1, right, cy, Style.WHITE, 1)
  end
  -- Time that will be added after the race.
  if e.penalty then gapW = gapW + 8 + Style.Text(e.penalty, SMALL, right - gapW - 8, cy, Style.PENALTY, 1) end
  Style.Text(Style.Fit(e.name, FONT, math.max(20, right - gapW - 8 - x)), FONT, x, cy, Style.WHITE)
end

-- top/bottom: vertical room for the panel. A smaller window shows fewer rows (the leader and the cars
-- around you, down to 2), never smaller text.
function Extended.Draw(sim, qualiMode, w, top, bottom, clockText, clockColor, msg)
  Roster.Update(os.clock())
  local list = Standings.Get(sim, qualiMode)
  if #list == 0 then return end

  local x1, x2 = 12, w - 12
  local fit = math.floor((bottom - top - HEADER_H - 4 - (msg and MESSAGE_H or 0)) / ROW_H)
  local rows = pickRows(list, math.max(2, math.min(MAX_ROWS, fit)))
  local rowsTop = top + HEADER_H + 2
  local rowsEnd = rowsTop + #rows * ROW_H + 2
  local y2 = rowsEnd + (msg and MESSAGE_H or 0)

  Style.Panel(x1, top, x2, y2)
  local class, color = Standings.ClassTitle()
  Style.Header(x1, top, x2, HEADER_H, {
    title = Style.SessionTitle(sim), tag = class, tagColor = color,
    lap = not qualiMode and Standings.LapText() or nil, clock = clockText, clockColor = clockColor, clockSize = CLOCK,
  })
  local fuelW = Style.FuelWidth(SMALL)
  for i, e in ipairs(rows) do drawRow(e, x1, x2, rowsTop + (i - 1) * ROW_H, fuelW) end
  if #rows > 1 then Style.Box(x1 + 4, rowsTop + ROW_H - 0.5, x2 - 4, rowsTop + ROW_H + 0.5, Style.LINE) end
  if msg then Style.Message(x1, rowsEnd, x2, y2, msg, 14, 3, ui.CornerFlags and ui.CornerFlags.Bottom) end
end

return Extended

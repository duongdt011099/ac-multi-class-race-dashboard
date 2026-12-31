-- "Bottom bar" leaderboard: the class table laid out along the bottom of the screen. Drawn straight on the
-- screen (src/hud.lua), not in the leaderboard window:
--   * a full-width row at the bottom: the player's class only, in order (the class leader, then the cars
--     around the human car), as many as fit, each with its fuel level as a line along the top;
--   * the session, lap and clock (none in a lap race) at the top left, followed by the flag / rolling-start message if there is one.
local Standings = require("src/leaderboard/standings")
local Style = require("src/leaderboard/style")
local Roster = require("src/map/roster")

local SingleRow = {}

local floor, max, min = math.floor, math.max, math.min
local sFormat = string.format

-- Sizes in pixels on a 1080 px high screen.
local ROW_H, ROW_FONT = 44, 17
local FUEL_H = 4               -- the fuel line along the top of every car, part of ROW_H
local TOP_X, TOP_Y, TOP_H, TOP_FONT = 34, 36, 38, 19
local MAX_CARS = 6
local MIN_CELL_SCALE = 0.8     -- the cars shrink to this before fewer of them are shown

local FUEL_TRACK = rgbm(1, 1, 1, 0.14)

local gapWidths = {}   -- "cars/font size/qualifying" -> widest gap text seen

-- Every car takes the same width, measured over the whole class, so an order or gap change never makes
-- the row jump.
local function cellLayout(entries, k, fs, qualiMode)
  local L = {}
  local nameW, gapW = 0, Style.Measure(qualiMode and "+00:00.000" or "+00m00s", fs).x
  for _, e in ipairs(entries) do
    nameW = max(nameW, Style.Measure(e.name, fs).x + (e.penalty and Style.Measure(e.penalty, fs * 0.8).x + 6 * k or 0))
    gapW = max(gapW, Style.Measure(e.gap, fs).x)
  end
  -- Gap texts come and go: keep the widest seen, or the cells would keep changing size.
  local key = sFormat("%d/%d/%s", #entries, floor(fs * 10), tostring(qualiMode))
  if gapWidths[key] == nil or gapWidths[key] < gapW then gapWidths[key] = gapW end
  L.nameX = 74 * k
  L.gapRight = L.nameX + nameW + 14 * k + gapWidths[key]
  L.width = L.gapRight + 12 * k
  return L
end

-- The top border of a car's cell is its fuel gauge: as long as the fuel left (the full width is a full tank).
local function drawFuelLine(e, x, y, w, h)
  Style.Box(x, y, x + w, y + h, FUEL_TRACK)
  if e.fuel and e.fuel > 0 then Style.Box(x, y, x + w * e.fuel / 100, y + h, Style.FuelColor(e.fuel)) end
end

-- y1: below the fuel line.
local function drawCell(e, x, y1, y2, L, k, fs)
  local cy = (y1 + y2) / 2
  if e.idx == 0 then Style.Box(x, y1, x + L.width, y2, Style.PLAYER) end
  local px = Style.Position(e.rank, x + 6 * k, y1 + 2 * k, y2 - 2 * k, e.color, fs, k)
  Style.Badge(e.idx, px + 6 * k, cy, 22 * k)
  local nameW = Style.Text(e.name, fs, x + L.nameX, cy, Style.WHITE)
  if e.penalty then Style.Text(e.penalty, fs * 0.8, x + L.nameX + nameW + 6 * k, cy, Style.PENALTY) end
  if e.finished then
    Style.Chequered(x + L.gapRight, cy)
  else
    Style.Text(e.gap, fs * 0.94, x + L.gapRight, cy, Style.WHITE, 1)
  end
  if e.idx ~= 0 then Style.Box(x + L.width - 1, y1 + 8 * k, x + L.width, y2 - 8 * k, Style.LINE) end
end

-- In class order: the leader, then the cars around the human car. Unlike the class table the
-- human car never goes past the middle cell (the 4th of 6, the 3rd of 5): with nobody left behind it, the cells to its
-- right stay empty instead of it sliding to the far edge of the screen, where it is easy to miss.
local function pickCells(list, slots)
  local me = 1
  for i, e in ipairs(list) do
    if e.idx == 0 then me = i break end
  end
  local out = { list[1] }
  local first = max(2, me - floor(slots / 2) + 1)
  for i = first, min(#list, first + slots - 2) do out[#out + 1] = list[i] end
  return out
end

-- How many cars fit in `room` and how big they are. Worked out again only when the entries are refreshed or
-- the space changes, as it takes a lot of text measuring.
local fitted = {}
local function fitCells(entries, k, room, qualiMode)
  if fitted.entries == entries and fitted.forK == k and fitted.room == room then return fitted end
  local ck, L = k, cellLayout(entries, k, ROW_FONT * k, qualiMode)
  local wanted = min(MAX_CARS, #entries)
  -- In small steps: font sizes get rounded, so the width does not follow the scale exactly.
  while L.width * wanted > room and ck > k * MIN_CELL_SCALE do
    ck = max(k * MIN_CELL_SCALE, ck - 0.02 * k)
    L = cellLayout(entries, ck, ROW_FONT * ck, qualiMode)
  end
  -- At least the leader and the human car.
  local slots = max(2, min(MAX_CARS, floor(room / L.width)))
  -- With enough cars to fill them, the cells spread out to the right edge of the screen.
  if #entries >= slots then
    local extra = max(0, room / slots - L.width)
    L.gapRight, L.width = L.gapRight + extra, L.width + extra
  end
  fitted = { entries = entries, forK = k, room = room, k = ck, L = L, slots = slots }
  return fitted
end

local function drawRow(entries, x1, x2, bottom, k, qualiMode)
  if #entries == 0 then return end
  local y1, y2 = bottom - ROW_H * k, bottom
  Style.Panel(x1, y1, x2, y2, 0)
  local top = y1 + FUEL_H * k

  local title, color = Standings.ClassTitle()
  local titleW = Style.Tag(title, ROW_FONT * 0.9 * k, x1 + 10 * k, (top + y2) / 2, color)

  local left = x1 + titleW + 20 * k
  local fit = fitCells(entries, k, x2 - left, qualiMode)
  local L, ck = fit.L, fit.k

  ui.pushClipRect(vec2(x1, y1), vec2(x2, y2))
  for i, e in ipairs(pickCells(entries, fit.slots)) do
    local x = left + (i - 1) * L.width
    drawCell(e, x, top, y2, L, ck, ROW_FONT * ck)
    drawFuelLine(e, x + 2, y1, L.width - 4, FUEL_H * k)
  end
  ui.popClipRect()
end

-- Session, lap and clock (nil in a lap race) in one panel. Returns its right edge.
local function drawTop(x, y, k, title, lap, clock, clockColor)
  local h, fs, pad, gap = TOP_H * k, TOP_FONT * k, 14 * k, 16 * k
  -- Sized for zeros, so it keeps its width while the lap changes.
  local lapW = lap and Style.Measure((lap:gsub("%d", "0")), fs * 0.8).x + gap or 0
  local clockW = clock and Style.Measure(clock, fs).x + gap or 0
  local w = pad * 2 + Style.Measure(title, fs).x + lapW + clockW
  local cy = y + h / 2
  Style.Panel(x, y, x + w, y + h, k)
  local cx = x + pad
  cx = cx + Style.Text(title, fs, cx, cy, Style.WHITE) + gap
  if lap then Style.Text(lap, fs * 0.8, cx, cy, Style.DIM) end
  if clock then Style.Text(clock, fs, x + w - pad, cy, clockColor, 1) end
  return x + w
end

function SingleRow.Draw(sim, qualiMode, clockText, clockColor, msg)
  local screen = ac.getUI().windowSize
  local x1, x2, height = 0, screen.x, screen.y
  if height <= 0 then return end
  -- Three screens side by side: stay on the middle one.
  if x2 / height > 4 then x1, x2 = x2 / 3, x2 * 2 / 3 end
  local k = max(0.7, min(2.5, height / 1080))

  Roster.Update(os.clock())
  drawRow(Standings.Get(sim, qualiMode), x1, x2, height, k, qualiMode)

  local x, y = x1 + TOP_X * k, TOP_Y * k
  x = drawTop(x, y, k, Style.SessionTitle(sim), Standings.LapText(clockText ~= nil),
      clockText and Style.ShortClock(clockText), clockColor)
  if msg then
    x = x + 10 * k
    local fs = TOP_FONT * k
    local mx, my = x + Style.Measure(msg.text, fs).x + 36 * k, y + TOP_H * k
    Style.Panel(x, y, mx, my, k)
    Style.Message(x, y, mx, my, msg, fs, 3 * k)
  end
end

return SingleRow

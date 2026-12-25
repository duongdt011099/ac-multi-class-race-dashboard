-- "Single row" leaderboard: the look of the extended leaderboard laid out along the bottom of the
-- screen. Drawn straight on the screen (src/hud.lua), not in the leaderboard window:
--   * a full-width row at the bottom: the player's class only, in order (the class leader, then the cars
--     around the human car), as many as fit, each with its fuel level as a line along the top;
--   * the lap and the race clock at the top left, followed by the flag / rolling-start message if there is one.
local S = require("src/state")
local Positions = require("src/leaderboard/positions")
local Extended = require("src/leaderboard/extended")
local Roster = require("src/map/roster")
local TimedRace = require("src/timed_race")

local SingleRow = {}

local floor, max, min = math.floor, math.max, math.min
local sFormat = string.format

-- Sizes in pixels on a 1080 px high screen.
local ROW_H, ROW_FONT = 46, 19
local FUEL_H = 4               -- the fuel line along the top of every car, part of ROW_H
local TOP_X, TOP_Y, TOP_H, TOP_FONT, CLOCK_FONT = 34, 36, 40, 19, 24
local TOP_RADIUS = 8
local MAX_CARS = 6
local MIN_CELL_SCALE = 0.8     -- the cars shrink to this before fewer of them are shown
local REFRESH_SECONDS = 0.5    -- order and gaps

local FONT = "Bahnschrift;Weight=SemiBold"
-- DirectWrite puts a font's line gap above the text, so capitals and digits sit below the middle of the
-- measured height. How far, as a part of the font size (from the font's metrics):
local TEXT_DROP = 0.039

local WHITE = rgbm(0.95, 0.96, 1, 1)
local DIM = rgbm(0.66, 0.70, 0.78, 1)
local DARK = rgbm(0.05, 0.05, 0.07, 1)
local POS_BOX = rgbm(0.94, 0.95, 0.97, 1)
local POS_BOX_ME = rgbm(0.10, 0.42, 0.90, 1)
local CLOCK_ACCENT = rgbm(0.93, 0.16, 0.20, 1)
local SEPARATOR = rgbm(1, 1, 1, 0.16)
local FUEL_TRACK = rgbm(1, 1, 1, 0.14)
local FUEL_TRACK_ME = rgbm(0, 0, 0, 0.22)
local RIM = rgbm(1, 1, 1, 0.08)
local SHADOW = rgbm(0, 0, 0, 0.55)
local YELLOW = rgbm(252 / 255, 221 / 255, 9 / 255, 1)
local GREEN = rgbm(7 / 255, 137 / 255, 48 / 255, 1)
local BLACK = rgbm(0, 0, 0, 1)

local hasDWrite = type(ui.pushDWriteFont) == "function" and type(ui.dwriteDrawText) == "function"
    and type(ui.measureDWriteText) == "function"

local function measure(text, size)
  if not hasDWrite then return ui.measureText(text) end
  ui.pushDWriteFont(FONT)
  local m = ui.measureDWriteText(text, size)
  ui.popDWriteFont()
  return m
end

-- align: 0 = x is the left edge, 0.5 = the centre, 1 = the right edge. shadow: for text on the
-- see-through background.
local function drawText(text, size, x, cy, color, align, shadow)
  local m = measure(text, size)
  local pos = vec2(x - m.x * align, cy - m.y / 2 - size * TEXT_DROP)
  if not hasDWrite then
    ui.drawText(text, pos, color)
    return
  end
  ui.pushDWriteFont(FONT)
  if shadow then
    local o = max(1, size / 18)
    ui.dwriteDrawText(text, size, vec2(pos.x + o, pos.y + o), SHADOW)
  end
  ui.dwriteDrawText(text, size, pos, color)
  ui.popDWriteFont()
end

local function box(x1, y1, x2, y2, color, radius)
  ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), color, radius or 0)
end

-- The leaderboard's glass background; its opacity is set in the config window.
local function glass(x1, y1, x2, y2, radius)
  box(x1, y1, x2, y2, rgbm(0.025, 0.028, 0.04, S.leaderboardOpacity), radius)
  ui.drawRect(vec2(x1, y1), vec2(x2, y2), RIM, radius, nil, 1)
end

local entries = {}
local gapWidths = {}   -- "cars/font size/qualifying" -> widest gap text seen
local refreshedAt, refreshedQuali = -100, nil

local function refresh(h, sim, qualiMode)
  local now = os.clock()
  if qualiMode == refreshedQuali and now >= refreshedAt and now - refreshedAt < REFRESH_SECONDS then return end
  refreshedAt, refreshedQuali = now, qualiMode
  entries = Extended.Collect(qualiMode)
  if #entries == 0 then return end
  local playerBest = Positions.GetCarBestLapMs(0)
  local leaderKey = entries[1].key
  for _, e in ipairs(entries) do
    e.finished = not qualiMode and TimedRace.HasTakenFlag(e.idx)
    e.gap = Extended.GapText(h, sim, qualiMode, e, entries, playerBest, leaderKey)
    e.fuel = Extended.FuelPercent(e.car)
    local info = Roster.byIndex[e.idx]
    e.color = info and info.color or Roster.fallbackColor
  end
end

-- Every car takes the same width, measured over the whole class, so an order or gap change never makes
-- the row jump.
local function cellLayout(k, fs, qualiMode)
  local L = { posW = 36 * k, classW = 4 * k, pad = 12 * k }
  local nameW, gapW = 0, measure(qualiMode and "+00:00.000" or "+00m00s", fs).x
  for _, e in ipairs(entries) do
    nameW = max(nameW, measure(e.name, fs).x)
    gapW = max(gapW, measure(e.gap, fs).x)
  end
  -- Gap texts come and go: keep the widest seen, or the cells would keep changing size.
  local key = sFormat("%d/%d/%s", #entries, floor(fs * 10), tostring(qualiMode))
  if gapWidths[key] == nil or gapWidths[key] < gapW then gapWidths[key] = gapW end
  L.nameX = 6 * k + L.posW + 4 * k + L.classW + L.pad
  L.gapRight = L.nameX + nameW + 16 * k + gapWidths[key]
  L.width = L.gapRight + L.pad
  return L
end

-- The top border of a car's cell is its fuel gauge: as long as the fuel left (the full width is a full tank),
-- green, yellow or red by the level.
local function drawFuelLine(e, x, y, w, h)
  box(x, y, x + w, y + h, e.idx == 0 and FUEL_TRACK_ME or FUEL_TRACK)
  if e.fuel and e.fuel > 0 then
    box(x, y, x + w * e.fuel / 100, y + h, Extended.FuelColor(e.fuel))
  end
end

-- y1: below the fuel line.
local function drawCell(e, x, y1, y2, L, k, fs)
  local cy = (y1 + y2) / 2
  local b1, b2 = y1 + 6 * k, y2 - 6 * k
  -- The human car's cell is inverted, so it stands out: white with dark text, and a blue position box.
  local isMe = e.idx == 0
  if isMe then box(x, y1, x + L.width, y2, POS_BOX) end
  local px1 = x + 6 * k
  local px2 = px1 + L.posW
  box(px1, b1, px2, b2, isMe and POS_BOX_ME or POS_BOX, 2)
  box(px2 + 4 * k, b1, px2 + 4 * k + L.classW, b2, e.color)
  drawText(sFormat("%d", e.rank), fs, (px1 + px2) / 2, cy, isMe and WHITE or DARK, 0.5)
  drawText(e.name, fs, x + L.nameX, cy, isMe and DARK or WHITE, 0, not isMe)
  if e.finished then
    Extended.DrawChequeredFlag(x + L.gapRight - Extended.FLAG_W, cy)
  else
    drawText(e.gap, fs * 0.92, x + L.gapRight, cy, isMe and DARK or DIM, 1, not isMe)
  end
  if not isMe then box(x + L.width - 1, y1 + 8 * k, x + L.width, y2 - 8 * k, SEPARATOR) end
end

-- In class order: the leader, then the cars around the human car. Unlike the extended leaderboard the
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
local function fitCells(k, room, qualiMode)
  if fitted.entries == entries and fitted.forK == k and fitted.room == room then return fitted end
  local ck, L = k, cellLayout(k, ROW_FONT * k, qualiMode)
  local wanted = min(MAX_CARS, #entries)
  -- In small steps: font sizes get rounded, so the width does not follow the scale exactly.
  while L.width * wanted > room and ck > k * MIN_CELL_SCALE do
    ck = max(k * MIN_CELL_SCALE, ck - 0.02 * k)
    L = cellLayout(ck, ROW_FONT * ck, qualiMode)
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

local function drawRow(h, x1, x2, bottom, k, qualiMode)
  if #entries == 0 then return end
  local y1, y2 = bottom - ROW_H * k, bottom
  glass(x1, y1, x2, y2, 0)
  local top = y1 + FUEL_H * k

  -- The class name on its colour, like the title tab of the extended leaderboard.
  local title, titleFs = Extended.ClassTitle(), ROW_FONT * 0.9 * k
  local info = Roster.byIndex[0]
  local color = info and info.color or Roster.fallbackColor
  local titleW = measure(title, titleFs).x + 24 * k
  box(x1 + 8 * k, top + 7 * k, x1 + 8 * k + titleW, y2 - 7 * k, color, 4)
  drawText(title, titleFs, x1 + 8 * k + titleW / 2, (top + y2) / 2, h.TextOn(color), 0.5)

  local left = x1 + titleW + 16 * k
  local room = x2 - left
  local fit = fitCells(k, room, qualiMode)
  local L, ck = fit.L, fit.k

  ui.pushClipRect(vec2(x1, y1), vec2(x2, y2))
  for i, e in ipairs(pickCells(entries, fit.slots)) do
    local x = left + (i - 1) * L.width
    drawCell(e, x, top, y2, L, ck, ROW_FONT * ck)
    drawFuelLine(e, x + 2, y1, L.width - 4, FUEL_H * k)
  end
  ui.popClipRect()
end

-- The top panels return their right edge.
local function drawLap(x, y, k, text)
  local h, fs = TOP_H * k, TOP_FONT * k
  -- Sized for zeros, so it keeps its width while the number changes.
  local w = measure((text:gsub("%d", "0")), fs).x + 32 * k
  glass(x, y, x + w, y + h, TOP_RADIUS * k)
  drawText(text, fs, x + w / 2, y + h / 2, WHITE, 0.5, true)
  return x + w
end

-- Every digit is centred in a slot as wide as the widest digit: this font's "1" is much narrower than the
-- others, and the running time would shift sideways every second.
local digitSlot = { size = 0, w = 0 }

local function drawTime(x, y, k, text, color)
  local h, fs = TOP_H * k, CLOCK_FONT * k
  if digitSlot.size ~= fs then
    digitSlot.size, digitSlot.w = fs, 0
    for d = 0, 9 do digitSlot.w = max(digitSlot.w, measure(tostring(d), fs).x) end
  end
  local colonW = measure(":", fs).x + 2 * k
  local textW = 0
  for ch in text:gmatch(".") do textW = textW + (ch:match("%d") and digitSlot.w or colonW) end

  -- The accent bar takes the left margin, the text is centred in the whole panel.
  local w = textW + 40 * k
  glass(x, y, x + w, y + h, TOP_RADIUS * k)
  box(x + 7 * k, y + 9 * k, x + 10 * k, y + h - 9 * k, CLOCK_ACCENT, 1.5 * k)
  local cx = x + (w - textW) / 2
  for ch in text:gmatch(".") do
    local slot = ch:match("%d") and digitSlot.w or colonW
    drawText(ch, fs, cx + slot / 2, y + h / 2, color, 0.5, true)
    cx = cx + slot
  end
  return x + w
end

-- msg: { text, color, flag = "yellow" / "green" / nil, blinkOn }
local function drawMessage(x, y, k, msg)
  local h, fs = TOP_H * k, TOP_FONT * k
  local w = measure(msg.text, fs).x + 36 * k
  local fill, color = nil, msg.color
  if msg.flag == "yellow" then
    if msg.blinkOn then fill, color = YELLOW, BLACK else color = YELLOW end
  elseif msg.flag == "green" then
    fill, color = GREEN, WHITE
  end
  if fill then
    box(x, y, x + w, y + h, fill, TOP_RADIUS * k)
  else
    glass(x, y, x + w, y + h, TOP_RADIUS * k)
  end
  drawText(msg.text, fs, x + w / 2, y + h / 2, color, 0.5, fill == nil)
end

-- h: shared helpers from draw.lua (FormatGap, TextOn).
function SingleRow.Draw(h, sim, qualiMode, clockText, clockColor, msg)
  local screen = ac.getUI().windowSize
  local x1, x2, height = 0, screen.x, screen.y
  if height <= 0 then return end
  -- Three screens side by side: stay on the middle one.
  if x2 / height > 4 then x1, x2 = x2 / 3, x2 * 2 / 3 end
  local k = max(0.7, min(2.5, height / 1080))

  Roster.Update(os.clock())
  refresh(h, sim, qualiMode)
  drawRow(h, x1, x2, height, k, qualiMode)

  local x, y, gap = x1 + TOP_X * k, TOP_Y * k, 12 * k
  local lap = Extended.LapText(true)
  if lap then x = drawLap(x, y, k, lap) + gap end
  x = drawTime(x, y, k, clockText, clockColor)
  if msg then drawMessage(x + gap, y, k, msg) end
end

return SingleRow

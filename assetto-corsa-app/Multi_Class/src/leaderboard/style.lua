-- The look shared by every leaderboard style: flat see-through panels, white bold capitals, a bar in the
-- class colour in front of every driver and a lighter band behind the human car.
local S = require("src/state")
local C = require("src/constants")
local Sess = require("src/session")
local T = require("src/i18n")
local Crew = require("src/drivers/crew")

local Style = {}

local max, floor = math.max, math.floor
local sFormat = string.format

-- Segoe UI comes with Windows, covers every language of the app and has digits of one width, so a running
-- clock never shifts sideways.
local FONT = "Segoe UI;Weight=Bold"
-- DirectWrite puts a font's line gap above the text, so capitals and digits sit below the middle of the
-- measured height. How far, as a part of the font size (from the font's metrics):
local TEXT_DROP = 0.064

Style.WHITE = rgbm(1, 1, 1, 1)
Style.DIM = rgbm(0.78, 0.81, 0.87, 1)
Style.DARK = rgbm(0.05, 0.05, 0.07, 1)
Style.LINE = rgbm(1, 1, 1, 0.16)
Style.PLAYER = rgbm(1, 1, 1, 0.24)
Style.POS_BOX = rgbm(0, 0, 0, 0.34)
Style.HEADER = rgbm(0, 0, 0, 0.24)
Style.YELLOW = rgbm(252 / 255, 221 / 255, 9 / 255, 1)
Style.PENALTY = rgbm(1.0, 0.42, 0.36, 1)
Style.GREEN = rgbm(7 / 255, 137 / 255, 48 / 255, 1)
local SHADOW = rgbm(0, 0, 0, 0.5)
local TRACK = rgbm(1, 1, 1, 0.18)

local hasDWrite = type(ui.pushDWriteFont) == "function" and type(ui.dwriteDrawText) == "function"
    and type(ui.measureDWriteText) == "function"

function Style.Measure(text, size)
  if not hasDWrite then return ui.measureText(text) end
  ui.pushDWriteFont(FONT)
  local m = ui.measureDWriteText(text, size)
  ui.popDWriteFont()
  return m
end

-- align: 0 = x is the left edge (default), 0.5 = the centre, 1 = the right edge. plain: no shadow, for text
-- on a solid colour. Returns the width.
function Style.Text(text, size, x, cy, color, align, plain)
  local m = Style.Measure(text, size)
  local pos = vec2(x - m.x * (align or 0), cy - m.y / 2 - size * TEXT_DROP)
  if not hasDWrite then
    ui.drawText(text, pos, color)
    return m.x
  end
  ui.pushDWriteFont(FONT)
  if not plain then
    local o = max(1, size / 18)
    ui.dwriteDrawText(text, size, vec2(pos.x + o, pos.y + o), SHADOW)
  end
  ui.dwriteDrawText(text, size, pos, color)
  ui.popDWriteFont()
  return m.x
end

-- The text, shortened to maxW at a whole character.
function Style.Fit(text, size, maxW)
  if Style.Measure(text, size).x <= maxW then return text end
  while #text > 1 do
    text = text:gsub("[%z\1-\127\194-\244][\128-\191]*$", "")
    if Style.Measure(text .. "..", size).x <= maxW then return text .. ".." end
  end
  return text
end

function Style.Box(x1, y1, x2, y2, color, radius, corners)
  ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), color, radius or 0, corners)
end

-- Panel background; its opacity is set in the config window.
function Style.Panel(x1, y1, x2, y2, k)
  Style.Box(x1, y1, x2, y2, rgbm(0.10, 0.115, 0.16, S.leaderboardOpacity or 0.55), 3 * (k or 1))
end

-- Dark text on light colours, white on dark ones.
function Style.TextOn(color)
  local lum = 0.299 * color.r + 0.587 * color.g + 0.114 * color.b
  return lum > 0.55 and Style.DARK or Style.WHITE
end

-- A class name on its colour. align as in Text; width: fixed width, else as wide as the text.
function Style.TagWidth(text, size) return Style.Measure(text, size).x + size * 0.9 end

function Style.Tag(text, size, x, cy, color, align, width)
  local w = width or Style.TagWidth(text, size)
  local x1, half = x - w * (align or 0), size * 0.78
  Style.Box(x1, cy - half, x1 + w, cy + half, color, 2)
  Style.Text(Style.Fit(text, size, w - size * 0.3), size, x1 + w / 2, cy, Style.TextOn(color), 0.5, true)
  return w
end

-- "RACE", "QUALIFYING" or "PRACTICE".
function Style.SessionTitle(sim)
  if Sess.IsRaceMode(sim) then return T.t("lb.race") end
  return T.t(Sess.ReadLiveSessionType(sim) == C.SESSION_TYPE_QUALIFY and "lb.qualifying" or "lb.practice")
end

-- "00:58:12" -> "0:58:12".
local function shortClock(text) return (text:gsub("^0(%d:)", "%1")) end
Style.ShortClock = shortClock

-- Top band of a panel: the title, the class tag and the lap on the left, the clock on the right. What does
-- not fit is left out, the lap first. info: { title, tag, tagColor, lap, clock, clockColor, clockSize }.
function Style.Header(x1, y1, x2, h, info)
  local cy, pad, size = y1 + h / 2, 10, 17
  Style.Box(x1, y1, x2, y1 + h, Style.HEADER, 3, ui.CornerFlags and ui.CornerFlags.Top)
  local right = x2 - pad
  if info.clock then
    right = right - Style.Text(shortClock(info.clock), info.clockSize or size, right, cy, info.clockColor or Style.WHITE, 1) - 12
  end
  local x = x1 + pad
  x = x + Style.Text(Style.Fit(info.title, size, right - x), size, x, cy, Style.WHITE) + 10
  if info.tag and x + Style.TagWidth(info.tag, 11) <= right then
    x = x + Style.Tag(info.tag, 11, x, cy, info.tagColor) + 10
  end
  if info.lap and x + Style.Measure(info.lap, 13).x <= right then
    Style.Text(info.lap, 13, x, cy, Style.DIM)
  end
end

-- Flag / rolling-start message along the bottom of a panel. msg: { text, color, flag = "yellow" / "green" / nil,
-- blinkOn }. The yellow flag blinks between a yellow band and yellow text.
function Style.Message(x1, y1, x2, y2, msg, size, radius, corners)
  local fill, color = nil, msg.color
  if msg.flag == "yellow" then
    if msg.blinkOn then fill, color = Style.YELLOW, Style.DARK else color = Style.YELLOW end
  elseif msg.flag == "green" then
    fill, color = Style.GREEN, Style.WHITE
  end
  if fill then Style.Box(x1, y1, x2, y2, fill, radius or 3, corners) end
  local w, room = Style.Measure(msg.text, size).x, x2 - x1 - 16
  if w > room then size = max(9, floor(size * room / w)) end
  Style.Text(msg.text, size, (x1 + x2) / 2, (y1 + y2) / 2, color, 0.5, fill ~= nil)
end

-- Pictures from the game's own folders. A missing file is remembered, so it is looked for only once.
local images = {}
local function imagePath(key, build)
  if images[key] == nil then
    local ok, path = pcall(build)
    images[key] = ok and type(path) == "string" and io.fileExists(path) and path or false
  end
  return images[key]
end

local function drawIcon(path, x1, cy, w, h)
  if not path then return end
  ui.drawImage(path, vec2(x1, cy - h / 2), vec2(x1 + w, cy + h / 2), ui.ImageFit and ui.ImageFit.Fit)
end

-- The badge of the car's maker.
function Style.Badge(idx, x1, cy, size)
  local id = ac.getCarID(idx)
  if not id then return end
  drawIcon(imagePath("car/" .. id, function()
    return ac.getFolder(ac.FolderID.ContentCars) .. "/" .. id .. "/ui/badge.png"
  end), x1, cy, size, size)
end

-- The driver's national flag. The game's flag pictures are squares with an empty band above and below.
function Style.Flag(idx, x1, cy, size)
  local code = Crew.Nation(idx)
  if not code or code == "" then return end
  drawIcon(imagePath("flag/" .. code, function()
    return ac.getFolder(ac.FolderID.Root) .. "/content/gui/NationFlags/" .. code .. ".png"
  end), x1, cy, size, size)
end

-- Tyre compound in a white disc, like on a TV timing tower ("(SM)" -> SM).
function Style.Tyre(idx, cx, cy, radius)
  local name = ac.getTyresName(idx)
  name = type(name) == "string" and name:gsub("[^%w]", ""):upper() or ""
  if name == "" then return end
  name = name:sub(1, 2)
  ui.drawCircleFilled(vec2(cx, cy), radius, Style.WHITE, 24)
  Style.Text(name, radius * (#name == 1 and 1.35 or 1.02), cx, cy, Style.DARK, 0.5, true)
end

local FUEL_GREEN = rgbm(0.30, 0.86, 0.42, 1)
local FUEL_YELLOW = rgbm(1.00, 0.80, 0.20, 1)
local FUEL_RED = rgbm(1.00, 0.36, 0.33, 1)

-- 70% and above is green, 30-70% yellow, below 30% red.
function Style.FuelColor(pct)
  return pct >= 70 and FUEL_GREEN or pct >= 30 and FUEL_YELLOW or FUEL_RED
end

-- Fuel level: a small upright gauge and the percentage. Ends at x2.
function Style.FuelWidth(size) return 9 + Style.Measure("100%", size).x end

function Style.Fuel(pct, size, x2, cy)
  local x1, h = x2 - Style.FuelWidth(size), size * 1.15
  Style.Box(x1, cy - h / 2, x1 + 4, cy + h / 2, TRACK)
  if pct then Style.Box(x1, cy + h / 2 - h * pct / 100, x1 + 4, cy + h / 2, Style.FuelColor(pct)) end
  Style.Text(pct and sFormat("%d%%", floor(pct + 0.5)) or "--", size, x2, cy, Style.WHITE, 1)
end

-- Position on a dark box with the class colour bar in front of it. Returns the right edge.
function Style.Position(rank, x1, y1, y2, color, size, k)
  k = k or 1
  Style.Box(x1, y1 + 3 * k, x1 + 3 * k, y2 - 3 * k, color)
  local b1, b2 = x1 + 6 * k, x1 + 34 * k
  Style.Box(b1, y1 + 3 * k, b2, y2 - 3 * k, Style.POS_BOX, 2)
  Style.Text(rank and sFormat("%d", rank) or "-", size, (b1 + b2) / 2, (y1 + y2) / 2, Style.WHITE, 0.5)
  return b2
end

-- Small chequered flag: a plain 4 x 3 black / white rectangle (no pole), cy = vertical centre.
Style.CHEQUERED_W = 16
local FLAG_WHITE = rgbm(0.96, 0.96, 0.98, 1)
local FLAG_BLACK = rgbm(0.06, 0.06, 0.08, 1)
function Style.Chequered(x2, cy)
  local cell = Style.CHEQUERED_W / 4
  local x, top = x2 - Style.CHEQUERED_W, cy - cell * 1.5
  Style.Box(x - 0.5, top - 0.5, x2 + 0.5, top + cell * 3 + 0.5, SHADOW)
  for r = 0, 2 do
    for c = 0, 3 do
      Style.Box(x + c * cell, top + r * cell, x + (c + 1) * cell, top + (r + 1) * cell,
          (r + c) % 2 == 0 and FLAG_WHITE or FLAG_BLACK)
    end
  end
end

-- seconds, laps: as returned by RaceOrder.Gap. A gap of a lap or more is shown in whole laps
-- (1 LAP, 2 LAPS, ...).
function Style.FormatGap(seconds, laps)
  if laps then return T.tn("lb.laps", laps) end
  seconds = math.abs(seconds or 0)
  if seconds >= 59.95 then
    local whole = floor(seconds + 0.5)
    return sFormat("%dm%02ds", floor(whole / 60), whole % 60)
  end
  return sFormat("%.1fs", seconds)
end

return Style

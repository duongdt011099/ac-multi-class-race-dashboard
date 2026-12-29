-- "Position cards" leaderboard: one panel with the session clock, the lap, overall and class position in
-- large numbers, and the gap to the cars next to you in your class (or the flag / rolling-start message).
local S = require("src/state")
local U = require("src/util")
local LapValidity = require("src/lap_validity")
local Standings = require("src/leaderboard/standings")
local Style = require("src/leaderboard/style")
local Roster = require("src/map/roster")
local T = require("src/i18n")

local Simple = {}

local sFormat = string.format

local HEADER_H, GAP_H, MAX_CELL_H = 34, 34, 130
local UNDERLINE = rgbm(1, 1, 1, 0.55)

-- A label, the value in large numbers and, under a line, the total. tagColor: the label is a class name on
-- its colour.
local CAPS = 0.7            -- height of the digits, as a part of the font size
local TOTAL, SPACE = 0.42, 0.17   -- size of the total and the space around the line, as parts of the value's size
local MIN_TOTAL_SIZE = 10

local function drawCell(x1, x2, y1, y2, label, value, total, tagColor)
  local cx, w = (x1 + x2) / 2, x2 - x1 - 12
  local labelY = y1 + 17
  if tagColor then
    Style.Tag(label, 11.5, cx, labelY, tagColor, 0.5, math.min(w, Style.TagWidth(label, 11.5)))
  else
    Style.Text(Style.Fit(label, 13, w), 13, cx, labelY, Style.DIM, 0.5)
  end

  local top, bottom = y1 + 30 + (y2 - y1) / 30, y2 - 7
  local size = math.min(50, (bottom - top - 2) / (CAPS * (1 + TOTAL) + 2 * SPACE))
  local valueW = Style.Measure(value, size).x
  if valueW > w then size, valueW = size * w / valueW, w end

  local totalSize = math.max(MIN_TOTAL_SIZE, size * TOTAL)
  local valueH, totalH, space = size * CAPS, totalSize * CAPS, size * SPACE
  local y = (top + bottom - valueH - totalH - 2 * space - 2) / 2
  Style.Text(value, size, cx, y + valueH / 2, Style.WHITE, 0.5)
  -- No total (the laps of a timed race): the value still lines up with its neighbours.
  if not total then return end
  local lineY = y + valueH + space
  local half = math.min(w, math.max(size * 1.15, valueW)) / 2
  Style.Box(cx - half, lineY, cx + half, lineY + 2, UNDERLINE)
  Style.Text(total, totalSize, cx, lineY + 2 + space + totalH / 2, Style.DIM, 0.5)
end

local function drawCells(x1, x2, y1, y2, data)
  local lap = data.formationLap and "-" or sFormat("%d", math.max(1, data.currentLap))
  local cells = { { T.t("lb.lap"), lap, (data.totalLaps or 0) > 0 and data.totalLaps or nil } }
  -- A single class on the grid makes the class position redundant.
  local classes = (data.classTotal or 0) > 1
  cells[2] = { classes and T.t("lb.overall") or T.t("lb.position"), data.overallPos or "-", data.totalCars }
  if classes then
    local class, color = Standings.ClassTitle()
    cells[3] = { class, data.classPos or "-", data.classTotal, color }
  end
  local w = (x2 - x1) / #cells
  for i, c in ipairs(cells) do
    local cx1 = x1 + (i - 1) * w
    drawCell(cx1, cx1 + w, y1, y2, c[1], tostring(c[2]), c[3] and tostring(c[3]), c[4])
    if i > 1 then Style.Box(cx1 - 0.5, y1 + 10, cx1 + 0.5, y2 - 10, Style.LINE) end
  end
end

-- One line of the qualifying part: whose lap it is, and the time.
local function drawLapLine(x1, x2, cy, label, time)
  Style.Text(label, 13, x1 + 10, cy, Style.DIM)
  Style.Text(time, 14, x2 - 10, cy, Style.WHITE, 1)
end

local function drawQualiBest(x1, x2, y1, data)
  local cutMs = LapValidity.PlayerCutLapMs()
  drawLapLine(x1, x2, y1 + GAP_H * 0.45, T.t("lb.fastest"),
      data.classFastestMs and U.FormatLapMs(data.classFastestMs) or "--:--.---")
  drawLapLine(x1, x2, y1 + GAP_H * 1.15, T.t("lb.you"), data.playerBestMs and U.FormatLapMs(data.playerBestMs)
      or cutMs and T.t("lb.cutLap", U.FormatLapMs(cutMs)) or "--:--.---")
end

-- "-" is the car ahead in the class (time to make up) and "+" the one behind. Cars sitting in the pits are
-- skipped when the gaps are computed, so a pitted car never shows up here.
local function gapText(sim, data)
  if not sim.isSessionStarted then return "--" end
  if data.stopped then return T.t("lb.carStopped") end
  local front, behind = data.gapFront, data.gapBehind
  local parts = {}
  if front then parts[1] = "-" .. Style.FormatGap(front.seconds, front.laps) end
  if behind then parts[#parts + 1] = "+" .. Style.FormatGap(behind.seconds, behind.laps) end
  return #parts > 0 and table.concat(parts, "   |   ") or "--"
end

-- data: positions and gaps from draw.lua. The numbers and the gap can each be switched off in the config
-- window.
function Simple.Draw(sim, qualiMode, w, top, bottom, data, clockText, clockColor, msg)
  Roster.Update(os.clock())
  local x1, x2 = 12, w - 12
  local footH = 0
  if S.showTimeGap then
    if msg then footH = GAP_H
    elseif qualiMode then footH = GAP_H * 1.6
    elseif data.classTotal > 1 then footH = GAP_H end
  end
  local cellH = S.showPositionLap and math.max(56, math.min(MAX_CELL_H, bottom - top - HEADER_H - footH)) or 0
  local footTop = top + HEADER_H + cellH
  local y2 = footTop + footH

  Style.Panel(x1, top, x2, y2)
  Style.Header(x1, top, x2, HEADER_H, { title = Style.SessionTitle(sim), clock = clockText, clockColor = clockColor })
  if cellH > 0 then drawCells(x1, x2, top + HEADER_H, footTop, data) end
  if footH == 0 then return end

  if cellH > 0 then Style.Box(x1 + 4, footTop - 0.5, x2 - 4, footTop + 0.5, Style.LINE) end
  if msg then
    Style.Message(x1, footTop, x2, y2, msg, 16, 3, ui.CornerFlags and ui.CornerFlags.Bottom)
  elseif qualiMode then
    drawQualiBest(x1, x2, footTop, data)
  else
    Style.Text(gapText(sim, data), 16, (x1 + x2) / 2, (footTop + y2) / 2, Style.WHITE, 0.5)
  end
end

return Simple

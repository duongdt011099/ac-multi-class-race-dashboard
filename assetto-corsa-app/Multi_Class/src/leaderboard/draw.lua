-- Leaderboard window drawing (lap / overall / class panels and the bottom status panel).
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local Positions = require("src/leaderboard/positions")
local TimedRace = require("src/timed_race")
local SessionTimeUp = require("src/session_time_up")
local Extended = require("src/leaderboard/extended")
local SingleRow = require("src/leaderboard/single_row")
local Hud = require("src/hud")
local T = require("src/i18n")
local LapValidity = require("src/lap_validity")

local M = {}

local sFormat = string.format

local hasDWrite = (type(ui.pushDWriteFont) == "function" and type(ui.dwriteText) == "function")

-- Bahnschrift (shipped with Windows 10+) gives the numbers a clean, modern DIN look; labels use
-- Segoe UI Semibold. DirectWrite falls back to its default face if a family is missing.
local FONTS = {
  num = "Bahnschrift;Weight=SemiBold",
  label = "Segoe UI;Weight=SemiBold",
  head = "Bahnschrift;Weight=Bold",
  clock = "Technology:./fonts",
}

local function fontFor(name)
  return FONTS[name or "num"] or FONTS.num
end

function M.MeasureBoldText(text, fontSize, fontName)
  if hasDWrite then
    ui.pushDWriteFont(fontFor(fontName))
    local s = ui.measureDWriteText(text, fontSize)
    ui.popDWriteFont()
    return s
  end
  return ui.measureText(text)
end

-- Soft drop shadow under leaderboard text, so it stays readable on the see-through background.
-- Only switched on while the leaderboard draws (other windows keep plain text).
local TEXT_SHADOW = rgbm(0, 0, 0, 0.55)
local shadowOn = false

function M.DrawBoldText(text, centerX, centerY, fontSize, color, fontName)
  if not hasDWrite then
    local size = ui.measureText(text)
    ui.setCursor(vec2(centerX - size.x / 2, centerY - size.y / 2))
    if color then
      ui.textColored(text, color)
    else
      ui.text(text)
    end
    return size.y
  end
  ui.pushDWriteFont(fontFor(fontName))
  local size = ui.measureDWriteText(text, fontSize)
  local pos = vec2(centerX - size.x / 2, centerY - size.y / 2)
  if shadowOn then
    local o = math.max(1, fontSize / 18)
    ui.dwriteDrawText(text, fontSize, vec2(pos.x + o, pos.y + o), TEXT_SHADOW)
  end
  ui.setCursor(pos)
  if color then
    ui.dwriteText(text, fontSize, color)
  else
    ui.dwriteText(text, fontSize)
  end
  ui.popDWriteFont()
  return size.y
end

-- Text with a black outline: the same glyph drawn around the real one in 8 directions.
local OUTLINE = rgbm(0, 0, 0, 1)
local function drawOutlined(ch, fontSize, x, y, color, thickness)
  for dx = -1, 1 do
    for dy = -1, 1 do
      if dx ~= 0 or dy ~= 0 then
        ui.dwriteDrawText(ch, fontSize, vec2(x + dx * thickness, y + dy * thickness), OUTLINE)
      end
    end
  end
  ui.dwriteDrawText(ch, fontSize, vec2(x, y), color)
end

-- Clock drawn in fixed cells: every digit gets the width of a "0", with a faint "0" behind it and the
-- real digit right-aligned in the cell, so a narrow "1" never makes the time shift sideways.
function M.DrawClock(text, centerX, centerY, fontSize, color)
  if not hasDWrite then return M.DrawBoldText(text, centerX, centerY, fontSize, color) end
  ui.pushDWriteFont(FONTS.clock)
  local zero = ui.measureDWriteText("0", fontSize)
  local colon = ui.measureDWriteText(":", fontSize)
  local cells, total = {}, 0
  for i = 1, #text do
    local w = text:sub(i, i):match("%d") and zero.x or colon.x
    cells[i] = w
    total = total + w
  end
  local ghost = rgbm(color.r, color.g, color.b, 0.1)
  local thickness = math.max(1, fontSize / 28)
  local x, y = centerX - total / 2, centerY - zero.y / 2
  for i = 1, #text do
    local ch = text:sub(i, i)
    local m = ui.measureDWriteText(ch, fontSize)
    if ch:match("%d") then
      ui.dwriteDrawText("0", fontSize, vec2(x, y), ghost)
      drawOutlined(ch, fontSize, x + cells[i] - m.x, y, color, thickness)
    else
      drawOutlined(ch, fontSize, x + (cells[i] - m.x) / 2, y, color, thickness)
    end
    x = x + cells[i]
  end
  ui.popDWriteFont()
end

local MeasureBoldText = M.MeasureBoldText
local DrawBoldText = M.DrawBoldText

-- The lane the human car should hold during the formation, from its starting grid slot parity and
-- the current pole-side setting. nil when the slot is unknown.
function M.GetPlayerLaneSide()
  -- Started from the double-file point: the lane the car was put in (+1 = right), not its grid side.
  local state = S.rollingShortStart and S.rollingStartCars[0]
  if state then return (state.startSide or 1) > 0 and "RIGHT" or "LEFT" end
  local pos = S.rollingStartGridPositions[0]
  if type(pos) ~= "number" or pos <= 0 then return nil end
  local isOdd = (pos % 2 == 1)
  if S.rollingStartPoleOnRight then
    return isOdd and "RIGHT" or "LEFT"
  end
  return isOdd and "LEFT" or "RIGHT"
end

local function greenRecently(player, sim)
  return player.greenAt and type(sim.time) == "number" and sim.time / 1000 - player.greenAt <= 4
end

-- Each display returns its text, its colour and a key that names it in any language ("greenGo",
-- "green", "yellow", "single", "double", "ready", "unavailable"): code decides on the key, never the text.
local function rollingFormationDisplay(sim)
  local player = S.rollingStartCars[0]
  if player and player.green then
    if greenRecently(player, sim) then
      return T.t("lb.greenGo"), rgbm(0.25, 1.0, 0.35, 1), "greenGo"
    end
    return nil, nil, nil
  end
  if player.enteredPhase2 then return T.t("lb.doubleFile"), rgbm(1.0, 0.75, 0.25, 1), "double" end
  return T.t("lb.singleFile"), rgbm(1.0, 0.75, 0.25, 1), "single"
end

function M.GetRollingStartDisplay(sim)
  local state = S.rollingStartState
  if state ~= "staged" and state ~= "rolling" then
    if S.yellowPlayerActive then
      return T.t("lb.yellow"), rgbm(1.0, 0.9, 0.1, 1), "yellow"
    elseif (S.yellowGreenUntil or 0) > (S.yellowClock or 0) then
      return T.t("lb.green"), rgbm(1, 1, 1, 1), "green"
    end
  end
  -- Why a qualifying / practice lap gets no time, right when it happens.
  if Sess.IsQualiPracticeMode(sim) then
    local notice = LapValidity.PlayerNotice()
    if notice == "cut" then return T.t("lb.trackCut"), rgbm(1.0, 0.45, 0.35, 1), "cut" end
    if notice == "out" then return T.t("lb.outLap"), rgbm(0.75, 0.80, 0.90, 1), "outLap" end
  end
  if state == "staged" then
    return T.t("lb.rollingReady"), rgbm(1.0, 0.75, 0.25, 1), "ready"
  end

  if state == "complete" then
    local player = S.rollingStartCars[0]
    if player and greenRecently(player, sim) then
      return T.t("lb.greenGo"), rgbm(0.25, 1.0, 0.35, 1), "greenGo"
    end
    return nil, nil, nil
  end

  if state == "unavailable" then
    return T.t("lb.rollingUnavailable"), rgbm(1.0, 0.55, 0.25, 1), "unavailable"
  end

  if state == "rolling" then
    return rollingFormationDisplay(sim)
  end

  return nil, nil
end

local function fitBigSize(layout, bigText)
  local panelW, panelH = layout.panelW, layout.panelH
  local bigSize = math.max(12, math.floor(panelH * 0.5))
  local bigW = MeasureBoldText(bigText, bigSize).x
  if bigW > panelW * 0.9 then
    bigSize = math.max(12, math.floor(bigSize * (panelW * 0.9) / bigW))
  end
  local bigH = MeasureBoldText(bigText, bigSize).y
  local bigMaxHalf = panelH * 0.22
  if bigH / 2 > bigMaxHalf then
    bigSize = math.max(12, math.floor(bigSize * bigMaxHalf / (bigH / 2)))
  end
  return bigSize
end

-- Leaderboard cards follow a TV timing-graphics look (WEC / IMSA style): dark panels with small
-- rounded corners (opacity set in the config window), a thin hairline rim, accent bars and label tabs.
-- Only rounded rectangles and lines are used: CSP draws them anti-aliased, while filled quads come
-- out with jagged edges.
-- Cards drawn with an explicit fill (flag colours, config window, banners) stay solid.
local CARD_RADIUS = 4
local DIM_TEXT = rgbm(0.62, 0.66, 0.74, 1)
local GLASS_TINT = { r = 0.025, g = 0.028, b = 0.04 }
local GLASS_RIM = rgbm(1, 1, 1, 0.08)
local TAB_TEXT = rgbm(0.04, 0.04, 0.06, 1)
local hasGradient = type(ui.drawRectFilledMultiColor) == "function"

-- Vertical gradient (top colour to bottom colour). Both top corners share a colour and both bottom
-- corners share one, so the result does not depend on the corner order of the API.
local function drawVGradient(x1, y1, x2, y2, top, bottom)
  if not hasGradient or y2 <= y1 then return end
  ui.drawRectFilledMultiColor(vec2(x1, y1), vec2(x2, y2), top, top, bottom, bottom)
end

local function glassFill()
  local a = S.leaderboardOpacity or 0.55
  return rgbm(GLASS_TINT.r, GLASS_TINT.g, GLASS_TINT.b, a)
end

-- An outline is drawn only when asked for (the blinking yellow flag).
local function drawCard(x1, y1, x2, y2, fill, border)
  if fill then
    ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), fill, CARD_RADIUS)
  else
    local a = S.leaderboardOpacity or 0.55
    ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), glassFill(), CARD_RADIUS)
    -- A little darker toward the bottom for depth.
    drawVGradient(x1 + 1, y1 + (y2 - y1) * 0.4, x2 - 1, y2 - 1, rgbm(0, 0, 0, 0), rgbm(0, 0, 0, 0.18 * a))
    ui.drawRect(vec2(x1, y1), vec2(x2, y2), GLASS_RIM, CARD_RADIUS, nil, 1)
  end
  if border then
    ui.drawRect(vec2(x1, y1), vec2(x2, y2), border, CARD_RADIUS, nil, 2)
  end
end

-- Flat accent bar across the top edge of a card.
local function drawAccentTop(x1, y1, x2, accent)
  ui.drawRectFilled(vec2(x1, y1), vec2(x2, y1 + 3), accent, CARD_RADIUS, ui.CornerFlags and ui.CornerFlags.Top)
end

local function withAlpha(color, a)
  return rgbm(color.r, color.g, color.b, a)
end

-- Accent bar (a rounded rectangle). corners: optional ui.CornerFlags value, all corners by default.
local function drawBar(x1, y1, x2, y2, color, corners, radius)
  ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), color, radius or CARD_RADIUS, corners)
end
local LEFT_CORNERS = ui.CornerFlags and ui.CornerFlags.Left

-- Dark text on light colours, white on dark ones.
local function textOn(color)
  local lum = 0.299 * color.r + 0.587 * color.g + 0.114 * color.b
  return lum > 0.55 and TAB_TEXT or rgbm(1, 1, 1, 1)
end

-- A rounded label tab (x, y = top-left corner, height th) filled with fill, holding text. Returns
-- its width.
local function drawTab(x, y, th, text, fontSize, fill)
  local m = M.MeasureBoldText(text, fontSize, "head")
  local w = m.x + 18
  drawBar(x, y, x + w, y + th, fill)
  local wasShadow = shadowOn
  shadowOn = false
  M.DrawBoldText(text, x + 9 + m.x / 2, y + th / 2, fontSize, textOn(fill), "head")
  shadowOn = wasShadow
  return w
end

-- Shared with the configuration window so both use the same card styling.
M.DrawCard = drawCard
M.WithAlpha = withAlpha
M.DrawAccentTop = drawAccentTop
M.DrawVGradient = drawVGradient
M.DrawBar = drawBar
M.DrawTab = drawTab
M.TextOn = textOn

local TAB_H = 22

local function drawPanel(layout, x, title, bigText, totalText, color, accent)
  local panelW, panelTop, panelH, columnBottom = layout.panelW, layout.panelTop, layout.panelH, layout.columnBottom
  local cx = x + panelW / 2
  accent = accent or color

  drawCard(x, panelTop, x + panelW, columnBottom)
  -- Header: tab in the accent colour with the title, a hairline under it.
  ui.drawRectFilled(vec2(x + 1, panelTop + 1), vec2(x + panelW - 1, panelTop + TAB_H), rgbm(1, 1, 1, 0.04))
  drawTab(x + 4, panelTop + 3, TAB_H - 6, title, 11, accent)
  ui.drawLine(vec2(x, panelTop + TAB_H), vec2(x + panelW, panelTop + TAB_H), withAlpha(accent, 0.55), 1)

  local bodyTop = panelTop + TAB_H
  local bigCy = bodyTop + (columnBottom - bodyTop) * 0.45
  local bigSize = fitBigSize(layout, bigText)
  local drawnBigH = DrawBoldText(bigText, cx, bigCy, bigSize, color)

  if totalText then
    local label = "/ " .. totalText
    local totalSize = MeasureBoldText(label, 14)
    local totalCy = math.min(bigCy + drawnBigH / 2 + 6 + totalSize.y / 2, columnBottom - totalSize.y / 2 - 6)
    DrawBoldText(label, cx, totalCy, 14, DIM_TEXT)
  end
end

local function computeLayout()
  local w = ui.windowWidth()
  local h = ui.windowHeight()
  local layout = { w = w, h = h, padX = 12, gap = 16, panelTop = 8, gapPanelH = 46 }
  -- Timed race: a clock panel sits above the position panels, which move down to make room.
  layout.timePanelH = 62
  -- The clock panel is always there (race countdown, race elapsed time, or the practice / qualifying
  -- time left), so the position panels keep the same height in every session.
  layout.panelTop = 8 + layout.timePanelH + 10
  layout.panelW = (w - 2 * layout.padX - 2 * layout.gap) / 3
  layout.gapPanelTop = h - 8 - layout.gapPanelH
  -- Without the position panels, the bottom panel sits right under the clock instead.
  if not S.showPositionLap then
    layout.gapPanelTop = layout.panelTop
  end
  layout.columnBottom = layout.gapPanelTop - 10
  layout.panelH = layout.columnBottom - layout.panelTop
  return layout
end

-- Title of the CLASS panel: the player's class as named in the dashboard (uppercase to match the other titles).
local function playerClassTitle()
  local key = S.displayClass[0]
  if not key then return T.t("lb.class") end
  for _, name in ipairs(S.releaseClasses) do
    if "class" .. string.lower(name) == key then return T.Upper(name) end
  end
  return T.t("lb.class")
end

local function drawTopPanels(layout, data)
  local padX, panelW, gap = layout.padX, layout.panelW, layout.gap
  local lapTotalText = (data.totalLaps or 0) > 0 and sFormat("%d", data.totalLaps) or nil
  -- Timed race: until the final lap is known the panel counts the race clock down instead.
  local overallText = data.overallPos and sFormat("%d", data.overallPos) or "-"
  local classText = data.classPos and sFormat("%d", data.classPos) or "-"
  -- The formation lap is not counted: the panel reads "-" until the player crosses the line for
  -- the first time, and the racing laps then start at 1.
  local lapText = data.formationLap and "-" or sFormat("%d", math.max(1, data.currentLap))
  -- A single class on the grid makes the CLASS panel redundant: LAP and POSITION share the width.
  local singleClass = (data.classTotal or 0) <= 1
  if singleClass then
    panelW = (layout.w - 2 * padX - gap) / 2
    layout = setmetatable({ panelW = panelW }, { __index = layout })
  end
  drawPanel(layout, padX, T.t("lb.lap"), lapText, lapTotalText, rgbm(0.95, 0.96, 1, 1), rgbm(0.40, 0.68, 1.0, 1))
  drawPanel(layout, padX + panelW + gap, singleClass and T.t("lb.position") or T.t("lb.overall"), overallText,
      sFormat("%d", data.totalCars), rgbm(0.95, 0.96, 1, 1), rgbm(1.0, 0.72, 0.28, 1))
  if singleClass then return end
  if data.classTotal > 0 then
    drawPanel(layout, padX + 2 * (panelW + gap), playerClassTitle(), classText, sFormat("%d", data.classTotal),
        rgbm(0.45, 1.0, 0.55, 1), rgbm(0.30, 0.90, 0.45, 1))
  else
    drawPanel(layout, padX + 2 * (panelW + gap), T.t("lb.class"), "-", T.t("lb.noClass"),
        rgbm(0.55, 0.55, 0.6, 1), rgbm(0.45, 0.47, 0.55, 1))
  end
end

local YELLOW_FLAG_FILL = rgbm(252 / 255, 221 / 255, 9 / 255, 1)
local YELLOW_FLAG_BORDER = rgbm(1.0, 0.93, 0.45, 1)
local YELLOW_FLAG_TEXT = rgbm(0, 0, 0, 1)
local YELLOW_BLINK_HALF_SECONDS = 0.5

-- The yellow panel blinks: solid yellow with black text, then dark with yellow text.
local function yellowBlinkOn()
  return math.floor((S.yellowClock or 0) / YELLOW_BLINK_HALF_SECONDS) % 2 == 0
end
local GREEN_FLAG_FILL =rgbm(7 / 255, 137 / 255, 48 / 255, 1)
local GREEN_FLAG_BORDER = rgbm(0.30, 0.72, 0.42, 1)
local GREEN_FLAG_TEXT = rgbm(1, 1, 1, 1)

local function drawBottomPanelBox(layout, flag)
  local gapPanelRight = layout.w - layout.padX
  local fill, border = nil, nil
  if flag == "yellow" then
    if yellowBlinkOn() then
      fill = YELLOW_FLAG_FILL
    else
      border = YELLOW_FLAG_FILL
    end
  elseif flag == "green" then
    fill = GREEN_FLAG_FILL
  end
  local top = layout.gapPanelTop
  local bottom = top + layout.gapPanelH
  drawCard(layout.padX, top, gapPanelRight, bottom, fill, border)
  if not flag then
    -- Flat accent strip on the left edge for the neutral state.
    drawBar(layout.padX, top, layout.padX + 4, bottom, rgbm(0.40, 0.68, 1.0, 1), LEFT_CORNERS)
  end
end

local function drawRollingText(layout, text, color, flag)
  local w, padX = layout.w, layout.padX
  drawBottomPanelBox(layout, flag)
  if flag == "yellow" then
    color = yellowBlinkOn() and YELLOW_FLAG_TEXT or YELLOW_FLAG_FILL
  elseif flag == "green" then color = GREEN_FLAG_TEXT end
  local size = MeasureBoldText(text, 17)
  local fontSize = size.x > (w - 2 * padX - 24)
      and math.max(12, math.floor(17 * (w - 2 * padX - 24) / size.x))
      or 17
  DrawBoldText(text, w / 2, layout.gapPanelTop + layout.gapPanelH / 2, fontSize, color)
end

local function drawQualiBest(layout, data)
  local w, padX = layout.w, layout.padX
  local posY = layout.gapPanelTop + layout.gapPanelH / 2
  drawBottomPanelBox(layout)

  local fastLap = data.classFastestMs and U.FormatLapMs(data.classFastestMs) or "--:--.---"
  local cutMs = LapValidity.PlayerCutLapMs()
  local myLap = data.playerBestMs and U.FormatLapMs(data.playerBestMs)
      or cutMs and T.t("lb.cutLap", U.FormatLapMs(cutMs)) or "--:--.---"

  local maxW = w - 2 * padX - 24
  local gFs = 15
  local fastRow = T.t("lb.fastest") .. "  " .. fastLap
  local myRow = T.t("lb.you") .. "      " .. myLap
  local need = math.max(MeasureBoldText(fastRow, gFs).x, MeasureBoldText(myRow, gFs).x)
  if need > maxW then
    gFs = math.max(12, math.floor(gFs * maxW / need))
  end

  DrawBoldText(fastRow, w / 2, posY - (math.floor(gFs / 2) + 1), gFs, rgbm(0.35, 0.95, 0.45, 1))
  DrawBoldText(myRow, w / 2, posY + (math.floor(gFs / 2) + 1), gFs, rgbm(0.95, 0.95, 1, 1))
end

-- seconds, laps: as returned by RaceOrder.Gap. A gap of a lap or more is shown in whole laps
-- (1 LAP, 2 LAPS, ...).
local function formatGapSeconds(seconds, laps)
  if laps then return T.tn("lb.laps", laps) end
  seconds = math.abs(seconds or 0)
  if seconds >= 60 then
    local mins = math.floor(seconds / 60)
    local secs = math.floor(seconds % 60 + 0.5)
    if secs == 60 then
      mins = mins + 1
      secs = 0
    end
    return sFormat("%dm%02ds", mins, secs)
  end
  if seconds >= 10 then
    return sFormat("%.0fs", seconds)
  end
  return sFormat("%.1fs", seconds)
end

local function buildGapText(sim, data)
  local gapStr = "--"
  local gapColor = rgbm(0.55, 0.55, 0.6, 0.9)
  if not sim.isSessionStarted then return gapStr, gapColor end
  -- The labels read the other way round to the usual convention: "-" for the car ahead (time to
  -- make up) and "+" for the car behind. The position (ahead first) is unchanged. Cars sitting in
  -- the pits are skipped when the gaps are computed, so a pitted car never shows up here.
  local gapFront, gapBehind = data.gapFront, data.gapBehind
  if data.stopped then
    gapStr = T.t("lb.carStopped")
    gapColor = rgbm(1.0, 0.7, 0.35, 1)
  else
    local frontStr = gapFront and ("-" .. formatGapSeconds(gapFront.seconds, gapFront.laps))
    local behindStr = gapBehind and ("+" .. formatGapSeconds(gapBehind.seconds, gapBehind.laps))
    if frontStr and behindStr then
      gapStr = frontStr .. " / " .. behindStr
    else
      gapStr = frontStr or behindStr or gapStr
    end
  end
  return gapStr, gapColor
end

local function drawGapPanel(layout, sim, data)
  local w, padX = layout.w, layout.padX
  local gapStr, gapColor = buildGapText(sim, data)
  drawBottomPanelBox(layout)

  local gFs = 20
  local gSize = MeasureBoldText(gapStr, gFs)
  if gSize.x > (w - 2 * padX - 24) then
    gFs = math.max(12, math.floor(gFs * (w - 2 * padX - 24) / gSize.x))
  end
  DrawBoldText(gapStr, w / 2, layout.gapPanelTop + layout.gapPanelH / 2, gFs, gapColor)
end

-- Full-width clock panel above the LAP / OVERALL / CLASS panels: time left in a timed race or in
-- practice / qualifying, elapsed time in a lap race.
local function timePanelText(sim)
  if Sess.IsRaceMode(sim) then
    if TimedRace.IsTimedRace() then
      local color = S.timedRaceTimeUp and rgbm(1.0, 0.85, 0.25, 1) or rgbm(0.95, 0.96, 1, 1)
      return TimedRace.FormatClock(TimedRace.SecondsLeft()), color
    end
    return TimedRace.FormatClock(S.timedRaceSeconds or 0), rgbm(0.95, 0.96, 1, 1)
  end
  local ok, left = pcall(function() return sim.sessionTimeLeft end)
  local seconds = (ok and type(left) == "number" and left > 0) and left / 1000 or 0
  local color = SessionTimeUp.IsTimeUp() and rgbm(1.0, 0.85, 0.25, 1) or rgbm(0.95, 0.96, 1, 1)
  return TimedRace.FormatClock(seconds), color
end

local function drawTimePanel(layout, sim)
  local x1, x2 = layout.padX, layout.w - layout.padX
  local y1, y2 = 8, 8 + layout.timePanelH
  local accent = rgbm(0.93, 0.16, 0.20, 1)
  drawCard(x1, y1, x2, y2)
  -- Red bar on the left edge, like the session clock of a TV timing tower.
  drawBar(x1, y1, x1 + 4, y2, accent, LEFT_CORNERS)

  local text, color = timePanelText(sim)
  local cy = (y1 + y2) / 2 + 1
  local cx = layout.w / 2
  M.DrawClock(text, cx, cy, 50, color)
end

-- Which flag colours the message panel: "green", "yellow" or nil.
local function flagFor(rollingKey, rollingActive)
  if rollingKey == "greenGo" then return "green" end
  if not rollingActive then
    if S.yellowPlayerActive == true then return "yellow" end
    if (S.yellowGreenUntil or 0) > (S.yellowClock or 0) then return "green" end
  end
  return nil
end

-- Flag / rolling-start message in the bottom panel (yellow and green flags colour the whole panel).
local function drawBottomMessage(layout, rollingText, rollingColor, rollingActive, rollingKey)
  drawRollingText(layout, rollingText, rollingColor, flagFor(rollingKey, rollingActive))
end

-- Same message as a band inside the extended leaderboard's single panel.
local function drawMessageBand(x1, y1, x2, y2, text, color, flag)
  local bottomFlag = ui.CornerFlags and ui.CornerFlags.Bottom
  local textColor = color
  if flag == "yellow" then
    if yellowBlinkOn() then
      ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), YELLOW_FLAG_FILL, CARD_RADIUS, bottomFlag)
      textColor = YELLOW_FLAG_TEXT
    else
      textColor = YELLOW_FLAG_FILL
    end
  elseif flag == "green" then
    ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), GREEN_FLAG_FILL, CARD_RADIUS, bottomFlag)
    textColor = GREEN_FLAG_TEXT
  end
  local fontSize = 14
  local size = MeasureBoldText(text, fontSize)
  local maxW = x2 - x1 - 24
  if size.x > maxW then fontSize = math.max(10, math.floor(fontSize * maxW / size.x)) end
  DrawBoldText(text, (x1 + x2) / 2, (y1 + y2) / 2, fontSize, textColor)
end

local function collectData(qualiMode)
  local data = {}
  if qualiMode then
    data.overallPos, data.totalCars, data.classPos, data.classTotal, data.classFastestMs, data.playerBestMs = Positions.GetPlayerPositionsQuali()
    data.currentLap, data.totalLaps, data.stopped, data.formationLap = Positions.GetCurrentLapInfo()
  else
    data.overallPos, data.totalCars, data.classPos, data.classTotal, data.gapFront, data.gapBehind,
      data.currentLap, data.totalLaps, data.stopped, data.formationLap = Positions.GetPlayerPositions()
  end
  return data
end

function M.Leaderboard(dt)
  -- The whole app is off while "Enable Multiple Class Race" is unchecked.
  if Sess.AppDisabled() then return end
  local sim = ac.getSim()
  local layout = computeLayout()

  local qualiMode = Sess.IsQualiPracticeMode()
  local rollingText, rollingColor, rollingKey = M.GetRollingStartDisplay(sim)
  local data = collectData(qualiMode)

  -- During the rolling formation the engine classification is not meaningful yet, so hold the
  -- positions until every class has gone green (rollingStartState == "complete").
  local rollingActive = (S.rollingStartState == "staged" or S.rollingStartState == "rolling")
  if rollingActive then
    data.overallPos, data.classPos, data.gapFront, data.gapBehind = nil, nil, nil, nil
  end

  -- "Show leaderboard" unchecked: the window stays empty.
  -- The single row style is drawn on the screen itself (drawSingleRow), not in this window.
  if not S.showLeaderboard or S.leaderboardStyle == "row" then return end

  if S.leaderboardStyle == "extended" then
    -- One panel: race clock, the class table and the flag / rolling-start message.
    local clockText, clockColor = timePanelText(sim)
    local msg = rollingText and { text = rollingText, color = rollingColor, flag = flagFor(rollingKey, rollingActive) } or nil
    shadowOn = true
    Extended.Draw({ DrawCard = drawCard, FormatGap = formatGapSeconds, DrawClock = M.DrawClock, DrawMessage = drawMessageBand,
        DrawAccentTop = drawAccentTop, DrawVGradient = drawVGradient, DrawBar = drawBar, DrawTab = drawTab,
        TextOn = textOn }, sim,
        qualiMode, layout.w, 8, layout.h - 8, clockText, clockColor, msg)
    shadowOn = false
    return
  end

  shadowOn = true
  M.DrawSimple(layout, sim, data, qualiMode, rollingText, rollingColor, rollingActive, rollingKey)
  shadowOn = false
end

function M.DrawSimple(layout, sim, data, qualiMode, rollingText, rollingColor, rollingActive, rollingKey)
  drawTimePanel(layout, sim)

  if S.showPositionLap then
    drawTopPanels(layout, data)
  end

  if not S.showTimeGap then
    -- Bottom panel fully hidden: no gap, rolling-start / flag message or qualifying best.
    return
  end

  if rollingText then
    drawBottomMessage(layout, rollingText, rollingColor, rollingActive, rollingKey)
  elseif qualiMode then
    drawQualiBest(layout, data)
  elseif data.classTotal > 1 then
    drawGapPanel(layout, sim, data)
  end
end

-- Single row style, on the shared HUD layer. S.leaderboardOpened is only set while a valid live session
-- runs, so it follows the same rules as the leaderboard window.
local function drawSingleRow(mode)
  if mode ~= "game" or not S.showLeaderboard or S.leaderboardStyle ~= "row" then return end
  if not S.leaderboardOpened or Sess.AppDisabled() then return end
  local sim = ac.getSim()
  if sim.isInMainMenu then return end
  local text, color, key = M.GetRollingStartDisplay(sim)
  local rollingActive = S.rollingStartState == "staged" or S.rollingStartState == "rolling"
  local msg = text and { text = text, color = color, flag = flagFor(key, rollingActive), blinkOn = yellowBlinkOn() } or nil
  local clockText, clockColor = timePanelText(sim)
  SingleRow.Draw({ FormatGap = formatGapSeconds, TextOn = textOn }, sim,
      Sess.IsQualiPracticeMode(), clockText, clockColor, msg)
end

local hudAdded = false
function M.Init()
  if hudAdded then return end
  hudAdded = true
  Hud.Add("single row leaderboard", drawSingleRow)
end

return M

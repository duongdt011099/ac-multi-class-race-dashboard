-- Configuration window (script.clConfig body).
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local Classes = require("src/classes/manager")
local Writer = require("src/export/writer")
local Exporter = require("src/export/exporter")
local Audio = require("src/audio")
local RCtl = require("src/rolling/control")
local AITuning = require("src/ai/tuning")
local T = require("src/i18n")
local UT = require("src/ui_text")

local Config = {}

local sFormat = string.format
local colX = 24
local MUTED = rgbm(0.6, 0.6, 0.7, 1)

local Draw = require("src/leaderboard/draw")
local LeaderboardWindows = require("src/leaderboard/windows")

local CARD_MARGIN = 24      -- gap between the window edge and the cards (the panel padding)
local CARD_PAD_TOP = 34     -- room for the section title inside a card
-- Motorsport broadcast palette: near-black surfaces, hairline borders, small rounded corners, red
-- accent bars and a single red highlight colour.
local ACCENT_BLUE = rgbm(0.93, 0.16, 0.20, 1)   -- the dashboard red (name kept; it is the main accent)
local SURFACE = rgbm(0.06, 0.062, 0.075, 0.85)
local SURFACE_BORDER = rgbm(0.17, 0.17, 0.20, 1)
local HEADER_BAND = rgbm(1, 1, 1, 0.035)
local TITLE_TEXT = rgbm(0.92, 0.93, 0.96, 1)
-- The panel and the cards are mostly opaque so the game still shows through a little.
local PANEL_BG = rgbm(0.022, 0.022, 0.028, 0.88)
local HEADER_BG = rgbm(0.075, 0.075, 0.09, 0.95)

-- Card heights measured on the previous frame (a card is drawn before its content, so it needs
-- last frame's height; the one-frame lag is not visible).
local sectionHeights = {}

local function drawBackgroundAndTitle(w, h)
  -- Main panel: square, inset from the window edge, with a hairline border.
  ui.drawRectFilled(vec2(6, 6), vec2(w - 6, h - 6), PANEL_BG, 0)
  ui.drawRect(vec2(6, 6), vec2(w - 6, h - 6), SURFACE_BORDER, 0, nil, 1)

  -- Measure the title block first so the header band can be drawn behind it.
  local titleText = "MULTIPLE CLASS RACE"   -- the app's name stays as it is in every language
  ui.pushFont(ui.Font.Title)
  local titleSize = ui.measureText(titleText)
  ui.popFont()
  UT.PushFont("small")
  local subText = T.Upper(T.t("cfg.subtitle"))
  local subSize = UT.Measure(subText)
  UT.PopFont()

  local titleY = 20
  local subY = titleY + titleSize.y + 2
  local headerBottom = subY + subSize.y + 14

  -- Header band: a red bar beside the title and a thin red base line.
  ui.drawRectFilled(vec2(7, 7), vec2(w - 7, headerBottom), HEADER_BG, 0)
  Draw.DrawBar(24, titleY + 2, 28, subY + subSize.y - 1, ACCENT_BLUE, nil, 2)
  ui.drawRectFilled(vec2(7, headerBottom), vec2(w - 7, headerBottom + 2), ACCENT_BLUE, 0)

  local textX = 38
  ui.pushFont(ui.Font.Title)
  ui.setCursor(vec2(textX, titleY))
  ui.text(titleText)
  ui.popFont()

  UT.PushFont("small")
  ui.setCursor(vec2(textX + 1, subY))
  UT.Text(subText, Draw.WithAlpha(ACCENT_BLUE, 1))
  UT.PopFont()

  return headerBottom + 18
end

-- Column layout for the current frame: every card has a column (sec.col) and the cards of a column
-- stack top to bottom, each as tall as its own content. The window is COLS cards wide.
local COLS = 2
local layout = { cols = COLS, cardW = 0, baseX = 0 }
local COL_GAP = 14
local ROW_GAP = 14

local function beginColumns(w)
  layout.cols = COLS
  layout.cardW = (w - 2 * CARD_MARGIN - (layout.cols - 1) * COL_GAP) / layout.cols
end

-- Draws one titled card (x1..x2, y0..y0+height) around the content produced by fn, and returns the
-- height its content actually needed.
local function drawSection(sec, x1, y0, height)
  local x2 = x1 + layout.cardW
  Draw.DrawCard(x1, y0, x2, y0 + height, SURFACE)
  ui.drawRect(vec2(x1, y0), vec2(x2, y0 + height), SURFACE_BORDER, 4, nil, 1)
  -- Header band with a small red marker before the title, like a timing-graphics label.
  ui.drawRectFilled(vec2(x1 + 1, y0 + 1), vec2(x2 - 1, y0 + 30), HEADER_BAND, 4, ui.CornerFlags and ui.CornerFlags.Top)
  ui.drawLine(vec2(x1, y0 + 30), vec2(x2, y0 + 30), SURFACE_BORDER, 1)

  colX = x1 + 12
  UT.PushFont("small")
  local secTitle = T.Upper(sec.title)
  if T.IsRightToLeft() then
    Draw.DrawBar(x2 - 15, y0 + 8, x2 - 12, y0 + 23, ACCENT_BLUE, nil, 1.5)
    ui.setCursor(vec2(x2 - 22 - UT.Measure(secTitle).x, y0 + 8))
  else
    Draw.DrawBar(x1 + 12, y0 + 8, x1 + 15, y0 + 23, ACCENT_BLUE, nil, 1.5)
    ui.setCursor(vec2(colX + 10, y0 + 8))
  end
  UT.Text(secTitle, TITLE_TEXT)
  UT.PopFont()

  -- Line breaks inside the card return to the indent, so move it to this column.
  local indent = colX - layout.baseX
  if indent > 0 then ui.indent(indent) else indent = 0 end
  ui.setCursor(vec2(colX, y0 + CARD_PAD_TOP + 4))
  local wrapped = type(ui.pushTextWrapPos) == "function" and type(ui.popTextWrapPos) == "function"
  if wrapped then ui.pushTextWrapPos(x2 - 12) end
  layout.innerW = layout.cardW - 24
  sec.fn(layout.cardW + 24)   -- the section functions size full-width controls as (w - 48)
  if wrapped then ui.popTextWrapPos() end
  if indent > 0 then ui.unindent(indent) end

  local used = ui.getCursor().y - y0
  sectionHeights[sec.key] = used
  return used
end

-- Lays the sections out in columns. A card is drawn before its content, so its height comes from
-- the height measured on the previous frame. Returns the y below the tallest column.
local function drawSections(sections, top)
  local colY = {}
  for c = 1, layout.cols do colY[c] = top end
  for _, sec in ipairs(sections) do
    local c = math.max(1, math.min(layout.cols, sec.col or 1))
    local x1 = CARD_MARGIN + (c - 1) * (layout.cardW + COL_GAP)
    local height = math.max(80, sectionHeights[sec.key] or 0)
    local measured = drawSection(sec, x1, colY[c], height)
    colY[c] = colY[c] + math.max(height, measured) + ROW_GAP
  end
  local bottom = top
  for c = 1, layout.cols do bottom = math.max(bottom, colY[c]) end
  return bottom
end

-- Splits text into lines no wider than maxW, measured with the current font (see ui_text.lua).
local wrapLines = UT.WrapLines

-- Checkbox whose label wraps inside the card instead of running past its edge. Returns true when
-- the box (or its label) was clicked, like ui.checkbox. The label is wrapped by hand: the later
-- lines line up under the first one, next to the box.
-- Right-to-left (Arabic) layout: rows run from the card's right edge, so checkboxes and radio buttons
-- sit on the right with their label right-aligned beside them, and an indent comes in from the right.
local rtlIndent = 0
local boxW = 25   -- width of a checkbox / radio button; measured once one has been drawn

local function rtl() return T.IsRightToLeft() end
local function rightEdge() return colX + (layout.innerW or 240) - rtlIndent - 2 end

local function indentIn(n)
  if rtl() then rtlIndent = rtlIndent + n else ui.indent(n) end
end

local function indentOut(n)
  if rtl() then rtlIndent = rtlIndent - n else ui.unindent(n) end
end

-- One line of text ending at the right edge (right-to-left), at the current line.
local function textRight(line, color, rightX)
  ui.setCursor(vec2((rightX or rightEdge()) - UT.Measure(line).x, ui.getCursor().y))
  UT.Text(line, color)
end

-- A checkbox or radio button (drawn by widget(id)) on the right with its label wrapped to its left.
local function rtlToggleRow(label, widget)
  local y = ui.getCursor().y
  local boxX = rightEdge() - boxW
  ui.setCursor(vec2(boxX, y))
  local clicked = widget("##" .. label)
  if type(ui.itemRectMin) == "function" and type(ui.itemRectMax) == "function" then
    local w = ui.itemRectMax().x - ui.itemRectMin().x
    if w > 8 and w < 60 then boxW = w end
  end
  local textRightX = boxX - 6
  local lines = wrapLines(label, math.max(60, textRightX - colX))
  local nextY = ui.getCursor().y
  ui.setCursor(vec2(textRightX - UT.Measure(lines[1]).x, y + 4))
  UT.Text(lines[1])
  if type(ui.itemClicked) == "function" and ui.itemClicked() then clicked = true end
  for i = 2, #lines do textRight(lines[i], nil, textRightX) end
  ui.setCursor(vec2(colX, math.max(nextY, ui.getCursor().y)))
  return clicked
end

local function radioRow(label, active, id)
  if not rtl() then return UT.Radio(label, active, id) end
  return rtlToggleRow(label, function(wid) return ui.radioButton(wid .. id, active) end)
end

local function checkRow(label, value)
  if rtl() then
    return rtlToggleRow(label, function(wid) return ui.checkbox(wid, value) end)
  end
  local clicked = ui.checkbox("##" .. label, value)
  ui.sameLine()
  local textX = ui.getCursor().x
  local maxW = math.max(60, (layout.innerW or 240) - (textX - colX))
  local lines = wrapLines(label, maxW)
  UT.Text(lines[1])
  if type(ui.itemClicked) == "function" and ui.itemClicked() then clicked = true end
  for i = 2, #lines do
    ui.setCursor(vec2(textX, ui.getCursor().y))
    UT.Text(lines[i])
  end
  return clicked
end

-- Rounded, softly coloured widgets. Returns how many colours / vars were pushed.
local function pushModernStyle()
  local colours = {
    { "FrameBg", rgbm(1, 1, 1, 0.07) }, { "FrameBgHovered", rgbm(1, 1, 1, 0.13) },
    { "FrameBgActive", rgbm(1, 1, 1, 0.18) },
    { "Button", rgbm(0.93, 0.16, 0.20, 0.30) }, { "ButtonHovered", rgbm(0.93, 0.16, 0.20, 0.60) },
    { "ButtonActive", rgbm(0.93, 0.16, 0.20, 0.85) },
    { "CheckMark", ACCENT_BLUE },
    { "SliderGrab", ACCENT_BLUE }, { "SliderGrabActive", rgbm(1.0, 0.35, 0.38, 1) },
    { "Header", rgbm(0.93, 0.16, 0.20, 0.25) }, { "HeaderHovered", rgbm(0.93, 0.16, 0.20, 0.40) },
  }
  local pushed = 0
  for _, entry in ipairs(colours) do
    local id = ui.StyleColor and ui.StyleColor[entry[1]]
    if id ~= nil then
      ui.pushStyleColor(id, entry[2])
      pushed = pushed + 1
    end
  end
  ui.pushStyleVar(ui.StyleVar.FrameRounding, 2)
  return pushed
end

-- Draws text wrapped to the card's inner width. Breaks at spaces, and inside a word that is too
-- long on its own (such as a folder path), so nothing runs into the next column.
local function drawWrapped(text, color)
  for _, l in ipairs(wrapLines(text, (layout.innerW or 240) - rtlIndent)) do
    if rtl() then textRight(l, color) else UT.Text(l, color) end
  end
end

-- Shortens the middle of a path ("D:\Steam\...\Multi_Class") so the drive and the last folders
-- both stay visible.
local function middleEllipsize(text, maxWidth)
  if ui.measureText(text).x <= maxWidth then return text end
  local function build(n)
    local head = math.ceil(n * 0.4)
    return text:sub(1, head) .. "..." .. text:sub(#text - (n - head) + 1)
  end
  local lo, hi = 1, #text - 1
  while lo < hi do
    local mid = math.ceil((lo + hi) / 2)
    if ui.measureText(build(mid)).x <= maxWidth then lo = mid else hi = mid - 1 end
  end
  return build(lo)
end

-- One-line path field: subtle rounded box, middle-ellipsised, full path in the tooltip.
local function drawPathField(path, color, tooltip)
  local innerW = layout.innerW or 240
  local shown = middleEllipsize(path, innerW - 16)
  local pos = ui.getCursor()
  local th = ui.measureText(shown).y
  ui.drawRectFilled(vec2(colX, pos.y), vec2(colX + innerW, pos.y + th + 10), rgbm(1, 1, 1, 0.06), 6)
  ui.setCursor(vec2(colX + 8, pos.y + 5))
  ui.textColored(shown, color or rgbm(0.92, 0.94, 1, 1))
  if ui.itemHovered() then ui.setTooltip(tooltip and (path .. "\n\n" .. tooltip) or path) end
  ui.setCursor(vec2(colX, pos.y + th + 14))
end

local function drawMusicSection(w)
  if checkRow(T.t("cfg.music"), S.rollingMusicEnabled) then
    S.rollingMusicEnabled = not S.rollingMusicEnabled
    S.storedSettings.rollingMusicEnabled = S.rollingMusicEnabled
    if not S.rollingMusicEnabled then Audio.Reset() end
  end
  S.rollingMusicVolume = C.AUDIO_VOLUME
  S.storedSettings.rollingMusicVolume = C.AUDIO_VOLUME
  ui.dummy(vec2(0, 8))
end

local function drawAutopilotSection(w)
  if checkRow(T.t("cfg.formationLap"), S.formationLapEnabled) then
    S.formationLapEnabled = not S.formationLapEnabled
    S.storedSettings.formationLapEnabled = S.formationLapEnabled
    S.autopilotEnabled = S.StoredAutopilot()
    if not S.autopilotEnabled then RCtl.SetPlayerAutopilot(false) end
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.formationLap.tip"))
  end
  -- The autopilot belongs to the formation lap: without one it is off and not offered.
  if not S.formationLapEnabled then
    ui.dummy(vec2(0, 8))
    return
  end
  indentIn(18)
  if checkRow(T.t("cfg.autopilot"), S.autopilotEnabled) then
    S.autopilotEnabled = not S.autopilotEnabled
    S.storedSettings.autopilotEnabled = S.autopilotEnabled
    if not S.autopilotEnabled then RCtl.SetPlayerAutopilot(false) end
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.autopilot.tip"))
  end
  indentOut(18)
  ui.dummy(vec2(0, 8))
end

local mapPickerColor = rgbm(1, 1, 1, 1)

-- Slider with its label inside, for a row indented by 18. The slider draws its text with the game's
-- font, so in a language that font cannot show the label goes above it and the slider shows the
-- number only. Returns the value and whether it changed, like ui.slider.
local function sliderRow(w, id, label, value, min, max, numberFormat)
  local format = label:gsub("%%", "%%%%") .. ": " .. numberFormat
  if T.NeedsDWrite() then
    if rtl() then textRight(label) else UT.Text(label) end
    format = numberFormat
  end
  -- The slider spans the card less the indent, which in right-to-left is on the right.
  if rtl() then ui.setCursor(vec2(colX, ui.getCursor().y)) end
  if ui.setNextItemWidth then ui.setNextItemWidth(math.max(160, w - 48 - 18)) end
  return ui.slider(id, value, min, max, format)
end

local LEADERBOARD_STYLES = {
  { id = "simple", label = "cfg.simple", preview = "previews/simple.png" },
  { id = "extended", label = "cfg.extended", preview = "previews/extended.png" },
  { id = "row", label = "cfg.singleRow", preview = "previews/row.png" },
}
local PREVIEW_SIZE = vec2(480, 270)   -- in the popup shown while the mouse is over an option

local function updateLeaderboardWindow()
  LeaderboardWindows.Update(not ac.getSim().isInMainMenu)
end

local function drawGeneralSection(w)
  if checkRow(T.t("cfg.autoExit"), S.autoExitAfterRace) then
    S.autoExitAfterRace = not S.autoExitAfterRace
    S.storedSettings.autoExitAfterRace = S.autoExitAfterRace
    if not S.autoExitAfterRace then S.raceExitAt = nil end
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.autoExit.tip"))
  end
  if checkRow(T.t("cfg.leaderboard"), S.showLeaderboard) then
    S.showLeaderboard = not S.showLeaderboard
    S.storedSettings.showLeaderboard = S.showLeaderboard
    updateLeaderboardWindow()
  end
  if S.showLeaderboard then
    indentIn(18)
    for _, style in ipairs(LEADERBOARD_STYLES) do
      if radioRow(T.t(style.label), S.leaderboardStyle == style.id, "lbStyle_" .. style.id) then
        S.leaderboardStyle = style.id
        S.storedSettings.leaderboardStyle = style.id
        updateLeaderboardWindow()
      end
      if ui.itemHovered() then
        UT.Tooltip(T.t(style.label .. ".tip"), style.preview, PREVIEW_SIZE)
      end
    end
    ui.dummy(vec2(0, 8))
    local opacity, opacityChanged = sliderRow(w, "##lbOpacity", T.t("cfg.opacity"),
        S.leaderboardOpacity * 100, 0, 100, "%.0f%%")
    if opacityChanged then
      S.leaderboardOpacity = math.max(0, math.min(1, opacity / 100))
      S.storedSettings.leaderboardOpacity = S.leaderboardOpacity
    end
    if ui.itemHovered() then
      UT.Tooltip(T.t("cfg.opacity.tip"))
    end
    if S.leaderboardStyle == "extended" then
      if checkRow(T.t("cfg.relative"), S.showRelative) then
        S.showRelative = not S.showRelative
        S.storedSettings.showRelative = S.showRelative
        updateLeaderboardWindow()
      end
      if ui.itemHovered() then
        UT.Tooltip(T.t("cfg.relative.tip"))
      end
    end
    if S.leaderboardStyle == "simple" then
      if checkRow(T.t("cfg.positionLap"), S.showPositionLap) then
        S.showPositionLap = not S.showPositionLap
        S.storedSettings.showPositionLap = S.showPositionLap
      end
      if checkRow(T.t("cfg.timeGap"), S.showTimeGap) then
        S.showTimeGap = not S.showTimeGap
        S.storedSettings.showTimeGap = S.showTimeGap
      end
      if ui.itemHovered() then
        UT.Tooltip(T.t("cfg.timeGap.tip"))
      end
    end
    indentOut(18)
  end
  if checkRow(T.t("cfg.map"), S.showMap) then
    S.showMap = not S.showMap
    S.storedSettings.showMap = S.showMap
    ac.setWindowOpen("cl_trackmap", S.showMap and not ac.getSim().isInMainMenu)
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.map.tip"))
  end
  if S.showMap then
    indentIn(18)
    ui.dummy(vec2(0, 10))
    if rtl() then
      -- Label on the right, the colour swatch to its left.
      local y = ui.getCursor().y
      local label = T.t("cfg.myCarColor")
      local lw = UT.Measure(label).x
      ui.setCursor(vec2(rightEdge() - lw, y + 4))
      UT.Text(label)
      ui.setCursor(vec2(rightEdge() - lw - 8 - boxW, y))
    else
      UT.Text(T.t("cfg.myCarColor"))
      ui.sameLine()
    end
    local shown = S.humanCarColor
    if not shown then
      shown = require("src/map/roster").PlayerColor(os.clock()) or rgbm(1, 1, 1, 1)
    end
    -- Clicking the swatch opens the colour picker as a popup.
    ui.colorButton("##humancarcolor", rgbm(shown.r, shown.g, shown.b, 1), ui.ColorPickerFlags.NoPicker)
    if ui.itemClicked() then
      mapPickerColor = rgbm(shown.r, shown.g, shown.b, 1)
      -- Popup above the config window; it closes when you click outside of it.
      ui.popup(function()
        local flags = ui.ColorPickerFlags.NoAlpha + ui.ColorPickerFlags.NoSidePreview
            + ui.ColorPickerFlags.PickerHueBar + ui.ColorPickerFlags.DisplayHex
        if ui.colorPicker("##humancarpicker", mapPickerColor, flags) then
          S.humanCarColor = rgbm(mapPickerColor.r, mapPickerColor.g, mapPickerColor.b, 1)
          S.storedSettings.humanCarColor = string.format("#%02x%02x%02x",
            math.floor(mapPickerColor.r * 255 + 0.5), math.floor(mapPickerColor.g * 255 + 0.5),
            math.floor(mapPickerColor.b * 255 + 0.5))
        end
        -- Also here: a click outside the popup only closes it, so the button below it needs two clicks.
        if S.humanCarColor and UT.Button(T.t("cfg.useClassColor"), "useClassColorPopup") then
          S.humanCarColor = nil
          S.storedSettings.humanCarColor = ""
          ui.closePopup()
        end
      end, { padding = vec2(10, 10) })
    end
    if ui.itemHovered() then UT.Tooltip(T.t("cfg.myCarColor.tip")) end
    if S.humanCarColor then
      if rtl() then
        -- Its own line, ending at the right edge.
        ui.setCursor(vec2(rightEdge() - UT.Measure(T.t("cfg.useClassColor")).x - 20, ui.getCursor().y + 4))
      else
        ui.sameLine()
      end
      if UT.Button(T.t("cfg.useClassColor"), "useClassColor") then
        S.humanCarColor = nil
        S.storedSettings.humanCarColor = ""
      end
    end
    indentOut(18)
  end
  if checkRow(T.t("cfg.nameTags"), S.showDriverNameTags) then
    S.showDriverNameTags = not S.showDriverNameTags
    S.storedSettings.showDriverNameTags = S.showDriverNameTags
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.nameTags.tip"))
  end
  if checkRow(T.t("cfg.formationGuide"), S.showFormationGuide) then
    S.showFormationGuide = not S.showFormationGuide
    S.storedSettings.showFormationGuide = S.showFormationGuide
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.formationGuide.tip"))
  end
  if checkRow(T.t("cfg.visibleCars"), S.limitVisibleCars) then
    S.limitVisibleCars = not S.limitVisibleCars
    S.storedSettings.limitVisibleCars = S.limitVisibleCars
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.visibleCars.tip"))
  end
  -- No slider on a grid no larger than the minimum: there is nothing to choose.
  if S.limitVisibleCars and S.driverCount > C.VISIBLE_CARS_MIN then
    indentIn(18)
    ui.dummy(vec2(0, 8))
    -- On a grid smaller than the stored number the slider shows the grid; the setting is kept.
    local count, countChanged = sliderRow(w, "##visibleCars", T.t("cfg.visibleCars.count"),
        math.min(S.visibleCarCount, S.driverCount), C.VISIBLE_CARS_MIN, S.driverCount, "%.0f")
    if countChanged then
      S.visibleCarCount = math.max(C.VISIBLE_CARS_MIN, math.min(S.driverCount, math.floor(count + 0.5)))
      S.storedSettings.visibleCarCount = S.visibleCarCount
    end
    if ui.itemHovered() then
      UT.Tooltip(T.t("cfg.visibleCars.tip"))
    end
    indentOut(18)
  end
  ui.dummy(vec2(0, 8))
end

local function drawYellowFlagSection(w)
  if checkRow(T.t("cfg.fcy"), S.yellowFlagEnabled) then
    S.yellowFlagEnabled = not S.yellowFlagEnabled
    S.storedSettings.yellowFlagEnabled = S.yellowFlagEnabled
  end
  if checkRow(T.t("cfg.blueFlag"), S.blueFlagEnabled) then
    S.blueFlagEnabled = not S.blueFlagEnabled
    S.storedSettings.blueFlagEnabled = S.blueFlagEnabled
  end
  if checkRow(T.t("cfg.flagSounds"), S.flagSoundEnabled) then
    S.flagSoundEnabled = not S.flagSoundEnabled
    S.storedSettings.flagSoundEnabled = S.flagSoundEnabled
    if not S.flagSoundEnabled then Audio.ResetFlags() end
  end
  S.flagSoundVolume = C.AUDIO_VOLUME
  S.storedSettings.flagSoundVolume = C.AUDIO_VOLUME
  ui.dummy(vec2(0, 8))
end

local function drawAISection(w)
  if checkRow(T.t("cfg.enhancedAI"), S.enhancedAIEnabled) then
    S.enhancedAIEnabled = not S.enhancedAIEnabled
    S.storedSettings.enhancedAIEnabled = S.enhancedAIEnabled
    pcall(AITuning.OnEnhancedToggled)
    U.Log("HAI: enhanced AI " .. (S.enhancedAIEnabled and "on" or "off"))
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.enhancedAI.tip"))
  end
  if checkRow(T.t("cfg.ghostQuali"), S.ghostAIInQualifying) then
    S.ghostAIInQualifying = not S.ghostAIInQualifying
    S.storedSettings.ghostAIInQualifying = S.ghostAIInQualifying
    U.Log("GHOST: ghost AI in qualifying " .. (S.ghostAIInQualifying and "on" or "off"))
  end
  if ui.itemHovered() then
    UT.Tooltip(T.t("cfg.ghostQuali.tip"))
  end
  ui.dummy(vec2(0, 8))
end

-- The classes come from the dashboard's session file, so this is a read-only summary.
local function drawClassRow(ci)
  local clsName = S.releaseClasses[ci]
  local cars = {}
  for i = 0, S.driverCount - 1 do
    if S.manualDriverClass[i] == clsName then
      local car = ac.getCarName and ac.getCarName(i) or T.t("cfg.carNumber", i + 1)
      local okDriver, driver = pcall(function() return ac.getDriverName and ac.getDriverName(i) end)
      cars[#cars + 1] = (okDriver and type(driver) == "string" and driver ~= "") and (driver .. " - " .. car) or car
    end
  end
  ui.setCursor(vec2(colX, ui.getCursor().y + 6))
  drawWrapped(clsName .. " (" .. T.tn("cfg.cars", #cars) .. ")")
  if #cars > 0 and ui.itemHovered() then
    ui.setTooltip(table.concat(cars, "\n"))
  end
end

local function drawClassList()
  if #S.releaseClasses > 0 then
    ui.setCursor(vec2(colX, ui.getCursor().y + 4))

    for ci = 1, #S.releaseClasses do
      drawClassRow(ci)
    end
  else
    ui.setCursor(vec2(colX, ui.getCursor().y))
    UT.PushFont("small")
    drawWrapped(T.t("cfg.noClasses"), rgbm(0.9, 0.7, 0.3, 1))
    UT.PopFont()
  end
end

local function drawEnduranceSection(w)
  do
    if S.driverCount > 0 then
      drawClassList()
    else
      ui.setCursor(vec2(colX, ui.getCursor().y))
      UT.PushFont("small")
      UT.Text(T.t("cfg.waitingForCars"), rgbm(0.6, 0.7, 0.9, 1))
      UT.PopFont()
    end

    ui.dummy(vec2(0, 8))
  end
end

local function drawUnsupportedMessage(w, err)
  ui.setCursor(vec2(colX, ui.getCursor().y))
  ui.pushItemWidth(w - 48)
  drawWrapped(err and T.Text(err) or T.t("cfg.unsupported"))
  ui.popItemWidth()
  ui.dummy(vec2(0, 8))
end

-- Outside the dashboard the app has nothing to configure: no controls, only a large centered notice.
local function drawNotFromDashboard(w, h)
  ui.drawRectFilled(vec2(6, 6), vec2(w - 6, h - 6), PANEL_BG, 0)
  ui.drawRect(vec2(6, 6), vec2(w - 6, h - 6), SURFACE_BORDER, 0, nil, 1)

  UT.PushFont("title")
  local lines = wrapLines(T.t("session.notFromDashboard"), w - 64)
  local lineH = UT.Measure("Ag").y + 4
  local y = math.max(24, (h - #lines * lineH) / 2)
  for _, line in ipairs(lines) do
    ui.setCursor(vec2((w - UT.Measure(line).x) / 2, y))
    UT.Text(line, rgbm(0.95, 0.55, 0.3, 1))
    y = y + lineH
  end
  UT.PopFont()

  ui.setCursor(vec2(layout.baseX, y))
  ui.dummy(vec2(1, math.max(0, 200 - y)))
end

function Config.Draw()
  local valid, err = Sess.CheckSessionValidity()
  local sim = ac.getSim()
  local w = ui.windowWidth()
  local h = ui.windowHeight()

  layout.baseX = ui.getCursor().x   -- the window's default line-start x
  rtlIndent = 0

  if not Sess.IsDashboardLaunch() then
    drawNotFromDashboard(w, h)
    return
  end

  ui.pushStyleVar(ui.StyleVar.FramePadding, vec2(6, 6))
  local pushedColours = pushModernStyle()

  local top = drawBackgroundAndTitle(w, h)
  beginColumns(w)

  -- Left column: classes and the general (display) options; right column: everything else.
  local sections = { { key = "race", title = T.t("cfg.section.classes"), fn = drawEnduranceSection, col = 1 } }
  if S.enduranceEnabled then
    sections[#sections + 1] = { key = "general", title = T.t("cfg.section.general"), fn = drawGeneralSection, col = 1 }
    sections[#sections + 1] = { key = "music", title = T.t("cfg.section.music"), fn = drawMusicSection, col = 2 }
    sections[#sections + 1] = { key = "autopilot", title = T.t("cfg.section.autopilot"), fn = drawAutopilotSection, col = 2 }
    sections[#sections + 1] = { key = "flags", title = T.t("cfg.section.flags"), fn = drawYellowFlagSection, col = 2 }
    sections[#sections + 1] = { key = "ai", title = T.t("cfg.section.ai"), fn = drawAISection, col = 2 }
    if not valid then
      sections[#sections + 1] = { key = "notice", title = T.t("cfg.section.notice"), col = 2,
        fn = function(width) drawUnsupportedMessage(width, err) end }
    end
  end

  -- Reserve the room below the last row so the auto-sized window includes it.
  local bottom = drawSections(sections, top)
  ui.setCursor(vec2(layout.baseX, bottom))
  ui.dummy(vec2(1, 14))

  ui.popStyleVar(2)   -- FrameRounding + FramePadding
  if pushedColours > 0 then ui.popStyleColor(pushedColours) end
end

return Config

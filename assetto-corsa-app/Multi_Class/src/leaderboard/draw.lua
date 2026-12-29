-- Leaderboard entry points: collects what the chosen style shows (clock, positions, flag / rolling-start
-- message) and draws it. Also holds the bold text and card helpers of the banners and the config window.
local S = require("src/state")
local Sess = require("src/session")
local Positions = require("src/leaderboard/positions")
local TimedRace = require("src/timed_race")
local SessionTimeUp = require("src/session_time_up")
local Extended = require("src/leaderboard/extended")
local SingleRow = require("src/leaderboard/single_row")
local Simple = require("src/leaderboard/simple")
local Relative = require("src/leaderboard/relative")
local Hud = require("src/hud")
local T = require("src/i18n")
local LapValidity = require("src/lap_validity")

local M = {}

local hasDWrite = (type(ui.pushDWriteFont) == "function" and type(ui.dwriteText) == "function")

-- Bahnschrift (shipped with Windows 10+) gives the numbers a clean, modern DIN look; labels use
-- Segoe UI Semibold. DirectWrite falls back to its default face if a family is missing.
local FONTS = {
  num = "Bahnschrift;Weight=SemiBold",
  label = "Segoe UI;Weight=SemiBold",
  head = "Bahnschrift;Weight=Bold",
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
  ui.setCursor(pos)
  if color then
    ui.dwriteText(text, fontSize, color)
  else
    ui.dwriteText(text, fontSize)
  end
  ui.popDWriteFont()
  return size.y
end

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

-- Solid card and accent bar, shared with the banners and the configuration window. Only rounded rectangles are
-- used: CSP draws them anti-aliased, while filled quads come out with jagged edges.
local CARD_RADIUS = 4

function M.DrawCard(x1, y1, x2, y2, fill)
  ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), fill, CARD_RADIUS)
end

function M.WithAlpha(color, a)
  return rgbm(color.r, color.g, color.b, a)
end

-- corners: optional ui.CornerFlags value, all corners by default.
function M.DrawBar(x1, y1, x2, y2, color, corners, radius)
  ui.drawRectFilled(vec2(x1, y1), vec2(x2, y2), color, radius or CARD_RADIUS, corners)
end

local YELLOW_BLINK_HALF_SECONDS = 0.5

-- The yellow message blinks: solid yellow with black text, then yellow text.
local function yellowBlinkOn()
  return math.floor((S.yellowClock or 0) / YELLOW_BLINK_HALF_SECONDS) % 2 == 0
end

-- The clock: time left in a timed race or in practice / qualifying. nil in a lap race, which has none.
local function timePanelText(sim)
  if Sess.IsRaceMode(sim) then
    if not TimedRace.IsTimedRace() then return nil end
    local color = S.timedRaceTimeUp and rgbm(1.0, 0.85, 0.25, 1) or rgbm(0.95, 0.96, 1, 1)
    return TimedRace.FormatClock(TimedRace.SecondsLeft()), color
  end
  local ok, left = pcall(function() return sim.sessionTimeLeft end)
  local seconds = (ok and type(left) == "number" and left > 0) and left / 1000 or 0
  local color = SessionTimeUp.IsTimeUp() and rgbm(1.0, 0.85, 0.25, 1) or rgbm(0.95, 0.96, 1, 1)
  return TimedRace.FormatClock(seconds), color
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

-- The flag / rolling-start message of this moment for Style.Message, or nil.
local function currentMessage(sim)
  local text, color, key = M.GetRollingStartDisplay(sim)
  if not text then return nil end
  local rollingActive = S.rollingStartState == "staged" or S.rollingStartState == "rolling"
  return { text = text, color = color, flag = flagFor(key, rollingActive), blinkOn = yellowBlinkOn() }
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
  local qualiMode = Sess.IsQualiPracticeMode()
  -- Collected in every style: it also keeps the position debounce and the stopped state running.
  local data = collectData(qualiMode)

  -- During the rolling formation the engine classification is not meaningful yet, so hold the
  -- positions until every class has gone green (rollingStartState == "complete").
  if S.rollingStartState == "staged" or S.rollingStartState == "rolling" then
    data.overallPos, data.classPos, data.gapFront, data.gapBehind = nil, nil, nil, nil
  end

  -- "Show leaderboard" unchecked: the window stays empty.
  -- The bottom bar is drawn on the screen itself (drawSingleRow), not in this window.
  if not S.showLeaderboard or S.leaderboardStyle == "row" then return end

  local clockText, clockColor = timePanelText(sim)
  local msg = currentMessage(sim)
  local w, top, bottom = ui.windowWidth(), 8, ui.windowHeight() - 8
  if S.leaderboardStyle == "extended" then
    Extended.Draw(sim, qualiMode, w, top, bottom, clockText, clockColor, msg)
  else
    Simple.Draw(sim, qualiMode, w, top, bottom, data, clockText, clockColor, msg)
  end
end

M.Relative = Relative.Draw

-- Bottom bar style, on the shared HUD layer. S.leaderboardOpened is only set while a valid live session
-- runs, so it follows the same rules as the leaderboard window.
local function drawSingleRow(mode)
  if mode ~= "game" or not S.showLeaderboard or S.leaderboardStyle ~= "row" then return end
  if not S.leaderboardOpened or Sess.AppDisabled() then return end
  local sim = ac.getSim()
  if sim.isInMainMenu then return end
  local clockText, clockColor = timePanelText(sim)
  SingleRow.Draw(sim, Sess.IsQualiPracticeMode(), clockText, clockColor, currentMessage(sim))
end

local hudAdded = false
function M.Init()
  if hudAdded then return end
  hudAdded = true
  Hud.Add("single row leaderboard", drawSingleRow)
end

return M

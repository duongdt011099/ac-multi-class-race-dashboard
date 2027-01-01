-- "Five green lights" banner shown at the top of the screen whenever the player is given green
-- (rolling start green only, not the green after a yellow flag).
local S = require("src/state")
local C = require("src/constants")
local Draw = require("src/leaderboard/draw")
local Audio = require("src/audio")
local Exporter = require("src/export/exporter")
local U = require("src/util")
local T = require("src/i18n")
local ShortStart = require("src/rolling/short_start")

local M = {}

-- Banner pictures live in banners/: the lights, which have no text, at the top, and the rest in one
-- folder per language (made by assetto-corsa-app/banner-source/make-banners.ps1). Paths are relative
-- to the app folder; T.Banner picks the folder of the dashboard's language.
local IMAGE = "banners/green_lights.png"
local IMAGE_ASPECT = 120 / 500     -- height / width of the PNG
local FADE_SECONDS = 0.4

local AUTOPILOT_IMAGE = T.Banner("auto_pilot")       -- "Auto Pilot Mode"
local MANUAL_IMAGE = T.Banner("manual_control")     -- "Manual Control, Hold your steering wheel"
local CONTROL_IMAGES = { T.Banner("you_have_control_1"), T.Banner("you_have_control_2") }   -- "You have control", blinking

local SAVED_IMAGE = T.Banner("result_saved")         -- "Session Result Saved" (practice / qualifying / race)

local WAIT_IMAGE = T.Banner("wait_for_others")       -- "Wait for other cars" (finished, back in the pits)

local LANE_LEFT_IMAGE = T.Banner("lane_left")        -- "Your Lane: LEFT" (autopilot off, double file)
local LANE_RIGHT_IMAGE = T.Banner("lane_right")      -- "Your Lane: RIGHT"


local LAST_LAP_IMAGES = { T.Banner("last_lap_1"), T.Banner("last_lap_2") }   -- "Last Lap" (final lap of a race), blinking black / white

local alpha = 0.0
local lastLapAlpha = 0.0
local lastLapLogged = nil
local LAST_LAP_BANNER_SECONDS = 5.0
local lastLapBannerUntil = nil
local lastLeaderScanAt = 0
local leaderLapCount = 0
local leaderFinalLc = nil
local leaderDoneLc = nil
local laneAlpha = 0.0
local laneShown = nil
local waitAlpha = 0.0
local wasWaiting = false
local savedAlpha = 0.0
local finishedAlpha = 0.0
local autoAlpha = 0.0
local manualAlpha = 0.0
local controlAlpha = 0.0
local yellowAlpha = 0.0
local yellowLeft = 5

local RACE_FINISHED_IMAGE = T.Banner("race_finished")   -- "Race Finished" (human car took the flag)
local FINISH_BANNER_SECONDS = 8.0
local finishBannerUntil = 0
local playerWasFinished = false
local finishAlpha = 0.0

local startAlpha = 0.0
local startShown = nil      -- last status drawn, kept for the fade-out
local startLogged = nil

local function fittedText(text, x, y, size, maxWidth, color, font)
  local w = Draw.MeasureBoldText(text, size, font).x
  if w > maxWidth then size = math.max(8, math.floor(size * maxWidth / w)) end
  Draw.DrawBoldText(text, x, y, size, color, font)
end

-- Start without the formation lap: drawn in code, since it names the classes and counts the cars.
-- Amber while the car is locked, green once it may go.
local function drawStartBanner(status, width, height, a)
  local go = status.key == "go"
  local r, g, b = 1.0, 0.75, 0.25
  if go then r, g, b = 0.35, 1.0, 0.45 end
  Draw.DrawCard(0, 0, width, height, rgbm(0.06, 0.08, 0.07, 0.94 * a))
  ui.drawRectFilled(vec2(0, 0), vec2(width, height * 0.06), rgbm(r, g, b, a))
  local title, line = T.t("start.title"), nil
  if status.key == "ready" then
    line = T.t("start.ready")
  elseif status.key == "otherClass" then
    line = T.t("start.otherClass", status.leaving, status.own)
  elseif status.key == "ownClass" then
    title = T.t("start.ownClass")
    line = status.ahead > 0 and T.tn("start.ahead", status.ahead) or T.t("start.next")
  else
    title, line = T.t("start.go"), T.t(status.frontRow and "start.go.lead" or "start.go.hint")
  end
  local titleColor, lineColor = rgbm(r, g, b, a), rgbm(0.9, 0.93, 0.98, a)
  -- The class line is long: its two halves get a line each, or it would shrink until unreadable.
  local first, second
  if status.key == "otherClass" then first, second = line:match("^(.-)  %-  (.+)$") end
  if first then
    fittedText(title, width / 2, height * 0.28, math.floor(height * 0.26), width * 0.94, titleColor)
    fittedText(first, width / 2, height * 0.58, math.floor(height * 0.18), width * 0.94, lineColor, "label")
    fittedText(second, width / 2, height * 0.82, math.floor(height * 0.18), width * 0.94, lineColor, "label")
    return
  end
  fittedText(title, width / 2, height * 0.38, math.floor(height * 0.32), width * 0.94, titleColor)
  fittedText(line, width / 2, height * 0.75, math.floor(height * 0.19), width * 0.94, lineColor, "label")
end

local function fade(current, showing, dt)
  local step = (dt or 0.016) / FADE_SECONDS
  if showing then return math.min(1.0, current + step) end
  return math.max(0.0, current - step)
end

function M.Draw(dt)
  local sim = ac.getSim()
  local _, _, key = Draw.GetRollingStartDisplay(sim)
  -- Race-start green only: the green shown after a yellow flag is excluded.
  local yellowGreen = (S.yellowGreenUntil or 0) > (S.yellowClock or 0)
  local showing = (key == "greenGo" or key == "green") and not yellowGreen

  -- Manual-control notice: while the "autopilot off" clip plays, and briefly after the hand-over.
  local manual = Audio.IsAutopilotOffPlaying() or (S.manualBannerUntil or 0) > os.clock()
  -- Once the player's class has gone green (or the start is over) the notice is no longer relevant.
  local playerState = S.rollingStartCars and S.rollingStartCars[0]
  local startLive = S.rollingStartState == "staged" or S.rollingStartState == "rolling"
  if (playerState and playerState.green) or not startLive then
    manual = false
    S.manualBannerUntil = 0
  end
  -- The "You have control" banner outranks the manual notice: the autopilot-off clip can still be
  -- playing when the car is handed back, and must not keep the new banner from showing.
  local control = (S.controlBannerUntil or 0) > os.clock() and not showing
  -- Once the car has been handed back (the "You have control" banner was raised this attempt), the
  -- "Hold your steering wheel" notice is done for good: it must not come back after the control
  -- banner times out, even while the autopilot-off clip is still playing.
  if (S.controlBannerUntil or 0) > 0 then
    manual = false
    S.manualBannerUntil = 0
  end
  -- Developer mode: the AI always drives, so there is no hand-over to announce.
  if S.developerMode then manual, control = false, false end
  local auto = S.playerAutopilotOn == true and not manual and not showing and not S.developerMode
  manual = manual and not showing and not control
  -- "You have control" after the autopilot hands the car back: two images swapped every few tenths of
  -- a second make it blink. Like the manual notice it hides the lower-priority banners.
  -- Start without the formation lap: whose turn it is, until the human car has left.
  local startStatus = not showing and not control and ShortStart.PlayerStatus() or nil
  local startKey = startStatus and (startStatus.key .. "/" .. tostring(startStatus.leaving or startStatus.ahead or ""))
  if startKey and startKey ~= startLogged then U.Log("SHORT: start banner " .. startKey) end
  startLogged = startKey
  local covered = manual or control or startStatus ~= nil

  -- Lane notice for a human driver who steers the formation lap themselves (autopilot off):
  -- shown from the double-file phase until the player's class goes green.
  local laneImage = nil
  if not S.autopilotEnabled and startLive and playerState and playerState.enteredPhase2
      and not playerState.green and not showing and not covered then
    local side = Draw.GetPlayerLaneSide()
    if side == "LEFT" then laneImage = LANE_LEFT_IMAGE elseif side == "RIGHT" then laneImage = LANE_RIGHT_IMAGE end
  end
  -- Last-lap notice: shown for LAST_LAP_BANNER_SECONDS from the moment the human car starts its
  -- final lap of a race (S.playerOnFinalLap still tracks the whole lap until it takes the flag). A car on the lead lap starts its final lap with lap count totalLaps-1. A
  -- lapped car never gets there, so for it the final lap starts at its first line crossing after
  -- the overall leader began the leader's own final lap, and ends at its first crossing after the
  -- leader has finished.
  local lastLap = false
  local playerFinished = false
  local totalLaps = S.liveTotalLaps or 0
  -- Timed race before the time is up: the expected final lap (see timed_race.lua) announces it.
  if totalLaps <= 0 then totalLaps = S.timedPredictedFinishLaps or 0 end
  if S.liveSessionType == "race" and totalLaps > 0 and not startLive then
    local okCar, car = pcall(ac.getCar, 0)
    local lc = okCar and car and car.lapCount or nil
    if type(lc) == "number" then
      local nowClock = os.clock()
      if nowClock - lastLeaderScanAt > 0.5 then
        lastLeaderScanAt = nowClock
        local best = 0
        for i = 0, (S.driverCount or 1) - 1 do
          local okOther, other = pcall(ac.getCar, i)
          local olc = okOther and other and other.lapCount or nil
          if type(olc) == "number" and olc > best then best = olc end
        end
        leaderLapCount = best
      end
      if lc < (lastLapLogged or 0) then leaderFinalLc, leaderDoneLc = nil, nil end   -- new session
      if leaderLapCount < totalLaps - 1 then leaderFinalLc, leaderDoneLc = nil, nil end
      if leaderLapCount >= totalLaps - 1 and leaderFinalLc == nil then leaderFinalLc = lc end
      if leaderLapCount >= totalLaps and leaderDoneLc == nil then leaderDoneLc = lc end
      if lc ~= lastLapLogged then
        lastLapLogged = lc
        pcall(U.Log, string.format("LASTLAP: player lapCount=%d totalLaps=%d leaderLapCount=%d", lc, totalLaps, leaderLapCount))
      end
      local onFinalLap = lc >= totalLaps - 1 or (leaderFinalLc ~= nil and lc > leaderFinalLc)
      local finished = lc >= totalLaps or (leaderDoneLc ~= nil and lc > leaderDoneLc)
      lastLap = onFinalLap and not finished
      playerFinished = finished
      S.playerOnFinalLap = lastLap
    end
  end
  playerFinished = playerFinished or S.playerRetired == true
  -- The banner itself only shows for the first few seconds of the final lap.
  if lastLap then
    if lastLapBannerUntil == nil then lastLapBannerUntil = os.clock() + LAST_LAP_BANNER_SECONDS end
  else
    lastLapBannerUntil = nil
  end
  lastLap = lastLap and lastLapBannerUntil > os.clock() and not showing and not covered and not S.playerRetired
  lastLapAlpha = fade(lastLapAlpha, lastLap, dt)

  -- Race-finish notice: a few seconds from the moment the human car takes the flag.
  if playerFinished and not playerWasFinished then
    finishBannerUntil = os.clock() + FINISH_BANNER_SECONDS
    pcall(U.Log, "FINISH: player took the flag; showing the race finish banner")
  end
  playerWasFinished = playerFinished
  local finishNotice = playerFinished and finishBannerUntil > os.clock() and S.raceFinishedBanner ~= true
      and not showing and not covered
  finishAlpha = fade(finishAlpha, finishNotice, dt)

  laneAlpha = fade(laneAlpha, laneImage ~= nil, dt)
  if laneImage then laneShown = laneImage end

  local okWait, waiting = pcall(Exporter.IsPlayerWaitingForOthers, sim)
  waiting = okWait and waiting == true and not showing and not covered and not finishNotice
  wasWaiting = waiting
  waitAlpha = fade(waitAlpha, waiting, dt)

  local saved = (S.resultSavedBannerUntil or 0) > os.clock() and not showing and not covered
  savedAlpha = fade(savedAlpha, saved, dt)
  finishedAlpha = fade(finishedAlpha, S.raceFinishedBanner == true and not showing and not covered, dt)

  alpha = fade(alpha, showing, dt)
  autoAlpha = fade(autoAlpha, auto, dt)
  manualAlpha = fade(manualAlpha, manual, dt)
  controlAlpha = fade(controlAlpha, control, dt)

  local size = ui.windowSize()
  local width = size.x
  local height = width * IMAGE_ASPECT
  if alpha > 0.0 then
    ui.drawImage(IMAGE, vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, alpha))
  end
  startAlpha = fade(startAlpha, startStatus ~= nil, dt)
  startShown = startStatus or startShown
  if startAlpha > 0.0 and startShown then drawStartBanner(startShown, width, height, startAlpha) end
  if autoAlpha > 0.0 then
    ui.drawImage(AUTOPILOT_IMAGE, vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, autoAlpha))
  end
  if manualAlpha > 0.0 then
    ui.drawImage(MANUAL_IMAGE, vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, manualAlpha))
  end
  if controlAlpha > 0.0 then
    local blink = math.floor(os.clock() / C.CONTROL_BANNER_BLINK_SECONDS) % 2 + 1
    ui.drawImage(CONTROL_IMAGES[blink], vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, controlAlpha))
  end
  if lastLapAlpha > 0.0 then
    -- Blinks between a black card with white text and a white card with black text.
    local blink = math.floor(os.clock() / C.CONTROL_BANNER_BLINK_SECONDS) % 2 + 1
    ui.drawImage(LAST_LAP_IMAGES[blink], vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, lastLapAlpha))
  end
  if laneAlpha > 0.0 and laneShown then
    ui.drawImage(laneShown, vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, laneAlpha))
  end
  if finishAlpha > 0.0 then
    ui.drawImage(RACE_FINISHED_IMAGE, vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, finishAlpha))
  end
  if waitAlpha > 0.0 then
    ui.drawImage(WAIT_IMAGE, vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, waitAlpha))
  end
  if finishedAlpha > 0.0 then
    -- Drawn in code: a card with a chequered strip, the headline and a hint to leave.
    local x1, y1, x2, y2 = 0, 0, width, height
    local fill = rgbm(0.06, 0.08, 0.07, 0.94 * finishedAlpha)
    Draw.DrawCard(x1, y1, x2, y2, fill)
    local cell, cols = (y2 - y1) / 6, math.floor((x2 - x1) / ((y2 - y1) / 6))
    for c = 0, cols - 1 do
      for r = 0, 1 do
        local light = (c + r) % 2 == 0
        local cx = x1 + c * cell
        ui.drawRectFilled(vec2(cx, y1 + r * cell * 0.5), vec2(math.min(cx + cell, x2), y1 + (r + 1) * cell * 0.5),
          rgbm(light and 1 or 0.1, light and 1 or 0.1, light and 1 or 0.1, 0.9 * finishedAlpha))
      end
    end
    local mid = (x1 + x2) / 2
    Draw.DrawBoldText(S.finishedBannerTitle or T.t("finished.session"), mid, y1 + (y2 - y1) * 0.48, math.floor((y2 - y1) * 0.34),
      rgbm(0.45, 1.0, 0.55, finishedAlpha))
    local hint = T.t("finished.canExit")
    if S.raceExitAt then
      hint = T.tn("finished.exitingIn", math.max(0, math.ceil(S.raceExitAt - os.clock())))
    end
    Draw.DrawBoldText(hint, mid, y1 + (y2 - y1) * 0.80,
      math.floor((y2 - y1) * 0.16), rgbm(0.85, 0.88, 0.95, finishedAlpha), "label")
  end
  -- Yellow flag warning when the flag sounds are off: drawn in code, counting down to the limit.
  local yellowSoon = S.fcy == "yellow_pending" and S.fcyNoAudio == true and not showing and not covered
  yellowAlpha = fade(yellowAlpha, yellowSoon, dt)
  if yellowAlpha > 0.0 then
    if yellowSoon then
      yellowLeft = math.max(1, math.ceil(C.YELLOW_NO_AUDIO_COUNTDOWN_SECONDS - ((S.yellowClock or 0) - (S.fcyAt or 0))))
    end
    ui.drawImage(T.Banner(string.format("yellow_in_%d", math.max(1, math.min(5, yellowLeft)))),
      vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, yellowAlpha))
  end
  if savedAlpha > 0.0 then
    ui.drawImage(SAVED_IMAGE, vec2(0, 0), vec2(width, height), rgbm(1, 1, 1, savedAlpha))
  end
end

return M

-- Per-frame update (script.update body) and the session-start callback.
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local Classes = require("src/classes/manager")
local Grid = require("src/grid")
local Snap = require("src/export/snapshot")
local Exporter = require("src/export/exporter")
local RCtl = require("src/rolling/control")
local PoleSide = require("src/rolling/pole_side")
local Prepare = require("src/rolling/prepare")
local ShortStart = require("src/rolling/short_start")
local RUpdate = require("src/rolling/update")
local Audio = require("src/audio")
local Yellow = require("src/yellow/yellow")
local FlagLights = require("src/race_control/flag_lights")
local CrashGuard = require("src/crashguard/crashguard")
local AITuning = require("src/ai/tuning")
local SafetyCar = require("src/safetycar/safetycar")
local Pos = require("src/leaderboard/positions")
local LeaderboardWindows = require("src/leaderboard/windows")
local LapValidity = require("src/lap_validity")
local Incidents = require("src/incidents")
local RaceOrder = require("src/race_order")
local SessionTimeUp = require("src/session_time_up")
local T = require("src/i18n")
local TimedRace = require("src/timed_race")
local DevConfig = require("src/dev/config")
local DevRecovery = require("src/dev/recovery")
local GhostQuali = require("src/ghost_quali")
local VisibleCars = require("src/visible_cars")
local Visibility = require("src/car_visibility")
local PitStop = require("src/pit/pit_stop")
local DriverChange = require("src/drivers/change")
local DriverChoice = require("src/drivers/choice")

local Frame = {}

-- Developer mode: the AI drives the human car for the whole session, never handed back.
local function maintainDeveloperAutopilot(sim)
  S.autopilotEnabled = true   -- runtime only; the stored checkbox value is left alone
  -- Finished / out of the race (timed_race.lua teleported it to the pits and locks it there with the
  -- brakes, which the autopilot would override): release the autopilot so the car stays parked.
  if S.playerRetired == true then
    if S.playerAutopilotOn then RCtl.SetPlayerAutopilot(false) end
    return
  end
  if S.playerAutopilotOn or sim.isInMainMenu == true or sim.isSessionStarted ~= true then return end
  -- A race that has not been staged yet is handled by the rolling-start preparation itself, which
  -- holds the car on the grid together with the field.
  if Sess.IsRaceMode(sim) and S.rollingStartState == "idle" then return end
  RCtl.SetPlayerAutopilot(true)
end

local pausedAt = nil   -- os.clock() when the in-game pause began (nil = not paused)

local sFormat = string.format

local function readSessionName(sim)
  local sessionName = ""
  local okName, name = pcall(function() return ac.getSessionName(sim.currentSessionIndex) end)
  if okName and type(name) == "string" then sessionName = name end
  return sessionName
end

local function readSessionTypeAndOver(sim)
  local sessionType, sessionOver = nil, nil
  if ac.getSession then
    local okSession, session = pcall(ac.getSession, sim.currentSessionIndex)
    if okSession and session then
      local okType, value = pcall(function() return session.type end)
      if okType then sessionType = value end
      local okOver, over = pcall(function() return session.isOver end)
      if okOver then sessionOver = over end
    end
  end
  return sessionType, sessionOver
end

local function readSessionTimeBucket(sim)
  local sessionTimeLeft = nil
  local okTimeLeft, timeLeft = pcall(function() return sim.sessionTimeLeft end)
  if okTimeLeft and type(timeLeft) == "number" then sessionTimeLeft = timeLeft end
  return sessionTimeLeft and math.floor(sessionTimeLeft / 1000) or nil
end

local function buildEntryLine(sim)
  local sessionName = readSessionName(sim)
  local sessionType, sessionOver = readSessionTypeAndOver(sim)

  local resultsVisible = nil
  local okResults, results = pcall(function() return sim.isLookingAtSessionResults end)
  if okResults then resultsVisible = results end
  local sessionTimeBucket = readSessionTimeBucket(sim)
  local playerInPit = Snap.IsPlayerInPit()

  return sFormat(
    "EXPORT: update-entry started=%s prevStarted=%s index=%s prevIndex=%s cars=%d " ..
    "name='%s' sessionType=%s raceType=%s leftSec=%s playerInPit=%s over=%s results=%s",
    tostring(sim.isSessionStarted), tostring(S.lastSessionStarted),
    tostring(sim.currentSessionIndex), tostring(S.lastSessionIndex), S.driverCount,
    sessionName, tostring(sessionType), tostring(sim.raceSessionType),
    tostring(sessionTimeBucket), tostring(playerInPit),
    tostring(sessionOver), tostring(resultsVisible))
end

-- Log the incoming state before any export-side API calls. If the transition handler
-- encounters an AC/CSP state object that is no longer valid after cars disappear, this
-- entry still records the zero-car state that led to the failure.
local UPDATE_ENTRY_INTERVAL = 5.0
local lastUpdateEntryAt = -1000.0

local function logUpdateEntry(sim)
  local now = os.clock()
  if now - lastUpdateEntryAt < UPDATE_ENTRY_INTERVAL then return end
  lastUpdateEntryAt = now
  local entryOk, entryLine = pcall(buildEntryLine, sim)
  if entryOk and entryLine ~= S.lastExportUpdateDiagnostic then
    S.lastExportUpdateDiagnostic = entryLine
    U.Log(entryLine)
  elseif not entryOk then
    U.Log("EXPORT: update-entry diagnostics failed: " .. tostring(entryLine))
  end
end

local function resetRollingToIdle()
  RCtl.SetPlayerAutopilot(false)
  if S.rollingStartState ~= "idle" then
    RCtl.RestoreRollingStartControls(false)
    S.rollingStartState = "idle"
    S.rollingStartStatus = ""
  end
end

-- Drops everything that belonged to the attempt that just ended. The captured starting grid
-- (grid slots and measured sides) is deliberately NOT touched: an in-place restart puts the
-- field back on the very same grid, and re-measuring it later would record the aborted
-- attempt's classification/formation instead.
local function resetAttemptState()
  RCtl.RestoreRollingStartControls(false)
  pcall(Yellow.Reset)
  pcall(FlagLights.Reset)
  pcall(CrashGuard.Reset)
  pcall(DevRecovery.Reset)
  pcall(AITuning.Reset)
  pcall(SafetyCar.Reset)
  pcall(PitStop.Reset)
  pcall(DriverChange.Reset)
  pcall(DriverChoice.Close)
  pcall(Audio.ResetAll)
  pcall(TimedRace.OnSessionStart)
  pcall(ShortStart.Reset)
  S.rollingStartState = "idle"
  S.rollingStartStatus = ""
  -- Banners, timers and one-shot flags of the attempt that just ended.
  S.manualBannerUntil = 0
  S.controlBannerUntil = 0
  S.autopilotResumeAfterReplay = nil
  S.rollingStartLaneDiagDone = false
  S.rollingStartDiagAt = nil
  S.rollingStartDiagFrame = 0
  S.yellowPlayerLimited = false
  S.leaderboardOpened = false
  S.playerStoppedState = false
  S.raceDisplayStable = nil
  S.raceDisplayPending = nil
  S.gridReordered = false
  S.classReloadAttempted = false
end

-- AC does not always fire ac.onSessionStart for an in-place restart, so also watch the
-- true -> false edge of isSessionStarted. This is read before the export frame, so
-- lastSessionStarted still holds the previous frame's value. The edge means the attempt is
-- over (restart or race end); tear the formation down so the next attempt can stage again.
-- It must never run while the session is live: a staged formation has to survive green.
local function detectSessionEnded(sim)
  if S.lastSessionStarted == true and sim.isSessionStarted ~= true then
    resetAttemptState()
    S.firstFrame = true
    -- Keep the grid capture for the restart that is normally about to happen. A genuinely
    -- new session clears it through ac.onSessionStart(restarted=false).
    S.gridReordered = S.rollingStartGridCaptured
    pcall(function() Pos.InvalidateLeaderboardCache() end)
    U.Log("ROLLING: session ended in place; formation reset (grid capture kept=" ..
        tostring(S.rollingStartGridCaptured) .. ")")
  end
end

local function runExportFrame(sim)
  local updateOk, sessionChanged, sessionEnded, sessionBegan, sessionSwitched =
      pcall(Exporter.UpdateResultExportFrame, sim)
  if not updateOk then
    local message = tostring(sessionChanged)
    if message ~= S.lastExportTransitionError then
      U.Log("EXPORT: transition handler failed: " .. message)
      S.lastExportTransitionError = message
    end
    sessionChanged = false
  else
    S.lastExportTransitionError = nil
  end
  return sessionChanged, sessionSwitched
end

local function handleSessionChange(sessionChanged, sessionSwitched)
  if sessionSwitched then
    resetRollingToIdle()
    -- A different session: its own grid and its own lane convention have to be captured again.
    S.rollingStartGridCaptured = false
    S.rollingStartStartSides = {}
    pcall(function() Pos.InvalidateLeaderboardCache() end)
  end
  if sessionChanged then
    S.firstFrame = true
    pcall(function() Pos.InvalidateLeaderboardCache() end)
  end
end

-- Captures the starting grid and the pole side. This happens ONCE per session: AC's in-place
-- restart keeps the same grid, but the cars are not back on it when the restart is detected, so
-- recording the slots again there would capture the live race classification instead of the grid,
-- and the pole side would be measured from the aborted attempt's formation, mirroring every
-- column of the field.
local function recordAndReorderGrid(sim)
  if not S.rollingStartGridCaptured then
    -- A new session: the manual lane override only lasts for one session.
    S.rollingStartPoleOnRight = false
    S.rollingStartPoleSideSource = "auto"
    S.rollingStartStartSides = {}
    Grid.RecordStartingPositions()
    PoleSide.DetectRollingStartPoleSide()
    S.rollingStartGridCaptured = true
  else
    U.Log("ROLLING: grid capture reused (same session); pole side and grid slots kept")
  end
  Grid.ReorderGridByClass()
  S.gridReordered = true
end

local function logGridCars()
  for i = 0, S.driverCount - 1 do
    local okID, carID = pcall(function() return ac.getCarID and ac.getCarID(i) end)
    if not okID then carID = nil end
    U.Log(sFormat("GRID: i=%d carID=%s name=%s", i, tostring(carID), tostring(ac.getCarName and ac.getCarName(i))))
  end
end

local function firstFrameGridSetup(sim)
  logGridCars()
  local okLoad, loadErr = pcall(Classes.LoadClassesFromSessionFile)
  if not okLoad then
    U.Log("FIRSTFRAME: LoadClassesFromSessionFile FAILED err=" .. tostring(loadErr))
  end
  if Sess.IsRaceMode(sim) and not S.gridReordered then
    recordAndReorderGrid(sim)
  end
end

-- The starting grid is read from the engine's ranking, which is wrong for a moment after cars hidden
-- in the previous session (visible car limit, qualifying ghosts) are shown again: wait it out.
local function gridNotReadable(sim)
  return Sess.IsRaceMode(sim) and not S.rollingStartGridCaptured and sim.isSessionStarted ~= true
      and Visibility.UpsetsRanking()
end

local function handleFirstFrame(sim)
  if not S.firstFrame or gridNotReadable(sim) then return end
  -- Cleared before the work runs: if anything below throws, the flag stays false so a
  -- single failure cannot turn into a per-frame infinite loop.
  S.firstFrame = false
  U.Log(sFormat("FIRSTFRAME: idx=%s race=%s dc=%d rc=%d", tostring(sim.currentSessionIndex), tostring(Sess.IsRaceMode()), S.driverCount, #S.releaseClasses))
  S.leaderboardOpened = false
  S.playerStoppedState = false
  -- The captured grid is only dropped when it belongs to an older session: an in-place restart
  -- reuses the same grid, and clearing it here would leave the rolling start with the live race
  -- classification instead of the grid slots.
  if not S.rollingStartGridCaptured then
    S.allDriversStartingPos = {}
    S.rollingStartGridPositions = {}
  end
  if S.driverCount > 0 then
    firstFrameGridSetup(sim)
  end
  U.Log(sFormat("FIRSTFRAME DONE: rc=%d classes={%s}", #S.releaseClasses, table.concat(S.releaseClasses, ",")))
end

-- Attempts at most once per session. Without this guard the block re-ran every frame
-- whenever no class was assigned, reloading storage for the whole grid each time and
-- starving the leaderboard.
local function reloadClassesIfMissing(sim)
  if not S.classReloadAttempted and #S.releaseClasses == 0 and S.driverCount > 0 then
    S.classReloadAttempted = true
    Classes.LoadClassesFromSessionFile()
    if #S.releaseClasses > 0 then
      Classes.BuildClassInfo()
      if Sess.IsRaceMode(sim) then
        recordAndReorderGrid(sim)
      end
    end
  end
end

local function prepareRollingIfNeeded(sim, valid)
  -- A race already under way when a replay ended must not be re-staged: the grid is long gone.
  if S.rollingSkipSessionKey and not S.rollingRestartPending
      and S.rollingSkipSessionKey == Sess.GetCurrentSessionKey(sim) then
    return
  end
  if valid and Sess.IsRaceMode(sim) and S.rollingStartState == "idle" and S.driverCount > 0
      and (S.rollingRestartPending or not Sess.IsSessionFinished(sim)) then
    if not S.gridReordered then
      if gridNotReadable(sim) then return end
      recordAndReorderGrid(sim)
    end
    local okRolling, rollingResult = pcall(Prepare.PrepareRollingStart, sim)
    if not okRolling then
      RCtl.MarkRollingStartUnavailable(T.Msg("msg.prepareFailed", tostring(rollingResult)), true)
    elseif rollingResult == "wait" then
      -- The restart signal arrived while the sim still reports the aborted attempt as
      -- running. Keep retrying: once the field is back on the grid this will stage.
      return
    end
  end
end

local function stopForInvalidSession(validationError)
  if S.rollingStartState == "staged" or S.rollingStartState == "rolling" then
    RCtl.MarkRollingStartUnavailable(
      T.Msg("msg.rollingStopped", validationError or T.Msg("msg.sessionNotSupported")),
      false)
  end
end

local function updateRolling(sim, dt)
  pcall(Audio.Update, dt)
  local rollingOk, rollingErr = pcall(RUpdate.UpdateRollingStart, sim)
  if not rollingOk then
    RCtl.MarkRollingStartUnavailable(T.Msg("msg.rollingStoppedSafely", tostring(rollingErr)), false)
  end
  local shortOk, shortErr = pcall(ShortStart.Update, sim)
  if not shortOk then U.Log("SHORT: update failed: " .. tostring(shortErr)) end
  local yellowOk, yellowErr = pcall(Yellow.Update, sim, dt)
  if not yellowOk then
    U.Log("YELLOW: update failed: " .. tostring(yellowErr))
    pcall(Yellow.Reset)
  end
  local lightsOk, lightsErr = pcall(FlagLights.Update, sim, dt)
  if not lightsOk then
    U.Log("LIGHTS: update failed: " .. tostring(lightsErr))
    pcall(FlagLights.Reset)
  end
  local cgOk, cgErr = pcall(CrashGuard.Update, sim, dt)
  if not cgOk then U.Log("CRASH: update failed: " .. tostring(cgErr)) end
  if RCtl.DevAutopilotActive() then
    local drOk, drErr = pcall(DevRecovery.Update, sim, dt)
    if not drOk then U.Log("DEV: recovery failed: " .. tostring(drErr)) end
  end
  local aiOk, aiErr = pcall(AITuning.Update, sim, dt)
  if not aiOk then
    U.Log("AI: update failed: " .. tostring(aiErr))
    pcall(AITuning.Reset)
  end
  local scOk, scErr = pcall(SafetyCar.Update, sim, dt)
  if not scOk then
    U.Log("SAFETY: update failed: " .. tostring(scErr))
    pcall(SafetyCar.Reset)
  end
  local crewOk, crewErr = pcall(DriverChange.Update, sim, dt)
  if not crewOk then
    U.Log("CREW: update failed: " .. tostring(crewErr))
    pcall(DriverChange.Release)
  end
  pcall(DriverChoice.Update)
  if S.developerMode then
    local callOk, callErr = pcall(function() require("src/dev/pit_call").Update(sim) end)
    if not callOk then U.Log("DEV: pit call failed: " .. tostring(callErr)) end
  end
  local pitOk, pitErr = pcall(PitStop.Update, sim, dt)
  if not pitOk then
    U.Log("PIT: update failed: " .. tostring(pitErr))
    pcall(PitStop.Reset)
  end
end

-- Closes the in-race windows. leaderboardOpened is cleared with them, so Frame.Update opens them
-- again on the next live frame (after a replay, or once the app is enabled again).
local function closeRaceWindows()
  S.leaderboardOpened = false
  LeaderboardWindows.Update(false)
  ac.setWindowOpen("cl_greenlights", false)
  ac.setWindowOpen("cl_trackmap", false)
end

local function stopAllFeatures(sim, keepRaceState, keepFlagLights)
  RCtl.SetPlayerAutopilot(false)
  RCtl.RestoreRollingStartControls(false)
  pcall(Yellow.Reset)
  if not keepFlagLights then pcall(FlagLights.Reset) end
  pcall(AITuning.Reset)
  pcall(SafetyCar.Reset)
  pcall(PitStop.Reset)
  pcall(DriverChange.Release)
  pcall(DriverChoice.Close)
  -- A race that is already under way keeps its "complete" / "unavailable" state through a replay:
  -- the race clock only runs in those states, and nothing re-stages a race that has started.
  if not (keepRaceState and (S.rollingStartState == "complete" or S.rollingStartState == "unavailable")) then
    S.rollingStartState = "idle"
    S.rollingStartStatus = ""
  end
  closeRaceWindows()
end

function Frame.Update(dt)
  local sim = ac.getSim()
  S.driverCount = SafetyCar.CompetitorCount(sim)

  if DevConfig.Poll() then
    U.Log("DEV: developer mode " .. (S.developerMode and "ENABLED" or "disabled") .. " (config.json)")
    if not S.developerMode then
      RCtl.SetPlayerAutopilot(false)
      S.autopilotEnabled = S.StoredAutopilot()
    end
  end

  -- Paused from the in-game menu: the whole app stands still (no session tracking, rolling start,
  -- flags, timers or exports) with its audio held, and carries on from the same spot on resume.
  -- (Not during a replay: only the flag lights run then, and they must keep following it.)
  if sim.isPaused == true and sim.isInMainMenu ~= true and not U.IsReplayActive(sim) then
    if not pausedAt then pausedAt = os.clock() end
    pcall(Audio.Suspend)
    return
  end
  pcall(Audio.Resume)
  if pausedAt then
    -- First frame after a pause: dt can span the whole pause, which would run every flag/race timer
    -- forward at once (a yellow flag turning green on resume). Count it as one ordinary frame and
    -- push the wall-clock deadlines (banners, auto exit) back by the time spent paused.
    local paused = os.clock() - pausedAt
    pausedAt = nil
    dt = 0.016
    if (S.manualBannerUntil or 0) > 0 then S.manualBannerUntil = S.manualBannerUntil + paused end
    if (S.controlBannerUntil or 0) > 0 then S.controlBannerUntil = S.controlBannerUntil + paused end
    if (S.resultSavedBannerUntil or 0) > 0 then S.resultSavedBannerUntil = S.resultSavedBannerUntil + paused end
    if S.raceExitAt then S.raceExitAt = S.raceExitAt + paused end
  end
  -- A long hitch must never advance the flag and race clocks by more than a moment either.
  dt = math.min(dt or 0.016, 0.25)

  -- Replay: the app is disabled while a replay is being watched, except the flag lights on
  -- the track's boards, and no session result may be auto-saved from replay data. The auto-save
  -- preference itself is left untouched, so it comes back as soon as the replay ends.
  if U.IsReplayActive(sim) then
    -- Positions and gaps cached before the replay are stale (and stamped on another clock).
    pcall(function() Pos.InvalidateLeaderboardCache() end)
    S.playerStoppedState = false
    local rollingLive = S.rollingStartState == "staged" or S.rollingStartState == "rolling"
    if rollingLive then
      -- A formation lap in progress is only paused by the replay: keep its state so it carries on
      -- afterwards, and remember to hand the car back to the autopilot.
      if S.playerAutopilotOn then
        S.autopilotResumeAfterReplay = true
        RCtl.SetPlayerAutopilot(false)
      end
      pcall(Yellow.Reset)
      pcall(AITuning.Reset)
      -- Clears leaderboardOpened too: the windows must come back when the replay ends.
      closeRaceWindows()
    else
      if sim.isSessionStarted == true and Sess.IsRaceMode(sim) then
        S.rollingSkipSessionKey = Sess.GetCurrentSessionKey(sim)
      end
      stopAllFeatures(sim, true, true)
    end
    pcall(GhostQuali.Reset)
    pcall(VisibleCars.Reset)
    ac.setWindowOpen("cl_config", false)
    -- Not Sess.AppDisabled(): a replay opened from Content Manager is never a dashboard launch, and
    -- the flag lights should still follow it.
    if S.enduranceEnabled then
      local lightsOk, lightsErr = pcall(FlagLights.Update, sim, dt, true)
      if not lightsOk then
        U.Log("LIGHTS: replay update failed: " .. tostring(lightsErr))
        pcall(FlagLights.Reset)
      end
    else
      pcall(FlagLights.Reset)
    end
    return
  end

  if S.autopilotResumeAfterReplay then
    S.autopilotResumeAfterReplay = nil
    if S.autopilotEnabled and Sess.IsRaceMode(sim)
        and (S.rollingStartState == "staged" or S.rollingStartState == "rolling") then
      RCtl.SetPlayerAutopilot(true)
    end
  end

  -- "Enable Multiple Class Race" unchecked: every feature of the app is off, only the
  -- enable checkbox remains in the config window.
  if Sess.AppDisabled() then
    stopAllFeatures(sim)
    pcall(GhostQuali.Reset)
    pcall(VisibleCars.Reset)
    if sim.isInMainMenu == true then
      ac.setWindowOpen("cl_config", true)
    end
    S.lastSessionStarted = sim.isSessionStarted
    S.lastSessionIndex = sim.currentSessionIndex
    return
  end

  -- The autopilot only ever belongs to a staged/rolling race start; never leave it on elsewhere
  -- (practice, qualifying, a finished race or an unsupported session).
  if S.developerMode then maintainDeveloperAutopilot(sim) end
  if S.playerAutopilotOn and not S.developerMode and not (Sess.IsRaceMode(sim) and
      (S.rollingStartState == "staged" or S.rollingStartState == "rolling")) then
    RCtl.SetPlayerAutopilot(false)
  end

  logUpdateEntry(sim)
  pcall(LapValidity.Update, sim)
  pcall(Incidents.Update, Sess.IsRaceMode(sim) and sim.isSessionStarted == true and not U.IsReplayActive(sim)
      and S.rollingStartState ~= "staged" and S.rollingStartState ~= "rolling")
  pcall(RaceOrder.Update, sim, Sess.IsRaceMode(sim) and sim.isSessionStarted == true
      and S.rollingStartState ~= "staged" and S.rollingStartState ~= "rolling",
      Sess.IsRaceMode(sim) and sim.isSessionStarted == true and S.rollingStartState == "rolling", dt)
  detectSessionEnded(sim)
  handleSessionChange(runExportFrame(sim))
  pcall(Exporter.UpdateAutoExit)
  local valid, validationError = Sess.CheckSessionValidity()
  handleFirstFrame(sim)
  reloadClassesIfMissing(sim)
  -- Before the validity check: once a practice / qualifying result is up AC clears the session
  -- name, the session stops counting as valid, and the cars still on track must be brought in.
  -- Before the rolling start too, so releasing the held AI on a new session never undoes its hold.
  local tuOk, tuErr = pcall(SessionTimeUp.Update, sim, dt)
  if not tuOk then U.Log("SESSION: time-up update failed: " .. tostring(tuErr)) end
  -- Before the validity check too: it decides from the live session type on its own.
  local ghOk, ghErr = pcall(GhostQuali.Update, sim)
  if not ghOk then
    U.Log("GHOST: update failed: " .. tostring(ghErr))
    pcall(GhostQuali.Reset)
  end
  local vcOk, vcErr = pcall(VisibleCars.Update, sim)
  if not vcOk then
    U.Log("VISIBLE: update failed: " .. tostring(vcErr))
    pcall(VisibleCars.Reset)
  end
  prepareRollingIfNeeded(sim, valid)

  if sim.isInMainMenu == true then
    ac.setWindowOpen("cl_config", true)
  end

  if not valid then
    stopForInvalidSession(validationError)
    return
  end

  if not S.leaderboardOpened and sim.isInMainMenu ~= true then
    if S.showLeaderboard then LeaderboardWindows.Update(true) end
    ac.setWindowOpen("cl_greenlights", true)
    if S.showMap then ac.setWindowOpen("cl_trackmap", true) end
    S.leaderboardOpened = true
  end

  updateRolling(sim, dt)
  local timedOk, timedErr = pcall(TimedRace.Update, sim, dt)
  if not timedOk then U.Log("TIMED: update failed: " .. tostring(timedErr)) end
end

-- ac.onSessionStart fires both for a genuinely new session and for an in-place
-- "Restart Session" (the callback's `restarted` flag). Both must drop the leftover field,
-- but only a genuinely new session brings a new grid: on a restart AC puts the field back
-- on the same grid, so the captured slots and measured sides have to survive.
function Frame.OnSessionStart(sessionIndex, restarted)
  resetAttemptState()
  S.firstFrame = true
  S.rollingRestartPending = restarted == true
  pcall(LapValidity.Reset)
  pcall(Incidents.Reset)
  pcall(RaceOrder.Reset)
  pcall(SessionTimeUp.Reset)
  pcall(GhostQuali.Reset)
  pcall(VisibleCars.Reset)

  if restarted == true then
    -- Keep the grid capture and the class ordering that was built from it: the cars are
    -- going back to exactly the same slots, and recapturing now (or later, when they are
    -- on the old attempt's formation) would corrupt the class spacing.
    S.gridReordered = S.rollingStartGridCaptured
  else
    S.allDriversStartingPos = {}
    S.rollingStartGridPositions = {}
    S.rollingStartGridCaptured = false
    S.rollingStartStartSides = {}
  end

  -- Persistent class assignments stay valid across a restart; only the derived caches go.
  pcall(function() Pos.InvalidateLeaderboardCache() end)

  if S.liveSessionPending then
    S.resultResetAfterExport = true
  else
    Exporter.ResetResultExport()
    S.resultResetAfterExport = false
  end
  S.lastExportDiagnostic = nil
  U.Log(sFormat("onSessionStart: restarted=%s firstFrame=true gridCaptured=%s",
      tostring(restarted), tostring(S.rollingStartGridCaptured)))
end

return Frame

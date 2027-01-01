-- All mutable app state, shared by every module through this single table.
-- Field names are identical to the file-level locals of the old single-file app.
local C = require("src/constants")
local S = {}

-- Persisted user settings. ac.storage rejects undeclared keys, so every key is declared here.
S.storedSettings = ac.storage({
  enduranceEnabled = true,
  dashboardLaunchId = "",
  resultExportEnabled = true,
  resultFolder = "",
  rollingMusicEnabled = true,
  rollingMusicVolume = C.AUDIO_VOLUME,
  flagSoundEnabled = true,
  flagSoundVolume = C.AUDIO_VOLUME,
  yellowFlagEnabled = true,
  blueFlagEnabled = true,
  formationLapEnabled = false,
  autopilotEnabled = true,
  autoExitAfterRace = true,
  showPositionLap = true,
  showTimeGap = true,
  showMap = true,
  mapFollowMode = false,
  showLeaderboard = true,
  showRelative = true,
  humanCarColor = "",
  leaderboardExtended = true,   -- before leaderboardStyle existed; only read when that is empty
  leaderboardStyle = "",
  leaderboardOpacity = 0.55,
  driverWindowPlaced = "",      -- screen size the driver window was last put in place for
  enhancedAIEnabled = true,
  showDriverNameTags = true,
  showFormationGuide = true,
  ghostAIInQualifying = true,
  limitVisibleCars = true,
  visibleCarCount = C.VISIBLE_CARS_MIN,
})

-- Grid / session tracking
S.driverCount               = 0
S.allDriversStartingPos     = {}
S.rollingStartGridPositions = {}
S.firstFrame                = true
S.leaderboardOpened         = false
S.lastSessionIndex          = nil
S.lastSessionStarted        = nil
S.playerStoppedState        = false
S.raceDisplayStable         = nil
S.raceDisplayPending        = nil
S.gridReordered             = false
S.classReloadAttempted      = false
-- Armed when ac.onSessionStart reports an in-place restart (or when a started session ends in
-- place). While set, a staging attempt that finds the race still moving is retried on the next
-- frame instead of permanently marking the rolling start unavailable: right after a restart the
-- sim still reports the aborted attempt's state for a few frames.
S.rollingRestartPending    = false

-- Class assignment
S.driverClass       = {}
S.displayClass      = {}
S.classOrder        = {}
S.releaseClasses    = {}
S.manualDriverClass = {}

-- Settings mirrored from storedSettings
-- enduranceEnabled has to be known before the first frame: while it is off, the frame
-- update returns early and never reaches the class-loading path that restores settings.
S.enduranceEnabled   = true  -- always on: the app only runs for sessions started from the dashboard
S.resultExportEnabled = true
S.resultFolder       = ""
S.rollingMusicEnabled = S.storedSettings.rollingMusicEnabled ~= false
S.rollingMusicVolume  = C.AUDIO_VOLUME
S.flagSoundEnabled    = S.storedSettings.flagSoundEnabled ~= false
S.flagSoundVolume     = C.AUDIO_VOLUME
S.yellowFlagEnabled   = S.storedSettings.yellowFlagEnabled ~= false
S.blueFlagEnabled     = S.storedSettings.blueFlagEnabled ~= false
-- Off (the default): the field starts from the double-file point instead of driving a formation lap (rolling/short_start.lua).
S.formationLapEnabled = S.storedSettings.formationLapEnabled == true
-- The autopilot only drives the formation lap, so it is off without one; the stored choice is kept.
function S.StoredAutopilot()
  return S.formationLapEnabled and S.storedSettings.autopilotEnabled ~= false
end
S.autopilotEnabled    = S.StoredAutopilot()
S.autoExitAfterRace   = S.storedSettings.autoExitAfterRace ~= false
S.showPositionLap     = S.storedSettings.showPositionLap ~= false
S.showTimeGap         = S.storedSettings.showTimeGap ~= false
S.showMap             = S.storedSettings.showMap ~= false
-- Track map view: false = whole track, true = zoomed in on the player, heading up.
S.mapFollowMode       = S.storedSettings.mapFollowMode == true
S.showLeaderboard     = S.storedSettings.showLeaderboard ~= false
-- The relative table next to the class table (src/leaderboard/relative.lua).
S.showRelative        = S.storedSettings.showRelative ~= false
-- Driver name tags above the cars (src/nametags.lua). On by default.
S.showDriverNameTags  = S.storedSettings.showDriverNameTags ~= false
-- Formation gap guide painted on the track in double file (src/rolling/gap_guide.lua). On by default.
S.showFormationGuide  = S.storedSettings.showFormationGuide ~= false
-- AI cars invisible and without collisions for the human in qualifying (src/ghost_quali.lua). On by default.
S.ghostAIInQualifying = S.storedSettings.ghostAIInQualifying ~= false
-- Only draw the cars nearest to the player (src/visible_cars.lua), and how many. On by default.
S.limitVisibleCars = S.storedSettings.limitVisibleCars ~= false
S.visibleCarCount = math.max(C.VISIBLE_CARS_MIN, math.floor(tonumber(S.storedSettings.visibleCarCount) or 0))
-- Colour of the human car on the track map (hex); nil = use the class colour.
S.humanCarColor = nil
do
  local hex = S.storedSettings.humanCarColor
  local h = type(hex) == "string" and hex:match("^#(%x%x%x%x%x%x)$")
  if h then
    S.humanCarColor = rgbm(tonumber(h:sub(1, 2), 16) / 255, tonumber(h:sub(3, 4), 16) / 255, tonumber(h:sub(5, 6), 16) / 255, 1)
  end
end
-- Leaderboard style: "simple" (Position cards), "extended" (Class table) or "row" (Bottom bar).
S.leaderboardStyle = S.storedSettings.leaderboardStyle
if S.leaderboardStyle ~= "simple" and S.leaderboardStyle ~= "extended" and S.leaderboardStyle ~= "row" then
  S.leaderboardStyle = S.storedSettings.leaderboardExtended ~= false and "extended" or "simple"
end
-- Opacity of the leaderboard's glass background (0 = fully see-through, 1 = solid).
S.leaderboardOpacity = tonumber(S.storedSettings.leaderboardOpacity) or 0.55
S.leaderboardOpacity = math.max(0, math.min(1, S.leaderboardOpacity))
-- Enhanced AI (ai/persona, human, racecraft, strategy): personality, mistakes, racecraft and pit
-- strategy for the AI cars. One switch, on by default.
S.enhancedAIEnabled = S.storedSettings.enhancedAIEnabled ~= false
-- os.clock() time at which the game is shut down after a finished race (nil = not scheduled).
S.raceExitAt          = nil
-- Faster-class AI cars commit to passes on slower classes (see overtake/overtake.lua).
S.overtakeAssistEnabled = true
-- Safety car: index of the extra AI car (last in race.ini), nil when the race has none.
S.safetyCarIndex      = nil
S.safetyCarHolding    = false   -- true while the field must wait for the safety car to start moving
-- Bumped each time the rolling start is staged (first start or restart), so modules can spot a new attempt.
S.rollingAttempt        = 0
S.carsTotal           = 0   -- sim.carsCount, safety car included (S.driverCount excludes it)
if S.storedSettings.rollingMusicVolume ~= nil then S.storedSettings.rollingMusicVolume = C.AUDIO_VOLUME end
if S.storedSettings.flagSoundVolume ~= nil then S.storedSettings.flagSoundVolume = C.AUDIO_VOLUME end

-- Full course yellow: "green" -> "yellow_pending" (countdown clip) -> "yellow" -> "green_pending"
-- (green clip) -> "green". yellowPlayerActive is true while the yellow panel shows.
S.fcy                 = "green"
S.fcyAt               = 0.0
S.fcyNoAudio          = false   -- yellow countdown is a banner (flag sounds are off), not a clip
S.yellowHazards       = {}
S.yellowCars          = {}
S.yellowArmed         = false
S.yellowLeaderDist    = 0.0
S.yellowGuardUntil    = 0.0
S.yellowSlowCooldownUntil = 0.0
S.yellowPlayerActive  = false
S.yellowClock         = 0.0
S.crashStrikes        = {}   -- AI car -> times it crashed into the pits
S.crashLocked         = {}   -- AI car -> locked in the pits for the rest of the race
S.crashHeldUntil      = {}   -- AI car -> crash guard clock at which its repair in the pits ends
S.crashPitEvents      = {}   -- AI car -> seconds it was a hazard before reaching the pits (set by yellow.lua)
S.yellowSlowKmh       = nil
S.yellowGreenUntil    = 0.0

-- Result export
S.resultExportStatus         = ""
S.exportedSessionKey         = nil
S.nextExportRetryAt          = 0
S.resultResetAfterExport     = false
S.lastExportDiagnostic       = nil
S.lastExportCaptureError     = nil
S.lastExportUpdateDiagnostic = nil
S.lastExportTransitionError  = nil

-- Snapshot of the session that is currently running. It is captured every frame while
-- the session is alive because by the time the session has ended Assetto Corsa has
-- already discarded the display name, the session index and the lap count, and the car
-- may have been moved back to the pits. The result is therefore written from this
-- snapshot, never from whatever the live state happens to be at the end.
S.liveSessionType           = nil
S.liveSessionKey            = nil
S.liveTrackName             = ""
S.liveTotalLaps             = 0
S.liveSessionPending        = false
S.liveSessionCars           = {}
S.liveSessionCarCount       = 0
S.liveSessionTimeLeft       = nil
S.liveSessionHadCountdown   = false
S.finishedRacePositions     = {}
S.liveRollingStartLapOffset = 0

-- Timed race (see timed_race.lua)
S.timedRaceMinutes   = 0       -- 0 = ordinary lap-limited race
S.timedRaceSeconds   = 0.0     -- race clock, running from the green flag
S.timedRaceTimeUp    = false
S.timedFinishLaps    = nil     -- AC lap count at which the race ends, known once the time is up
S.timedPredictedFinishLaps = nil   -- expected race distance before time up (leader's best lap > time left)
S.timedRaceComplete  = false
S.raceLeaderFinished = false   -- the race leader has taken the flag: the pits are closed
S.playerRetired      = false   -- the human went back to the pits on the final lap: counted as finished, held there
S.playerOnFinalLap   = false   -- set by the last-lap banner logic (covers lapped cars)

-- Rolling start
S.rollingStartState          = "idle"
S.rollingStartStatus         = ""
S.rollingSkipSessionKey      = nil   -- race session that was running when a replay took over
S.rollingStartGroups        = {}
S.rollingStartCars           = {}
-- Flat front-to-back release order (overall leader first). Cars are released in class-relative
-- two-car rows, one class after another, on the shared release timer.
S.rollingStartQueue          = {}
S.rollingStartRaceHasStarted = false
S.rollingStartReleaseTimer   = 0.0
S.rollingStartSessionTime    = 0.0
S.rollingStartLastFrame      = nil
S.rollingStartSessionKey     = nil
S.rollingStartDiagFrame      = 0
-- Start without the formation lap (rolling/short_start.lua): true once it is under way in this race.
S.rollingShortStart          = false
-- Laps AC counted before the first racing lap: nil = not known yet (1 is assumed: the formation lap).
S.rollingLapOffset           = nil
S.shortStartFinishLaps       = nil   -- lap count at which the app ends a lap race whose AC limit is a lap too far
S.shortStartPreLine          = {}    -- car index -> true until it has crossed the line for the first time
-- Which physical side the odd-numbered grid slots occupy during the rolling-start formation.
-- true = P1/P3/... form on the right, false = on the left (the reference app default). This is
-- re-detected from the human car's actual grid side every session and can be overridden in the
-- config window for the current session.
S.rollingStartPoleOnRight    = false
-- Set once per session by DetectRollingStartPoleSide: "auto" when measured from the grid,
-- "manual" when the player toggled it afterwards.
S.rollingStartPoleSideSource = "auto"
-- The starting grid and the pole side are captured once per session. AC's in-place restart reuses
-- the same grid, but the cars are not back on it when the restart is detected: capturing again
-- there would record the live race classification instead of the grid slots, and the pole side
-- would be measured from the aborted attempt's formation and mirror the whole field.
S.rollingStartGridCaptured  = false
-- Which side of its two-wide grid row each car starts on (+1 = right of its row partner,
-- -1 = left). Measured once per session, for the same reason as the capture above.
S.rollingStartStartSides    = {}
-- One-shot guard for the lane-placement diagnostic (see MaintainRollingFormation).
S.rollingStartLaneDiagDone   = false
-- physics.blockTeleportingToPits() disposable, held only while the formation is running.
S.rollingPitBlock            = nil


-- Debug log
S.debugLogFile = nil

-- Developer mode (config.json "enableDeveloperMode", see dev/config.lua). Not a stored setting.
S.developerMode = false
S.logBuffer = {}

return S

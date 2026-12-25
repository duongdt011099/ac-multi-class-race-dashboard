-- The track's own flag panels: runs each flag and picks which one every panel shows.
--
-- AC's own blue flag (physics.overrideRacingFlag(ac.FlagType.FasterCar)) feeds FLAG_TYPE, which lights
-- every flag panel on the track and also the car's dash screen. Instead, the app finds the panels
-- itself (panels.lua), gives each one its own material and colours them one by one. AC's racing flag is
-- never set here, so the cockpit display does not change.
--
-- Files:
--   flag_lights.lua (this file)  when the lights run, and which flag wins on a panel
--   blue_flag.lua                panels ahead of a car being lapped
--   chequered_flag.lua           panels near the finish line on a car's last lap
--   car_laps.lua                 lap and pit state of the cars, shared by the flags
--   panel_painter.lua            puts the picked light on the panels
--   panels.lua                   finds the panels
-- A new flag = a new file + a line in lightPicker below + its light in panel_painter.lua.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local BlueFlag = require("src/race_control/blue_flag")
local ChequeredFlag = require("src/race_control/chequered_flag")
local Laps = require("src/race_control/car_laps")
local Painter = require("src/race_control/panel_painter")
local Panels = require("src/race_control/panels")

local sFormat = string.format

local M = {}

local clock = 0.0
local lastScanAt = -1000.0
local inReplay = false    -- the last Update was for a replay
local startHeld = false   -- the panels are being held dark through a rolling start's formation
local startGreenLeft = 0  -- seconds the panels still show green after the rolling start's first green

-- Returns the function that names a panel's light this frame, highest priority first.
local function lightPicker(sim)
  -- Same moments the yellow module puts AC's own track flag to yellow / green (syncTrackFlag): panels
  -- with their own material may no longer follow the track config's flag condition.
  local fcyYellow = S.yellowPlayerActive == true
  local fcyGreen = (S.yellowGreenUntil or 0) > (S.yellowClock or 0)
  -- While AC shows the player its own blue flag, the track config lights every panel in the track's
  -- blue. Panels the app is not colouring are held at their original look, so only the app's blue
  -- (near the car) shows.
  local rest = sim.raceFlagType == ac.FlagType.FasterCar and "original" or nil
  return function(panel)
    if fcyYellow then return "yellow" end
    if fcyGreen then return "green" end
    if ChequeredFlag.IsShownOn(panel, clock) then return "chequered" end
    return BlueFlag.ShownOn(panel, clock) or rest
  end
end

function M.Reset()
  Painter.Reset()
  BlueFlag.Reset()
  ChequeredFlag.Reset()
  Laps.Reset()
  lastScanAt = -1000.0
  clock = 0.0
  startHeld, startGreenLeft = false, 0
end

local function resetIfLit()
  if Painter.IsActive() or BlueFlag.IsActive() or ChequeredFlag.IsActive() then M.Reset() end
end

-- True once any car of the rolling start has been given the green.
local function anyRollingGreen()
  for _, state in pairs(S.rollingStartCars or {}) do
    if type(state) == "table" and state.green then return true end
  end
  return false
end

-- Rolling start: AC lights the flag panels green the moment the session starts, which is the start
-- of the formation, not of the race. The panels are held dark (the same per-panel takeover the flags
-- use) until the first class gets the green, then show green for C.START_GREEN_PANEL_SECONDS.
-- Returns "dark", "green" or nil (nothing to do: the normal panel logic runs).
local function startPanelMode(sim, dt)
  if not Sess.IsRaceMode(sim) then
    startHeld, startGreenLeft = false, 0
    return nil
  end
  local live = S.rollingStartState == "staged" or S.rollingStartState == "rolling"
  local green = anyRollingGreen() or S.rollingStartState == "complete"
  if live and not green then
    startHeld, startGreenLeft = true, 0
    return "dark"
  end
  if startHeld then
    startHeld = false
    -- Green only when the race really started (not when the rolling start was abandoned).
    if green then
      startGreenLeft = C.START_GREEN_PANEL_SECONDS
      U.Log("LIGHTS: rolling start green; track panels green")
    else
      U.Log("LIGHTS: rolling start ended without a green; track panels released")
    end
  end
  if startGreenLeft > 0 then
    startGreenLeft = startGreenLeft - (dt or 0.016)
    if startGreenLeft > 0 then return "green" end
  end
  return nil
end

-- A race session, by name or (a replay opened from Content Manager may have no session name) by
-- AC's session type. Practice and qualifying are left out: lap counts there mean nothing for lapping.
local function isRace(sim)
  if Sess.IsRaceMode(sim) then return true end
  local ok, raceType = pcall(function() return sim.raceSessionType end)
  return ok and ac.SessionType ~= nil and raceType == ac.SessionType.Race
end

local function shouldRun(sim, replay)
  if not S.blueFlagEnabled then return false end
  -- A replay is usually watched once the race is over: the live session state (finished, formation
  -- lap paused by the replay) says nothing about the moment being replayed.
  if replay then return isRace(sim) end
  if not Sess.IsRaceMode(sim) then return false end
  if sim.isSessionStarted ~= true then return false end
  if S.rollingStartState == "staged" or S.rollingStartState == "rolling" then return false end
  -- AC may call the session over while cars are still coming to the line: the chequered flag stays out
  -- for them until the results are on screen.
  if Sess.IsSessionFinished(sim) then
    return S.raceLeaderFinished == true and U.SafeGet(sim, "isLookingAtSessionResults") ~= true
  end
  return true
end

-- replay: true while a replay is being watched (the only part of the app that runs then). Switching
-- between live and replay starts the lights over.
function M.Update(sim, dt, replay)
  replay = replay == true
  if replay ~= inReplay then
    resetIfLit()
    inReplay = replay
    if replay then
      local okType, raceType = pcall(function() return sim.raceSessionType end)
      U.Log(sFormat("LIGHTS: replay started (session '%s', type %s, %d cars); flag lights %s",
          Sess.GetSessionNameLower(sim), tostring(okType and raceType), S.driverCount or 0,
          shouldRun(sim, true) and "follow the replay" or "off: not a race, or the blue flag option is off"))
    else
      U.Log("LIGHTS: replay ended, flag lights follow the live race")
    end
  end
  -- Rolling start: panels dark through the formation, green at the real start (live only, and
  -- whether or not the blue flag option is on).
  if not replay then
    local startMode = startPanelMode(sim, dt)
    if startMode then
      if Panels.Discover() > 0 then Painter.Paint(clock, inReplay, function() return startMode end) end
      return
    end
  end
  if not shouldRun(sim, replay) then
    resetIfLit()
    return
  end
  local trackLength = sim.trackLengthM
  if not U.IsFinite(trackLength) or trackLength <= C.ROLLING_START_MIN_TRACK_LENGTH_M then return end
  if Panels.Discover() == 0 then return end

  clock = clock + (dt or 0.016)
  if clock - lastScanAt >= C.BLUE_SCAN_SECONDS then
    lastScanAt = clock
    Laps.Scan(clock)
    ChequeredFlag.Update(clock, trackLength, inReplay)
    -- No blue under a full course yellow, nor once AC has called the session over (only the chequered
    -- flag is still out then).
    local suspended = not inReplay and ((S.fcy ~= nil and S.fcy ~= "green") or Sess.IsSessionFinished(sim))
    if BlueFlag.Update(sim, clock, trackLength, inReplay, suspended) then
      Painter.LogReadbackAt(clock + 0.5)
    end
  end
  Painter.Paint(clock, inReplay, lightPicker(sim))
end

return M

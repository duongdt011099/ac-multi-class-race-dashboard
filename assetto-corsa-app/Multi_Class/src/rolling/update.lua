-- Rolling start: per-frame state machine (staged -> rolling -> complete).
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local RCtl = require("src/rolling/control")
local Prepare = require("src/rolling/prepare")
local Formation = require("src/rolling/formation")
local Green = require("src/rolling/green")
local ShortStart = require("src/rolling/short_start")

local getCar = ac.getCar

local M = {}

local function ResetToIdle()
  RCtl.RestoreRollingStartControls()
  S.rollingStartState = "idle"
  S.rollingStartStatus = ""
end

-- Returns true when the session/mode changed and the procedure was torn down.
local function TearDownIfSessionChanged(sim)
  if not Sess.IsRaceMode(sim) then
    ResetToIdle()
    return true
  end
  if S.rollingStartSessionKey and Sess.GetCurrentSessionKey(sim) ~= S.rollingStartSessionKey then
    ResetToIdle()
    return true
  end
  return false
end

local function ClampedFrameDelta(now)
  local dt = now - (S.rollingStartLastFrame or now)
  if dt < 0 then dt = 0 end
  if dt > 0.25 then dt = 0.25 end
  S.rollingStartLastFrame = now
  return dt
end

-- Returns true when the frame must end here.
local function HandleStagedOrEnded(sim, now)
  if S.rollingStartState == "staged" then
    -- Cars stay on AC's real grid until the race actually starts, unless the formation lap is off:
    -- then they are moved to the double-file point, and the start waits until they stand there.
    local canBegin = U.IsFinite(sim.trackLengthM) and sim.trackLengthM > C.ROLLING_START_MIN_TRACK_LENGTH_M
    local inPlace = not canBegin or ShortStart.Stage(sim, ClampedFrameDelta(now))
    if sim.isSessionStarted ~= true or not inPlace then return true end

    local startTrackLength = sim.trackLengthM
    if not U.IsFinite(startTrackLength) or startTrackLength <= C.ROLLING_START_MIN_TRACK_LENGTH_M then
      RCtl.MarkRollingStartUnavailable(require("src/i18n").Msg("msg.trackLengthAtStart"))
      return true
    end

    S.rollingStartState = "rolling"
    S.rollingStartStatus = "SINGLE FILE â€” FORMATION"
    Prepare.BeginRollingStart(now)
    U.Log("ROLLING: race start detected; formation beginning.")
  elseif S.rollingStartState == "rolling" and sim.isSessionStarted ~= true then
    RCtl.RestoreRollingStartControls()
    S.rollingStartState = "finished"
    S.rollingStartStatus = ""
    U.Log("ROLLING: session ended before every car received green; controls restored.")
    return true
  end
  return false
end

local function GreenWholeClass(group, now)
  group.green = true
  group.greenAt = now
  group.windowCloseTimer = 0
  for _, memberIndex in ipairs(group.cars) do
    local memberState = S.rollingStartCars[memberIndex]
    if memberState and not memberState.green then
      Green.GiveRollingGreen(memberIndex, memberState, now)
    end
  end
end

-- Fold the line wrap into the per-frame delta so travel stays continuous across laps.
local function AccumulateTravel(state, progress)
  local rawDelta = progress - state.lastProgress
  local delta = rawDelta
  if delta < -0.5 then
    delta = delta + 1.0
  elseif delta > 0.5 then
    delta = delta - 1.0
  end
  state.travelled = (state.travelled or 0.0) + delta
  if math.abs(rawDelta) > 0.5 then
    state.wrapCount = (state.wrapCount or 0) + 1
  end
  return rawDelta < -0.5
end

-- 0 when the human driver has driven off ahead of the whole class (see GREEN_RUNAWAY_GAP_M), else nil.
local function RunawayCar(group, trackLength)
  if S.playerAutopilotOn == true then return nil end
  local st = S.rollingStartCars[0]
  local player = st and not st.dropped and S.rollingStartGroups[st.groupIndex] == group and getCar(0)
  if not (player and type(player.splinePosition) == "number") then return nil end
  local others = false
  for _, memberIndex in ipairs(group.cars) do
    local member = memberIndex ~= 0 and S.rollingStartCars[memberIndex]
    local car = member and not member.dropped and getCar(memberIndex)
    if car and type(car.splinePosition) == "number" then
      others = true
      local lead = player.splinePosition - car.splinePosition
      if lead > 0.5 then lead = lead - 1.0 elseif lead < -0.5 then lead = lead + 1.0 end
      if lead * trackLength <= C.ROLLING_START_GREEN_RUNAWAY_GAP_M then return nil end
    end
  end
  return others and 0 or nil
end

local function CheckCarForGreen(carIndex, state, now, trackLength)
  local car = getCar(carIndex)
  if not (car and type(car.splinePosition) == "number") then
    return
  end
  if type(state.lastProgress) ~= "number" then
    state.lastProgress = U.NormalizeTrackProgress(car.splinePosition)
    state.travelled = state.travelled or 0.0
    state.wrapCount = state.wrapCount or 0
    return
  end
  local progress = U.NormalizeTrackProgress(car.splinePosition)
  -- A car teleported to the pits mid-formation jumps along the spline (e.g. 0.72 -> 0.03), which
  -- AccumulateTravel would read as a line crossing and arm the green for its whole class far from
  -- the line. Retired cars, and any frame that jumps further than a teleport, never arm green.
  local jump = progress - state.lastProgress
  if jump > 0.5 then jump = jump - 1.0 elseif jump < -0.5 then jump = jump + 1.0 end
  if state.retired or math.abs(jump) * (trackLength or 0) > C.ROLLING_START_TELEPORT_JUMP_METERS then
    state.lastProgress = progress
    return
  end
  local crossedForward = AccumulateTravel(state, progress)

  -- Travel is counted from the grid through the single-file run-up too (not only once double file
  -- starts), otherwise a car's first phase-2 frame measures from its stale grid progress and the
  -- class needs roughly an extra half lap before it can go green.
  if state.enteredPhase2 == true and crossedForward and (state.travelled or 0.0) >= C.ROLLING_START_GREEN_MIN_TRAVEL_LAP then
    state.greenArmed = true
  end
  state.lastProgress = progress
  if not state.greenArmed then return end
  local group = S.rollingStartGroups[state.groupIndex]
  if not group then
    Green.GiveRollingGreen(carIndex, state, now)
  elseif not group.green and RunawayCar(group, trackLength) ~= carIndex then
    -- Green on the line, whatever the state of the rows behind: it used to be held until the tail had
    -- closed up, which left the front row past the line without a green for up to 15 s.
    -- A human who drove off ahead of the class does not give it: the class would go green far before
    -- the line. The next car over the line does.
    U.Log(string.format("ROLLING: class %s green: car %d crossed the line", tostring(group.label), carIndex))
    GreenWholeClass(group, now)
  end
end

-- Detect each car's line crossings. A class goes green the moment its first car crosses the
-- start line having already covered at least GREEN_MIN_TRAVEL_LAP of a lap since leaving the
-- grid. Measuring travel (rather than counting crossings) keeps this correct whether the grid
-- sits just before the line (first crossing immediate, green after a full lap) or just after it
-- (first crossing already ~a lap in, green right there). The old fixed "two crossings" rule
-- made grid-after-line tracks such as Spa force a second, ~10-minute formation lap.
local function DetectGreenCrossings(now, trackLength)
  for _, carIndex in ipairs(S.rollingStartQueue) do
    local state = S.rollingStartCars[carIndex]
    if state and not state.green then CheckCarForGreen(carIndex, state, now, trackLength) end
  end
end

local function AllClassesGreen()
  for _, group in ipairs(S.rollingStartGroups or {}) do
    if not group.green then return false end
  end
  return true
end

local function CompleteRollingStart()
  -- No car is left holding a lane offset now that the whole field is racing. A class that went
  -- green only just now (or with a centred double file well off the racing line)
  -- can still be metres off the line: snapping that to 0 made the whole class swerve at once, so
  -- those cars keep easing back after completion (EasePostGreenOffsets).
  S.rollingPostGreenOffsets = {}
  for carIndex, state in pairs(S.rollingStartCars) do
    if carIndex ~= 0 or RCtl.DevAutopilotActive() then
      local offset = state.currentSplineOffset or 0.0
      if math.abs(offset) > 0.05 then
        S.rollingPostGreenOffsets[carIndex] = offset
      else
        RCtl.SetRollingLaneOffset(carIndex, 0.0)
      end
    end
    state.currentSplineOffset = 0.0
  end
  RCtl.ReleaseRollingPitBlock()
  S.rollingStartState = "complete"
  S.rollingStartStatus = "GREEN â€” GO"
  S.raceDisplayPending = nil
  S.raceDisplayStable = nil
  U.Log("ROLLING: every class received green.")
end

-- After completion: ease the leftover lane offsets back to the racing line at the green rate.
local function EasePostGreenOffsets(dt)
  local pending = S.rollingPostGreenOffsets
  if not pending or next(pending) == nil then return end
  local step = C.ROLLING_START_GREEN_OFFSET_RAMP_MPS * dt
  for carIndex, offset in pairs(pending) do
    if math.abs(offset) <= step then
      RCtl.SetRollingLaneOffset(carIndex, 0.0)
      pending[carIndex] = nil
    else
      offset = offset - (offset > 0 and step or -step)
      RCtl.SetRollingLaneOffset(carIndex, offset)
      pending[carIndex] = offset
    end
  end
end

function M.UpdateRollingStart(sim)
  if S.rollingStartState == "idle" then return end
  if TearDownIfSessionChanged(sim) then return end
  local now = type(sim.time) == "number" and sim.time / 1000 or 0
  if S.rollingStartState == "complete" then
    local dt = ClampedFrameDelta(now)
    EasePostGreenOffsets(dt)
    -- The last class went green on the frame the start completed: finish its caution ramp.
    Formation.RampClassCaution(dt)
    return
  end
  if S.rollingStartState == "unavailable" or S.rollingStartState == "finished" then return end

  if HandleStagedOrEnded(sim, now) then return end
  if S.rollingStartState ~= "rolling" then return end

  local trackLength = sim.trackLengthM
  if not U.IsFinite(trackLength) or trackLength <= C.ROLLING_START_MIN_TRACK_LENGTH_M then
    RCtl.MarkRollingStartUnavailable(require("src/i18n").Msg("msg.trackLengthInFormation"))
    return
  end

  ShortStart.HoldPlayer()
  Formation.MaintainRollingFormation(ClampedFrameDelta(now), trackLength)
  DetectGreenCrossings(now, trackLength)

  -- The procedure is complete once every class has gone green.
  if AllClassesGreen() then
    CompleteRollingStart()
    return
  end

  local playerState = S.rollingStartCars[0]
  if playerState and not playerState.green then
    S.rollingStartStatus = playerState.enteredPhase2 and "DOUBLE FILE â€” FORMATION" or "SINGLE FILE â€” FORMATION"
  end
end

return M

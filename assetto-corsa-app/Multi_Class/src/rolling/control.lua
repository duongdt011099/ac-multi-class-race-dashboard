-- Low-level AI control for the rolling start: lane offsets, pit-teleport block, hold/release.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Audio = require("src/audio")
local Slide = require("src/ai/slide")

local sFormat = string.format
local setAITopSpeed = physics.setAITopSpeed
local setAICaution = physics.setAICaution
local setAIThrottleLimit = physics.setAIThrottleLimit

local M = {}

-- CSP keeps a car on a lateral lane offset from the AI racing line. The offset is in metres and is
-- applied through setAISplineAbsoluteOffset (the fraction-based setAISplineOffset is a different,
-- much smaller unit and does not hold a two-wide formation at speed).
function M.SetRollingLaneOffset(carIndex, offsetMeters)
  pcall(physics.setAISplineAbsoluteOffset, carIndex, offsetMeters, false)
end

-- Belt-and-suspenders guard against AC teleporting a long-held car to the pits while it is being
-- held on the grid. physics.blockTeleportingToPits() takes NO arguments, is GLOBAL (it is not a
-- per-car flag) and returns an ac.Disposable - a function you must call to release the block.
-- The old code called it as (carIndex, blocked) and discarded the returned disposable, so every
-- hold/release left a fresh permanent global block active. That is what stopped the PLAYER from
-- being moved to the pits at the end of the race (black screen / lost wheel / no pit teleport).
-- Acquire the block once for the formation and release it as soon as the formation is over.
function M.AcquireRollingPitBlock()
  if S.rollingPitBlock == nil and type(physics.blockTeleportingToPits) == "function" then
    local ok, disposable = pcall(physics.blockTeleportingToPits)
    if ok and disposable ~= nil then
      S.rollingPitBlock = disposable
    end
    U.Log(sFormat("ROLLING: pit teleport block acquired=%s", tostring(S.rollingPitBlock ~= nil)))
  end
end

function M.ReleaseRollingPitBlock()
  if S.rollingPitBlock ~= nil then
    pcall(S.rollingPitBlock)
    S.rollingPitBlock = nil
  end
end

-- Formation aggression: CSP's AI pulls out of line to overtake a slower car in front according to
-- its aggression (the launcher value), and no speed cap or lane offset stops it trying: it peeks
-- out, is held back and returns to the file. Every car the formation drives is held at 0 until
-- it is handed back (green, abort, stall recovery). Each car's own value is kept for the session,
-- so the AI tuning layer takes the real one as its base even if it reads the car right after the
-- hand-back.
local originalAggression = {}   -- [carIndex] = the car's own aggression
local heldAggression = {}       -- [carIndex] = true while held at 0

function M.HoldAggression(carIndex)
  if heldAggression[carIndex] then return end
  if originalAggression[carIndex] == nil then
    local car = ac.getCar(carIndex)
    local a = car and car.aiAggression
    if type(a) ~= "number" then return end
    originalAggression[carIndex] = a
  end
  if pcall(physics.setAIAggression, carIndex, 0.0) then heldAggression[carIndex] = true end
end

function M.RestoreAggression(carIndex)
  if not heldAggression[carIndex] then return end
  heldAggression[carIndex] = nil
  pcall(physics.setAIAggression, carIndex, originalAggression[carIndex])
end

-- The car's own aggression from before the formation held it, nil if it was never held.
function M.BaseAggression(carIndex)
  return originalAggression[carIndex]
end

-- CSP retires an AI car that stands still for a while, and a retired car never drives again. Has to be
-- called again and again for as long as a car that is to go back out is standing.
function M.KeepFromRetiring(carIndex)
  if type(physics.preventAIFromRetiring) == "function" then pcall(physics.preventAIFromRetiring, carIndex) end
end

-- Gets a car that stood in the pits for long going: also wakes its body, which the physics engine puts to sleep.
function M.SendOut(carIndex)
  M.KeepFromRetiring(carIndex)
  M.RestoreAIControl(carIndex, false)
  if type(physics.awakeCar) == "function" then pcall(physics.awakeCar, carIndex) end
end

function M.RestoreAIControl(carIndex, clearOffset)
  M.RestoreAggression(carIndex)
  pcall(setAITopSpeed, carIndex, 999999.0)
  pcall(setAIThrottleLimit, carIndex, 1.0)
  pcall(setAICaution, carIndex, 1.0)
  pcall(physics.setAIStopCounter, carIndex, 0.0)
  if clearOffset ~= false then
    M.SetRollingLaneOffset(carIndex, 0.0)
  end
end

-- Hands the human car to (or takes it back from) CSP's AI driver. Only used for the optional
-- single-file autopilot; S.playerAutopilotOn tracks it so it is released exactly once.
function M.SetPlayerAutopilot(enabled)
  if enabled == (S.playerAutopilotOn == true) then return end
  if type(physics.setCarAutopilot) ~= "function" then
    if enabled then U.Log("ROLLING: physics.setCarAutopilot is unavailable; autopilot skipped") end
    return
  end
  -- Signature is setCarAutopilot(active, chooseTyres): it always acts on the user car, there is no
  -- car index argument (passing 0 first would read as active=true).
  local ok, err = pcall(physics.setCarAutopilot, enabled)
  if not ok then
    U.Log("ROLLING: setCarAutopilot failed: " .. tostring(err))
    return
  end
  S.playerAutopilotOn = enabled
  if not enabled then M.RestoreAIControl(0, true) end
  U.Log("ROLLING: player autopilot " .. (enabled and "ON" or "OFF (manual)"))
end

-- True only in developer mode while the autopilot drives the human car. Every dev-only behaviour of
-- the rolling start goes through this, so with developer mode off the code paths are the originals.
function M.DevAutopilotActive()
  return S.developerMode == true and S.playerAutopilotOn == true
end

function M.RestoreRollingStartControls()
  Audio.Reset()
  M.SetPlayerAutopilot(false)
  -- The player car (index 0) is never held, so only the AI cars need their controls handed back.
  for carIndex in pairs(S.rollingStartCars) do
    if carIndex ~= 0 then
      M.RestoreAIControl(carIndex, true)
      Slide.SetGrip(carIndex, C.AI_BASE_GRIP)
    end
  end

  M.ReleaseRollingPitBlock()

  S.rollingStartCars = {}
  S.rollingStartGroups = {}
  S.rollingStartQueue = {}
  S.rollingStartRaceHasStarted = false
  S.rollingStartReleaseTimer = 0.0
  S.rollingStartSessionTime = 0.0
  S.rollingStartLastFrame = nil
  S.rollingStartSessionKey = nil
end

-- message: a T.Msg (or a plain string). The log gets it in English, the toast in the player's language.
function M.MarkRollingStartUnavailable(message)
  local T = require("src/i18n")
  message = message or T.Msg("msg.rollingUnavailable")
  M.RestoreRollingStartControls()
  S.rollingStartState = "unavailable"
  S.rollingStartStatus = T.English(message)
  U.Log("ROLLING: unavailable: " .. S.rollingStartStatus)
  pcall(function() ui.toast(ui.Icons.Warning, T.Text(message)) end)
end

function M.HoldRollingCar(carIndex)
  -- The human car is only ever held while the autopilot is driving it.
  if carIndex == 0 and S.playerAutopilotOn ~= true then return end

  setAITopSpeed(carIndex, 0.0)
  setAIThrottleLimit(carIndex, 0.0)
  setAICaution(carIndex, 1.0)
  physics.setAIStopCounter(carIndex, C.ROLLING_START_STOP_COUNTER_HELD)
  M.SetRollingLaneOffset(carIndex, 0.0)
end

-- Short description of the car ahead in the class order: its speed and how far in front it is.
-- Added to the release log so the run-up spacing can be checked in the log.
local function AheadInfo(state)
  local group = S.rollingStartGroups and S.rollingStartGroups[state.groupIndex]
  if not (group and group.cars and state.classPosition) then return "" end
  local aheadIndex = group.cars[state.classPosition - 1]
  local aheadCar = aheadIndex and ac.getCar(aheadIndex)
  if not aheadCar then return "" end

  local gapText = ""
  local sim = ac.getSim()
  local trackLength = sim and sim.trackLengthM
  local car = ac.getCar(state.carIndex)
  if type(trackLength) == "number" and trackLength > 0
      and type(aheadCar.splinePosition) == "number" and car
      and type(car.splinePosition) == "number" then
    local d = aheadCar.splinePosition - car.splinePosition
    if d > 0.5 then d = d - 1.0 elseif d < -0.5 then d = d + 1.0 end
    gapText = sFormat(", %.0f m ahead", d * trackLength)
  end
  return sFormat(" | ahead car %d at %.0f km/h%s", aheadIndex, aheadCar.speedKmh or 0, gapText)
end

function M.ReleaseRollingCar(carIndex)
  local state = S.rollingStartCars[carIndex]
  if not state or state.released then return end

  state.released = true
  state.releasedAt = S.rollingStartSessionTime
  if carIndex == 0 then
    if S.autopilotEnabled and (S.developerMode or not S.rollingShortStart) then M.SetPlayerAutopilot(true) end
    if S.playerAutopilotOn then physics.setAIStopCounter(0, 0.0) end   -- lift the grid hold
    return
  end

  physics.setAIStopCounter(carIndex, 0.0)
  U.Log(sFormat("ROLLING: released car %d (queue %d)%s", carIndex, state.queueIndex or -1, AheadInfo(state)))
end

return M

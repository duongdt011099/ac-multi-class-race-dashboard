-- Ghost AI in qualifying: the AI cars keep driving their qualifying laps, but the human driver
-- neither sees nor touches them, so a flying lap is never ruined by traffic.
--   * the car's scene node is hidden (body, driver, wheels, shadows, mirrors),
--   * its name label is hidden (also skips it in src/nametags.lua, which reads isHidingLabels),
--   * its collisions are off (physics.disableCarCollisions; this marks the AI's own lap invalid in
--     AC, but the app only judges lap validity for the player, see src/lap_validity.lua).
--   * it drives as if alone: caution 0 (no gap kept to the car ahead) and held on its racing line
--     with AI awareness overridden (no swerving round other cars). src/ai/tuning.lua also skips
--     its traffic logic for it (yielding, avoiding, slipstream / dirty air, following speed cap).
-- The car the camera is focused on stays visible, so watching an AI car still works. The AI
-- still shows on the leaderboard and track map.
-- Everything is restored the moment the session is not a live qualifying session any more.
local S = require("src/state")
local U = require("src/util")
local C = require("src/constants")
local Sess = require("src/session")

local M = {}

local ghosted = {}   -- car index -> { node = ac.SceneReference, hidden = bool }
local active = false
local nextPinAt = 0.0
local PIN_EVERY_SECONDS = 1.0   -- re-sent now and then in case another feature reset them

-- Drive as if the track were empty: no following gap, no moving off the line for other cars.
local function pin(i)
  pcall(physics.setAICaution, i, 0.0)
  pcall(physics.setAISplineAbsoluteOffset, i, 0.0, true)
end

-- Car i is a ghost right now (the AI layer drives it as if alone).
function M.IsGhost(i)
  return ghosted[i] ~= nil
end

-- Re-applies the solo driving at once (after the AI layer released its own offset).
function M.Pin(i)
  if ghosted[i] then pin(i) end
end

local function setHidden(i, entry, hidden)
  if entry.hidden == hidden then return end
  entry.hidden = hidden
  if entry.node then pcall(entry.node.setVisible, entry.node, not hidden) end
end

local function restoreCar(i, entry)
  setHidden(i, entry, false)
  pcall(physics.disableCarCollisions, i, false)
  pcall(ac.hideCarLabels, i, false)
  pcall(physics.setAISplineAbsoluteOffset, i, 0.0, false)
  pcall(physics.setAICaution, i, 1.0)
end

-- Gives every ghosted car back its look, label and collisions.
function M.Reset()
  if not active and next(ghosted) == nil then return end
  for i, entry in pairs(ghosted) do restoreCar(i, entry) end
  ghosted = {}
  nextPinAt = 0.0
  if active then U.Log("GHOST: qualifying ghost AI off, cars restored") end
  active = false
end

local function wanted(sim)
  if not S.ghostAIInQualifying then return false end
  if sim.isInMainMenu == true or sim.isSessionStarted ~= true then return false end
  return Sess.ReadLiveSessionType(sim) == C.SESSION_TYPE_QUALIFY
end

local function ghostCar(i)
  local node = nil
  local okNode, ref = pcall(ac.findNodes, "carRoot:" .. i)
  if okNode and ref then node = ref end
  local entry = { node = node, hidden = false }
  ghosted[i] = entry
  pcall(physics.disableCarCollisions, i, true)
  pcall(ac.hideCarLabels, i, true)
  pin(i)
  return entry
end

function M.Update(sim)
  if not wanted(sim) then
    M.Reset()
    return
  end
  if not active then
    active = true
    U.Log("GHOST: qualifying ghost AI on")
  end
  local focused = sim.focusedCar
  local now = os.clock()
  local repin = now >= nextPinAt
  if repin then nextPinAt = now + PIN_EVERY_SECONDS end
  for i = 0, sim.carsCount - 1 do
    local car = ac.getCar(i)
    local isGhost = car ~= nil and car.isAIControlled == true and i ~= S.safetyCarIndex
    local entry = ghosted[i]
    if isGhost then
      entry = entry or ghostCar(i)
      setHidden(i, entry, i ~= focused)
      if repin then pin(i) end
    elseif entry then
      -- The car was taken over (or became the safety car): hand it back as a normal car.
      restoreCar(i, entry)
      ghosted[i] = nil
    end
  end
end

return M

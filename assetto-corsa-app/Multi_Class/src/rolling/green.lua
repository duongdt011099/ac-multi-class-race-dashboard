-- Rolling start: green light for a single car.
local S = require("src/state")
local U = require("src/util")
local RCtl = require("src/rolling/control")
local C = require("src/constants")
local Slide = require("src/ai/slide")

local sFormat = string.format

local M = {}

function M.GiveRollingGreen(carIndex, state, now)
  if state.green then return end

  state.green = true
  state.greenAt = now
  -- Hand the AI back its racing controls now; the lane offset eases out over the next moments.
  -- The human car counts too when the autopilot drives it (developer mode never hands it back).
  if carIndex ~= 0 or RCtl.DevAutopilotActive() then
    RCtl.RestoreAIControl(carIndex, false)
    Slide.SetGrip(carIndex, C.AI_BASE_GRIP)
  end
  U.Log(sFormat("ROLLING: car %d green at progress %.3f", carIndex, state.lastProgress or -1))
  if carIndex == 0 then
    S.rollingStartStatus = "GREEN â€” GO"
  end
end

return M

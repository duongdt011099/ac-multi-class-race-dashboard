-- Developer mode only, to try driver changes without driving a whole stint.
-- Ctrl+V: the autopilot brings the human's own car in, and the human chooses the next driver in the window.
-- Ctrl+B: one of the other cars comes in. It is the car the camera is on, or else the one that reaches the end
-- of its lap first; each further press calls the next car.
-- frame.lua loads this file only while S.developerMode is on; nothing else knows about it.
local S = require("src/state")
local U = require("src/util")
local Crew = require("src/drivers/crew")
local Change = require("src/drivers/change")

local M = {}

local KEY_CONTROL, KEY_V, KEY_B = 17, 86, 66
local LAST_CALL_SPLINE = 0.85   -- past this point a car is too late for this lap's pit entry
local wasDown = {}

-- True once when Ctrl and the key go down.
local function pressed(key)
  local ok, down = pcall(function() return ac.isKeyDown(KEY_CONTROL) and ac.isKeyDown(key) end)
  down = ok and down == true
  local new = down and not wasDown[key]
  wasDown[key] = down
  return new
end

local function show(text)
  U.Log("DEV: " .. text)
  pcall(ac.setMessage, "Developer mode", text)
end

-- The cars to try, best first.
local function candidates(sim)
  local list = {}
  for i in pairs(Crew.All()) do
    local car = i ~= 0 and ac.getCar(i)
    if car then
      local spline = car.splinePosition or 0
      local rank = i == sim.focusedCar and 2 or spline < LAST_CALL_SPLINE and spline or spline - 1
      list[#list + 1] = { index = i, rank = rank }
    end
  end
  table.sort(list, function(a, b)
    if a.rank ~= b.rank then return a.rank > b.rank end
    return a.index < b.index
  end)
  return list
end

local function callAI(sim)
  for _, c in ipairs(candidates(sim)) do
    if Change.CallIn(c.index) then
      show(string.format("car %d (%s) comes in for a driver change", c.index, Crew.Name(c.index)))
      return
    end
  end
  show("no AI car is free to come in")
end

local function callOwn()
  if Change.CallIn(0) then
    show("your car goes to the pits: choose the next driver in the window")
  else
    show("your car cannot come in now (it is already called, or in the pits)")
  end
end

function M.Update(sim)
  local own, other = pressed(KEY_V), pressed(KEY_B)
  if not (own or other) or S.developerMode ~= true then return end
  if not Change.Running() then
    show("driver changes are not running (only in a green career race over 30 minutes)")
  elseif own then
    callOwn()
  else
    callAI(sim)
  end
end

return M

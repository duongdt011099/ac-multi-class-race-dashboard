-- Multiple Class Race: entry point. All logic lives in src/; this file only wires the
-- functions named in manifest.ini and the game callbacks to the modules.
local U = require("src/util")
local Frame = require("src/frame")
local Draw = require("src/leaderboard/draw")
local Config = require("src/config_window")
local GreenLights = require("src/green_lights")
local RCtl = require("src/rolling/control")
local Exporter = require("src/export/exporter")
local TrackMap = require("src/map/trackmap")
local Nametags = require("src/nametags")
local GapGuide = require("src/rolling/gap_guide")
local DriverScreen = require("src/drivers/screen")
local DriverChoice = require("src/drivers/choice")

Nametags.Init()
GapGuide.Init()
Draw.Init()
DriverScreen.Init()

function script.update(dt)
  Frame.Update(dt)
end

function script.clLeaderboard(dt)
  Draw.Leaderboard(dt)
end

function script.clRelative(dt)
  Draw.Relative(dt)
end

function script.clGreenLights(dt)
  GreenLights.Draw(dt)
end

function script.clTrackMap(dt)
  TrackMap.Draw(dt)
end

function script.clDriverChange()
  DriverChoice.Draw()
end

function script.clDevLog(dt)
  require("src/dev/log_window").Draw(dt)
end

function script.clConfig()
  Config.Draw()
end

ac.onSessionStart(function(sessionIndex, restarted)
  Frame.OnSessionStart(sessionIndex, restarted)
end)

local function registerReleaseCallbacks()
  local okRelease, releaseErr = pcall(ac.onRelease, Exporter.ExportExpiredSessionOnRelease)
  if not okRelease then
    U.Log("EXPORT: failed to register release fallback: " .. tostring(releaseErr))
  end

  local okRolling, rollingErr = pcall(ac.onRelease, function()
    RCtl.RestoreRollingStartControls(false)
    pcall(require("src/yellow/yellow").Reset)
    pcall(require("src/race_control/flag_lights").Reset)
    pcall(require("src/ghost_quali").Reset)
    pcall(require("src/visible_cars").Reset)
    pcall(require("src/pit/pit_stop").Reset)
  end)
  if not okRolling then
    U.Log("ROLLING: failed to register cleanup callback: " .. tostring(rollingErr))
  end
end

if type(ac.onRelease) == "function" then
  registerReleaseCallbacks()
end

U.Log("=== APP LOADED ===")

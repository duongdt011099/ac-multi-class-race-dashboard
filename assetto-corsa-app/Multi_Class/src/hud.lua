-- Shared HUD layer: one ui.onExclusiveHUD registration (called before the other apps draw, so the
-- leaderboard and map stay on top) that runs every screen-space overlay projected onto the 3D view
-- (driver name tags, the formation gap readout). Each drawer runs in its own pcall, so one failing
-- overlay never hides the others.
local U = require("src/util")

local Hud = {}

local drawers = {}   -- list of { name, fn, failed }
local registered = false

local function drawAll(mode)
  if mode ~= "game" and mode ~= "replay" then return end
  for _, d in ipairs(drawers) do
    local ok, err = pcall(d.fn, mode)
    if not ok and not d.failed then
      d.failed = true
      U.Log("HUD: " .. d.name .. " draw failed: " .. tostring(err))
    end
  end
  -- Return nothing: the rest of the HUD and the other apps draw as usual.
end

local function ensureRegistered()
  if registered or type(ui.onExclusiveHUD) ~= "function" then return end
  local ok, err = pcall(ui.onExclusiveHUD, drawAll)
  registered = ok
  if not ok then U.Log("HUD: failed to register the HUD callback: " .. tostring(err)) end
end

-- Adds a drawer, called as fn(mode) every frame in game and replay views. Drawers run in the order
-- they were added (later ones on top). Needs a CSP build with ui.onExclusiveHUD; without it the
-- drawers simply never run.
function Hud.Add(name, fn)
  drawers[#drawers + 1] = { name = name, fn = fn }
  ensureRegistered()
end

return Hud

-- Draws the flag panels in the light flag_lights.lua picked for each: writes the panel's own material
-- and redraws its mesh over the track's drawing of it. Knows nothing about why a panel is lit.
local C = require("src/constants")
local U = require("src/util")
local Panels = require("src/race_control/panels")

local sFormat = string.format

local M = {}

-- The lights a panel can show. rgb is the plain 0-255 colour (used as it is by the redraw), glow the
-- material multiplier for the track's lighting; blink alternates it with dark. Besides these,
-- "dark" is off and "original" holds the panel at its own look.
local LIGHTS = {
  yellow    = { rgb = C.PANEL_YELLOW_RGB, glow = C.PANEL_BRIGHTNESS, blink = true },
  green     = { rgb = C.PANEL_GREEN_RGB, glow = C.PANEL_BRIGHTNESS },
  blue      = { rgb = C.PANEL_BLUE_RGB, glow = C.PANEL_BLUE_BRIGHTNESS, blink = true },
  chequered = { rgb = C.PANEL_WHITE_RGB, glow = C.PANEL_BRIGHTNESS, blink = true },
}
local DARK = rgb(0, 0, 0)

local clock = 0.0
local inReplay = false
local active = false      -- true while any panel is driven by the app
local drawHandle = nil
local readbackAt = nil    -- clock at which to log what a blue panel really shows (once per lapping)

local function glowColour(light)
  local k = light.glow / 255
  return rgb(light.rgb[1] * k, light.rgb[2] * k, light.rgb[3] * k)
end

-- Sets a panel's colour for this frame (panel.want / panel.wantKey); want nil = original look.
local function setPanel(panel, name, blinkOn)
  local light = name and LIGHTS[name]
  local want, key = nil, name or "off"
  if light and (blinkOn or not light.blink) then
    want = glowColour(light)
  elseif light or name == "dark" then
    want, key = DARK, "dark"
  end
  panel.want, panel.wantKey, panel.force = want, key, name ~= nil
end

-- Writes the decided colours. Driven panels are written every time (the track config's flashing
-- flag adjustments rewrite ksEmissive each frame); the rest only when they change back.
local function pushColours()
  for _, panel in ipairs(Panels.List()) do
    Panels.Set(panel, panel.want, panel.wantKey, panel.force)
  end
end

-- Diagnostics: how often the track config rewrote a driven panel between the app's update and the
-- scene-ready write (logged every few seconds while panels are driven).
local overwriteFrames, checkedFrames, overwriteLogAt = 0, 0, 0.0

local function checkOverwritten()
  for _, panel in ipairs(Panels.List()) do
    if panel.want then
      local e = Panels.ReadEmissive(panel)
      local w = panel.want
      checkedFrames = checkedFrames + 1
      if math.abs(e.r - w.r) + math.abs(e.g - w.g) + math.abs(e.b - w.b) > 0.05 then
        overwriteFrames = overwriteFrames + 1
      end
      break
    end
  end
  if clock >= overwriteLogAt and checkedFrames > 0 then
    U.Log(sFormat("LIGHTS: track config rewrote a driven panel in %d of %d frames before the scene-ready write%s",
        overwriteFrames, checkedFrames, inReplay and " (replay)" or ""))
    overwriteFrames, checkedFrames, overwriteLogAt = 0, 0, clock + 5.0
  end
end

-- Redraws every driven panel's own mesh in its colour, over the track's drawing of it. The track
-- config's flag adjustments can rewrite the panel material after every write the app makes (seen in
-- replays: the green "start" flag flashing through the blue); a redraw does not depend on the
-- material, so the colour always shows. The shader stays trivial: one that fails to compile halts
-- the whole script.
local overlayParams = {
  mesh = nil,
  transform = "original",
  textures = {},
  values = { gColor = rgbm(0, 0, 0, 1) },
  -- gWhiteRefPoint: the scene's white level (as CSP's own debug app uses it), so 0..1 colours show
  -- as themselves whatever the exposure.
  shader = "float4 main(PS_IN pin) { return float4(gColor.rgb * gWhiteRefPoint, 1); }",
}
local overlayFailed = false

-- The chequered flag: black and white squares laid over the board's face, in world space (the boards'
-- texture coordinates differ from track to track). `side` runs along the face, whichever way it points.
local chequeredParams = {
  mesh = nil,
  transform = "original",
  textures = {},
  values = { gCentre = vec3(), gSquare = 0.25, gBright = C.PANEL_OVERLAY_BRIGHTNESS },
  shader = [[
    float4 main(PS_IN pin) {
      float3 pos = pin.PosC + gCameraPosition - gCentre;
      float2 side = float2(pin.NormalW.z, -pin.NormalW.x);
      side /= max(length(side), 0.001);
      float2 cell = floor(float2(dot(pos.xz, side), pos.y) / gSquare);
      float white = frac((cell.x + cell.y) * 0.5) < 0.25 ? 1 : 0;
      float3 shown = white * gBright;
      return float4(shown * gWhiteRefPoint, 1);
    }
  ]],
}

-- About five squares across a board, whatever its size; a group's size says nothing about its boards.
local function chequeredSquare(panel)
  if panel.group then return 0.25 end
  return math.max(0.1, math.min(0.5, (panel.size or 1.25) / 5))
end

local function overlayColour(key)
  local c = LIGHTS[key] and LIGHTS[key].rgb
  if not c then return rgbm(0, 0, 0, 1) end
  local k = C.PANEL_OVERLAY_BRIGHTNESS / 255
  return rgbm(c[1] * k, c[2] * k, c[3] * k, 1)
end

local function drawOverlays()
  if overlayFailed then return end
  render.setBlendMode(render.BlendMode.Opaque)
  render.setDepthMode(render.DepthMode.ReadOnlyLessEqual)
  render.setCullMode(render.CullMode.None)
  for _, panel in ipairs(Panels.List()) do
    if panel.want then
      local params = overlayParams
      if panel.wantKey == "chequered" then
        params = chequeredParams
        params.values.gCentre = panel.center
        params.values.gSquare = chequeredSquare(panel)
      else
        params.values.gColor = overlayColour(panel.wantKey)
      end
      params.mesh = panel.ref
      local ok, err = pcall(render.mesh, params)
      if not ok then
        overlayFailed = true
        U.Log("LIGHTS: board redraw failed, using material colours only: " .. tostring(err))
        return
      end
    end
  end
end

-- Extra writes after CSP's own per-frame material adjustments (which run after script.update):
-- when the scene is ready (before the main pass is drawn) and again while the track is drawn, plus
-- the redraw of the driven panels.
local function ensureDrawHandle()
  if drawHandle then return end
  local handles = {}
  local okReady, ready = pcall(render.onSceneReady, function()
    if active then
      pcall(checkOverwritten)
      pcall(pushColours)
    end
  end)
  if okReady and ready then handles[#handles + 1] = ready end
  local okDraw, draw = pcall(render.on, "main.track.opaque", function()
    if active then
      pcall(pushColours)
      pcall(drawOverlays)
    end
  end)
  if okDraw and draw then handles[#handles + 1] = draw end
  if #handles == 0 then
    U.Log("LIGHTS: could not register the render callbacks: " .. tostring(ready) .. " / " .. tostring(draw))
    return
  end
  drawHandle = handles
end

local function disposeDrawHandle()
  if not drawHandle then return end
  local handles = drawHandle
  drawHandle = nil
  for _, handle in ipairs(handles) do
    if not pcall(function() handle:dispose() end) then pcall(handle) end
  end
end

-- One log line per lapping: what a blue panel really shows half a second after it went blue.
local function logReadback()
  if not readbackAt or clock < readbackAt then return end
  readbackAt = nil
  for _, panel in ipairs(Panels.List()) do
    if panel.wantKey == "blue" or panel.wantKey == "dark" then
      local e = Panels.ReadEmissive(panel)
      local w = panel.want or DARK
      U.Log(sFormat("LIGHTS: panel at p=%.3f wants %s (%.2f,%.2f,%.2f), shows (%.2f,%.2f,%.2f)",
          panel.p, panel.wantKey, w.r, w.g, w.b, e.r, e.g, e.b))
      return
    end
  end
end

-- Shows on every panel the light lightFor(panel) names (nil = the panel's original look).
function M.Paint(now, replay, lightFor)
  clock, inReplay = now, replay
  local blinkOn = math.floor(clock / C.BLUE_BLINK_SECONDS) % 2 == 0
  active = false
  for _, panel in ipairs(Panels.List()) do
    setPanel(panel, lightFor(panel), blinkOn)
    if panel.force then active = true end
  end
  pushColours()
  if active then ensureDrawHandle() end
  logReadback()
end

function M.LogReadbackAt(at)
  readbackAt = at
end

function M.IsActive()
  return active
end

function M.Reset()
  disposeDrawHandle()
  readbackAt = nil
  overwriteLogAt = 0.0
  Panels.RestoreAll()
  active = false
end

return M

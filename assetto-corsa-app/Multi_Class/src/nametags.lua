-- Driver name tags: a label above every car with its class (in the class colour) and the driver's
-- name. Drawn on the HUD layer (ui.onExclusiveHUD, called before the other apps, so the leaderboard
-- and map stay on top), positioned by projecting a point just above each car's roof to the screen.
-- Switched by S.showDriverNameTags (config window, "General").
local S = require("src/state")
local U = require("src/util")
local Roster = require("src/map/roster")
local Sess = require("src/session")
local TrackMap = require("src/map/trackmap")

local Nametags = {}

-- Only cars near your own (focused) car get a tag: they fade in between SHOW_DISTANCE and
-- FADE_START metres from it. Tag size still follows the distance to the camera.
local SHOW_DISTANCE = 50
local FADE_START = 35
local MAX_DISTANCE = 220     -- metres from the camera: farther cars get no tag (TV cameras)
local NEAR_DISTANCE = 15     -- closer than this (to the camera) the tag is drawn at full size
local FONT_NEAR, FONT_FAR = 12, 9
local POSITION_REFRESH = 0.5 -- seconds between class position updates
local ROOF_GAP = 0.75        -- metres between the roof and the tag (high enough to keep the car in view)

local hasDWrite = type(ui.pushDWriteFont) == "function" and type(ui.dwriteDrawText) == "function"
    and type(ui.measureDWriteText) == "function"
local FONT = "Segoe UI;Weight=Bold"
local TAG_OPACITY = 0.80     -- the whole tag is drawn at this opacity
-- A tag fading in or out is only drawn once its fade reaches this level: below it the tag is hidden
-- instead of showing as a barely visible ghost on cars further away.
local MIN_FADE = 0.65

local NAME_BG = rgbm(0.03, 0.03, 0.04, 0.72)
local tmpPos = vec3()
local visible = {}           -- reused list of { index, dist, x, y }

local function measure(text, size)
  if hasDWrite then return ui.measureDWriteText(text, size) end
  return ui.measureText(text)
end

local function drawText(text, size, pos, color)
  if hasDWrite then ui.dwriteDrawText(text, size, pos, color) else ui.drawText(text, pos, color) end
end

local function driverName(i, info)
  if info and type(info.driver) == "string" and info.driver ~= "" then return info.driver end
  local ok, name = pcall(ac.getDriverName, i)
  return (ok and type(name) == "string") and name or ""
end

-- Dark text on light class colours, white on dark ones.
local function textOn(color)
  local lum = 0.299 * color.r + 0.587 * color.g + 0.114 * color.b
  return lum > 0.6 and rgbm(0.05, 0.05, 0.06, 1) or rgbm(1, 1, 1, 1)
end

local function withAlpha(c, a) return rgbm(c.r, c.g, c.b, (c.mult or 1) * a) end

local POS_BG = rgbm(0.95, 0.95, 0.96, 1)
local POS_TEXT = rgbm(0.05, 0.05, 0.06, 1)
local LEFT_CORNERS = ui.CornerFlags and ui.CornerFlags.Left

-- One tag: [P2][GT3][Driver Name]. The position box is white, the class box takes the class
-- colour and the name sits on a dark background with a thin class-colour underline.
local function drawTag(entry, positions)
  local i = entry.index
  local info = Roster.byIndex[i]
  local name = driverName(i, info)
  local className = info and info.class or ""
  if name == "" and className == "" then return end
  local pos = positions[i]
  local posText = pos and ("P" .. pos) or ""

  local t = math.max(0, math.min(1, (entry.dist - NEAR_DISTANCE) / (MAX_DISTANCE - NEAR_DISTANCE)))
  local size = FONT_NEAR + (FONT_FAR - FONT_NEAR) * t
  local near = entry.near
  local fade = near <= FADE_START and 1 or math.max(0, 1 - (near - FADE_START) / (SHOW_DISTANCE - FADE_START))
  if fade < MIN_FADE then return end
  local alpha = fade * TAG_OPACITY

  local small = size * 0.85
  local padX, padY = size * 0.4, size * 0.12
  local posSize = measure(posText, small)
  local classSize = measure(className, small)
  local nameSize = measure(name, size)
  local h = math.max(nameSize.y, classSize.y, posSize.y) + padY * 2
  local posW = posText ~= "" and (posSize.x + padX * 2) or 0
  local classW = className ~= "" and (classSize.x + padX * 2) or 0
  local nameW = name ~= "" and (nameSize.x + padX * 2) or 0
  local w = posW + classW + nameW
  local x0 = entry.x - w / 2
  local y0 = entry.y - h

  local classColor = (info and info.color) or Roster.fallbackColor
  local rounding = h * 0.25
  ui.drawRectFilled(vec2(x0, y0), vec2(x0 + w, y0 + h), withAlpha(NAME_BG, alpha), rounding)
  local x = x0
  if posW > 0 then
    ui.drawRectFilled(vec2(x, y0), vec2(x + posW, y0 + h), withAlpha(POS_BG, alpha), rounding, LEFT_CORNERS)
    drawText(posText, small, vec2(x + padX, y0 + (h - posSize.y) / 2), withAlpha(POS_TEXT, alpha))
    x = x + posW
  end
  if classW > 0 then
    ui.drawRectFilled(vec2(x, y0), vec2(x + classW, y0 + h), withAlpha(classColor, alpha),
        x == x0 and rounding or 0, x == x0 and LEFT_CORNERS or nil)
    drawText(className, small, vec2(x + padX, y0 + (h - classSize.y) / 2), withAlpha(textOn(classColor), alpha))
    x = x + classW
  end
  if nameW > 0 then
    -- Thin class-colour underline ties the name to the class box.
    ui.drawRectFilled(vec2(x, y0 + h - 1.5), vec2(x0 + w - rounding * 0.5, y0 + h), withAlpha(classColor, alpha * 0.9), 0)
    drawText(name, size, vec2(x + padX, y0 + (h - nameSize.y) / 2), withAlpha(rgbm(1, 1, 1, 1), alpha))
  end
end

local positions, positionsAt = {}, -100

local function draw()
  if not S.showDriverNameTags then return end
  -- Only for sessions launched from the dashboard: otherwise a leftover mcr_session.json from an
  -- earlier dashboard race would still feed the tags.
  if not Sess.IsDashboardLaunch() then return end
  local sim = ac.getSim()
  if not sim or sim.isInMainMenu then return end
  Roster.Update(os.clock())

  -- Distances are measured from the focused car (your car, or the one a replay/TV camera follows);
  -- with no focused car, from the camera.
  local focused = sim.focusedCar >= 0 and ac.getCar(sim.focusedCar) or nil
  local origin = focused and focused.position or sim.cameraPosition

  local count = 0
  for i = 0, sim.carsCount - 1 do
    local car = ac.getCar(i)
    if car and i ~= sim.focusedCar and i ~= S.safetyCarIndex and car.isActive and not car.isHidingLabels then
      local dist = car.distanceToCamera
      local near = car.position:distance(origin)
      if dist and dist > 1 and dist < MAX_DISTANCE and near < SHOW_DISTANCE then
        local height = 1.2
        if car.aabbSize and car.aabbSize.y > 0.5 then height = math.min(2.5, car.aabbSize.y) end
        tmpPos:set(car.position):addScaled(car.up, height + ROOF_GAP)
        local p = ui.projectPoint(tmpPos)
        if U.IsFinite(p.x) and U.IsFinite(p.y) then
          count = count + 1
          local e = visible[count] or {}
          visible[count] = e
          e.index, e.dist, e.near, e.x, e.y = i, dist, near, p.x, p.y
        end
      end
    end
  end
  for k = count + 1, #visible do visible[k] = nil end
  if count == 0 then return end

  -- Far tags first so the nearer ones are drawn on top.
  table.sort(visible, function(a, b) return a.dist > b.dist end)
  local now = os.clock()
  if now - positionsAt > POSITION_REFRESH or now < positionsAt then
    positionsAt = now
    local ok, result = pcall(TrackMap.ClassPositions)
    positions = ok and result or {}
  end

  if hasDWrite then ui.pushDWriteFont(FONT) end
  for k = 1, count do drawTag(visible[k], positions) end
  if hasDWrite then ui.popDWriteFont() end
end

local registered = false

-- Registers the HUD callback once. Needs a CSP build with ui.onExclusiveHUD; without it the setting
-- simply has no effect.
function Nametags.Init()
  if registered or type(ui.onExclusiveHUD) ~= "function" then return end
  local ok, err = pcall(ui.onExclusiveHUD, function(mode)
    if mode == "game" or mode == "replay" then
      local okDraw, drawErr = pcall(draw)
      if not okDraw and not Nametags.errorLogged then
        Nametags.errorLogged = true
        U.Log("NAMETAGS: draw failed: " .. tostring(drawErr))
      end
    end
    -- Return nothing: the rest of the HUD and the other apps draw as usual.
  end)
  registered = ok
  if not ok then U.Log("NAMETAGS: failed to register HUD callback: " .. tostring(err)) end
end

return Nametags

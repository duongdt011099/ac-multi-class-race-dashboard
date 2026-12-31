-- The map window: track outline and one dot per car (class color, class or overall position).
local Roster = require("src/map/roster")
local Track = require("src/map/track")
local S = require("src/state")
local LapValidity = require("src/lap_validity")
local RaceOrder = require("src/race_order")
local T = require("src/i18n")
local UT = require("src/ui_text")

local M = {}


local ROAD_EDGE = rgbm(0.02, 0.02, 0.03, 1)
local ROAD = rgbm(1, 1, 1, 1)
local WHITE = rgbm(1, 1, 1, 1)
local BLACK = rgbm(0, 0, 0, 1)
local PIT_COLOR = rgbm(0.48, 0.50, 0.55, 0.6)

local clock = 0

-- Follow (zoom) mode: meters of track visible across the window's shorter side, and where the
-- player's car sits on screen (fraction of the height; below centre to show more road ahead).
local FOLLOW_SPAN_M = 340
local FOLLOW_ANCHOR_Y = 0.62
local followAngle = nil  -- smoothed heading (radians) so the map does not jitter

local function smoothHeading(look, dt)
  local target = math.atan2(look.x, look.z)
  if not followAngle then followAngle = target return target end
  local diff = (target - followAngle + math.pi) % (2 * math.pi) - math.pi
  followAngle = followAngle + diff * math.min(1, (dt or 0) * 10)
  return followAngle
end

-- Pill-shaped toggle in the bottom-left corner, only while the cursor is over the map window.
local BTN_BG = rgbm(0.06, 0.06, 0.08, 0.78)
local BTN_BG_HOVER = rgbm(0.14, 0.14, 0.18, 0.9)
local BTN_BORDER = rgbm(1, 1, 1, 0.22)
local BTN_ACCENT = rgbm(0.98, 0.45, 0.12, 1)

local function drawModeButton(size)
  -- AllowWhenBlockedByActiveItem keeps the button alive while it is being pressed.
  local flags = ui.HoveredFlags and ui.HoveredFlags.AllowWhenBlockedByActiveItem
  if not ui.windowHovered(flags) then return false end

  local label = S.mapFollowMode and T.t("map.fullMap") or T.t("map.followCar")
  local fs, h = 13, 32
  ui.pushDWriteFont("Bahnschrift;Weight=Bold")
  local tw = ui.measureDWriteText(label, fs)
  local w = h + tw.x + 14
  local pos = vec2(14, size.y - h - 14)
  ui.setCursor(pos)
  local clicked = ui.invisibleButton("##mapmode", vec2(w, h))
  local over = ui.itemHovered()
  local pressed = ui.itemActive()
  if clicked then
    S.mapFollowMode = not S.mapFollowMode
    S.storedSettings.mapFollowMode = S.mapFollowMode
    followAngle = nil
  end

  local p2 = pos + vec2(w, h)
  ui.drawRectFilled(pos, p2, over and BTN_BG_HOVER or BTN_BG, h / 2)
  ui.drawRect(pos, p2, over and BTN_ACCENT or BTN_BORDER, h / 2, nil, 1.5)

  -- Icon disc on the left: the mode you switch to (arrow = follow, loop = full track).
  local c = pos + vec2(h / 2, h / 2)
  ui.drawCircleFilled(c, h / 2 - 4, pressed and WHITE or BTN_ACCENT, 24)
  local ic = pressed and BTN_ACCENT or WHITE
  if S.mapFollowMode then
    ui.drawCircle(c, 6, ic, 20, 2)
    ui.drawCircleFilled(c + vec2(0, -6), 2.2, ic, 10)
  else
    ui.drawTriangleFilled(c + vec2(0, -7), c + vec2(5.5, 6), c + vec2(-5.5, 6), ic)
    ui.drawTriangleFilled(c + vec2(0, 2.5), c + vec2(5.5, 6.5), c + vec2(-5.5, 6.5),
      pressed and WHITE or BTN_ACCENT)
  end

  ui.dwriteDrawText(label, fs, vec2(pos.x + h + 4, pos.y + (h - tw.y) / 2), WHITE)
  ui.popDWriteFont()
  return over
end

local function isRace()
  local ok, t = pcall(function() return ac.getSession(ac.getSim().currentSessionIndex).type end)
  return ok and t == ac.SessionType.Race
end

-- Builds the car list with overall and per-class positions.
local function collectCars(race)
  local cars = {}
  local total = ac.getSim().carsCount
  -- The safety car is the extra car after the competitors: it is never drawn.
  if S.driverCount > 0 and S.driverCount < total then total = S.driverCount end
  for i = 0, total - 1 do
    local car = ac.getCar(i)
    if car and car.isConnected and i ~= S.safetyCarIndex then
      local key
      if race then
        -- Like the leaderboard: once the race is finished the engine rewrites racePosition, so a
        -- car's frozen finishing position wins over the live order.
        local p = S.finishedRacePositions[i] or RaceOrder.Position(i, car)
        key = (type(p) == "number" and p > 0) and p or (1e6 + i)
      else
        local best = LapValidity.BestLapMs(i, car)
        key = (best and best > 0) and best or (1e12 + i)
      end
      cars[#cars + 1] = { index = i, car = car, info = Roster.byIndex[i], key = key }
    end
  end
  table.sort(cars, function(a, b)
    if a.key ~= b.key then return a.key < b.key end
    return a.index < b.index
  end)

  local perClass = {}
  for rank, c in ipairs(cars) do
    c.overall = rank
    local cls = c.info and c.info.class or "?"
    perClass[cls] = (perClass[cls] or 0) + 1
    c.classPos = perClass[cls]
  end
  return cars
end

-- Class position of every car (car index -> position), ranked like the map dots: race order in a
-- race, best lap otherwise. Used by the driver name tags.
function M.ClassPositions()
  local out = {}
  for _, c in ipairs(collectCars(isRace())) do out[c.index] = c.classPos end
  return out
end

function M.Draw(dt)
  clock = clock + (dt or 0)
  if not S.showMap then return end
  Roster.Update(clock)

  -- Guard: like the Multi_Class app, only active for sessions started from the dashboard
  -- (no usable session file = standalone launch from Steam = nothing is drawn).
  if not Roster.loaded then return end

  local size = ui.windowSize()

  local view, roadW
  local me = S.mapFollowMode and ac.getCar(0) or nil
  if me then
    local scale = math.min(size.x, size.y) / FOLLOW_SPAN_M
    local a = smoothHeading(me.look, dt)
    view = Track.FollowView(me.position.x, me.position.z, math.sin(a), math.cos(a),
      vec2(size.x / 2, size.y * FOLLOW_ANCHOR_Y), scale)
    roadW = math.clamp(scale * 12, 8, 60)
  else
    local pad = math.max(56, math.min(size.x, size.y) * 0.09)
    view = Track.View(0, vec2(pad, pad), vec2(size.x - pad * 2, size.y - pad * 2))
    roadW = view and math.clamp(view.scale * 14, 6, 26)
  end
  if not view then
    ui.dwriteDrawText(T.t("map.noTrack"), 18, vec2(20, 20), WHITE)
    drawModeButton(size)
    return
  end

  -- Follow mode: the road and cars fade out towards the window edges instead of a hard cut.
  local fade = nil
  if me then
    local margin = math.min(size.x, size.y) * 0.22
    fade = function(p)
      local d = math.min(p.x, size.x - p.x, p.y, size.y - p.y)
      local t = math.clamp(d / margin, 0, 1)
      return t * t * (3 - 2 * t)
    end
  end
  view.path(ROAD_EDGE, roadW + 6, fade)
  view.path(ROAD, roadW, fade)
  view.startLine(WHITE, 4, roadW * 0.75, fade)

  local race = isRace()
  local cars = collectCars(race)

  local radius = math.clamp(math.min(size.x, size.y) / 50, 9, 18)
  local fontSize = radius * 1.15
  local mouse = ui.mouseLocalPos()
  local hovered = nil

  -- Back to front: last place first, so the leaders and the player stay on top.
  for _, c in ipairs(cars) do c.inPit = c.car.isInPitlane == true or c.car.isInPit == true end
  table.sort(cars, function(a, b)
    if a.inPit ~= b.inPit then return a.inPit end
    if (a.index == 0) ~= (b.index == 0) then return b.index == 0 end
    return a.overall > b.overall
  end)

  for _, c in ipairs(cars) do
    local p = view.project(c.car.position.x, c.car.position.z)
    local f = fade and fade(p) or 1  -- soft-border alpha (follow mode)
    local function a(col) return f >= 1 and col or rgbm(col.r, col.g, col.b, col.mult * f) end
    local color = c.info and c.info.color or Roster.fallbackColor
    if c.index == 0 and S.humanCarColor then color = S.humanCarColor end
    local label = tostring(c.classPos)
    local r = radius

    if f <= 0.02 then
      -- Fully inside the faded border (or off-screen): nothing to draw.
    elseif c.inPit then
      -- In the pits: small, greyed-out dot without a number.
      r = radius * 0.55
      if c.index == 0 then ui.drawCircleFilled(p, r + 3, a(rgbm(1, 1, 1, 0.45)), 20) end
      ui.drawCircleFilled(p, r + 1, a(rgbm(0, 0, 0, 0.5)), 20)
      ui.drawCircleFilled(p, r, a(PIT_COLOR), 20)
    else
      if c.index == 0 then
        ui.drawCircleFilled(p, r + 4, a(WHITE), 24)
      end
      ui.drawCircleFilled(p, r + 1.5, a(BLACK), 24)
      ui.drawCircleFilled(p, r, a(color), 24)

      local lum = color.r * 0.3 + color.g * 0.59 + color.b * 0.11
      ui.pushDWriteFont("Bahnschrift;Weight=Bold")
      local m = ui.measureDWriteText(label, fontSize)
      ui.dwriteDrawText(label, fontSize, p - m / 2, a(lum > 0.6 and BLACK or WHITE))
      ui.popDWriteFont()
    end

    if f > 0.3 and mouse and ui.windowHovered() and (mouse - p):length() < r + 3 then hovered = c end
  end

  local overButton = drawModeButton(size)

  if hovered and not overButton then
    local info = hovered.info
    ui.beginTooltip()
    UT.Text(require("src/drivers/crew").Name(hovered.index) or info and info.driver or "")
    if info and info.team and info.team ~= "" then UT.Text(info.team) end
    UT.Text((info and info.class or T.t("map.noClass")) .. "  |  " .. T.t("map.overall", hovered.overall)
      .. (info and ("  |  " .. T.t("map.inClass", hovered.classPos)) or ""))
    ui.endTooltip()
  end

end

return M

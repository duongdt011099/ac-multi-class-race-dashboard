-- Rolling start: formation gap guide for the human car, shown from the moment it enters the double
-- file until its class goes green, whether the autopilot is still driving or not. A strip is
-- painted on the track in the player's lane, from their nose to the tail of the car they follow,
-- coloured by the gap:
--   red    - too close (closer than the AI lane guard keeps cars): back off
--   green  - in the slot the AI rows settle at: hold it
--   yellow - too far back: close up (a trailing row keeps the class from taking green)
-- Two thin bars across the strip mark the window itself (red: nose no further forward; green: nose
-- at least this far forward), so the driver sees where the slot is, not only whether they are in
-- it. Under the car ahead a small readout gives the gap in metres and the hint.
--
-- The car followed is the one physically ahead in the player's own lane (formation.lua's
-- BuildLaneOrder). A front-row car has none: it follows the previous class's nearest car with the
-- double-file class gap as the window. The overall front row gets no guide (it sets the pace).
-- Gaps are centre to centre along the track, the same measure the AI spacing uses (constants
-- GAP_GUIDE_*). Switched by S.showFormationGuide (config window, "General").
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local T = require("src/i18n")
local Hud = require("src/hud")

local getCar = ac.getCar
local sFormat = string.format
local min, max, sqrt = math.min, math.max, math.sqrt

local M = {}

local RED = rgbm(1.00, 0.18, 0.14, 1)
local YELLOW = rgbm(1.00, 0.80, 0.10, 1)
local GREEN = rgbm(0.20, 0.95, 0.35, 1)
local DEFAULT_HALF_LENGTH = 2.3

local hasDWrite = type(ui.pushDWriteFont) == "function" and type(ui.dwriteDrawText) == "function"
    and type(ui.measureDWriteText) == "function"
local FONT = "Segoe UI;Weight=Bold"

-- Per-frame result of Refresh(), read by both the 3D strip and the HUD readout.
local guide = {
  active = false,
  aheadIndex = nil,
  laneMode = true,  -- following the car ahead in the own lane (false: the previous class)
  gap = 0,          -- centre-to-centre metres to the car followed
  minGap = 0, maxGap = 0,
  state = "green",  -- "red" | "green" | "yellow"
  alpha = 0,        -- eased 0..1 visibility
  color = rgbm(GREEN.r, GREEN.g, GREEN.b, 1), -- eased colour
}
local lastClock = nil

local function wrap(d)
  if d > 0.5 then return d - 1.0 elseif d < -0.5 then return d + 1.0 end
  return d
end

local function halfLength(car)
  local size = car and car.aabbSize
  if size and U.IsFinite(size.z) and size.z > 2.0 and size.z < 8.0 then return size.z * 0.5 end
  return DEFAULT_HALF_LENGTH
end

-- Nearest car of the previous class physically ahead of the player (within CLASS_RANGE_M).
local function previousClassCar(st, car, trackLength)
  local prev = S.rollingStartGroups and S.rollingStartGroups[(st.groupIndex or 1) - 1]
  if not (prev and prev.cars) or prev.green then return nil end
  local bestIndex, bestGap
  for _, idx in ipairs(prev.cars) do
    local other = S.rollingStartCars[idx]
    local otherCar = other and not other.dropped and getCar(idx)
    if otherCar and type(otherCar.splinePosition) == "number" then
      local g = wrap(otherCar.splinePosition - car.splinePosition) * trackLength
      if g > 0 and g < C.GAP_GUIDE_CLASS_RANGE_M and (not bestGap or g < bestGap) then
        bestIndex, bestGap = idx, g
      end
    end
  end
  return bestIndex, bestGap
end

local function shouldShow(sim, st)
  if not S.showFormationGuide then return false end
  if S.rollingStartState ~= "staged" and S.rollingStartState ~= "rolling" then return false end
  if not (st and st.enteredPhase2 and not st.green and not st.dropped) then return false end
  if not sim or sim.isInMainMenu or sim.isReplayActive or sim.focusedCar ~= 0 then return false end
  return true
end

local function lerpColor(c, target, t)
  c.r = c.r + (target.r - c.r) * t
  c.g = c.g + (target.g - c.g) * t
  c.b = c.b + (target.b - c.b) * t
end

-- Works out what to show this frame; called from the render callback (once per frame).
local function Refresh()
  local now = os.clock()
  local dt = lastClock and min(0.1, max(0, now - lastClock)) or 0
  lastClock = now

  local sim = ac.getSim()
  local st = S.rollingStartCars and S.rollingStartCars[0]
  local trackLength = sim and sim.trackLengthM or 0
  local car = getCar(0)
  local want = trackLength > 0 and car and type(car.splinePosition) == "number" and shouldShow(sim, st)

  local aheadIndex, gap, minGap, maxGap, laneMode
  if want then
    aheadIndex = st.laneAheadIndex
    local aheadCar = aheadIndex and getCar(aheadIndex)
    if aheadCar and type(aheadCar.splinePosition) == "number" then
      gap = wrap(aheadCar.splinePosition - car.splinePosition) * trackLength
      minGap, maxGap, laneMode = C.GAP_GUIDE_LANE_MIN_M, C.GAP_GUIDE_LANE_MAX_M, true
    else
      aheadIndex, gap = previousClassCar(st, car, trackLength)
      minGap, maxGap, laneMode = C.GAP_GUIDE_CLASS_MIN_M, C.GAP_GUIDE_CLASS_MAX_M, false
    end
    if not aheadIndex or not gap or gap <= 0 then aheadIndex = nil end
  end

  local fade = dt / C.GAP_GUIDE_FADE_SECONDS
  if aheadIndex then
    guide.aheadIndex, guide.gap, guide.minGap, guide.maxGap = aheadIndex, gap, minGap, maxGap
    guide.laneMode = laneMode
    guide.state = gap < minGap and "red" or (gap <= maxGap and "green" or "yellow")
    if not guide.active then
      -- Appearing: start in the right colour instead of blending from the last one.
      local c = guide.state == "red" and RED or (guide.state == "green" and GREEN or YELLOW)
      guide.color.r, guide.color.g, guide.color.b = c.r, c.g, c.b
    end
    guide.active = true
    guide.alpha = min(1, guide.alpha + fade)
  else
    guide.alpha = max(0, guide.alpha - fade)
    if guide.alpha <= 0 then guide.active, guide.aheadIndex = false, nil end
  end
  if guide.active then
    local target = guide.state == "red" and RED or (guide.state == "green" and GREEN or YELLOW)
    lerpColor(guide.color, target, min(1, fade * 1.5))
  end
end

-- ---------------------------------------------------------------------------------------------
-- 3D strip

local toWorld = ac.trackProgressToWorldCoordinate
local hasRaycast = physics and type(physics.raycastTrack) == "function"
local DOWN = vec3(0, -1, 0)
local tmp = vec3()

-- AI line point and a unit sideways vector (horizontal) at a progress.
local function frameAt(progress, trackLength)
  local a = toWorld(progress % 1.0)
  local b = toWorld((progress + 1.0 / trackLength) % 1.0)
  local fx, fz = b.x - a.x, b.z - a.z
  local len = sqrt(fx * fx + fz * fz)
  if len < 1e-4 then return a, 0, 0 end
  return a, -fz / len, fx / len
end

-- Sideways offset of a car from the AI line, in the frame frameAt gives at its progress.
local function lateralOffset(car, trackLength)
  local c, sx, sz = frameAt(car.splinePosition, trackLength)
  return (car.position.x - c.x) * sx + (car.position.z - c.z) * sz
end

-- Puts (x, z) on the road surface: raycast down when the build supports it, else the spline height.
local function onRoad(out, x, y, z)
  out:set(x, y, z)
  if hasRaycast then
    tmp:set(x, y + 1.5, z)
    local ok, d = pcall(physics.raycastTrack, tmp, DOWN, 4.0)
    if ok and type(d) == "number" and d >= 0 then out.y = y + 1.5 - d end
  end
  out.y = out.y + C.GAP_GUIDE_LIFT_M
  return out
end

-- Reused point buffers: left/right edge of each cross-section of the strip.
local lefts, rights = {}, {}
local function point(list, k)
  local p = list[k]
  if not p then p = vec3(); list[k] = p end
  return p
end

local quadColor = rgbm(1, 1, 1, 1)

local function crossSection(k, along, nose, offFrom, offTo, length, trackLength)
  local c, sx, sz = frameAt(nose + along / trackLength, trackLength)
  local t = length > 0 and along / length or 0
  local off = offFrom + (offTo - offFrom) * t
  local half = C.GAP_GUIDE_WIDTH_M * 0.5
  local cx, cz = c.x + sx * off, c.z + sz * off
  onRoad(point(lefts, k), cx + sx * half, c.y, cz + sz * half)
  onRoad(point(rights, k), cx - sx * half, c.y, cz - sz * half)
end

local function drawQuad(l0, l1, r1, r0, color, alpha)
  quadColor.r, quadColor.g, quadColor.b, quadColor.mult = color.r, color.g, color.b, alpha
  render.quad(l0, l1, r1, r0, quadColor)
end

-- A thin bar across the lane `along` metres past the player's nose.
local function drawBar(along, nose, offFrom, offTo, length, trackLength, color, alpha)
  if along <= 0.5 or along >= length then return end
  local depth = 0.35
  crossSection(1, along - depth * 0.5, nose, offFrom, offTo, length, trackLength)
  crossSection(2, along + depth * 0.5, nose, offFrom, offTo, length, trackLength)
  drawQuad(lefts[1], lefts[2], rights[2], rights[1], color, alpha)
end

local function drawStrip()
  if not guide.active or guide.alpha <= 0.01 or not toWorld then return end
  local sim = ac.getSim()
  local trackLength = sim and sim.trackLengthM or 0
  local car, aheadCar = getCar(0), guide.aheadIndex and getCar(guide.aheadIndex)
  if trackLength <= 0 or not (car and aheadCar) then return end

  local playerHalf, aheadHalf = halfLength(car), halfLength(aheadCar)
  local nose = car.splinePosition + playerHalf / trackLength
  local fullLength = guide.gap - playerHalf - aheadHalf      -- nose to the tail of the car ahead
  local length = min(fullLength, C.GAP_GUIDE_MAX_LENGTH_M)
  if length < 0.5 then return end

  -- Lane mode: run from the player's line to the car ahead's line (it is in the same lane). Class
  -- mode: the car followed may be in the other lane, so the strip stays on the player's line.
  local offFrom = lateralOffset(car, trackLength)
  local offTo = offFrom
  if guide.laneMode then
    offTo = lateralOffset(aheadCar, trackLength)
  end
  -- The far end of a clipped strip is not the car's line yet: interpolate only part of the way.
  if fullLength > length then offTo = offFrom + (offTo - offFrom) * (length / fullLength) end

  render.setBlendMode(render.BlendMode.AlphaBlend)
  render.setDepthMode(render.DepthMode.ReadOnlyLessEqual)
  render.setCullMode(render.CullMode.None)

  local steps = max(1, math.ceil(length / C.GAP_GUIDE_STEP_M))
  local base = C.GAP_GUIDE_ALPHA * guide.alpha
  -- Red pulses so it is noticed out of the corner of the eye.
  if guide.state == "red" then base = base * (0.75 + 0.25 * math.sin(os.clock() * 12.0)) end
  for k = 0, steps do
    crossSection(k + 1, length * k / steps, nose, offFrom, offTo, length, trackLength)
  end
  for k = 1, steps do
    -- Fades in over the first metres past the nose so it never pops up right under the view.
    local along = length * (k - 0.5) / steps
    local a = base * min(1, 0.25 + along / 4.0)
    drawQuad(lefts[k], lefts[k + 1], rights[k + 1], rights[k], guide.color, a)
  end

  -- The window: nose positions where the gap equals minGap (red bar) and maxGap (green bar).
  local barAlpha = min(1, 0.9 * guide.alpha)
  drawBar(guide.gap - guide.minGap, nose, offFrom, offTo, length, trackLength, RED, barAlpha)
  drawBar(guide.gap - guide.maxGap, nose, offFrom, offTo, length, trackLength, GREEN, barAlpha)
end

-- ---------------------------------------------------------------------------------------------
-- HUD readout under the car followed

local function measure(text, size)
  if hasDWrite then return ui.measureDWriteText(text, size) end
  return ui.measureText(text)
end

local function drawText(text, size, pos, color)
  if hasDWrite then ui.dwriteDrawText(text, size, pos, color) else ui.drawText(text, pos, color) end
end

local LABEL_BG = rgbm(0.03, 0.03, 0.04, 0.70)
local labelPos = vec3()

local function drawReadout()
  if not guide.active or guide.alpha <= 0.05 then return end
  local aheadCar = guide.aheadIndex and getCar(guide.aheadIndex)
  if not (aheadCar and aheadCar.position and aheadCar.look) then return end
  -- Just behind the car's rear bumper, near the ground: clear of the name tag above the roof.
  labelPos:set(aheadCar.position):addScaled(aheadCar.look, -halfLength(aheadCar) - 0.3)
  local p = ui.projectPoint(labelPos)
  if not (U.IsFinite(p.x) and U.IsFinite(p.y)) then return end
  local dist = aheadCar.distanceToCamera or 20
  if dist <= 0 or dist > 150 then return end

  local key = guide.state == "red" and "guide.backOff" or (guide.state == "green" and "guide.hold" or "guide.closeUp")
  local hint = T.t(key)
  local gapText = sFormat("%.1f m", guide.gap)
  local size = max(11, min(18, 18 - (dist - 10) * 0.08))
  local small = size * 0.72
  local a = guide.alpha
  local color = rgbm(guide.color.r, guide.color.g, guide.color.b, a)

  if hasDWrite then ui.pushDWriteFont(FONT) end
  local gs, hs = measure(gapText, size), measure(hint, small)
  local w = max(gs.x, hs.x) + size * 0.9
  local h = gs.y + hs.y + size * 0.3
  local x0, y0 = p.x - w * 0.5, p.y + size * 0.4
  ui.drawRectFilled(vec2(x0, y0), vec2(x0 + w, y0 + h), rgbm(LABEL_BG.r, LABEL_BG.g, LABEL_BG.b, LABEL_BG.mult * a), h * 0.2)
  ui.drawRectFilled(vec2(x0, y0), vec2(x0 + w, y0 + 2.5), color, 0)
  drawText(gapText, size, vec2(p.x - gs.x * 0.5, y0 + size * 0.15), rgbm(1, 1, 1, a))
  drawText(hint, small, vec2(p.x - hs.x * 0.5, y0 + size * 0.15 + gs.y), color)
  if hasDWrite then ui.popDWriteFont() end
end

-- ---------------------------------------------------------------------------------------------

local initialised, stripFailed = false, false

-- Registers the render and HUD callbacks once. Needs a CSP build with render.on / render.quad;
-- without them the guide simply never shows.
function M.Init()
  if initialised then return end
  initialised = true
  if type(render) ~= "table" or type(render.on) ~= "function" or type(render.quad) ~= "function" then
    U.Log("GAPGUIDE: this CSP build cannot draw on the track, formation gap guide disabled")
    return
  end
  local ok, err = pcall(render.on, "main.track.transparent", function()
    local okRefresh, refreshErr = pcall(Refresh)
    if not okRefresh then
      if not stripFailed then U.Log("GAPGUIDE: refresh failed: " .. tostring(refreshErr)) end
      stripFailed = true
      return
    end
    if stripFailed then return end
    local okDraw, drawErr = pcall(drawStrip)
    if not okDraw then
      stripFailed = true
      U.Log("GAPGUIDE: strip draw failed: " .. tostring(drawErr))
    end
  end)
  if not ok then
    U.Log("GAPGUIDE: failed to register the render callback: " .. tostring(err))
    return
  end
  Hud.Add("gap guide", drawReadout)
end

return M

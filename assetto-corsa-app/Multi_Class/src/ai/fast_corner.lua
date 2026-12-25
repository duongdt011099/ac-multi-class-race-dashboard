-- Fast corners ahead, read from the racing line's own shape. A car taking a fast corner a few metres
-- off its line runs out of road at the exit, so ai/passing.lua brings a passing car back to the line
-- before one and lets it carry on after it. A slow corner (the car brakes for it) is not one: passes
-- into a braking zone are normal racing. (Idea: AdvancedIA 2.1.0.)
local C = require("src/constants")

local abs, max, floor, pi = math.abs, math.max, math.floor, math.pi

local M = {}

local STEP = 10.0      -- m between samples
local ARM = 15.0       -- m either side used to measure the bend
local curve = {}       -- [bin] = signed curvature (1/m), cached
local curveLen = nil

local function heading(a, b)
  return math.atan2(b.x - a.x, b.z - a.z)
end

local function curvature(bin, bins, len)
  local k = curve[bin]
  if k then return k end
  local toWorld = ac.trackProgressToWorldCoordinate
  k = 0.0
  local p = bin / bins
  local ok, res = pcall(function()
    local a, b, c = toWorld((p - ARM / len) % 1.0), toWorld(p % 1.0), toWorld((p + ARM / len) % 1.0)
    local dh = heading(b, c) - heading(a, b)
    if dh > pi then dh = dh - 2 * pi elseif dh < -pi then dh = dh + 2 * pi end
    return dh / ARM
  end)
  if ok and type(res) == "number" and res == res then k = res end
  curve[bin] = k
  return k
end

-- True when the next corner within FAST_CORNER_SECONDS of car data d (ai/field.lua) is a fast one.
function M.Ahead(d)
  if not C.FAST_CORNER_ENABLED or d.speed < C.FAST_CORNER_MIN_KMH then return false end
  local len = ac.getSim().trackLengthM
  if not (type(len) == "number" and len > 500 and ac.trackProgressToWorldCoordinate) then return false end
  if len ~= curveLen then curve, curveLen = {}, len end
  local bins = floor(len / STEP)
  local first = floor(d.prog * bins)
  local reach = floor(max(C.FAST_CORNER_MIN_AHEAD_M, d.speed / 3.6 * C.FAST_CORNER_SECONDS) / STEP)
  local kOn = 1.0 / C.FAST_CORNER_MAX_RADIUS_M
  for n = 0, reach do
    local k = curvature((first + n) % bins, bins, len)
    if abs(k) >= kOn then
      -- The first corner found decides: how far it turns, and how tight it gets.
      local sign, total, peak = k > 0 and 1 or -1, 0.0, 0.0
      for m = n, n + 40 do
        local q = curvature((first + m) % bins, bins, len) * sign
        if q < kOn * 0.6 then break end
        total = total + q * STEP
        if q > peak then peak = q end
      end
      if total >= C.FAST_CORNER_MIN_TURN_RAD then
        return peak <= 1.0 / C.FAST_CORNER_MIN_RADIUS_M
      end
    end
  end
  return false
end

function M.Reset() curve, curveLen = {}, nil end

return M

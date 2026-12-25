-- Danger zones: the corners where AI cars lose control, learned from where they actually do it and kept
-- per track. The game's AI drives some corners on the limit of what its line allows (Barcelona,
-- spline 0.39: hypercars at level 1.0 spun there alone, lap after lap, on cold tyres and on warm ones),
-- and nothing in the AI itself learns from it. Here:
--   learning  an AI car going into trouble (ai/field.lua: spinning, sliding, an impact) above
--             DANGER_MIN_KMH, or stopping on track (the yellow flag's hazard: a slow spin into the gravel
--             never looks like an impact), records an incident at that point of the lap: weight 1 with no car within
--             DANGER_SOLO_M (it lost it on its own), DANGER_CONTACT_WEIGHT with cars around it. Incidents
--             within DANGER_MERGE_M of a zone of the same class build that zone up (at most DANGER_MAX_WEIGHT).
--   memory    zones are saved in danger_zones_2.txt (the first file was learned while the AI
--             had too little grip, and is no longer read) next to the app, one line per zone (track, class,
--             lap fraction, weight); every session that loads them fades them by DANGER_FADE, so a
--             corner that stops catching cars is forgotten after a while.
--   driving   Ahead(i) is 0..1 from DANGER_BEFORE_M before a zone to DANGER_AFTER_M past it: full at
--             DANGER_FULL_WEIGHT for the class that crashed there, DANGER_OTHER_CLASS of that for the others.
--             ai/tuning.lua turns it into earlier braking and gentler corner entry.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local Field = require("src/ai/field")
local Slide = require("src/ai/slide")

local sFormat = string.format
local abs, min, max = math.abs, math.min, math.max
local getCar = ac.getCar

local M = {}

local trackKey = nil   -- "<track id>/<layout>", nil until known
local zones = {}       -- { prog, weight, class }
local others = {}      -- raw lines of the other tracks, written back untouched
local troubleWas = {}  -- [i] = trouble flag at the last scan
local hazardWas = {}   -- [i] = yellow-flag hazard flag at the last scan
local lastAt = {}      -- [i] = clock of its last recorded incident
local clock = 0.0

local function filePath()
  if type(ac.dirname) == "function" then return ac.dirname() .. "/danger_zones_2.txt" end
  return "danger_zones_2.txt"
end

local function currentTrackKey()
  local okId, id = pcall(ac.getTrackID)
  if not okId or type(id) ~= "string" or id == "" then return nil end
  local okL, layout = pcall(ac.getTrackLayout)
  return id .. "/" .. ((okL and type(layout) == "string") and layout or "")
end

local function trackLength()
  local len = ac.getSim().trackLengthM
  if type(len) == "number" and len > 100 then return len end
  return nil
end

local function save()
  if not trackKey then return end
  pcall(function()
    local f = io.open(filePath(), "w")
    if not f then return end
    for _, line in ipairs(others) do f:write(line, "\n") end
    for _, z in ipairs(zones) do
      f:write(sFormat("%s;%s;%.4f;%.2f\n", trackKey, z.class, z.prog, z.weight))
    end
    f:close()
  end)
end

local function load(key)
  trackKey, zones, others = key, {}, {}
  pcall(function()
    local f = io.open(filePath(), "r")
    if not f then return end
    for line in f:lines() do
      local t, cls, p, w = line:match("^(.-);(.-);([%d%.]+);([%d%.]+)%s*$")
      if t == key then
        local weight = (tonumber(w) or 0) * C.DANGER_FADE
        if weight >= C.DANGER_MIN_WEIGHT then
          zones[#zones + 1] = { prog = tonumber(p) or 0, weight = weight, class = cls }
        end
      elseif t then
        others[#others + 1] = line
      end
    end
    f:close()
  end)
  for _, z in ipairs(zones) do
    U.Log(sFormat("DANGER: %s zone at %.3f for %s, weight %.2f", key, z.prog, z.class, z.weight))
  end
  U.Log(sFormat("DANGER: %d zone(s) loaded for %s", #zones, key))
  save()   -- the fade is written back at once
end

-- Lap-fraction distance from a to b going forward, in metres.
local function aheadM(a, b, len)
  local dp = b - a
  if dp < 0 then dp = dp + 1.0 end
  return dp * len
end

-- prog: where it lost the car (the start of its slide when one was seen, else where it is now).
local function record(i, d, weight, prog)
  if weight <= 0 then return end
  local len = trackLength()
  if not len then return end
  local cls = S.driverClass[i] or "?"
  for _, z in ipairs(zones) do
    if z.class == cls then
      local m = min(aheadM(z.prog, prog, len), aheadM(prog, z.prog, len))
      if m < C.DANGER_MERGE_M then
        -- Ran into the crash that is already there: not another loss of control.
        if weight < 1 and clock - (z.lastAt or -1e9) < C.DANGER_PILEUP_SECONDS then return end
        z.lastAt = clock
        -- Pulled towards where this one happened, by its share of the weight.
        local dp = prog - z.prog
        if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
        z.prog = (z.prog + dp * weight / (z.weight + weight)) % 1.0
        z.weight = min(C.DANGER_MAX_WEIGHT, z.weight + weight)
        U.Log(sFormat("DANGER: car %d (%s) lost control at %.3f, %.0f km/h%s; zone %.3f now weight %.2f",
            i, cls, prog, d.speed, weight < 1 and " (cars around)" or " (alone)", z.prog, z.weight))
        save()
        return
      end
    end
  end
  zones[#zones + 1] = { prog = prog, weight = weight, class = cls, lastAt = clock }
  U.Log(sFormat("DANGER: car %d (%s) lost control at %.3f, %.0f km/h%s; new zone, weight %.2f",
      i, cls, prog, d.speed, weight < 1 and " (cars around)" or " (alone)", weight))
  save()
end

-- Every apply tick while cars are on track (any session).
function M.Update(dt)
  if not C.DANGER_ENABLED then return end
  clock = clock + dt
  local key = currentTrackKey()
  if key and key ~= trackKey then load(key) end
  if not trackKey then return end
  for i = 1, S.driverCount - 1 do
    local d = i ~= S.safetyCarIndex and Field.Get(i)
    local now = d and d.trouble or false
    local y = S.yellowCars and S.yellowCars[i]
    local hz = (y and y.hazard) and true or false
    local onset = (now and not troubleWas[i] and d.speed >= C.DANGER_MIN_KMH) or (hz and not hazardWas[i])
    if d and onset and clock - (lastAt[i] or -1e9) > C.DANGER_REPEAT_SECONDS then
      local car = getCar(i)
      if car and car.isInPitlane ~= true and car.isInPit ~= true then
        lastAt[i] = clock
        record(i, d, d.nearest > C.DANGER_SOLO_M and 1.0 or C.DANGER_CONTACT_WEIGHT,
            Slide.OnsetProg(i) or d.prog)
      end
    end
    troubleWas[i], hazardWas[i] = now, hz
  end
end

-- How much a danger zone lies just ahead of car i (0 = none, 1 = a known bad corner for its class).
function M.Ahead(i, d)
  if not C.DANGER_ENABLED or #zones == 0 then return 0 end
  local len = trackLength()
  if not len then return 0 end
  local cls = S.driverClass[i] or "?"
  local best = 0
  for _, z in ipairs(zones) do
    local to = aheadM(d.prog, z.prog, len)          -- zone ahead of the car
    local past = aheadM(z.prog, d.prog, len)        -- car past the zone
    if to < C.DANGER_BEFORE_M or past < C.DANGER_AFTER_M then
      local s = min(1.0, z.weight / C.DANGER_FULL_WEIGHT) * (z.class == cls and 1.0 or C.DANGER_OTHER_CLASS)
      if s > best then best = s end
    end
  end
  return best
end

-- A new session: forget per-car state (zones stay).
function M.Reset()
  troubleWas, hazardWas, lastAt = {}, {}, {}
end

return M

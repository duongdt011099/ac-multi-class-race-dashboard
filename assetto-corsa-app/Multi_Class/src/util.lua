-- Small stateless helpers shared by every module.
local C = require("src/constants")
local S = require("src/state")

local U = {}

local sFormat = string.format
local mMin = math.min

local MAX_LOG_BYTES = 20 * 1024 * 1024

local function resolveLogPath()
  if type(ac.dirname) == "function" then
    return ac.dirname() .. "/debug.log"
  end
  if type(io.relative) == "function" then
    return io.relative("debug.log")
  end
  return "debug.log"
end

local MAX_LIVE_LINES = 400

function U.Log(msg)
  -- Developer mode: keep the tail in memory for the live log window.
  if S.developerMode then
    pcall(function()
      local buffer = S.logBuffer
      if not buffer then buffer = {} S.logBuffer = buffer end
      buffer[#buffer + 1] = os.date("%H:%M:%S ") .. tostring(msg)
      if #buffer > MAX_LIVE_LINES then table.remove(buffer, 1) end
    end)
  end
  if not C.DEBUG_ENABLED then return end
  pcall(function()
    if not S.debugLogFile then
      local path = resolveLogPath()
      local file = io.open(path, "a")
      -- The log used to grow without bound (hundreds of MB); start over once it is large.
      if file and (file:seek("end") or 0) > MAX_LOG_BYTES then
        file:close()
        file = io.open(path, "w")
      end
      S.debugLogFile = file
    end
    if S.debugLogFile then
      S.debugLogFile:write(msg .. "\n")
      S.debugLogFile:flush()
    end
  end)
end

-- Reads obj[key] without ever throwing. Returns nil when the read fails.
function U.SafeGet(obj, key)
  local ok, value = pcall(function() return obj[key] end)
  if ok then return value end
  return nil
end

-- One-line dump of a car's drivetrain / input / damage state for the debug log.
function U.CarDiag(car)
  local function n(key)
    local v = U.SafeNumber(car, key)
    return v and sFormat("%.2f", v) or "n/a"
  end
  return sFormat("gear=%s rpm=%s gas=%s brake=%s clutch=%s handbrake=%s engineLife=%s",
      n("gear"), n("rpm"), n("gas"), n("brake"), n("clutch"), n("handbrake"), n("engineLifeLeft"))
end

-- Reads a numeric field. Returns nil unless the value is a number.
function U.SafeNumber(obj, key)
  local value = U.SafeGet(obj, key)
  if type(value) == "number" then return value end
  return nil
end

-- Reads a boolean field. Returns nil unless the value is a boolean.
function U.SafeBool(obj, key)
  local value = U.SafeGet(obj, key)
  if type(value) == "boolean" then return value end
  return nil
end

-- ac.getCarID wrapped for older CSP builds and mid-teardown grids. Returns nil on failure.
function U.SafeCarID(carIndex)
  local ok, id = pcall(function() return ac.getCarID and ac.getCarID(carIndex) end)
  if ok then return id end
  return nil
end

-- Trims surrounding whitespace and returns exactly one value.
function U.Trim(s)
  local trimmed = (s or ""):gsub("^%s+", ""):gsub("%s+$", "")
  return trimmed
end

-- Driver name shortened to first initial + surname: "John Smith" -> "J. Smith",
-- "John Paul Smith" -> "J. Smith". Surname particles stay with the surname, in lower case
-- ("Paul Di Resta" -> "P. di Resta", "Giedo van der Garde" -> "G. van der Garde") and so does a
-- suffix ("Carlos Sainz Jr." -> "C. Sainz Jr."). A single-word name is returned as it is. UTF-8
-- safe: the initial is the whole first character, so "Élodie Martin" -> "É. Martin".
local NAME_PARTICLES = {
  da = true, das = true, de = true, del = true, della = true, der = true, des = true, di = true,
  ["do"] = true, dos = true, du = true, la = true, le = true, van = true, von = true, den = true,
  ten = true, ter = true, af = true, av = true, zu = true, bin = true, ibn = true, al = true,
}
local NAME_SUFFIXES = { jr = true, sr = true, ii = true, iii = true, iv = true }
local shortNameCache = {}
function U.ShortDriverName(name)
  if type(name) ~= "string" or name == "" then return name or "" end
  local cached = shortNameCache[name]
  if cached then return cached end
  local words = {}
  for w in name:gmatch("%S+") do words[#words + 1] = w end
  local short = name
  if #words >= 2 then
    local last = #words
    local suffix = nil
    if last >= 3 and NAME_SUFFIXES[words[last]:lower():gsub("%.$", "")] then
      suffix = words[last]
      last = last - 1
    end
    -- The surname starts at its last word and takes in any particles in front of it.
    local first = last
    while first > 2 and NAME_PARTICLES[words[first - 1]:lower()] do first = first - 1 end
    local parts = {}
    for k = first, last do
      local w = words[k]
      parts[#parts + 1] = (k < last and NAME_PARTICLES[w:lower()]) and w:lower() or w
    end
    if suffix then parts[#parts + 1] = suffix end
    local initial = words[1]:match("^[%z\1-\127\194-\244][\128-\191]*") or words[1]:sub(1, 1)
    short = initial .. ". " .. table.concat(parts, " ")
  end
  shortNameCache[name] = short
  return short
end

-- Backslashes to forward slashes. Returns exactly one value.
function U.NormalizePath(p)
  if type(p) ~= "string" or p == "" then return p or "" end
  local normalized = p:gsub("\\", "/")
  return normalized
end

function U.FormatLapMs(ms)
  if type(ms) ~= "number" or ms <= 0 then return "--:--.---" end
  local minutes = math.floor(ms / 60000)
  local rest = ms % 60000
  local seconds = math.floor(rest / 1000)
  local milli = rest % 1000
  return sFormat("%02d:%02d.%03d", minutes, seconds, milli)
end

-- Control characters must be escaped too: a driver name containing a raw newline
-- or tab would otherwise produce invalid JSON.
function U.JsonEscape(s)
  s = tostring(s or "")
  s = s:gsub("\\", "\\\\"):gsub('"', '\\"')
  s = s:gsub("\n", "\\n"):gsub("\r", "\\r"):gsub("\t", "\\t")
  s = s:gsub("[\1-\31]", function(c) return sFormat("\\u%04x", string.byte(c)) end)
  return s
end

function U.EditDistance(a, b)
  local m, n = #a, #b
  if m == 0 then return n end
  if n == 0 then return m end
  local d = {}
  for i = 0, m do d[i * (n + 1)] = i end
  for j = 0, n do d[j] = j end
  for i = 1, m do
    local row = i * (n + 1)
    for j = 1, n do
      local cost = (a:sub(i, i) == b:sub(j, j)) and 0 or 1
      d[row + j] = mMin(d[row - (n + 1) + j] + 1, d[row + j - 1] + 1, d[row - (n + 1) + j - 1] + cost)
    end
  end
  return d[m * (n + 1) + n]
end

function U.IsFinite(v)
  return type(v) == "number" and v == v and math.abs(v) ~= math.huge
end

function U.NormalizeTrackProgress(progress)
  return progress - math.floor(progress)
end

-- True while a replay is being watched. sim.isReplayActive is the field CSP exposes for
-- this; the older candidate names are kept as fallbacks for older builds.
function U.IsReplayActive(sim)
  sim = sim or ac.getSim()
  if not sim then return false end
  local ok, active = pcall(function() return sim.isReplayActive end)
  if ok and active == true then return true end
  -- Fallbacks: none of these are documented, but checking them costs nothing.
  for _, read in ipairs({
    function() return sim.isInReplay end,
    function() return sim.isReplay end,
    function() return sim.replayMode end,
  }) do
    local okField, value = pcall(read)
    if okField and value == true then return true end
  end
  if type(ac.isInReplay) == "function" then
    local okFn, res = pcall(ac.isInReplay)
    if okFn and res == true then return true end
  end
  return false
end

-- AC lap count at which the first racing lap is done: one less when AC counted no lap before it (see
-- rolling/short_start.lua).
function U.OpeningLapCount()
  return C.YELLOW_MIN_LAP_COUNT - (S.rollingLapOffset == 0 and 1 or 0)
end

return U

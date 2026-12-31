-- The drivers who share a car, from the dashboard's session file (see classes/session_file.lua), and who
-- of them is driving now. Only career races have crews: in every other session (championship, quick race, a
-- game not started from the dashboard) there are none, and with them no driver changes, limits or penalties.
-- Everything that shows a driver's name asks Crew.Name: Assetto Corsa itself
-- only knows the first driver of a car, and the exported result keeps that name to identify the car.
local C = require("src/constants")
local U = require("src/util")
local Sess = require("src/session")
local SessionFile = require("src/map/session_file")

local Crew = {}

local cars = {}          -- car index -> { drivers = { { name, photo, nation, level, total } }, current, last, stint, penalty }
local timing = {}        -- car index -> { last, at = { [lap count] = clock }, flag }: when it completed its last laps
local LAPS_KEPT = 6      -- the highest penalty is worth fewer laps than this
local maxStint = nil     -- seconds one driver may stay in the car; nil: no driver changes in this race
local loadedFor = nil
local triedAt = -100.0

local function sameCar(index, carId)
  local actual = U.SafeCarID(index)
  return actual and carId and actual:lower() == tostring(carId):lower()
end

local function load()
  cars, maxStint = {}, nil
  if not Sess.IsDashboardLaunch() then return false end
  local data = SessionFile.Read()
  if not data then return false end
  if data.career ~= true then
    U.Log("CREW: not a career race, no driver changes")
    return true
  end
  local carIds = {}
  for _, c in ipairs(data.cars) do
    if tonumber(c.index) then carIds[tonumber(c.index)] = c.carId end
  end
  local count = 0
  for _, entry in ipairs(type(data.crews) == "table" and data.crews or {}) do
    local index = tonumber(entry.index)
    local drivers = {}
    for _, d in ipairs(type(entry.drivers) == "table" and entry.drivers or {}) do
      if type(d.name) == "string" and d.name ~= "" then
        drivers[#drivers + 1] = { name = d.name, photo = d.photo, nation = d.nation, level = tonumber(d.level), total = 0.0 }
      end
    end
    if index and #drivers > 1 and sameCar(index, carIds[index]) then
      cars[index] = { drivers = drivers, current = 1, stint = 0.0, penalty = 0 }
      count = count + 1
    end
  end
  local minutes = tonumber(data.maxStintMinutes)
  maxStint = minutes and minutes > 0 and minutes * 60.0 or nil
  U.Log(string.format("CREW: %d car(s) with a crew, longest stint %s", count, maxStint and (minutes .. " min") or "not limited"))
  return true
end

-- Loads the crews once per session; retried until the file and the grid are there.
function Crew.Update(sim)
  local key = Sess.GetCurrentSessionKey(sim)
  if loadedFor == key then return end
  local now = os.clock()
  if now - triedAt < 2.0 and now >= triedAt then return end
  triedAt = now
  local ok, done = pcall(load)
  if ok and done then loadedFor = key end
end

-- A new or restarted session: everyone is back to the first driver.
function Crew.Reset()
  cars, timing, maxStint, loadedFor, triedAt = {}, {}, nil, nil, -100.0
end

function Crew.All() return cars end
function Crew.Get(i) return cars[i] end
function Crew.MaxStint() return maxStint end

-- Whoever sits in car i now, or nil when the game does not know the car either.
function Crew.Name(i)
  local c = cars[i]
  if c then return c.drivers[c.current].name end
  local ok, name = pcall(ac.getDriverName, i)
  return ok and type(name) == "string" and name or nil
end

-- Nation code of whoever sits in car i now; empty when it is not known.
function Crew.Nation(i)
  local c = cars[i]
  local nation = c and c.drivers[c.current].nation
  if type(nation) == "string" then return nation end
  return ac.getDriverNationCode(i)
end

function Crew.Penalty(i)
  local c = cars[i]
  return c and c.penalty or 0
end

function Crew.Disqualified(i) return Crew.Penalty(i) >= C.DRIVER_PENALTY_MAX end

-- Notes when car i completed a lap, until it takes the flag: the way to the pits after that can count one more.
function Crew.NoteLap(i, laps, clock, flag)
  local t = timing[i]
  if not t then
    timing[i] = { last = laps, at = {}, flag = flag }
    return
  end
  if t.flag then return end
  if laps ~= t.last then
    t.last, t.at[laps] = laps, clock
    t.at[laps - LAPS_KEPT] = nil
  end
  t.flag = flag
end

-- { last, at, flag } of car i for the result, where a penalty is weighed against the gaps; nil when not timed.
function Crew.Timing(i) return timing[i] end

-- Whether driver k of car i can take over: not the one in the car, and not the one who got out at the last change,
-- who sits out a turn. A crew of two has nobody else.
function Crew.CanTakeOver(i, k)
  local c = cars[i]
  if not c or not c.drivers[k] or k == c.current then return false end
  return k ~= c.last or #c.drivers < 3
end

-- The driver who has driven least among those who can take over.
function Crew.Next(i)
  local c, best = cars[i], nil
  if not c then return nil end
  for k, d in ipairs(c.drivers) do
    if Crew.CanTakeOver(i, k) and (not best or d.total < c.drivers[best].total) then best = k end
  end
  return best
end

return Crew

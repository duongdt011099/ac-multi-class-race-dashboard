-- JSON bodies for exported results, built from the live session snapshot.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")

local Json = {}

local sFormat = string.format

-- Practice / Qualifying: a bare array of best laps, read by
-- RaceService.ImportSessionResultAsync.
function Json.BuildSessionResultJson()
  local entries = {}

  for _, carData in ipairs(S.liveSessionCars) do
    if carData.bestMs > 0 then
      entries[#entries + 1] = {
        driver = U.JsonEscape(carData.driver),
        car = U.JsonEscape(carData.car),
        skin = U.JsonEscape(carData.skin),
        best = U.FormatLapMs(carData.bestMs)
      }
    end
  end

  local out = { "[" }
  for k, e in ipairs(entries) do
    out[#out + 1] = "    {"
    out[#out + 1] = sFormat('        "driver": "%s",', e.driver)
    out[#out + 1] = sFormat('        "car": "%s",', e.car)
    out[#out + 1] = sFormat('        "skin": "%s",', e.skin)
    out[#out + 1] = sFormat('        "bestLapTimeMs": "%s"', e.best)
    out[#out + 1] = (k < #entries) and "    }," or "    }"
  end
  out[#out + 1] = "]"
  return table.concat(out, "\n")
end

local function playerLine(carData)
  return sFormat(
    '    { "name": "%s", "car": "%s", "skin": "%s" }',
    U.JsonEscape(carData.driver),
    U.JsonEscape(carData.car),
    U.JsonEscape(carData.skin))
end

local function collectRaceEntries()
  local players = {}
  local lapsTotal = {}
  local bestLaps = {}
  local order = {}

  for _, carData in ipairs(S.liveSessionCars) do
    local officialLapCount = math.max(0, carData.lapCount - S.liveRollingStartLapOffset)

    players[#players + 1] = playerLine(carData)
    lapsTotal[#lapsTotal + 1] = tostring(officialLapCount)

    if carData.bestMs > 0 and officialLapCount > 0 then
      bestLaps[#bestLaps + 1] = sFormat(
        '    { "car": %d, "lap": %d, "time": %d }',
        carData.index,
        officialLapCount,
        carData.bestMs)
    end

    order[#order + 1] = {
      index = carData.index,
      laps = officialLapCount,
      position = carData.position > 0 and carData.position or (carData.index + 1),
      penalty = carData.penalty or 0,
      timing = carData.timing,
    }
  end
  return players, lapsTotal, bestLaps, order
end

-- Seconds car is ahead of other with both penalties counted, at the last lap both completed. Not at the flag: it
-- can fall between two cars a few seconds apart, and the one ahead then drives a lap more. Nil when other did not
-- finish or is too many laps behind to be timed against.
local function leadWithPenalties(car, other)
  local a, b = car.timing, other.timing
  if not a or not b or not b.flag then return nil end
  local lap = math.min(a.last, b.last)
  if not a.at[lap] or not b.at[lap] then return nil end
  return (b.at[lap] + other.penalty) - (a.at[lap] + car.penalty)
end

-- Driver change penalties: the seconds go on top of the race time, so a car drops behind everyone who was less
-- than its penalty behind.
local function applyPenalties(order)
  for k = #order - 1, 1, -1 do
    local car, place = order[k], k
    if car.penalty > 0 then
      for j = k + 1, #order do
        local lead = leadWithPenalties(car, order[j])
        if lead and lead >= 0 then break end
        if lead then place = j end
      end
      table.remove(order, k)
      table.insert(order, place, car)
    end
  end
end

local function disqualified(entry) return (entry.penalty or 0) >= C.DRIVER_PENALTY_MAX end

-- Behind everyone else, which is also last in their class.
local function dropDisqualified(order)
  local out = {}
  for k = #order, 1, -1 do
    if disqualified(order[k]) then table.insert(out, 1, table.remove(order, k)) end
  end
  for _, entry in ipairs(out) do order[#order + 1] = entry end
end

local function buildRaceResultOrder(order)
  -- AC's racePosition can be stale or rewritten once the timer ends, so completed laps rank
  -- first and the AC position only breaks ties between cars on the same lap count.
  table.sort(order, function(a, b)
    if a.laps ~= b.laps then return a.laps > b.laps end
    if a.position == b.position then return a.index < b.index end
    return a.position < b.position
  end)
  applyPenalties(order)
  dropDisqualified(order)

  local raceResult = {}
  for k, entry in ipairs(order) do
    raceResult[k] = tostring(entry.index)
  end
  return raceResult
end

-- Race: a Content Manager compatible session file, read by
-- RaceService.ImportRaceResultAsync. Emitting the same shape means the existing
-- importer, class classification and points award all work unchanged.
function Json.BuildRaceResultJson(trackName, totalLaps)
  local players, lapsTotal, bestLaps, order = collectRaceEntries()
  local raceResult = buildRaceResultOrder(order)

  local out = { "{" }
  out[#out + 1] = sFormat('  "track": "%s",', U.JsonEscape(trackName or ""))
  out[#out + 1] = '  "numberOfSessions": 1,'
  -- The player's incidents, for the career's safety rating. Not part of the Content Manager format.
  if S.liveIncidents then
    out[#out + 1] = sFormat('  "incidents": { "contacts": %d, "walls": %d, "cuts": %d },',
        S.liveIncidents.contacts, S.liveIncidents.walls, S.liveIncidents.cuts)
  end
  -- Penalty seconds per car, in the order of the players; already part of raceResult.
  local penalties, excluded, any = {}, {}, false
  for k, carData in ipairs(S.liveSessionCars) do
    penalties[k] = tostring(carData.penalty or 0)
    excluded[k] = tostring(disqualified(carData))
    any = any or (carData.penalty or 0) > 0
  end
  if any then
    out[#out + 1] = '  "penalties": [' .. table.concat(penalties, ", ") .. '],'
    out[#out + 1] = '  "disqualified": [' .. table.concat(excluded, ", ") .. '],'
  end
  out[#out + 1] = '  "players": ['
  out[#out + 1] = table.concat(players, ",\n")
  out[#out + 1] = '  ],'
  out[#out + 1] = '  "sessions": ['
  out[#out + 1] = '    {'
  out[#out + 1] = '      "event": 0,'
  out[#out + 1] = '      "name": "Race",'
  out[#out + 1] = '      "type": 3,'
  out[#out + 1] = sFormat('      "lapsCount": %d,', math.max(0, totalLaps - S.liveRollingStartLapOffset))
  out[#out + 1] = '      "duration": 0,'
  out[#out + 1] = '      "laps": [],'
  out[#out + 1] = '      "lapsTotal": [' .. table.concat(lapsTotal, ", ") .. '],'
  out[#out + 1] = '      "bestLaps": ['
  out[#out + 1] = table.concat(bestLaps, ",\n")
  out[#out + 1] = '      ],'
  out[#out + 1] = '      "raceResult": [' .. table.concat(raceResult, ", ") .. ']'
  out[#out + 1] = '    }'
  out[#out + 1] = '  ]'
  out[#out + 1] = "}"
  return table.concat(out, "\n")
end

return Json

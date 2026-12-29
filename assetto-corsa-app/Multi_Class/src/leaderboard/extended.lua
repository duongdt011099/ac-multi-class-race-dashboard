-- Extended leaderboard: the player's class only, at most 6 rows. The class leader is always on top
-- and the rows below it are the ones around the human car. Each row shows
-- position - driver name - time gap (a chequered flag once the car has taken the flag in a race) - fuel level blocks (fuel percentage, coloured by how much is left).
-- The gap is the best-lap difference to the class leader in practice / qualifying, and the interval to
-- the car directly ahead in the class in a race.
local S = require("src/state")
local U = require("src/util")
local Positions = require("src/leaderboard/positions")
local Roster = require("src/map/roster")
local RaceOrder = require("src/race_order")
local TimedRace = require("src/timed_race")
local T = require("src/i18n")
local LapValidity = require("src/lap_validity")

local Extended = {}

local MAX_ROWS = 6
local ROW_H = 32
local FONT = "Bahnschrift;Weight=SemiBold"
local sFormat = string.format

-- Timing-tower styling: white position boxes with dark numbers, a class-colour bar next to them, and
-- the human car's row highlighted in blue with a blue position box.
local PLAYER_FILL = rgbm(0.12, 0.38, 0.88, 0.34)
local PLAYER_RIM = rgbm(0.45, 0.72, 1.0, 0.70)
local POS_BOX = rgbm(0.94, 0.95, 0.97, 1)
local POS_BOX_ME = rgbm(0.22, 0.55, 1.0, 1)
local WHITE = rgbm(0.95, 0.96, 1, 1)
local DIM = rgbm(0.66, 0.70, 0.78, 1)
local ACCENT = rgbm(0.40, 0.68, 1.0, 1)
local DARK = rgbm(0.05, 0.05, 0.07, 1)
local HEADER_FILL = rgbm(0, 0, 0, 0.28)
local STRIPE_FILL = rgbm(1, 1, 1, 0.03)
local CLOCK_ACCENT = rgbm(0.93, 0.16, 0.20, 1)
local SEPARATOR = rgbm(1, 1, 1, 0.06)
local SHADOW = rgbm(0, 0, 0, 0.55)
local BLOCK_EMPTY = rgbm(1, 1, 1, 0.13)

local FUEL_GREEN = rgbm(0.25, 0.85, 0.40, 1)
local FUEL_YELLOW = rgbm(1.00, 0.80, 0.20, 1)
local FUEL_RED = rgbm(0.95, 0.27, 0.25, 1)

-- 70% and above is green, 30-70% yellow, below 30% red.
local function fuelColor(pct)
  if pct >= 70 then return FUEL_GREEN end
  if pct >= 30 then return FUEL_YELLOW end
  return FUEL_RED
end

-- All cars of the player's class (every car when the class is unknown), best first. The safety car is
-- not part of S.driverCount, so it never shows up.
local function collect(qualiMode)
  local playerClass = S.displayClass[0]
  local list = {}
  for i = 0, S.driverCount - 1 do
    local car = ac.getCar(i)
    if car and car.isConnected ~= false and (not playerClass or S.displayClass[i] == playerClass) then
      local name = ac.getDriverName(i)
      if name and name ~= "" then
        local key
        if qualiMode then
          local best = Positions.GetCarBestLapMs(i)
          key = (type(best) == "number" and best > 0) and best or (1e12 + i)
        else
          -- Once the race is finished the engine rewrites racePosition: keep the frozen one.
          local p = S.finishedRacePositions[i] or RaceOrder.Position(i, car)
          key = (type(p) == "number" and p > 0) and p or (1e6 + i)
        end
        list[#list + 1] = { idx = i, car = car, name = U.ShortDriverName(name), key = key }
      end
    end
  end
  table.sort(list, function(a, b) return a.key < b.key end)
  for rank, c in ipairs(list) do c.rank = rank end
  return list
end

-- Leader first, then the rows around the human car, at most maxRows in total (it sits in the middle of the
-- other rows when it can).
local function pickRows(list, maxRows)
  local n = #list
  if n <= maxRows then return list end
  local r = 1
  for i, c in ipairs(list) do
    if c.idx == 0 then r = i break end
  end
  local out = {}
  if r == 1 then
    for i = 1, maxRows do out[i] = list[i] end
    return out
  end
  out[1] = list[1]
  local s = math.max(2, math.min(r - math.floor((maxRows - 1) / 2), n - maxRows + 2))
  for i = s, s + maxRows - 2 do out[#out + 1] = list[i] end
  return out
end

local function inPits(car)
  return car.isInPitlane == true or car.isInPit == true
end

-- list: the whole class in race order (not only the rows on screen), so the interval is always to
-- the car really ahead.
local function gapText(h, sim, qualiMode, c, list, leaderKey)
  if qualiMode then
    if c.key >= 1e12 then
      -- No counted lap yet: say so when that is because the player's last one was cut.
      local cutMs = c.idx == 0 and LapValidity.PlayerCutLapMs() or nil
      return cutMs and T.t("lb.cutLap", U.FormatLapMs(cutMs)) or "--"
    end
    if c.rank == 1 then return U.FormatLapMs(c.key) end
    local d = (c.key - leaderKey) / 1000
    if d >= 60 then return "+" .. U.FormatLapMs(c.key - leaderKey) end
    return sFormat("+%.3f", d)
  end
  if not sim.isSessionStarted then return "--" end
  -- No gap during the formation lap / double file: only after every class has gone green.
  if S.rollingStartState == "staged" or S.rollingStartState == "rolling" then return "--" end
  local finished = S.finishedRacePositions[c.idx] ~= nil
  -- A car parked in the pits for good is retired ("RET") and one making a stop is "PIT".
  if not finished then
    if Positions.IsRetiredInPit(c.idx) then return T.t("lb.retired") end
    if inPits(c.car) then return T.t("lb.pit") end
  end
  if c.rank == 1 then return T.t("lb.leader") end
  -- Interval to the nearest car ahead that is racing on track: one in the pits has no on-track gap.
  local ahead = nil
  for k = c.rank - 1, 1, -1 do
    local a = list[k]
    if a and not inPits(a.car) and not Positions.IsRetiredInPit(a.idx) then ahead = a break end
  end
  -- After the flag the cars are sent to the pits and the on-track gap means nothing any more.
  if not ahead or (finished and inPits(c.car)) then return "--" end
  local seconds, laps = RaceOrder.Gap(ahead.idx, c.idx)
  if not (seconds or laps) then return "--" end
  return "+" .. h.FormatGap(seconds, laps)
end

local function fuelPercent(car)
  local max = car.maxFuel
  local fuel = car.fuel
  if type(max) ~= "number" or max <= 0 or type(fuel) ~= "number" then return nil end
  return math.max(0, math.min(100, fuel / max * 100))
end

-- Fuel as four separate level blocks (each one is 25%) with the percentage to the right of them.
-- 100% = 4 blocks, 50% = 2 blocks, 19% = 1 block. Every block keeps its own colour (red, orange,
-- yellow-green, green from the first to the last), so a low tank only lights the red one; empty blocks stay dark.
local BLOCKS = 4
local BLOCK_COLORS = {
  rgbm(0.92, 0.22, 0.22, 1),
  rgbm(1.00, 0.62, 0.12, 1),
  rgbm(0.80, 0.86, 0.18, 1),
  rgbm(0.28, 0.82, 0.32, 1),
}

local function fuelMetrics(height, textSize)
  local bw, bg = math.max(4, height * 0.42), math.max(2, height * 0.12)
  local blocksW = BLOCKS * bw + (BLOCKS - 1) * bg
  local textW = ui.measureDWriteText("100%", textSize).x
  return bw, bg, blocksW, textW, blocksW + 10 + textW
end

-- leftX: left edge of the whole fuel cell.
local function drawFuel(leftX, cy, height, textSize, pct)
  local bw, bg, blocksW, textW = fuelMetrics(height, textSize)
  local filled = pct and math.min(BLOCKS, math.ceil(pct / (100 / BLOCKS) - 0.001)) or 0
  for b = 1, BLOCKS do
    local bx = leftX + (b - 1) * (bw + bg)
    ui.drawRectFilled(vec2(bx, cy - height / 2), vec2(bx + bw, cy + height / 2),
        b <= filled and BLOCK_COLORS[b] or BLOCK_EMPTY, 0)
  end
  local label = pct and sFormat("%d%%", math.floor(pct + 0.5)) or "--"
  local m = ui.measureDWriteText(label, textSize)
  local lp = vec2(leftX + blocksW + 10 + textW - m.x, cy - m.y / 2)
  ui.dwriteDrawText(label, textSize, vec2(lp.x + 1, lp.y + 1), SHADOW)
  ui.dwriteDrawText(label, textSize, lp, WHITE)
end

-- Small chequered flag: a plain 4 x 3 black / white rectangle (no pole), cy = vertical centre.
local FLAG_W, FLAG_H = 16, 12
local FLAG_WHITE = rgbm(0.96, 0.96, 0.98, 1)
local FLAG_BLACK = rgbm(0.06, 0.06, 0.08, 1)
local function drawChequeredFlag(x, cy)
  local top = cy - FLAG_H / 2
  local cols, rows = 4, 3
  local cw, ch = FLAG_W / cols, FLAG_H / rows
  ui.drawRectFilled(vec2(x - 0.5, top - 0.5), vec2(x + FLAG_W + 0.5, top + FLAG_H + 0.5), SHADOW)
  for r = 0, rows - 1 do
    for c = 0, cols - 1 do
      local p1 = vec2(x + c * cw, top + r * ch)
      ui.drawRectFilled(p1, vec2(p1.x + cw, p1.y + ch), (r + c) % 2 == 0 and FLAG_WHITE or FLAG_BLACK)
    end
  end
end

local function fitName(name, fontSize, maxW)
  local m = ui.measureDWriteText(name, fontSize)
  if m.x <= maxW then return name end
  while #name > 2 do
    name = name:sub(1, #name - 1)
    if ui.measureDWriteText(name .. "..", fontSize).x <= maxW then return name .. ".." end
  end
  return name
end

-- Title of the table: the player's class name as set in the dashboard.
local function classTitle()
  local key = S.displayClass[0]
  if key then
    for _, name in ipairs(S.releaseClasses) do
      if "class" .. string.lower(name) == key then return T.Upper(name) end
    end
  end
  return T.t("lb.class")
end

-- currentOnly: leave out the total number of laps.
local function lapText(currentOnly)
  local ok, cur, total, _, formation = pcall(Positions.GetCurrentLapInfo)
  if not ok then return nil end
  local c = formation and "-" or sFormat("%d", math.max(1, cur or 1))
  if not currentOnly and (total or 0) > 0 then return T.t("lb.lapOf", c, total) end
  return T.t("lb.lapNumber", c)
end

-- Text with a soft drop shadow, so it stays readable over the see-through background.
local function shadowText(text, size, pos, color)
  local o = math.max(1, size / 18)
  ui.dwriteDrawText(text, size, vec2(pos.x + o, pos.y + o), SHADOW)
  ui.dwriteDrawText(text, size, pos, color)
end

local function textAt(text, size, x, cy, color, alignRight)
  local m = ui.measureDWriteText(text, size)
  shadowText(text, size, vec2(alignRight and (x - m.x) or x, cy - m.y / 2), color)
  return m
end

-- h: shared helpers from draw.lua. top/bottom: vertical room for the whole card: race clock, table and
-- (when there is one) the flag / rolling-start message, all in a single panel.
function Extended.Draw(h, sim, qualiMode, w, top, bottom, clockText, clockColor, msg)
  Roster.Update(os.clock())

  local list = collect(qualiMode)
  if #list == 0 then return end
  local leaderKey = list[1].key

  local x1, x2 = 12, w - 12
  -- Fixed sizes: resizing the window never scales the text. A smaller window shows fewer rows instead
  -- (the leader and the cars around you), down to 2; a taller one shows up to MAX_ROWS.
  local titleH, labelH = 24, 16
  local rowH, fs, fuelH, fuelFs = ROW_H, 15, 14, 13
  local clockH, msgH = 52, 28
  local fit = math.floor((bottom - top - clockH - titleH - labelH - (msg and msgH or 0)) / rowH)
  local rows = pickRows(list, math.max(2, math.min(MAX_ROWS, fit)))
  local n = #rows
  ui.pushDWriteFont(FONT)
  local _, _, _, _, fuelW = fuelMetrics(fuelH, fuelFs)
  ui.popDWriteFont()
  local tableTop = top + clockH
  local rowsEnd = tableTop + titleH + labelH + n * rowH
  local y2 = rowsEnd + (msg and msgH or 0)

  local fuelRight = x2 - 12
  local gapRight = fuelRight - fuelW - 16
  local posX1, posX2 = x1 + 8, x1 + 36
  local posCx = (posX1 + posX2) / 2
  local nameX = x1 + 52

  ui.pushDWriteFont(FONT)
  h.DrawCard(x1, top, x2, y2)

  -- Clock band on top, with a red bar on its left edge.
  h.DrawBar(x1, top, x1 + 4, top + clockH, CLOCK_ACCENT, ui.CornerFlags and ui.CornerFlags.TopLeft)
  h.DrawClock(clockText or "00:00:00", (x1 + x2) / 2, top + clockH / 2 + 1, 44, clockColor or WHITE)
  ui.drawLine(vec2(x1, tableTop), vec2(x2, tableTop), SEPARATOR, 1)

  -- Title band: a tab in the class colour with the class name, the human driver's lap on the right.
  local titleCy = tableTop + titleH / 2
  local myInfo = Roster.byIndex[0]
  ui.popDWriteFont()
  h.DrawTab(x1 + 8, tableTop + 3, titleH - 6, classTitle(), 12, (myInfo and myInfo.color) or ACCENT)
  ui.pushDWriteFont(FONT)
  local lt = (not qualiMode) and lapText() or nil
  if lt then textAt(lt, 12, x2 - 12, titleCy, WHITE, true) end

  -- Column labels.
  local labelY = tableTop + titleH
  ui.drawRectFilled(vec2(x1, labelY), vec2(x2, labelY + labelH), HEADER_FILL)
  local labelCy = labelY + labelH / 2
  local lfs = 10
  local posLabel, fuelLabel = T.t("lb.pos"), T.t("lb.fuel")
  local pm = ui.measureDWriteText(posLabel, lfs)
  shadowText(posLabel, lfs, vec2(posCx - pm.x / 2, labelCy - pm.y / 2), DIM)
  textAt(T.t("lb.driver"), lfs, nameX, labelCy, DIM, false)
  textAt(qualiMode and T.t("lb.best") or T.t("lb.gap"), lfs, gapRight, labelCy, DIM, true)
  local fm = ui.measureDWriteText(fuelLabel, lfs)
  shadowText(fuelLabel, lfs, vec2(fuelRight - fuelW / 2 - fm.x / 2, labelCy - fm.y / 2), DIM)

  for i, c in ipairs(rows) do
    local ry1 = labelY + labelH + (i - 1) * rowH
    local ry2 = ry1 + rowH
    local cy = (ry1 + ry2) / 2
    local isMe = c.idx == 0
    local info = Roster.byIndex[c.idx]
    local accent = info and info.color or ACCENT

    if isMe then
      ui.drawRectFilled(vec2(x1, ry1), vec2(x2, ry2), PLAYER_FILL)
      h.DrawVGradient(x1, ry1, x2, ry2, rgbm(1, 1, 1, 0.07), rgbm(1, 1, 1, 0))
      ui.drawLine(vec2(x1, ry1 + 0.5), vec2(x2, ry1 + 0.5), PLAYER_RIM, 1)
      ui.drawLine(vec2(x1, ry2 - 0.5), vec2(x2, ry2 - 0.5), PLAYER_RIM, 1)
    elseif i % 2 == 0 then
      ui.drawRectFilled(vec2(x1, ry1), vec2(x2, ry2), STRIPE_FILL)
    end
    if not isMe then ui.drawLine(vec2(x1 + 8, ry1), vec2(x2 - 8, ry1), SEPARATOR, 1) end

    -- Position box (white, blue for the human car) and the class-colour bar beside it.
    ui.drawRectFilled(vec2(posX1, ry1 + 4), vec2(posX2, ry2 - 4), isMe and POS_BOX_ME or POS_BOX, 2)
    ui.drawRectFilled(vec2(posX2 + 4, ry1 + 4), vec2(posX2 + 7, ry2 - 4), accent, 0)
    local posText = sFormat("%d", c.rank)
    local pmm = ui.measureDWriteText(posText, fs)
    ui.dwriteDrawText(posText, fs, vec2(posCx - pmm.x / 2, cy - pmm.y / 2), isMe and WHITE or DARK)

    -- A car that has taken the flag shows a chequered flag in the gap column instead of a time.
    local gapW
    if not qualiMode and TimedRace.HasTakenFlag(c.idx) then
      drawChequeredFlag(gapRight - FLAG_W, cy)
      gapW = FLAG_W
    else
      local gapStr = gapText(h, sim, qualiMode, c, list, leaderKey)
      local gs = math.max(11, fs * 0.92)
      gapW = textAt(gapStr, gs, gapRight, cy, isMe and WHITE or DIM, true).x
    end

    local name = fitName(c.name, fs, math.max(20, gapRight - gapW - 12 - nameX))
    textAt(name, fs, nameX, cy, WHITE, false)

    drawFuel(fuelRight - fuelW, cy, fuelH, fuelFs, fuelPercent(c.car))
  end

  -- Flag / rolling-start message band at the bottom of the same panel.
  if msg then
    ui.drawLine(vec2(x1 + 8, rowsEnd), vec2(x2 - 8, rowsEnd), SEPARATOR, 1)
    h.DrawMessage(x1, rowsEnd, x2, y2, msg.text, msg.color, msg.flag)
  end
  ui.popDWriteFont()
end

-- Shared with the single row style (single_row.lua).
Extended.Collect = collect
Extended.LapText = lapText
Extended.ClassTitle = classTitle
Extended.GapText = gapText
Extended.FuelPercent = fuelPercent
Extended.FuelColor = fuelColor
Extended.DrawChequeredFlag = drawChequeredFlag
Extended.FLAG_W = FLAG_W

return Extended

-- What the driver changes put on the screen: the notice for each change at the top right, like a
-- substitution in football (green arrow in, red arrow out, with both photos), and the message that sends the
-- human to the pits. Drawn on the shared HUD layer; the choice of a driver is a window (drivers/choice.lua).
local C = require("src/constants")
local S = require("src/state")
local Style = require("src/leaderboard/style")
local Hud = require("src/hud")
local Roster = require("src/map/roster")
local Sess = require("src/session")
local Change = require("src/drivers/change")
local T = require("src/i18n")
local TimedRace = require("src/timed_race")

local M = {}

local max, min = math.max, math.min

local CARD = rgbm(0.07, 0.08, 0.11, 0.94)
local GREEN = rgbm(0.20, 0.80, 0.36, 1)
local RED = rgbm(0.93, 0.24, 0.24, 1)
local AMBER = rgbm(1.0, 0.72, 0.15, 1)
local PHOTO_BG = rgbm(0.17, 0.18, 0.22, 1)

local WIDTH, HEADER_H, ROW_H = 330, 30, 54
local HEIGHT = HEADER_H + ROW_H * 2 + 8
local MAX_SHOWN = 3
local MAX_BESIDE_CHOICE = 2 -- the window for the human's choice is right below them
local TOP = 120             -- below the game's own notices

local shown = {}            -- notices on screen: { notice, from }
local lastNotice = nil

local function alpha(c, a) return rgbm(c.r, c.g, c.b, c.mult * a) end

-- A round photo. Without a file it is an empty circle.
function M.Photo(path, x, cy, size, a)
  ui.drawCircleFilled(vec2(x + size / 2, cy), size / 2, alpha(PHOTO_BG, a), 32)
  if type(path) ~= "string" or path == "" then return end
  pcall(ui.drawImageRounded, path, vec2(x, cy - size / 2), vec2(x + size, cy + size / 2), rgbm(1, 1, 1, a),
    vec2(0, 0), vec2(1, 1), size / 2)
end

function M.Arrow(cx, cy, r, up, a)
  local d = up and -1 or 1
  local color = alpha(up and GREEN or RED, a)
  ui.drawCircleFilled(vec2(cx, cy), r, color, 24)
  local white = rgbm(1, 1, 1, a)
  local tip, base = vec2(cx, cy + d * r * 0.62), cy + d * r * 0.02
  local left, right = vec2(cx - r * 0.5, base), vec2(cx + r * 0.5, base)
  if up then ui.drawTriangleFilled(tip, right, left, white) else ui.drawTriangleFilled(tip, left, right, white) end
  ui.drawRectFilled(vec2(cx - r * 0.17, min(base, cy - d * r * 0.55)), vec2(cx + r * 0.17, max(base, cy - d * r * 0.55)), white)
end

local function row(driver, x, cy, k, up, a)
  local size = 44 * k
  M.Photo(driver.photo, x + 14 * k, cy, size, a)
  M.Arrow(x + 76 * k, cy, 11 * k, up, a)
  local name = Style.Fit(driver.name, 17 * k, (WIDTH - 108) * k)
  Style.Text(name, 17 * k, x + 96 * k, cy - 8 * k, alpha(Style.WHITE, a), 0, true)
  Style.Text(T.t(up and "crew.in" or "crew.out"), 12 * k, x + 96 * k, cy + 11 * k, alpha(up and GREEN or RED, a), 0, true)
end

local function drawNotice(n, x, y, k, a)
  local info = Roster.byIndex[n.car]
  local color = info and info.color or Roster.fallbackColor
  local w, h = WIDTH * k, HEIGHT * k
  Style.Box(x, y, x + w, y + h, alpha(CARD, a), 6 * k)
  Style.Box(x, y, x + 5 * k, y + h, alpha(color, a), 2 * k)
  local cy = y + HEADER_H * k / 2 + 2 * k
  local title = info and info.team ~= "" and info.team or T.t("crew.title")
  local tagW = 0
  if info and info.class then
    tagW = Style.TagWidth(info.class, 12 * k)
    Style.Tag(info.class, 12 * k, x + w - 10 * k, cy, alpha(color, a), 1)
  end
  Style.Text(Style.Fit(title, 14 * k, w - tagW - 34 * k), 14 * k, x + 14 * k, cy, alpha(Style.DIM, a), 0, true)
  Style.Box(x + 14 * k, y + HEADER_H * k, x + w - 10 * k, y + HEADER_H * k + 1, alpha(Style.LINE, a))
  row(n.to, x, y + (HEADER_H + 4 + ROW_H * 0.5) * k, k, true, a)
  row(n.from, x, y + (HEADER_H + 4 + ROW_H * 1.5) * k, k, false, a)
end

-- Each notice gets its full time on screen, so with many changes at once the rest wait their turn.
local function drawNotices(x2, k)
  local list, now = Change.Notices()
  local most = Change.ChoiceOpen() and MAX_BESIDE_CHOICE or MAX_SHOWN
  for _, n in ipairs(list) do
    if not n.shownAt and #shown < most then
      n.shownAt = now
      shown[#shown + 1] = n
    end
  end
  for i = #shown, 1, -1 do
    local age = now - shown[i].shownAt
    if age > C.DRIVER_NOTICE_SECONDS or age < 0 then table.remove(shown, i) end
  end
  for i, n in ipairs(shown) do
    local age = now - n.shownAt
    local a = max(0.0, min(1.0, age / 0.35, (C.DRIVER_NOTICE_SECONDS - age) / 0.35))
    local slide = (1 - a) * 40 * k
    drawNotice(n, x2 - (WIDTH + 20) * k + slide, (TOP + (i - 1) * (HEIGHT + 10)) * k, k, a)
  end
end

local function drawWarning(x1, x2, height, k)
  local key, value = Change.Warning()
  if not key then return end
  local title = T.t("crew." .. key)
  local line
  if key == "pitNextLap" or key == "pitThisLap" then
    line = T.t("crew.timeLeft", (TimedRace.FormatClock(value):gsub("^00:", "")))
  elseif key == "disqualified" or value == "last" then
    line = T.t(value == "last" and "crew.over.last" or "crew.disqualified.hint")
  elseif key == "penalty" or key == "over" then
    line = T.t("crew." .. key .. ".hint", value or C.DRIVER_PENALTY_SECONDS)
  elseif key == "changing" then
    line = T.t("crew.changing.hint", value)
  else
    line = T.t("crew.cancelled.hint")
  end
  local bad = key == "penalty" or key == "over" or key == "disqualified"
  local color = bad and RED or key == "changing" and GREEN or AMBER
  local tw, lw = Style.Measure(title, 26 * k).x, Style.Measure(line, 16 * k).x
  local w, h = max(tw, lw) + 56 * k, 78 * k
  local cx, y = (x1 + x2) / 2, height * 0.17
  Style.Box(cx - w / 2, y, cx + w / 2, y + h, CARD, 6 * k)
  -- The coloured edge blinks while the human still has to act.
  local blink = key == "changing" or math.floor(os.clock() / 0.5) % 2 == 0
  Style.Box(cx - w / 2, y, cx + w / 2, y + 5 * k, blink and color or alpha(color, 0.35), 2 * k)
  Style.Text(title, 26 * k, cx, y + 31 * k, color, 0.5, true)
  Style.Text(line, 16 * k, cx, y + 59 * k, Style.WHITE, 0.5, true)
end

local function draw(mode)
  if mode ~= "game" or Sess.AppDisabled() or not S.leaderboardOpened then return end
  local size = ac.getUI().windowSize
  local x1, x2, height = 0, size.x, size.y
  if height <= 0 then return end
  if x2 / height > 4 then x1, x2 = x2 / 3, x2 * 2 / 3 end   -- three screens: the middle one
  local k = max(0.7, min(2.5, height / 1080))
  Roster.Update(os.clock())
  drawNotices(x2, k)
  drawWarning(x1, x2, height, k)
end

local added = false
function M.Init()
  if added then return end
  added = true
  Hud.Add("driver changes", draw)
end

return M

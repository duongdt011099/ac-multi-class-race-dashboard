-- The window that asks the human in the pits who drives on (cl_driverpick in manifest.ini). A stop for
-- fuel or tyres can keep the driver; once a change is due only the others can be chosen.
-- It sits at the right edge, clear of the pit lane ahead. After the choice it shrinks to a strip, which opens it
-- again when clicked, and it is gone while the drivers swap: the banner of drivers/screen.lua counts down then.
-- Like the notices there it fades in and out, also between the list and the strip.
local C = require("src/constants")
local S = require("src/state")
local Style = require("src/leaderboard/style")
local Change = require("src/drivers/change")
local Crew = require("src/drivers/crew")
local Screen = require("src/drivers/screen")
local T = require("src/i18n")
local TimedRace = require("src/timed_race")

local M = {}

local WINDOW = "cl_driverpick"
local W, H, PAD, ROW_H, HEAD_H = 420, 330, 16, 62, 78
local STRIP_H = 58
local MARGIN, TOP = 20, 440   -- from the right edge, and below two notices of drivers/screen.lua (at 1080 lines)
local BG = rgbm(0.07, 0.08, 0.11, 0.97)
local ROW = rgbm(1, 1, 1, 0.07)
local ROW_HOVER = rgbm(1, 1, 1, 0.16)
local FAINT = rgbm(1, 1, 1, 0.35)
local GREEN = rgbm(0.20, 0.80, 0.36, 1)
local RESTING = 0.35          -- how strongly the driver who sits out this turn is drawn
local AMBER = rgbm(1.0, 0.72, 0.15, 1)

local FADE_IN, FADE_OUT = 0.35, 0.6   -- seconds

local wanted = false          -- the human can choose now
local open = false            -- the window is on screen, perhaps still fading out
local expanded = false        -- the strip was clicked to choose again
local shade = 0.0             -- 0 = invisible, 1 = fully there
local strip = false           -- what is on screen: the strip or the list
local view = nil              -- what was last drawn; it stays the same while the window fades out for good
local fadedAt = 0.0

local function live() return Change.ChoiceOpen() and not Change.Choice().job end

local function stripWanted()
  local pick = Change.Choice().pick
  return pick ~= nil and pick ~= 0 and not expanded
end

-- Opens, fades and closes the window with the stop. Called every live frame.
function M.Update()
  local now = os.clock()
  local dt = math.max(0.0, math.min(0.1, now - fadedAt))
  fadedAt = now
  local is = live()
  if is and not wanted then expanded = false end
  wanted = is
  if wanted and not open then
    open, shade, strip, view = true, 0.0, stripWanted(), nil
    ac.setWindowOpen(WINDOW, true)
  end
  if not open then return end
  if wanted and strip == stripWanted() then
    shade = math.min(1.0, shade + dt / FADE_IN)
    return
  end
  shade = math.max(0.0, shade - dt / FADE_OUT)
  if shade > 0 then return end
  if wanted then strip = stripWanted() else M.Close() end
end

-- At once, for the end of a session.
function M.Close()
  wanted, view = false, nil
  if not open then return end
  open = false
  ac.setWindowOpen(WINDOW, false)
end

local function faded(c) return rgbm(c.r, c.g, c.b, c.mult * shade) end

local function box(x1, y1, x2, y2, color, radius) Style.Box(x1, y1, x2, y2, faded(color), radius) end

local function text(s, size, x, cy, color, align) Style.Text(s, size, x, cy, faded(color), align or 0, true) end

local function accessor()
  for _, w in ipairs(ac.getAppWindows()) do
    if w.name:find(WINDOW, 1, true) then return ac.accessAppWindow(w.name) end
  end
end

-- Once per screen size; after that it stays where the user drags it.
local function place(win)
  local size = ac.getUI().windowSize
  local key = string.format("%.0fx%.0f", size.x, size.y)
  if S.storedSettings.driverWindowPlaced == key then return end
  local right = size.x / size.y > 4 and size.x * 2 / 3 or size.x   -- three screens: the middle one
  local k = math.max(0.7, math.min(2.5, size.y / 1080))
  win:move(vec2(right - W - MARGIN, math.min(TOP * k, size.y - H - MARGIN)))
  S.storedSettings.driverWindowPlaced = key
end

-- The window takes the mouse on its whole area, so it is no larger than what it shows.
local function fit(height)
  local win = accessor()
  if not win then return end
  place(win)
  if math.abs(win:size().y - height) > 1 then win:resize(vec2(W, height)) end
end

local function clock(seconds) return (TimedRace.FormatClock(seconds):gsub("^00:", "")) end

-- A clickable row; returns true when it was clicked. Nothing can be clicked while the window fades out.
local function button(id, y, h, on)
  ui.setCursor(vec2(PAD, y))
  local clicked = ui.invisibleButton(id, vec2(W - 2 * PAD, h)) and view.usable
  local hovered = ui.itemHovered() and view.usable
  box(PAD, y, W - PAD, y + h, hovered and ROW_HOVER or ROW, 5)
  if on then box(PAD, y, PAD + 4, y + h, GREEN, 2) end
  if hovered then ui.setMouseCursor(ui.MouseCursor.Hand) end
  return clicked
end

local function drawStrip(driver)
  pcall(fit, STRIP_H)
  box(0, 0, W, STRIP_H, BG, 8)
  ui.setCursor(vec2(0, 0))
  if ui.invisibleButton("again", vec2(W, STRIP_H)) and view.usable then expanded = true end
  if ui.itemHovered() and view.usable then
    box(0, 0, W, STRIP_H, ROW, 8)
    ui.setMouseCursor(ui.MouseCursor.Hand)
  end
  box(0, 0, 5, STRIP_H, GREEN, 2)
  local cy = STRIP_H / 2
  Screen.Photo(driver.photo, PAD, cy, 40, shade)
  text(Style.Fit(driver.name, 16, W - 130), 16, PAD + 52, cy - 9, Style.WHITE)
  text(Style.Fit(T.t("crew.picked"), 12, W - 130), 12, PAD + 52, cy + 11, Style.DIM)
  Screen.Arrow(W - PAD - 14, cy, 12, true, shade)
end

-- Copied, because a change that starts or a new session replaces the driver while the window still fades.
local function look()
  local info = Change.Choice()
  local crew = info.crew
  if not crew then return nil end
  local out = { due = info.due, pick = info.pick, suggested = info.suggested, current = crew.current,
    stint = crew.stint, drivers = {}, usable = strip == stripWanted() }
  for k, d in ipairs(crew.drivers) do
    out.drivers[k] = { name = d.name, photo = d.photo, total = d.total, free = Crew.CanTakeOver(0, k) }
  end
  return out
end

local function pick(k)
  view.pick, expanded = k, false
  Change.Pick(k)
end

local function drawList()
  local others = #view.drivers - 1
  local height = HEAD_H + others * (ROW_H + 8) + (view.due and 0 or 46) + 34
  pcall(fit, height)
  box(0, 0, W, height, BG, 8)
  box(0, 0, W, 5, view.due and AMBER or GREEN, 2)

  text(T.t(view.due and "crew.choose.due" or "crew.choose"), 21, PAD, 29, Style.WHITE)
  local now = view.drivers[view.current]
  text(Style.Fit(T.t("crew.driving", now.name, clock(view.stint)), 14, W - 2 * PAD), 14, PAD, 55, Style.DIM)

  local y = HEAD_H
  for k, d in ipairs(view.drivers) do
    if k ~= view.current then
      if d.free and button("driver" .. k, y, ROW_H, view.pick == k) then pick(k) end
      local cy = y + ROW_H / 2
      Screen.Photo(d.photo, PAD + 12, cy, 46, shade * (d.free and 1 or RESTING))
      text(Style.Fit(d.name, 17, W - 190), 17, PAD + 70, cy - 9, d.free and Style.WHITE or FAINT)
      text(T.t("crew.driven", clock(d.total)), 13, PAD + 70, cy + 12, d.free and Style.DIM or FAINT)
      if not d.free then
        text(T.t("crew.out"), 12, W - PAD - 12, cy, FAINT, 1)
      elseif view.pick == k then
        Screen.Arrow(W - PAD - 24, cy, 12, true, shade)
      elseif not view.pick and k == view.suggested then
        text(T.t("crew.suggested"), 12, W - PAD - 12, cy, GREEN, 1)
      end
      y = y + ROW_H + 8
    end
  end
  if not view.due then
    if button("stay", y, 38, view.pick == 0) then pick(0) end
    text(Style.Fit(T.t("crew.stay", now.name), 15, W - 60), 15, W / 2, y + 19, Style.WHITE, 0.5)
    y = y + 46
  end

  local hint
  if view.pick and view.pick ~= 0 then
    hint = T.t("crew.picked")
  elseif view.due then
    hint = T.t("crew.mustChoose")
  else
    hint = T.t("crew.takes", C.DRIVER_CHANGE_SECONDS)
  end
  text(Style.Fit(hint, 13, W - 2 * PAD), 13, PAD, y + 12, Style.DIM)
end

function M.Draw()
  if not open then return end
  if wanted and live() then
    view = look()
  elseif view then
    view.usable = false
  end
  if not view then return end
  local picked = view.pick and view.drivers[view.pick]
  if strip and picked then drawStrip(picked) else drawList() end
end

return M

-- The window that asks the human in the pits who drives on (cl_driverchange in manifest.ini). A stop for
-- fuel or tyres can keep the driver; once a change is due only the others can be chosen.
local C = require("src/constants")
local Style = require("src/leaderboard/style")
local Change = require("src/drivers/change")
local Crew = require("src/drivers/crew")
local Screen = require("src/drivers/screen")
local T = require("src/i18n")
local TimedRace = require("src/timed_race")

local M = {}

local WINDOW = "cl_driverchange"
local W, PAD, ROW_H, HEAD_H = 420, 16, 62, 78
local BG = rgbm(0.07, 0.08, 0.11, 0.97)
local ROW = rgbm(1, 1, 1, 0.07)
local ROW_HOVER = rgbm(1, 1, 1, 0.16)
local GREEN = rgbm(0.20, 0.80, 0.36, 1)
local AMBER = rgbm(1.0, 0.72, 0.15, 1)

local open = false

-- Opens and closes the window with the stop. Called every live frame.
function M.Update()
  local wanted = Change.ChoiceOpen()
  if wanted == open then return end
  open = wanted
  ac.setWindowOpen(WINDOW, open)
end

function M.Close()
  if not open then return end
  open = false
  ac.setWindowOpen(WINDOW, false)
end

local function clock(seconds) return (TimedRace.FormatClock(seconds):gsub("^00:", "")) end

-- A clickable row; returns true when it was clicked.
local function button(id, y, h, on)
  ui.setCursor(vec2(PAD, y))
  local clicked = ui.invisibleButton(id, vec2(W - 2 * PAD, h))
  local hovered = ui.itemHovered()
  Style.Box(PAD, y, W - PAD, y + h, hovered and ROW_HOVER or ROW, 5)
  if on then Style.Box(PAD, y, PAD + 4, y + h, GREEN, 2) end
  if hovered then ui.setMouseCursor(ui.MouseCursor.Hand) end
  return clicked
end

function M.Draw()
  if not Change.ChoiceOpen() then return end
  local info = Change.Choice()
  local crew = info.crew
  if not crew then return end
  local others = #crew.drivers - 1
  local height = HEAD_H + others * (ROW_H + 8) + (info.due and 0 or 46) + 34
  Style.Box(0, 0, W, height, BG, 8)
  Style.Box(0, 0, W, 5, info.due and AMBER or GREEN, 2)

  Style.Text(T.t(info.due and "crew.choose.due" or "crew.choose"), 21, PAD, 29, Style.WHITE, 0, true)
  local now = crew.drivers[crew.current]
  Style.Text(Style.Fit(T.t("crew.driving", now.name, clock(crew.stint)), 14, W - 2 * PAD), 14, PAD, 55, Style.DIM, 0, true)

  local y = HEAD_H
  for k, d in ipairs(crew.drivers) do
    if k ~= crew.current then
      local chosen = info.pick == k or (info.job and info.job.to == k)
      if button("driver" .. k, y, ROW_H, chosen) then Change.Pick(k) end
      local cy = y + ROW_H / 2
      Screen.Photo(d.photo, PAD + 12, cy, 46, 1)
      Style.Text(Style.Fit(d.name, 17, W - 190), 17, PAD + 70, cy - 9, Style.WHITE, 0, true)
      Style.Text(T.t("crew.driven", clock(d.total)), 13, PAD + 70, cy + 12, Style.DIM, 0, true)
      if chosen then
        Screen.Arrow(W - PAD - 24, cy, 12, true, 1)
      elseif not info.pick and k == info.suggested then
        Style.Text(T.t("crew.suggested"), 12, W - PAD - 12, cy, GREEN, 1, true)
      end
      y = y + ROW_H + 8
    end
  end
  if not info.due then
    if button("stay", y, 38, false) then Change.Pick(0) end
    Style.Text(Style.Fit(T.t("crew.stay", now.name), 15, W - 60), 15, W / 2, y + 19, Style.WHITE, 0.5, true)
    y = y + 46
  end

  local hint
  if info.job then
    hint = T.t("crew.changing.hint", math.ceil(math.max(0, info.job.left)))
  elseif info.pick then
    hint = T.t("crew.picked")
  elseif info.due then
    hint = T.t("crew.auto", crew.drivers[info.suggested].name, math.ceil(info.wait))
  else
    hint = T.t("crew.takes", C.DRIVER_CHANGE_SECONDS)
  end
  Style.Text(Style.Fit(hint, 13, W - 2 * PAD), 13, PAD, y + 12, Style.DIM, 0, true)
end

return M

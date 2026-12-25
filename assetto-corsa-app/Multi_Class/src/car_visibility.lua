-- Hides cars from the player's view without touching how they drive: the car's scene node is hidden
-- (body, driver, wheels, shadows, mirrors) and src/nametags.lua skips its name tag. Physics,
-- collisions and AI carry on as normal.
-- CSP ranks a hidden car behind the visible ones, so car.racePosition is wrong for the WHOLE field
-- while any car is hidden: use RaceOrder.Position (src/race_order.lua), never racePosition. It may
-- also report a hidden car as not active: use IsActive below instead of car.isActive.
-- Several features can hide the same car, each under its own reason (src/ghost_quali.lua,
-- src/visible_cars.lua): it is shown again only once no reason is left.
local M = {}

-- How long after a car is shown again the engine's ranking is still not trusted.
local SETTLE_SECONDS = 0.1
local shownAt = -100.0

local cars = {}   -- car index -> { node = ac.SceneReference, reasons = { [reason] = true }, hidden = bool }

local function carEntry(i)
  local entry = cars[i]
  if not entry then
    local okNode, ref = pcall(ac.findNodes, "carRoot:" .. i)
    entry = { node = okNode and ref or nil, reasons = {}, hidden = false }
    cars[i] = entry
  end
  return entry
end

function M.SetHidden(i, reason, hidden)
  if not hidden and not cars[i] then return end
  local entry = carEntry(i)
  entry.reasons[reason] = hidden and true or nil
  local hide = next(entry.reasons) ~= nil
  if entry.hidden == hide then return end
  entry.hidden = hide
  if not hide then shownAt = os.clock() end
  if entry.node then pcall(entry.node.setVisible, entry.node, not hide) end
end

function M.IsHidden(i)
  return cars[i] ~= nil and cars[i].hidden
end

-- car.isActive, but true for a car that is only hidden by this app.
function M.IsActive(i, car)
  return car.isActive ~= false or M.IsHidden(i)
end

-- True while car.racePosition cannot be trusted: a car is hidden, or was a moment ago.
function M.UpsetsRanking()
  local since = os.clock() - shownAt
  if since >= 0 and since < SETTLE_SECONDS then return true end
  for _, entry in pairs(cars) do
    if entry.hidden then return true end
  end
  return false
end

-- Drops one feature's reason from every car.
function M.Clear(reason)
  for i in pairs(cars) do M.SetHidden(i, reason, false) end
end

return M

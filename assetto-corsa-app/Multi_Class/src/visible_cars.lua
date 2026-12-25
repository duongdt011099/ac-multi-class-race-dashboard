-- Visible car limit, for slower PCs: only the cars nearest to the focused car (the player's, or the
-- one being watched) are drawn, up to S.visibleCarCount of them and within RANGE_M along the track.
-- Most of them are ahead; at most two are behind, for the mirrors (10 cars = 8 ahead + 2 behind).
-- It only hides them (src/car_visibility.lua): a hidden car keeps racing, collides and counts as
-- traffic for the AI exactly like a visible one, and stays on the leaderboard and track map.
-- The player's car, the focused car and the safety car are always drawn and use no place.
local S = require("src/state")
local U = require("src/util")
local Visibility = require("src/car_visibility")

local M = {}

local REASON = "limit"
local RANGE_M = 1000
local PLACES_BEHIND = 2     -- how many of the visible cars are kept for behind
local UPDATE_EVERY_SECONDS = 0.2
-- A car up to this far back overlaps the focused car: it counts as ahead, so that a car alongside
-- never has to share the places behind.
local ALONGSIDE_M = 6
-- A visible car counts as this much nearer, so two cars at the edge do not flicker in and out.
local KEEP_VISIBLE = 0.95

local active = false
local shown = {}         -- car index -> true while it is one of the visible cars
local nextUpdateAt = 0.0
local lastFocused = nil

function M.Reset()
  if not active then return end
  active = false
  shown = {}
  nextUpdateAt = 0.0
  lastFocused = nil
  Visibility.Clear(REASON)
  U.Log("VISIBLE: car limit off, all cars shown")
end

local function byRank(a, b)
  if a.pit ~= b.pit then return b.pit end
  if a.rank ~= b.rank then return a.rank < b.rank end
  return a.index < b.index
end

-- The cars to draw around the focused car, as a set of car indexes.
local function pickCars(sim, focused, count)
  local ref = ac.getCar(focused)
  local ahead, behind = {}, {}
  for i = 0, sim.carsCount - 1 do
    local car = ac.getCar(i)
    if car and Visibility.IsActive(i, car) and i ~= 0 and i ~= focused and i ~= S.safetyCarIndex then
      -- Signed distance along the lap, the short way round: positive = ahead.
      local gap = car.splinePosition - ref.splinePosition
      gap = (gap - math.floor(gap + 0.5)) * sim.trackLengthM
      local rank = math.abs(gap) * (shown[i] and KEEP_VISIBLE or 1)
      if rank <= RANGE_M then
        local list = gap >= -ALONGSIDE_M and ahead or behind
        -- Cars in the pits only take places left over by the cars on track, unless we are there too.
        list[#list + 1] = { index = i, rank = rank, pit = car.isInPitlane and not ref.isInPitlane }
      end
    end
  end
  table.sort(ahead, byRank)
  table.sort(behind, byRank)

  -- Places nobody behind needs go to the cars ahead, never the other way round.
  local nBehind = math.min(#behind, PLACES_BEHIND)
  local picked = {}
  for k = 1, nBehind do picked[behind[k].index] = true end
  for k = 1, math.min(#ahead, count - nBehind) do picked[ahead[k].index] = true end
  return picked
end

function M.Update(sim)
  local focused = sim.focusedCar
  -- No focused car (free camera): there is no "around the car", so everything is shown. Nor before the
  -- starting grid is recorded ("staged"): it is read from the engine's ranking, which hidden cars upset.
  local ready = sim.isSessionStarted == true or S.rollingStartState == "staged"
  if not S.limitVisibleCars or sim.isInMainMenu == true or not ready or focused < 0 or not ac.getCar(focused)
      or not (sim.trackLengthM > 0) then
    M.Reset()
    return
  end
  local now = os.clock()
  if active and focused == lastFocused and now < nextUpdateAt then return end
  if not active then
    active = true
    U.Log("VISIBLE: car limit on, " .. S.visibleCarCount .. " cars")
  end
  nextUpdateAt = now + UPDATE_EVERY_SECONDS
  lastFocused = focused

  shown = pickCars(sim, focused, S.visibleCarCount)
  for i = 1, sim.carsCount - 1 do
    Visibility.SetHidden(i, REASON, not shown[i] and i ~= focused and i ~= S.safetyCarIndex)
  end
end

return M

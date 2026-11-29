-- Driver personalities for the enhanced AI. Every AI car gets one, rolled at random the first time
-- it is asked for after the game starts (so the same names give different drivers every launch):
--   skill       level offset, 0 .. -SKILL_SPREAD (nobody is made faster than the dashboard set)
--   aggression  / caution  small +/- offsets on top of the car's own values
--   focus       0..1, a focused driver has lapses less often
--   errors      mistake multiplier (weaker drivers make more)
--   stamina     fatigue multiplier over a long stint
--   defend      chance of covering an attacker's move
--   bravery     chance of going for a same-class pass when held up
--   strategist  "early" / "normal" / "late" pit-stop character
--   drift       slow pace wander (phase, period)
local C = require("src/constants")
local U = require("src/util")

local sFormat = string.format
local random = math.random

local M = {}

local drivers = {}

local function between(lo, hi) return lo + (hi - lo) * random() end

local function roll(i)
  local skill = -C.HAI_SKILL_SPREAD * random()
  local weak = -skill / math.max(C.HAI_SKILL_SPREAD, 1e-6)   -- 0 = strongest, 1 = weakest
  local r = random()
  local p = {
    skill = skill,
    aggression = between(-C.HAI_AGGR_SPREAD, C.HAI_AGGR_SPREAD),
    caution = between(0, C.HAI_CAUTION_SPREAD),   -- never less careful than the game's AI
    focus = random(),
    errors = between(0.6, 1.4) * (1.0 + 0.6 * weak),
    stamina = between(0.7, 1.3),
    defend = between(0.3, 0.9),
    bravery = between(0.35, 0.95),
    strategist = r < 0.3 and "early" or r < 0.75 and "normal" or "late",
    driftPhase = between(0, 2 * math.pi),
    driftPeriod = between(C.HAI_DRIFT_PERIOD_MIN, C.HAI_DRIFT_PERIOD_MAX),
  }
  local okName, name = pcall(ac.getDriverName, i)
  U.Log(sFormat("HAI: car %d (%s) personality: skill %+.1f%% aggr %+.2f caution %+.2f focus %.2f errors x%.2f stamina x%.2f defend %.0f%% bravery %.0f%% strategist %s",
      i, okName and tostring(name) or "?", skill * 100, p.aggression, p.caution, p.focus, p.errors, p.stamina,
      p.defend * 100, p.bravery * 100, p.strategist))
  return p
end

function M.Get(i)
  local p = drivers[i]
  if not p then
    p = roll(i)
    drivers[i] = p
  end
  return p
end

-- Pace wander for driver i at time t (a fraction of level, +/- DRIFT).
function M.Drift(i, t)
  local p = M.Get(i)
  return C.HAI_DRIFT * math.sin(p.driftPhase + t * 2 * math.pi / p.driftPeriod)
end

-- New drivers. Called once when the app loads: one game launch from the dashboard is one weekend
-- (practice, qualifying and race keep the same drivers); a new launch, quick race included, rolls new ones.
function M.Reset()
  drivers = {}
  math.randomseed(os.time() + math.floor((os.clock() % 1) * 100000))
  for _ = 1, 5 do random() end
end

M.Reset()

return M

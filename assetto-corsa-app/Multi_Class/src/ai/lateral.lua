-- Lateral offset for the AI layer: the one place that moves an AI car off its racing line
-- (physics.setAISplineAbsoluteOffset, metres). Passing, defending, yielding and avoidance each ask
-- for a target; tuning.lua picks one per car and calls Drive() every apply tick. The offset is eased
-- towards the target at the requested rate and back to 0 when nobody wants it.
-- The sign of a positive offset (world left or right) is learned once: after a car has moved out,
-- its lateral track position must have shifted towards the side it was sent to; if it went the
-- other way twice in a row the sign is flipped for good; once a move went the right way it is kept.
local U = require("src/util")

local sFormat = string.format
local abs, min, max = math.abs, math.min, math.max

local M = {}

local state = {}      -- [i] = { off, sent, lat0, checkAt, checked, age }
local strict = {}     -- [i] = true while the game's own avoidance is switched off for car i
local signFlip = 1
local signKnown = false
local wrongMoves = 0

local function send(i, st, value)
  if abs(value - (st.sent or 0)) > 0.03 then
    st.sent = value
    pcall(physics.setAISplineAbsoluteOffset, i, value * signFlip, strict[i] == true)
  end
end

-- side: -1 / +1 in track-lateral terms (the same sign as Field's lat), meters >= 0. rate in m/s.
-- Returns the offset now applied (in side terms).
function M.Drive(i, d, side, meters, rate, dt)
  local st = state[i]
  if not st then
    if side == 0 or meters <= 0 then return 0 end
    st = { off = 0.0, age = 0.0 }
    state[i] = st
  end
  st.age = st.age + dt
  local target = side * meters
  st.off = st.off + max(-rate * dt, min(rate * dt, target - st.off))
  send(i, st, st.off)

  -- Sent to the other side halfway: that move says nothing about the sign, measure again.
  if st.lat0 and side ~= 0 and side ~= st.dir then st.lat0, st.checkAt = nil, nil end
  if target ~= 0 and not st.checked and not signKnown and d then
    if st.off * side > 1.0 and not st.lat0 then st.lat0, st.checkAt, st.dir = d.lat, st.age + 1.2, side end
    if st.lat0 and st.age >= st.checkAt then
      st.checked = true
      local moved = (d.lat - st.lat0) * st.dir
      if moved > 0.03 then
        signKnown = true
      elseif moved < -0.03 then
        wrongMoves = wrongMoves + 1
        U.Log(sFormat("AI: offset moved car %d the wrong way (lat %.2f -> %.2f), %d time(s)",
            i, st.lat0, d.lat, wrongMoves))
        if wrongMoves >= 2 then
          signFlip, signKnown = -signFlip, true
          U.Log("AI: flipping the offset sign for this session")
        end
      end
    end
  end

  if target == 0 and abs(st.off) < 0.05 then
    M.Release(i)
    return 0
  end
  return st.off
end

-- on: car i holds its lane and the game's own avoidance stops reacting to the cars around it (it
-- brakes for a slow car beside a clear lane). Only for a lane passing.lua has checked, renewed every tick.
function M.SetStrict(i, on)
  if (strict[i] == true) == on then return end
  strict[i] = on or nil
  local st = state[i]
  pcall(physics.setAISplineAbsoluteOffset, i, (st and st.sent or 0.0) * signFlip, on)
end
function M.IsStrict(i) return strict[i] == true end

-- Current offset of car i (side terms), 0 when the layer does not move it.
function M.Offset(i)
  local st = state[i]
  return st and st.off or 0
end

function M.Release(i)
  if state[i] or strict[i] then
    strict[i] = nil
    pcall(physics.setAISplineAbsoluteOffset, i, 0.0, false)
    state[i] = nil
  end
end

function M.Reset()
  for i in pairs(state) do M.Release(i) end
  for i in pairs(strict) do M.Release(i) end
  state = {}
end

return M

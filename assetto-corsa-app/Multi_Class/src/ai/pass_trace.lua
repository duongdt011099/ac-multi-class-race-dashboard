-- Pass trace: a CSV of every faster-class car closing on (or going by) a slower-class car, to see
-- why the faster cars do not get by. While a faster-class AI car is within PASS_TRACE_RANGE_M behind
-- a slower-class car (along the track), or up to PASS_TRACE_PAST_M past it, one row per pair every
-- PASS_TRACE_EVERY_S: where both cars are (world x/z, lateral track position, metres off the racing
-- line), where the track edges are (the AI spline's side distances, the learned drivable edge, the
-- room to each side over the stretch ahead), who moves each car off its line and by how much, what
-- the pass logic decided for the faster car this tick and why, and the AI values set on it (caution,
-- aggression, level, throttle limit, top-speed cap: a follow / hazard cap shows up there).
-- Written to pass_trace.csv next to debug.log, started over on every game start; a "# race" line
-- marks every new race.
--
-- Columns:
--   t           race clock (s)              lap_i      laps done by the faster car
--   i / cls_i   faster car and its class    j / cls_j  slower car and its class
--   along_m     metres along the track from i to j (> 0: j ahead)
--   dist_m      straight-line distance between the cars
--   v_i / v_j   speeds (km/h)
--   lat_i/j     lateral track position (-1..1 = the AI spline's side data; real tarmac may go wider)
--   line_lat    the racing line's lateral position (always 0: lat is measured from it)
--   half_w      half the track width (m) there: (side_a + side_b) / 2
--   side_a/b    ac.getTrackAISplineSides at car i: metres from the racing line to the -lat / +lat edge
--   edge_over   metres the drivable track goes past those edges, learned from where cars drive
--   off_i/j     metres each car sits off the racing line (towards +lat)
--   room_pos/neg  metres from the racing line to the usable edge on the +lat / -lat side, the least
--               over the next AI_PASS_ROOM_AHEAD_M (what passing.lua sizes its offset with)
--   latoff_i/j  offset the AI layer applies now (m, side terms: + = towards +lat)
--   src_*       who steers the car: pass / tow / letby / makeway / defend / avoid / careful / controlled:... / none
--   side_* m_*  the side (-1/+1) and metres it asked for
--   pass_*      car i's latched pass: target, side, seconds since it started
--   why_i       what the pass logic decided for car i this tick, and why
--   ahead_i gap_i  the car on car i's line ahead (Field), and how far
--   caution aggr level base_level throttle top  AI values sent to car i (top = top-speed cap)
--   gas brake   car i's pedals            turn_d turn_a  next turn: distance (m), angle (deg)
--   lane_held   1 while the game's own avoidance is off (ai/lateral.lua SetStrict)
--   x/z         world positions           contact  the car car i touched this frame (-1 none)
local C = require("src/constants")
local S = require("src/state")
local Field = require("src/ai/field")
local Passing = require("src/ai/passing")
local Lateral = require("src/ai/lateral")

local sFormat = string.format
local concat = table.concat

local M = {}

local HEADER = "t,lap_i,i,cls_i,j,cls_j,along_m,dist_m,v_i,v_j,lat_i,lat_j,line_lat,half_w,side_a,side_b,"
    .. "edge_over,off_i,off_j,room_pos,room_neg,latoff_i,latoff_j,src_i,side_i,m_i,src_j,side_j,m_j,"
    .. "pass_target,pass_side,pass_age,why_i,ahead_i,gap_i,caution,aggr,level,base_level,throttle,top,"
    .. "gas,brake,turn_d,turn_a,x_i,z_i,x_j,z_j,contact,lane_held"

local file = nil
local failed = false
local written = 0
local nextAt = 0.0
local lastClock = nil

local function path()
  if type(ac.dirname) == "function" then return ac.dirname() .. "/pass_trace.csv" end
  if type(io.relative) == "function" then return io.relative("pass_trace.csv") end
  return "pass_trace.csv"
end

local function open()
  if file or failed then return file end
  file = io.open(path(), "w")
  if not file then failed = true; return nil end
  file:write(HEADER .. "\n")
  written = #HEADER + 1
  return file
end

local function classRank(i)
  local key = S.driverClass[i]
  if not key then return nil end
  for r, k in ipairs(S.classOrder) do
    if k == key then return r end
  end
  return nil
end

local function num(v, fmt)
  if type(v) ~= "number" or v ~= v then return "" end
  return sFormat(fmt or "%.2f", v)
end

local function str(v)
  if v == nil then return "" end
  v = tostring(v)
  if v:find("[,\"]") then v = "\"" .. v:gsub("\"", "\"\"") .. "\"" end
  return v
end

local function raceMarker(f)
  local okId, id = pcall(ac.getTrackID)
  local okL, layout = pcall(ac.getTrackLayout)
  local len = ac.getSim().trackLengthM
  local classes = {}
  for r, k in ipairs(S.classOrder or {}) do classes[#classes + 1] = r .. "=" .. tostring(k) end
  local line = sFormat("# race %s track=%s layout=%s length=%.0f classes=%s\n", os.date("%Y-%m-%d %H:%M:%S"),
      okId and tostring(id) or "?", okL and tostring(layout) or "", type(len) == "number" and len or 0,
      concat(classes, " "))
  f:write(line)
  written = written + #line
end

local function row(clock, i, d, j, dj, along, len, info)
  local car = ac.getCar(i)
  local si, ap, bs = info(i)
  local sj = info(j)
  si, ap, bs, sj = si or {}, ap or {}, bs or {}, sj or {}
  local sides
  if ac.getTrackAISplineSides then
    local ok, s = pcall(ac.getTrackAISplineSides, d.prog % 1.0)
    if ok then sides = s end
  end
  local offI, offJ = Passing.OffLine(d), Passing.OffLine(dj)
  local roomP, roomN = Passing.RoomOn(1, d.prog), Passing.RoomOn(-1, d.prog)
  local st = Passing.State(i)
  local dx, dy, dz = d.px - dj.px, d.py - dj.py, d.pz - dj.pz
  -- collidedWith is the car index plus one (0 = the track).
  local contact = car and type(car.collidedWith) == "number" and car.collidedWith > 0 and car.collidedWith - 1 or -1
  return concat({
    num(clock, "%.1f"), str(car and car.lapCount), i, str(S.driverClass[i]), j, str(S.driverClass[j]),
    num(along, "%.1f"), num(math.sqrt(dx * dx + dy * dy + dz * dz), "%.1f"),
    num(d.speed, "%.0f"), num(dj.speed, "%.0f"), num(d.lat, "%.3f"), num(dj.lat, "%.3f"),
    num(0, "%.3f"), num(d.sidePos and (d.sidePos + d.sideNeg) * 0.5, "%.1f"),
    num(sides and sides.x, "%.1f"), num(sides and sides.y, "%.1f"), num(Passing.EdgeOver(), "%.2f"),
    num(offI, "%.1f"), num(offJ, "%.1f"), num(roomP, "%.1f"), num(roomN, "%.1f"),
    num(Lateral.Offset(i), "%.1f"), num(Lateral.Offset(j), "%.1f"),
    str(si.src), str(si.side), num(si.meters, "%.1f"), str(sj.src), str(sj.side), num(sj.meters, "%.1f"),
    str(st and st.target), str(st and st.side), num(st and st.age, "%.1f"), str(Passing.Reason(i)),
    str(d.carAhead), num(d.gapAhead, "%.0f"),
    num(ap.caution), num(ap.aggression), num(ap.level, "%.3f"), num(bs.level, "%.3f"), num(ap.throttle),
    num(ap.top and ap.top < 9999 and ap.top or nil, "%.0f"),
    num(car and car.gas), num(car and car.brake), num(d.turnDist, "%.0f"), num(d.turnAngle, "%.0f"),
    num(d.px, "%.1f"), num(d.pz, "%.1f"), num(dj.px, "%.1f"), num(dj.pz, "%.1f"),
    str(type(contact) == "number" and contact or -1), Lateral.IsStrict(i) and 1 or 0,
  }, ",")
end

-- Called once per AI apply tick in a race. info(i) returns the tuning layer's steer info, applied
-- values and base values for car i.
function M.Tick(clock, dt, info)
  if not C.PASS_TRACE_ENABLED or failed then return end
  if lastClock and clock < lastClock then nextAt = 0.0 end
  local newRace = lastClock == nil or clock < lastClock
  lastClock = clock
  if clock < nextAt then return end
  nextAt = clock + C.PASS_TRACE_EVERY_S
  if written > C.PASS_TRACE_MAX_BYTES then return end
  local len = ac.getSim().trackLengthM
  if not (type(len) == "number" and len > 100) then return end

  local lines = {}
  for i = 1, S.driverCount - 1 do
    local d = i ~= S.safetyCarIndex and Field.Get(i)
    local ri = d and classRank(i)
    if ri then
      for j = 0, S.driverCount - 1 do
        local dj = j ~= i and j ~= S.safetyCarIndex and Field.Get(j)
        local rj = dj and classRank(j)
        -- Slower classes, and the player in the car's own class.
        if rj and (rj > ri or (j == 0 and rj == ri)) then
          local dp = dj.prog - d.prog
          if dp > 0.5 then dp = dp - 1.0 elseif dp < -0.5 then dp = dp + 1.0 end
          local along = dp * len
          if along < C.PASS_TRACE_RANGE_M and along > -C.PASS_TRACE_PAST_M then
            lines[#lines + 1] = row(clock, i, d, j, dj, along, len, info)
          end
        end
      end
    end
  end
  if #lines == 0 and not newRace then return end
  local f = open()
  if not f then return end
  if newRace then raceMarker(f) end
  if #lines > 0 then
    local text = concat(lines, "\n") .. "\n"
    f:write(text)
    f:flush()
    written = written + #text
  end
end

return M

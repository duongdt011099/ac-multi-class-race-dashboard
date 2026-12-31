-- AI enhancement layer. Every AI car gets base values (its own ai.ini, scaled by
-- its class profile) plus the situation modifiers of ai/modifiers.lua, clamped and applied through
-- the physics.setAI* calls a few times a second. Cars that another feature is steering (the yellow
-- flag limit, the safety car, the rolling start, a crash-guard pit lock, the pits) are left alone and
-- re-tuned as soon as they are free again.
-- Also: stuck cars. A car that crawls under STUCK_KMH for STUCK_SECONDS with nothing slow ahead of
-- it to explain it is sent to the pits (the crash guard holds and repairs it there; in
-- practice / qualifying it is just held for STUCK_FREEZE_SECONDS). It only goes back out when CSP's AI rejoin setting is on (or in developer
-- mode); otherwise it stays retired in the pits. In practice / qualifying the stuck check runs too
-- (with or without the enhanced AI) and the car always goes back out; once the session clock has run
-- out session_time_up.lua takes over and keeps the cars in the pits instead.
-- Enhanced AI (S.enhancedAIEnabled, on by default): every car also gets a personality
-- (ai/persona.lua), human behaviour (ai/human.lua: pace drift, lapses, mistakes, fatigue, out-lap),
-- racecraft (ai/racecraft.lua: avoidance, defending, slipstream, dirty air, final laps, front radar,
-- practice / qualifying yield; ai/passing.lua: same-class passes) and a pit strategy
-- (ai/strategy.lua). Practice and qualifying run only the personality, human, avoidance, radar and
-- yield parts. Off: the race-only layer above, exactly as before.
local C = require("src/constants")
local CspSettings = require("src/csp_settings")
local S = require("src/state")
local U = require("src/util")
local Sess = require("src/session")
local RCtl = require("src/rolling/control")
local Formation = require("src/rolling/formation")
local Field = require("src/ai/field")
local Mods = require("src/ai/modifiers")
local Passing = require("src/ai/passing")
local Lateral = require("src/ai/lateral")
local Persona = require("src/ai/persona")
local Human = require("src/ai/human")
local Racecraft = require("src/ai/racecraft")
local Strategy = require("src/ai/strategy")
local Launch = require("src/ai/launch")
local Danger = require("src/ai/danger")
local Slide = require("src/ai/slide")
local OffLine = require("src/ai/offline")
local SessionTimeUp = require("src/session_time_up")
local PassTrace = require("src/ai/pass_trace")
local GhostQuali = require("src/ghost_quali")
local CrashGuard = require("src/crashguard/crashguard")

local sFormat = string.format
local getCar = ac.getCar
local abs, min, max = math.abs, math.min, math.max

local M = {}

local clock = 0.0          -- seconds since the race went green
local nextApplyAt = 0.0
local base = {}            -- [i] = the car's own values (ai.ini + the aggression it started with)
local cur = {}             -- [i] = values currently set on the car (smoothed)
local applied = {}         -- [i] = last values sent to physics
local stuck = {}           -- [i] = seconds spent crawling
local frozen = {}          -- [i] = clock at which a teleported car was sent to the pits
local slowT, slowLogged = {}, {}   -- diagnostics: seconds a car has crawled / already logged
local sessionKey = nil     -- human / strategy state belongs to one session
local raceMode = false     -- this session is a race (else practice / qualifying)
local finalLaps = false    -- the race is in its last laps
local nextStartDiagAt = 0.0
local firstLap = true      -- the leader has not finished the opening lap(s) yet
local restartAt = -1e9     -- clock of the last green after a yellow
local lastFcy = nil
local NO_TOP_SPEED = 999999.0
local steerInfo = {}       -- [i] = { src, side, meters }: who moved the car off its line last tick (pass trace)

local function inPit(car)
  return car.isInPitlane == true or car.isInPit == true
end

local function clamp(v, lo, hi) return max(lo, min(hi, v)) end

local function iniNumber(cfg, section, key, fallback)
  if not (cfg and cfg.get) then return fallback end
  local ok, v = pcall(cfg.get, cfg, section, key, fallback)
  if ok and type(v) == "number" then return v end
  return fallback
end

local function baseFor(i, car)
  local b = base[i]
  if b then return b end
  local cfg
  if ac.INIConfig and ac.INIConfig.carData then
    local ok, res = pcall(ac.INIConfig.carData, i, "ai.ini")
    if ok then cfg = res end
  end
  b = {
    brake = iniNumber(cfg, "PEDALS", "BRAKE_HINT", 1.0),
    lookahead = iniNumber(cfg, "LOOKAHEAD", "BASE", 12),
    steer = iniNumber(cfg, "STEER", "STEER_GAIN", 1.0),
    tyre = iniNumber(cfg, "TYRES", "HINT", 1.0),
    -- The rolling start held it at 0: take the car's own from before it.
    aggression = RCtl.BaseAggression(i) or (type(car.aiAggression) == "number" and car.aiAggression) or 0.3,
    -- The launch boost may have raised the level already: take the car's own from before it.
    level = Launch.BaseLevel(i) or ((type(car.aiLevel) == "number" and car.aiLevel > 0) and car.aiLevel or nil),
  }
  base[i] = b
  return b
end

local function profileFor(i)
  local key = S.driverClass[i]
  local p = key and C.AI_CLASS_PROFILES[string.lower(key)]
  return p or C.AI_PROFILE_DEFAULT
end

-- Cars another feature is steering right now. The second value is "yellow" for a car the yellow
-- flag only slows down (it may still steer round an obstacle), "hazard" for one that has stopped on
-- track (often just queued behind the wreck: it steers round it too) and "pit" for a car in the pit lane.
local function controlled(i, car)
  if i == 0 or i == S.safetyCarIndex or S.crashLocked[i] then return true end
  if inPit(car) then return true, "pit" end
  if S.fcy ~= "green" then return true end
  -- Just after a rolling-start green the class launches on a low-caution ramp; taking the car over
  -- here snapped caution straight to 1+ and the whole class lifted at the line.
  if S.rollingStartState == "complete" and Formation.CautionRamping(i) then return true, "ramp" end
  local y = S.yellowCars[i]
  if y and (y.limited or y.releasing) then return true, "yellow" end
  if y and y.hazard then return true, "hazard" end
  return false
end

local function restoreBase(i)
  local b = base[i]
  if not b then return end
  pcall(physics.setAICaution, i, 1.0)
  Slide.SetGrip(i, C.AI_BASE_GRIP)
  pcall(physics.setAIBrakeHint, i, b.brake)
  pcall(physics.setAIAggression, i, b.aggression)
  pcall(physics.setAILookaheadBase, i, b.lookahead)
  pcall(physics.setAITyresHint, i, b.tyre)
  pcall(physics.setAISteerMultiplier, i, b.steer)
  if b.level then pcall(physics.setAILevel, i, b.level) end
  if applied[i] and applied[i].throttle then pcall(physics.setAIThrottleLimit, i, 1.0) end
  if applied[i] and applied[i].top and applied[i].top < NO_TOP_SPEED then pcall(physics.setAITopSpeed, i, NO_TOP_SPEED) end
end

-- ---------------------------------------------------------------------------------------------
-- Stuck cars
local function blockedAhead(i, d)
  if d.carAhead < 0 or d.gapAhead > C.AI_STUCK_AHEAD_M then return false end
  local ad = Field.Get(d.carAhead)
  return ad ~= nil and ad.speed < C.AI_STUCK_QUEUE_KMH
end

local function updateStuck(dt)
  for i = 1, S.driverCount - 1 do
    local car = getCar(i)
    if S.crashHeldUntil[i] then
      frozen[i], stuck[i], slowT[i], slowLogged[i] = nil, nil, nil, nil   -- the crash guard has it
    elseif car and i ~= S.safetyCarIndex and not S.crashLocked[i] then
      local froze = frozen[i]
      if froze and raceMode and inPit(car) then CrashGuard.HoldForRepair(i) end
      if froze then
        -- Teleported: hold the car still in the pits for a while, then give it back.
        if inPit(car) then
          RCtl.KeepFromRetiring(i)
          pcall(physics.setAITopSpeed, i, 0.0)
          pcall(physics.setAIThrottleLimit, i, 0.0)
          pcall(physics.setAIStopCounter, i, C.ROLLING_START_STOP_COUNTER_HELD)
          if clock - froze >= C.AI_STUCK_FREEZE_SECONDS then
            frozen[i] = nil
            if not raceMode then
              -- Practice / qualifying: no race to retire from; the car simply goes back out.
              RCtl.SendOut(i)
              U.Log(sFormat("AI: car %d released from the pits after a stuck teleport (practice/qualifying)", i))
            elseif CspSettings.AIRejoinAllowed() then
              RCtl.SendOut(i)
              U.Log(sFormat("AI: car %d released from the pits after a stuck teleport", i))
            else
              -- CSP's "rejoin after going to pits" is off: the car is out of the race. The crash
              -- guard holds it in the pits from now on.
              S.crashLocked[i] = true
              U.Log(sFormat("AI: car %d retired in the pits after a stuck teleport (CSP rejoin off)", i))
            end
          end
        elseif clock - froze > 3.0 then
          frozen[i] = nil   -- the teleport did not take; start watching again
        end
      else
        local d = Field.Get(i)
        -- Diagnostics: a car crawling under SLOWLOG_KMH for SLOWLOG_SECONDS is logged once with what
        -- the AI layer was doing to it and what is in front of it.
        if d and clock >= C.AI_STUCK_GRACE_SECONDS and d.speed < C.AI_SLOWLOG_KMH then
          slowT[i] = (slowT[i] or 0.0) + dt
          if slowT[i] >= C.AI_SLOWLOG_SECONDS and not slowLogged[i] then
            slowLogged[i] = true
            local a = d.carAhead >= 0 and Field.Get(d.carAhead)
            local c = cur[i] or {}
            local y = S.yellowCars[i]
            U.Log(sFormat("AI: t=%.1f car %d (%s, class %s) slow at %.0f km/h for %.0f s | ahead=%s | set caution=%s grip=%s brake=%s aggr=%s look=%s | fcy=%s hazard=%s limited=%s | %s",
                clock, i, tostring(ac.getCarID(i)), tostring(S.driverClass[i]), d.speed, C.AI_SLOWLOG_SECONDS,
                a and sFormat("car %d at %.0f m, %.0f km/h", d.carAhead, d.gapAhead, a.speed) or "none",
                tostring(c.caution and sFormat("%.2f", c.caution)), tostring(c.grip and sFormat("%.2f", c.grip)),
                tostring(c.brake and sFormat("%.2f", c.brake)), tostring(c.aggression and sFormat("%.2f", c.aggression)),
                tostring(c.lookahead and sFormat("%.1f", c.lookahead)), tostring(S.fcy),
                tostring(y and y.hazard), tostring(y and y.limited), U.CarDiag(car)))
          end
        else
          slowT[i], slowLogged[i] = nil, nil
        end
        local watch = d and clock >= C.AI_STUCK_GRACE_SECONDS and S.fcy == "green"
            and d.speed < C.AI_STUCK_KMH and not blockedAhead(i, d)
            and not (S.yellowCars[i] and (S.yellowCars[i].limited or S.yellowCars[i].releasing))
        if watch then
          stuck[i] = (stuck[i] or 0.0) + dt
          if stuck[i] >= C.AI_STUCK_SECONDS then
            stuck[i] = nil
            U.Log(sFormat("AI: t=%.1f car %d stuck at %.0f km/h for %.0f s; teleporting it to the pits | %s",
                clock, i, d.speed, C.AI_STUCK_SECONDS, U.CarDiag(car)))
            local ok = physics.teleportCarTo and ac.SpawnSet and pcall(physics.teleportCarTo, i, ac.SpawnSet.Pits)
            if ok then
              frozen[i] = clock
              applied[i], cur[i] = nil, nil
            end
          end
        else
          stuck[i] = nil
        end
      end
    end
  end
end

-- ---------------------------------------------------------------------------------------------
local function smoothTo(i, key, target, dt, upFast)
  local c = cur[i]
  local v = c[key]
  if v == nil or (upFast and target > v) then
    c[key] = target
  else
    c[key] = v + (target - v) * min(1.0, dt * C.AI_SMOOTH_PER_SECOND)
  end
  return c[key]
end

local function send(i, key, value, fn, eps)
  local a = applied[i]
  if a[key] == nil or abs(a[key] - value) > eps then
    a[key] = value
    pcall(fn, i, value)
  end
end

-- The start: the first HAI_START_CALM_SECONDS and the whole opening lap (bunched field).
local function startCalm()
  return raceMode and (clock < C.HAI_START_CALM_SECONDS or firstLap)
end

-- Careful phase, per car (every race): its own opening lap, the first seconds after a restart, its
-- out-lap after the pits. No AI-vs-AI passing.
local function careful(i, car)
  if not raceMode then return false end
  return clock < C.HAI_START_CALM_SECONDS or (car.lapCount or 0) < U.OpeningLapCount()
      or clock - restartAt < C.HAI_RESTART_CALM_SECONDS or Human.IsOutLap(i, clock)
end

-- Timid phase, per car: only the first CAREFUL_PENALTY_SECONDS after the green / a restart, and its
-- out-lap. With the enhanced AI more caution and less aggression -- it used to last the whole
-- opening lap, and the player drove past half the field at the first corners.
local function timid(i)
  if not raceMode then return false end
  return clock < C.HAI_CAREFUL_PENALTY_SECONDS or clock - restartAt < C.HAI_CAREFUL_PENALTY_SECONDS
      or Human.IsOutLap(i, clock)
end

-- Only a nearly stopped car is an obstacle while the pack crawls away from the line.
local function packStart()
  return raceMode and clock < C.HAI_START_OBSTACLE_SECONDS
end

-- Throttle zone: the car is on the gas (corner exit or straight) and the next real turn is further
-- than it needs to brake for it, plus a margin. The AI level caps the throttle, so in this zone the
-- level is raised (see tune()); it drops back to the car's own before the braking zone, so braking
-- points and corner speeds stay those of its level.
local function throttleZone(car, fd)
  if not C.HAI_EXIT_BOOST_ENABLED then return false end
  if (car.gas or 0) < C.HAI_EXIT_MIN_GAS or (car.brake or 0) > 0.05 then return false end
  if abs(fd.turnAngle) < C.HAI_EXIT_GENTLE_DEG then return true end
  local v = (fd.speed or 0) / 3.6
  local reach = v * v / (2 * C.HAI_EXIT_BRAKE_DECEL) + v * C.HAI_EXIT_MARGIN_S + C.HAI_EXIT_MARGIN_M
  return fd.turnDist > reach
end

local function openLaneOk(i)
  return clock >= C.HAI_START_CALM_SECONDS and not timid(i)
end

-- Picks who moves the car off its line this tick (avoidance > practice / qualifying yield > passing
-- > defending) and drives the offset. Returns attack, extra caution, level offset.
local function steer(i, car, fd, applyDt, hai, safe, shy)
  local side, meters, rate, attack = 0, 0, C.AI_PASS_RETURN_MPS, false
  local caution, level = 0.0, 0.0
  local src, rejoinCap, chase = "none", nil, false
  if hai then
    local s, c, am = Racecraft.Avoid(i, car, fd, packStart())
    if s ~= 0 then side, meters, rate, caution, src = s, am or C.HAI_AVOID_OFFSET_M, C.HAI_AVOID_RATE_MPS, c, "avoid" end
    if side == 0 and C.REJOIN_ENABLED then
      -- Ran off the track with cars coming: stay on that side until they are by.
      local rs, rm, rc = OffLine.Rejoin(i, car, fd)
      if rs ~= 0 then
        side, meters, rate, src, rejoinCap = rs, rm, C.REJOIN_RATE_MPS, "rejoin", rc
        Passing.Release(i)
      end
    end
    if side == 0 and not raceMode then
      local ys, yl = Racecraft.Yield(i, car, fd, applyDt)
      if ys ~= 0 then side, meters, rate, level, src = ys, C.HAI_YIELD_OFFSET_M, C.HAI_YIELD_RATE_MPS, yl, "yield" end
    end
  end
  if side == 0 and raceMode and safe then src = "careful (no passing)" end
  -- Held up a faster class for too long: let it by, before any racing of its own.
  local letting, lift = false, nil
  if side == 0 and raceMode then
    local ls, lm, lt = Passing.LetBy(i, fd)
    if ls then
      letting, lift = true, lt
      side, meters, rate, src = ls, lm, C.AI_LET_BY_RATE_MPS, "letby"
    end
  end
  -- Careful but not timid (the opening lap once it has settled): only past a car that leaves the
  -- racing line free.
  if side == 0 and raceMode and not letting and (not safe or openLaneOk(i)) then
    local ps, pa, pm = Passing.Want(i, car, fd, applyDt, safe)
    if ps ~= 0 then side, meters, rate, attack, src = ps, pm or C.AI_PASS_OFFSET_M, C.AI_PASS_RATE_MPS, pa, "pass"
    else chase = pa end
  end
  -- Defending: against everyone outside the careful phase; against the player already on the
  -- opening lap (only the timid first seconds are off).
  if side == 0 and hai and raceMode and not letting and not shy then
    local ds, dm = Racecraft.Defend(i, car, fd, applyDt, finalLaps, safe)
    if ds ~= 0 then side, meters, rate, src = ds, dm, C.HAI_DEFEND_RATE_MPS, "defend" end
  end
  if side == 0 and raceMode and not letting then
    -- Being passed by a faster class: edge away from it instead of drifting into it.
    local rs, rm = Passing.MakeWay(i, fd)
    if rs ~= 0 and rm > 0 then side, meters, rate, src = rs, rm, C.AI_PASS_MAKE_ROOM_RATE_MPS, "makeway" end
  end
  -- On its line with nothing else to do: full attack to close up on the car holding it up.
  if chase and side == 0 then attack, src = true, "tow" end
  steerInfo[i] = { src = src, side = side, meters = meters }
  Lateral.Drive(i, fd, side, meters, rate, applyDt)
  return attack, caution, level, side ~= 0, rejoinCap, lift
end

-- Pace log: one line per car and lap (the player's too) with the lap time and the share of the lap the
-- AI spent on cold-tyre settings, in a danger zone, and close behind another car: why it was slow.
local pace = {}   -- [i] = { lap, t, cold, danger, follow }
local function notePace(i, fd, danger, cold, dt)
  local p = pace[i]
  if not p then return end
  p.t = p.t + dt
  if cold then p.cold = p.cold + dt end
  p.danger = p.danger + danger * dt
  if fd and fd.carAhead >= 0 and fd.gapAhead < 40 then p.follow = p.follow + dt end
end

local function logPace()
  for i = 0, S.driverCount - 1 do
    local car = getCar(i)
    if car and i ~= S.safetyCarIndex then
      local lap, p = car.lapCount or 0, pace[i]
      if p and lap > p.lap then
        local ms = car.previousLapTimeMs
        if type(ms) == "number" and ms > 0 then
          local t = max(p.t, 0.1)
          local a = applied[i] or {}
          U.Log(sFormat("PACE: car %d (%s) lap %d: %.1f s, track grip %.1f%%%s", i, tostring(ac.getCarID(i)), lap, ms / 1000,
              (tonumber(ac.getSim().roadGrip) or 0) * 100,
              i == 0 and " (player)" or sFormat(" | level %s, cold tyres %.0f%%, danger %.0f%%, close behind a car %.0f%% of the lap",
                  a.level and sFormat("%.3f", a.level) or "-", p.cold / t * 100, p.danger / t * 100, p.follow / t * 100)))
        end
      end
      if not p or lap ~= p.lap then pace[i] = { lap = lap, t = 0.0, cold = 0.0, danger = 0.0, follow = 0.0 } end
    end
  end
end

local function tune(i, car, applyDt)
  local b = baseFor(i, car)
  local p = profileFor(i)
  local fd = Field.Get(i)
  local hai = S.enhancedAIEnabled
  local attack, haiCaution, haiLevel, offLine, rejoinCap, lift = false, 0.0, 0.0, false, nil, nil
  local safe = careful(i, car)
  local shy = timid(i)
  -- Ghost in qualifying (src/ghost_quali.lua): nobody can be hit, so it drives as if alone. None of
  -- the traffic logic runs (moving off line, yielding, slipstream / dirty air, following cap).
  local ghost = GhostQuali.IsGhost(i)
  if (safe and not openLaneOk(i)) or ghost then Passing.Release(i) end
  if ghost then
    if Lateral.Offset(i) ~= 0 then Lateral.Release(i); GhostQuali.Pin(i) end
    Racecraft.Release(i)
    steerInfo[i] = { src = "ghost", side = 0, meters = 0 }
  elseif fd then
    attack, haiCaution, haiLevel, offLine, rejoinCap, lift = steer(i, car, fd, applyDt, hai, safe, shy)
  end
  -- Attacking down a lane that is really clear: hold it, without the game's AI braking for the slower
  -- car beside it.
  local laneClear = hai and attack and Passing.LaneClear(i)
  Lateral.SetStrict(i, laneClear and Passing.LaneSafe(i) or false)
  local m = (raceMode and Mods.Compute(i, car, clock, attack)) or {}

  cur[i] = cur[i] or {}
  applied[i] = applied[i] or {}

  -- Enhanced AI: personality + human behaviour + racecraft, on top of the situation modifiers.
  local haiAggression, throttle, flat = 0.0, 1.0, false
  -- Safe driving: a corner where cars keep going off (ai/danger.lua) and cold tyres. Both mean
  -- braking earlier and going in gentler, and no throttle boosts.
  local danger = (hai and fd) and Danger.Ahead(i, fd) or 0
  local cold = hai and (not raceMode or clock < C.HAI_COLD_MAX_SECONDS or Human.IsOutLap(i, clock)) and Human.TyresCold(car)
  notePace(i, fd, danger, cold, applyDt)
  if hai then
    local per = Persona.Get(i)
    local busy = offLine or (fd and fd.sbs ~= nil) or Racecraft.IsDefending(i) or Racecraft.IsYielding(i)
    -- No sudden slowing (lapse, mistake) with a car close behind or a faster car coming, nor on the
    -- opening lap: that is how the car behind ends up in its gearbox.
    if not busy and fd and not ghost then
      local close, lapper = Racecraft.TrafficBehind(i, fd)
      busy = close or lapper
    end
    busy = busy or startCalm() or safe
    local hl, hc = Human.Step(i, car, clock, { race = raceMode, raceTime = clock, busy = busy })
    haiLevel = haiLevel + per.skill + hl
    haiCaution = haiCaution + per.caution + hc
    haiAggression = per.aggression
    if shy then
      haiCaution = haiCaution + C.HAI_CAREFUL_CAUTION
      haiAggression = haiAggression - C.HAI_CAREFUL_AGGRESSION
    elseif raceMode and fd then
      -- Wheel to wheel with the player: fight for the place instead of lifting.
      local pa, pc, pf = Racecraft.PlayerBattle(i, fd)
      flat = pf
      haiAggression = haiAggression + pa
      haiCaution = haiCaution + pc
    end
    if fd and not ghost then
      local rm = Racecraft.Mods(i, car, fd, applyDt, { race = raceMode, attacking = attack, finalLaps = finalLaps })
      haiLevel = haiLevel + rm.level
      haiCaution = haiCaution + rm.caution
      haiAggression = haiAggression + rm.aggression
      if rm.throttle then throttle = rm.throttle end
    end
    -- Attacking with nothing left in its path: commit, do not sit beside it.
    if laneClear then haiCaution = haiCaution - C.AI_LANE_CLEAR_CAUTION end
    -- No danger-zone caution while going by on a clear lane with the turn still far off.
    local farTurn = fd and (fd.turnDist > C.HAI_PLAYER_FLAT_TURN_M or abs(fd.turnAngle) < 12)
    haiCaution = haiCaution + ((laneClear and farTurn) and 0 or C.DANGER_CAUTION * danger) + (cold and C.HAI_COLD_CAUTION or 0)
    -- An emergency keeps all of its caution: nothing may talk it down.
    if m.spike and haiCaution < 0 then haiCaution = 0 end
  end

  if lift then throttle = min(throttle, lift) end

  -- Beside its line going into a turn: brakes earlier.
  local tight, tightCap = 0, nil
  if hai and fd and not ghost and C.OFFLINE_ENABLED then
    local free = not cold and not shy and not offLine and (applied[i].top or NO_TOP_SPEED) >= NO_TOP_SPEED
    tight, tightCap = OffLine.Corner(i, fd, free)
  end

  local caution = clamp(p.caution + (m.aiCaution or 0) + haiCaution, 0.0, 3.0)
  if attack and not m.spike then caution = max(caution, C.AI_ATTACK_MIN_CAUTION) end
  if ghost then caution = 0.0 end
  local grip = clamp(C.AI_BASE_GRIP * p.grip + (m.aiGrip or 0), 0.1, 2.0)
  local brake = clamp(b.brake * p.brake + (m.brakehint or 0) - C.DANGER_BRAKE * danger
      - (cold and C.HAI_COLD_BRAKE or 0) - C.OFFLINE_BRAKE * tight, 0.05, 2.0)
  local aggression = clamp(b.aggression + p.aggression + (m.aggression or 0) + haiAggression, 0.05, 1.0)
  local lookahead = clamp(b.lookahead * p.lookahead + (m.lookaheadBase or 0), 1, 100)
  local tyre = clamp(b.tyre + (m.tyreHint or 0) - C.DANGER_TYRE * danger - (cold and C.HAI_COLD_TYRE or 0) - C.OFFLINE_TYRE * tight, 0.1, 2.0)
  local steerMul = clamp(b.steer * p.steer, 0.1, 10)

  -- More caution / more grip (an emergency) is taken at once; everything else eases in.
  caution = smoothTo(i, "caution", caution, applyDt, true)
  grip = smoothTo(i, "grip", grip, applyDt, true)
  brake = smoothTo(i, "brake", brake, applyDt, false)
  aggression = smoothTo(i, "aggression", aggression, applyDt, false)
  lookahead = smoothTo(i, "lookahead", lookahead, applyDt, false)
  tyre = smoothTo(i, "tyre", tyre, applyDt, false)

  send(i, "caution", caution, physics.setAICaution, 0.004)
  send(i, "grip", grip, Slide.SetGrip, 0.002)
  send(i, "brake", brake, physics.setAIBrakeHint, 0.004)
  send(i, "aggression", aggression, physics.setAIAggression, 0.004)
  send(i, "lookahead", lookahead, physics.setAILookaheadBase, 0.05)
  send(i, "tyre", tyre, physics.setAITyresHint, 0.002)
  send(i, "steer", steerMul, physics.setAISteerMultiplier, 0.01)

  -- A crash ahead: slow down in time (every race, not during the pack start).
  local cap = raceMode and fd and not packStart() and Racecraft.HazardCap(i, fd) or nil
  -- Safe following (every session, the start too: it only bites when closing hard).
  local follow = hai and fd and not ghost and Racecraft.FollowCap(i, fd) or nil
  if follow and (not cap or follow < cap) then cap = follow end
  if tightCap and (not cap or tightCap < cap) then cap = tightCap end
  if rejoinCap and (not cap or rejoinCap < cap) then cap = rejoinCap end
  send(i, "top", cap or NO_TOP_SPEED, physics.setAITopSpeed, 1.0)

  if hai and b.level and Launch.Owns(i) then
    -- The launch boost sets the level: send ours again from scratch once it lets go.
    applied[i].level, cur[i].level = nil, nil
  elseif hai and b.level then
    local level = clamp(b.level * (1.0 + haiLevel), 0.3, math.max(b.level, 1.0))
    -- Racing the player down a straight: full throttle (the level is the throttle cap), back to its
    -- own level before the braking zone. A radar lift (throttle limit below) still applies.
    local boostOk = danger < C.DANGER_NO_BOOST and not cold
    local straight = fd and (fd.turnDist > C.HAI_PLAYER_FLAT_TURN_M or abs(fd.turnAngle) < 12)
    if (flat or (attack and straight)) and boostOk then
      level = max(level, C.HAI_PLAYER_FLAT_LEVEL)
    elseif fd and boostOk and not shy and b.level < C.HAI_EXIT_LEVEL and throttleZone(car, fd) then
      -- Corner exit / straight: lift the throttle cap by the gap between its level and EXIT_LEVEL,
      -- keeping its personality / lapse offsets (a 0.95 car gets 100% gas, a weaker driver a bit less).
      level = min(1.0, level + (C.HAI_EXIT_LEVEL - b.level))
    end
    level = smoothTo(i, "level", level, applyDt, false)
    send(i, "level", level, physics.setAILevel, 0.0005)
    -- A lift is taken at once and eased back.
    local c = cur[i]
    if c.throttle == nil or throttle < c.throttle then c.throttle = throttle
    else c.throttle = c.throttle + (throttle - c.throttle) * min(1.0, applyDt * 3.0) end
    send(i, "throttle", c.throttle, physics.setAIThrottleLimit, 0.01)
  elseif not hai and (lift or applied[i].throttle) then
    send(i, "throttle", throttle, physics.setAIThrottleLimit, 0.01)
  end
end

-- Races only: the last laps (at most FINAL_SHARE of the race).
local function updateFinalLaps()
  finalLaps = false
  local total = S.liveTotalLaps or 0
  local lead = 0
  for j = 0, S.driverCount - 1 do
    local c = j ~= S.safetyCarIndex and getCar(j)
    if c and (c.lapCount or 0) > lead then lead = c.lapCount end
  end
  -- Same rule as the yellow flag's arming: the opening lap is over once the leader has done it.
  firstLap = lead < U.OpeningLapCount()
  if total > 0 then
    local left = total - lead
    finalLaps = left <= C.HAI_FINAL_LAPS and left <= math.max(1, math.floor(total * C.HAI_FINAL_SHARE + 0.5))
  end
end

-- Start diagnostics: for START_DIAG_SECONDS after the AI layer takes the race over, every
-- START_DIAG_EVERY seconds, one line per AI car with what it does and what is set on it.
local function logStart(why)
  if clock >= C.AI_START_DIAG_SECONDS or clock < nextStartDiagAt then return end
  nextStartDiagAt = clock + C.AI_START_DIAG_EVERY
  for i = 1, S.driverCount - 1 do
    local car = getCar(i)
    if car and i ~= S.safetyCarIndex then
      local a = applied[i] or {}
      local fd = Field.Get(i)
      U.Log(sFormat("AISTART: t=%.1f car %d v=%.0f gas=%.2f brake=%.2f gear=%s ctrl=%s hai=%s | caution=%s level=%s(base %s) thr=%s aggr=%s grip=%s | ahead=%s",
          clock, i, car.speedKmh or -1, car.gas or -1, car.brake or -1, tostring(car.gear), tostring(why[i] or "free"),
          tostring(S.enhancedAIEnabled), a.caution and sFormat("%.2f", a.caution) or "-",
          a.level and sFormat("%.3f", a.level) or "-", base[i] and base[i].level and sFormat("%.3f", base[i].level) or "-",
          a.throttle and sFormat("%.2f", a.throttle) or "-", a.aggression and sFormat("%.2f", a.aggression) or "-",
          a.grip and sFormat("%.2f", a.grip) or "-",
          (fd and fd.carAhead >= 0) and sFormat("car %d %.0f m", fd.carAhead, fd.gapAhead) or "none"))
    end
  end
end

-- Another driver took over car i: its strength changes by this factor.
function M.ScaleLevel(i, factor)
  local b, car = base[i], getCar(i)
  local level = b and b.level or (car and car.aiLevel)
  if type(level) ~= "number" or level <= 0 then return end
  level = clamp(level * factor, 0.3, 1.0)
  if b then b.level = level end
  pcall(physics.setAILevel, i, level)
end

-- What the AI layer is doing to car i, for the pass trace: who steers it, and the values set on it.
function M.TraceInfo(i)
  return steerInfo[i], applied[i], base[i]
end

function M.Reset()
  for i in pairs(base) do
    if i ~= 0 then
      restoreBase(i)
      if frozen[i] then RCtl.RestoreAIControl(i, false) end
    end
  end
  base, cur, applied, stuck, frozen, slowT, slowLogged = {}, {}, {}, {}, {}, {}, {}
  steerInfo = {}
  pace = {}
  clock, nextApplyAt, nextStartDiagAt = 0.0, 0.0, 0.0
  firstLap = true
  restartAt, lastFcy = -1e9, nil
  Passing.Reset()
  Lateral.Reset()
  Racecraft.Reset()
  OffLine.Reset()
  Strategy.ReleaseAll()
  Field.Reset()
end

local function shouldRun(sim)
  if sim.isSessionStarted ~= true then return false end
  local race = Sess.IsRaceMode(sim)
  if not race and not (S.enhancedAIEnabled and Sess.IsQualiPracticeMode(sim)) then return false end
  if race and (S.rollingStartState == "staged" or S.rollingStartState == "rolling") then return false end
  return not Sess.IsSessionFinished(sim)
end

-- The enhanced AI switch was flipped in the app window: hand every car back and start over.
function M.OnEnhancedToggled()
  M.Reset()
  Human.Reset()
  Strategy.Reset()
end

-- Practice / qualifying with the clock still running: the stuck-car check applies.
local function qualiPracticeStuckCheck(sim)
  return sim.isSessionStarted == true and Sess.IsQualiPracticeMode(sim)
      and not SessionTimeUp.IsTimeUp() and not Sess.IsSessionFinished(sim)
end

function M.Update(sim, dt)
  local key = Sess.GetCurrentSessionKey(sim)
  if key ~= sessionKey then
    sessionKey = key
    Human.Reset()
    Strategy.Reset()
    Launch.Reset()
    Danger.Reset()
    Slide.Reset()
  end
  if sim.isSessionStarted == true then Slide.Update(dt, S.rollingStartState == "rolling") end
  Launch.Update(sim, dt, Sess.IsRaceMode(sim))
  if not shouldRun(sim) and qualiPracticeStuckCheck(sim) then
    -- Enhanced AI off in practice / qualifying: only the stuck-car check runs, nothing is tuned.
    raceMode = false
    clock = clock + dt
    Field.Update(dt)
    if clock < nextApplyAt then return end
    local applyDt = max(dt, C.AI_APPLY_SECONDS)
    nextApplyAt = clock + C.AI_APPLY_SECONDS
    updateStuck(applyDt)
    return
  end
  if not shouldRun(sim) then
    if next(base) ~= nil or next(frozen) ~= nil then M.Reset() end
    return
  end
  raceMode = Sess.IsRaceMode(sim)
  clock = clock + dt
  Field.Update(dt)
  if clock < nextApplyAt then return end
  local applyDt = max(dt, C.AI_APPLY_SECONDS)
  nextApplyAt = clock + C.AI_APPLY_SECONDS
  local hai = S.enhancedAIEnabled
  if hai then Danger.Update(applyDt) end
  if hai and raceMode then updateFinalLaps() else finalLaps = false end
  Passing.Tick(applyDt, startCalm())
  Racecraft.Tick(applyDt)
  OffLine.Tick(applyDt)
  if raceMode and S.fcy == "green" and lastFcy ~= nil and lastFcy ~= "green" then
    restartAt = clock
    U.Log(sFormat("HAI: t=%.1f restart: no passing for %.0f s", clock, C.HAI_RESTART_CALM_SECONDS))
  end
  lastFcy = S.fcy

  local reasons = {}
  for i = 1, S.driverCount - 1 do
    local car = getCar(i)
    if car then
      local busy, why = controlled(i, car)
      if busy then reasons[i] = why or "other" end
      if busy then
        -- Someone else steers this car: forget what we set, so it is re-tuned when it is free. A
        -- crash-ahead cap is lifted first (the rolling-start ramp sets its own top speed).
        if applied[i] then
          local top = applied[i].top
          if top and top < NO_TOP_SPEED and why ~= "ramp" then pcall(physics.setAITopSpeed, i, NO_TOP_SPEED) end
          -- Stopped behind a wreck with the emergency caution still on, it would sit there for good.
          if why == "hazard" then restoreBase(i) end
          applied[i], cur[i] = nil, nil
        end
        Passing.Release(i)
        Lateral.SetStrict(i, false)
        steerInfo[i] = { src = "controlled:" .. (why or "other"), side = 0, meters = 0 }
        if why == "pit" and hai then Human.SeenInPit(i, clock) end
        -- The yellow flag only slows the car: it still goes round a stopped car.
        local goRound = why == "yellow" or why == "hazard"
        local fd = goRound and hai and Field.Get(i)
        local side, _, am = 0, 0, nil
        if fd then side, _, am = Racecraft.Avoid(i, car, fd, packStart()) end
        local rate = C.HAI_AVOID_RATE_MPS
        if fd and side == 0 and C.REJOIN_ENABLED then
          side, am = OffLine.Rejoin(i, car, fd)
          rate = C.REJOIN_RATE_MPS
        end
        if fd and side ~= 0 then
          Lateral.Drive(i, fd, side, am or C.HAI_AVOID_OFFSET_M, rate, applyDt)
        else
          Lateral.Release(i)
          Racecraft.Release(i, goRound)
        end
      elseif not frozen[i] then
        tune(i, car, applyDt)
      end
    end
  end
  if raceMode then
    pcall(PassTrace.Tick, clock, applyDt, M.TraceInfo)
    logStart(reasons)
    pcall(logPace)
    updateStuck(applyDt)
    if hai then Strategy.Update(applyDt) end
  elseif qualiPracticeStuckCheck(sim) then
    updateStuck(applyDt)
  end
end

return M

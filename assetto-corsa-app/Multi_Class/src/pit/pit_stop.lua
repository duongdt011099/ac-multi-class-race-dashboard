-- Pit stop animation. While a car is serviced in its box it is raised slowly on its air jacks. When
-- the service is over the player's car is turned slowly, still in the air, to PIT_EXIT_ANGLE_DEG
-- towards the driving lane, then dropped, and only then are the controls free. AI cars are lifted and
-- dropped too, but steer out by themselves.
--
-- Only the visible car is lifted (its scene node, and the camera when it sits on the car). The
-- physics car must be left completely alone until the service is over: lifting it for real, with
-- forces, made the game reset it to its setup and lock it in the box the moment the service ended.
-- Once the service is over the physics car is put at the exit angle in one step, and the visible car
-- then turns and comes down to where it already stands.
local C = require("src/constants")
local S = require("src/state")
local U = require("src/util")
local DriverChange = require("src/drivers/change")

local sFormat = string.format
local getCar = ac.getCar
local min, max, abs, rad = math.min, math.max, math.abs, math.rad

local M = {}

local approaches = {}     -- [car] = { trail, stopped }: how the car drove down the pit lane
local jobs = {}           -- [car] = running pit stop
local released = nil      -- the player's car was just let go: { time, nextLog }
local sceneHook = nil     -- render.onSceneReady subscription, held while a car is up

-- 0..1 with a soft start and end.
local function ease(t)
  t = max(0.0, min(1.0, t))
  return t * t * (3.0 - 2.0 * t)
end

local function flat(v)
  local len = math.sqrt(v.x * v.x + v.z * v.z)
  if len < 1e-3 then return nil end
  return vec3(v.x / len, 0, v.z / len)
end

local function dot(a, b) return a.x * b.x + a.z * b.z end

-- The human drives this car (the autopilot does not).
local function isHuman(i) return i == 0 and not S.playerAutopilotOn end

local function flagOn(car, key)
  local v = U.SafeGet(car, key)
  return v == true or (type(v) == "string" and v ~= "" and v ~= "false")
end

local function beingServiced(car)
  return flagOn(car, "isChangingTyres") or flagOn(car, "isRefueling") or flagOn(car, "isRepairing")
end

-- Which side of the box the driving lane is on, as a sign along `side`. The car came from that lane,
-- so the way it drove in tells; a straight drive in falls back to the side the race track is on.
local function laneSide(car, trail, look, side)
  local sum, n = 0.0, 0
  for _, p in ipairs(trail) do
    local rel = vec3(p.x - car.position.x, 0, p.z - car.position.z)
    local behind = -dot(rel, look)
    if behind > 8.0 and behind < 30.0 then sum, n = sum + dot(rel, side), n + 1 end
  end
  if n > 0 and abs(sum / n) > 0.8 then return sum > 0 and 1 or -1, "drive in" end
  local ok, track = pcall(ac.trackProgressToWorldCoordinate, car.splinePosition)
  if ok and track then
    local lateral = dot(vec3(track.x - car.position.x, 0, track.z - car.position.z), side)
    if abs(lateral) > 1.0 then return lateral > 0 and 1 or -1, "track side" end
  end
  return nil
end

-- Exit turn: the yaw to reach the exit angle, and the point to turn around. That is the rear corner
-- away from the lane, so no part of the car swings into the garage or the wall behind it.
local function planExit(car, trail)
  local look, side = flat(car.look), flat(car.side)
  if not look or not side then return nil end
  -- Measure the angle from the box, not from a car that was parked crooked.
  local axis = look
  local ok, boxLook = pcall(function() return flat(car.pitTransform.look) end)
  if ok and boxLook then
    local d = dot(boxLook, look)
    if abs(d) > 0.8 then axis = d > 0 and boxLook or vec3(-boxLook.x, 0, -boxLook.z) end
  end
  local sign, source = laneSide(car, trail, look, side)
  if not sign then return nil end

  -- `side` seen from the heading is either +90 or -90 degrees in the atan2(x, z) convention.
  local hand = (look.z * side.x - look.x * side.z) > 0 and 1 or -1
  local want = math.atan2(axis.x, axis.z) + sign * hand * rad(C.PIT_EXIT_ANGLE_DEG)
  local yaw = want - math.atan2(look.x, look.z)
  yaw = math.atan2(math.sin(yaw), math.cos(yaw))

  local size = U.SafeGet(car, "aabbSize")
  local halfLen = size and size.z > 2.0 and size.z * 0.5 or 2.3
  local halfWid = size and size.x > 1.0 and size.x * 0.5 or 0.95
  local p = car.position
  local pivot = vec3(p.x - look.x * halfLen - side.x * sign * halfWid, p.y,
      p.z - look.z * halfLen - side.z * sign * halfWid)
  return { yaw = yaw, pivot = pivot, source = source }
end

-- Turns x, z by yaw in the atan2(x, z) convention.
local function turned(x, z, yaw)
  local s, c = math.sin(yaw), math.cos(yaw)
  return x * c + z * s, z * c - x * s
end

-- Writes `from`, turned around the vertical through `pivot` and raised by `lift`, into `to`.
local function moveMatrix(to, from, pivot, yaw, lift)
  for _, row in ipairs({ "row1", "row2", "row3" }) do
    local r, t = from[row], to[row]
    local x, z = turned(r.x, r.z, yaw)
    t.x, t.y, t.z = x, r.y, z
  end
  local p, t = from.row4, to.row4
  local x, z = turned(p.x - pivot.x, p.z - pivot.z, yaw)
  t.x, t.y, t.z = pivot.x + x, p.y + lift, pivot.z + z
end

local function sameMatrix(a, b)
  for _, row in ipairs({ "row1", "row3", "row4" }) do
    local p, q = a[row], b[row]
    if abs(p.x - q.x) > 1e-5 or abs(p.y - q.y) > 1e-5 or abs(p.z - q.z) > 1e-5 then return false end
  end
  return true
end

-- Moves one node. The game may or may not write it again every frame: when the matrix is no longer
-- what was written here, it is the game's new one and becomes the base.
local function moveNode(node, job)
  local raw = node.raw
  if not node.written then
    node.base, node.written = raw:clone(), raw:clone()
  elseif not sameMatrix(raw, node.written) then
    node.base:set(raw)
  end
  moveMatrix(raw, node.base, job.pivot, job.showYaw, job.lift)
  node.written:set(raw)
end

local function restoreCar(job)
  for _, node in ipairs(job.nodes) do
    if node.written and sameMatrix(node.raw, node.written) then node.raw:set(node.base) end
  end
  job.nodes = {}
end

local function showCar(job)
  for _, node in ipairs(job.nodes) do moveNode(node, job) end
end

-- The car's root node normally stands at the origin and carries the body and the wheels. Moving it is
-- enough if the game passes that on to them; checked on the body once the car is a little way up.
-- If it does not, the body and the wheels are moved one by one.
local function bodyHeight(root, car)
  return root:findNodes("BODYTR"):getWorldTransformationRaw().row4.y - car.bodyTransform.position.y
end

local function checkShown(i, job, car)
  if job.checked or job.lift < 0.02 or job.showYaw ~= 0.0 then return end
  job.checked = true
  local ok, err = pcall(function()
    local up = bodyHeight(job.root, car) - job.restHeight
    local follows = up > job.lift * 0.5
    U.Log(sFormat("PIT: car %d raised %.3f m, body drawn %.3f m up%s", i, job.lift, up,
        follows and "" or "; moving body and wheels one by one"))
    local sim = ac.getSim()
    if job.human then
      U.Log(sFormat("PIT: camera mode=%s drivable=%s moved with the car=%s", tostring(sim.cameraMode),
          tostring(sim.driveableCameraMode), tostring(job.camera ~= nil)))
    end
    if follows then return end
    restoreCar(job)
    local parts = job.root:getChildren()
    for k = 1, #parts do
      local raw = parts:at(k):getTransformationRaw()
      if raw then job.nodes[#job.nodes + 1] = { raw = raw } end
    end
  end)
  if not ok then U.Log("PIT: cannot check the visible car: " .. tostring(err)) end
end

-- True while the camera is attached to the player's car and has to move with it.
local function cameraOnCar(sim)
  local mode = sim.cameraMode
  return max(sim.focusedCar or 0, 0) == 0 and (mode == ac.CameraMode.Cockpit or mode == ac.CameraMode.Car
      or mode == ac.CameraMode.Drivable or mode == ac.CameraMode.OnBoardFree)
end

local function dropCamera(job)
  if job.camera then pcall(function() job.camera:dispose() end) end
  job.camera = nil
end

local function moveCamera(job, sim)
  if not cameraOnCar(sim) then dropCamera(job) return end
  if not job.camera then
    if job.cameraRefused then return end
    local camera, why = ac.grabCamera("Pit stop")
    if not camera then
      job.cameraRefused = true
      U.Log("PIT: camera not available: " .. tostring(why))
      return
    end
    job.camera = camera
    -- A full share would switch the game to its free camera, which also blocks driving.
    pcall(function() camera.cameraRestoreThreshold = 1.0 end)
    camera.ownShare = 0.999
  end
  -- A camera sitting in or on the car goes up with it. One looking at the car from outside stays
  -- down, or the lift could not be seen; it only takes part in the turn.
  local outside = sim.cameraMode == ac.CameraMode.OnBoardFree or (sim.cameraMode == ac.CameraMode.Drivable
      and (sim.driveableCameraMode == ac.DrivableCamera.Chase or sim.driveableCameraMode == ac.DrivableCamera.Chase2))
  moveMatrix(job.camera.transform, job.camera.transformOriginal, job.pivot, job.showYaw, outside and 0.0 or job.lift)
end

local function show(job, sim)
  local ok, err = pcall(showCar, job)
  if ok and job.human and sim.isVRMode ~= true then ok, err = pcall(moveCamera, job, sim) end
  if not ok and not job.viewError then
    job.viewError = true
    U.Log("PIT: cannot move the visible car: " .. tostring(err))
  end
end

local function hookScene()
  if sceneHook or type(render) ~= "table" or type(render.onSceneReady) ~= "function" then return end
  local ok, hook = pcall(render.onSceneReady, function()
    for _, job in pairs(jobs) do pcall(showCar, job) end
  end)
  sceneHook = ok and hook or nil
end

local function unhookScene()
  if sceneHook then pcall(sceneHook) end
  sceneHook = nil
end

local function finish(i, job, why)
  restoreCar(job)
  dropCamera(job)
  jobs[i], approaches[i] = nil, nil
  if not next(jobs) then unhookScene() end
  U.Log(sFormat("PIT: car %d %s (%.1f s)", i, why, job.total))
end

local function begin(i, car, trail)
  local root = nil
  local okNode, raw = pcall(function()
    root = ac.findNodes("carRoot:" .. i)
    return root:getTransformationRaw()
  end)
  if not okNode or not raw then
    U.Log(sFormat("PIT: car %d has no visible node; no jacks", i))
    return
  end
  local p = car.position
  jobs[i] = { phase = "service", time = 0.0, total = 0.0, idle = 0.0, moving = 0.0, lift = 0.0, showYaw = 0.0,
    root = root, nodes = { { raw = raw } }, pivot = vec3(p.x, p.y, p.z), human = isHuman(i), trail = trail, fuel = car.fuel or 0, fuelPeak = car.fuel or 0, fuelLost = 0.0, nextLog = 0.0 }
  local okRest, rest = pcall(bodyHeight, root, car)
  jobs[i].restHeight = okRest and rest or 0.0
  hookScene()
  U.Log(sFormat("PIT: car %d is being serviced; going up", i))
end

local function setPhase(job, phase)
  job.phase, job.time = phase, 0.0
end

-- Watches a car in the pit lane and starts once the game services it. Only a car that drove in counts.
local function watch(i, car, dt)
  if car.isInPitlane ~= true and car.isInPit ~= true then approaches[i] = nil return end
  local a = approaches[i]
  local speed = car.speedKmh or 0
  if speed > 15.0 and car.isInPit ~= true then
    if not a then a = { trail = {} } approaches[i] = a end
    local last = a.trail[#a.trail]
    if not last or last:distance(car.position) > 1.0 then
      a.trail[#a.trail + 1] = vec3(car.position.x, car.position.y, car.position.z)
      if #a.trail > 60 then table.remove(a.trail, 1) end
    end
  end
  if not a then return end
  if a.trail[#a.trail]:distance(car.position) > 60.0 then approaches[i] = nil return end   -- teleported
  if speed < 1.0 and beingServiced(car) then
    approaches[i] = nil
    begin(i, car, a.trail)
  end
end

-- What the service left the car with. Placing a car makes the game put it back to its setup (seen: a
-- full tank back to the setup's 40 L), so this is given back afterwards.
local function carState(car)
  local state = { fuel = car.fuel or 0, compound = U.SafeNumber(car, "compoundIndex"),
    engine = U.SafeNumber(car, "engineLifeLeft"), km = {}, damage = {} }
  pcall(function()
    for w = 0, 3 do state.km[w] = car.wheels[w].tyreVirtualKM end
    for z = 0, 3 do state.damage[z] = car.damage[z] end
  end)
  return state
end

local function giveBack(i, job, car)
  local kept, done = job.kept, {}
  local function set(what, fn, ...)
    local ok, err = pcall(fn, ...)
    done[#done + 1] = ok and what or (what .. " FAILED: " .. tostring(err))
  end
  if abs((car.fuel or 0) - kept.fuel) > 0.3 then
    set(sFormat("fuel %.1f -> %.1f L", car.fuel or 0, kept.fuel), physics.setCarFuel, i, kept.fuel)
  end
  if kept.compound and car.compoundIndex ~= kept.compound then
    set("tyre compound " .. kept.compound, physics.setTyresCompound, i, ac.Wheel.All, kept.compound)
  end
  for w = 0, 3 do
    local km = U.SafeNumber(car.wheels[w], "tyreVirtualKM")
    if km and kept.km[w] and abs(km - kept.km[w]) > 0.05 then
      set(sFormat("tyre %d wear %.1f -> %.1f km", w, km, kept.km[w]), physics.setTyresVirtualKM, i, w, kept.km[w])
    end
  end
  if kept.engine and (car.engineLifeLeft or 0) > kept.engine + 1.0 then
    set("engine wear", physics.setCarEngineLife, i, kept.engine)
  end
  local d = kept.damage
  if d[3] then
    for z = 0, 3 do
      if (car.damage[z] or 0) < d[z] - 1.0 then
        set("body damage", physics.setCarBodyDamage, i, vec4(d[0], d[1], d[2], d[3]))
        break
      end
    end
  end
  if #done > 0 then U.Log(sFormat("PIT: car %d given back: %s", i, table.concat(done, ", "))) end
end

-- Asks for the physics car to be put at the exit angle, in one step. It shows up a frame or so later
-- (phase "place"); from then on showYaw takes the turn back for the visible car and runs out to zero.
local function placeAtExit(i, job, car)
  job.kept = carState(car)
  local exit = planExit(car, job.trail)
  if not exit then return false end
  local p, look = car.position, flat(car.look)
  local x, z = turned(p.x - exit.pivot.x, p.z - exit.pivot.z, exit.yaw)
  local dx, dz = turned(look.x, look.z, exit.yaw)
  -- setCarPosition's direction points out of the back of the car.
  local ok, err = pcall(physics.setCarPosition, i, vec3(exit.pivot.x + x, p.y, exit.pivot.z + z), vec3(-dx, 0, -dz))
  if not ok then
    U.Log("PIT: setCarPosition failed: " .. tostring(err))
    return false
  end
  job.exit, job.heading = exit, math.atan2(look.x, look.z)
  U.Log(sFormat("PIT: car %d service over; turning %.0f deg towards the pit lane (%s)", i, math.deg(exit.yaw), exit.source))
  return true
end

local function logStatus(i, job, car)
  local status = sFormat("tyres=%s fuel=%s repair=%s inPit=%s gear=%s", tostring(flagOn(car, "isChangingTyres")),
      tostring(flagOn(car, "isRefueling")), tostring(flagOn(car, "isRepairing")), tostring(car.isInPit),
      tostring(car.gear))
  if status == job.status and job.total < job.nextLog then return end
  job.status, job.nextLog = status, job.total + 2.0
  U.Log(sFormat("PIT: car %d %.1f s %s: %s brake=%.2f, %.1f L", i, job.total, job.phase, status, car.brake or 0, car.fuel or 0))
end

local function updateJob(i, job, car, dt, sim)
  job.total, job.time = job.total + dt, job.time + dt
  logStatus(i, job, car)

  local waiting = false
  if job.phase == "service" then
    job.lift = min(C.PIT_JACK_LIFT, job.lift + C.PIT_JACK_SPEED * ease(job.time / 0.6) * dt)
    local fuel = car.fuel or 0
    local working = beingServiced(car) or fuel > job.fuel + 1e-4
    job.idle = working and 0.0 or job.idle + dt
    -- The speed jumps for a moment while the game settles the car in its box: driving off only
    -- counts once the service is over, and when it lasts.
    job.moving = (not working and (car.speedKmh or 0) > 3.0) and job.moving + dt or 0.0
    -- As the service ends the game shows the old fuel level for a moment before the new one. Only a
    -- level that stays down means the car was put back to its setup, and then it is not to be moved.
    job.fuelPeak = max(job.fuelPeak, fuel)
    job.fuelLost = fuel < job.fuelPeak - 1.0 and job.fuelLost + dt or 0.0
    -- The game holds the brakes during the service; letting go of them means it is finished.
    local over = job.fuelLost == 0.0
        and (job.idle > C.PIT_SERVICE_GAP or (job.idle > 0.2 and (car.brake or 0) < 0.9))
    if job.fuelLost > 2.0 then
      U.Log(sFormat("PIT: car %d was reset by the game (%.1f -> %.1f L); no turn", i, job.fuelPeak, fuel))
      setPhase(job, "drop")
    elseif job.moving > 0.3 then
      U.Log(sFormat("PIT: car %d is already driving off (%.0f km/h); no turn", i, car.speedKmh or 0))
      setPhase(job, "drop")
    elseif over and DriverChange.Busy(i) then
      waiting = true   -- stays on the jacks until the next driver is in
    elseif over then
      if job.human and not S.playerRetired and placeAtExit(i, job, car) then
        setPhase(job, "place")
      else
        setPhase(job, "drop")
      end
    end
    job.fuel = fuel
    job.from = job.lift
  elseif job.phase == "place" then
    local yaw = math.atan2(car.look.x, car.look.z) - job.heading
    yaw = math.atan2(math.sin(yaw), math.cos(yaw))
    if abs(yaw - job.exit.yaw) < rad(10.0) then
      job.pivot, job.yaw, job.showYaw = job.exit.pivot, yaw, -yaw
      setPhase(job, "turn")
    elseif job.time > 0.5 then
      U.Log(sFormat("PIT: car %d was not placed at the exit angle (%.0f of %.0f deg); no turn", i,
          math.deg(yaw), math.deg(job.exit.yaw)))
      setPhase(job, "drop")
    end
  elseif job.phase == "turn" then
    -- A very short service: finish going up first.
    if job.lift < C.PIT_JACK_LIFT then
      job.lift = min(C.PIT_JACK_LIFT, job.lift + C.PIT_JACK_SPEED * dt)
      job.time = 0.0
    end
    job.from = job.lift
    job.showYaw = -job.yaw * (1.0 - ease(job.time / C.PIT_TURN_SECONDS))
    if job.time >= C.PIT_TURN_SECONDS + 0.1 then setPhase(job, "drop") end
  else
    -- Off the jacks: a free fall.
    job.lift = max(0.0, job.from - 0.5 * 9.81 * job.time * job.time)
  end

  if job.phase == "drop" and job.time > 0.0 and job.lift <= 0.0 then
    finish(i, job, "down and released")
    if job.human then released = { time = 0.0, nextLog = 0.0 } end
    return
  end
  -- Locked only once the car stands outside its box, and it runs out by itself.
  if job.exit or (waiting and job.human) then pcall(physics.lockUserControlsFor, 0.1) end
  if job.phase == "turn" and job.total >= (job.nextGiveBack or 0.0) then
    job.nextGiveBack = job.total + 0.5
    local ok, err = pcall(giveBack, i, job, car)
    if not ok then U.Log("PIT: could not give the service back: " .. tostring(err)) end
  end
  show(job, sim)
  checkShown(i, job, car)
end

-- The first seconds after the player's car is let go, for the debug log: should it not drive off,
-- this shows what holds it (locked pedals, gear, another service, broken suspension).
local function logAfterRelease(dt)
  local car = getCar(0)
  released.time = released.time + dt
  if not car or released.time > 12.0 or (car.speedKmh or 0) > 40.0 then released = nil return end
  if released.time < released.nextLog then return end
  released.nextLog = released.nextLog + 1.0
  local damage, load = 0.0, 0.0
  pcall(function()
    for w = 0, 3 do
      damage = max(damage, car.wheels[w].suspensionDamage or 0)
      load = load + car.wheels[w].load
    end
  end)
  U.Log(sFormat("PIT: player +%.0f s: %.1f km/h inPit=%s service=%s fuel=%.1f wheelLoad=%.0f N suspDamage=%.2f | %s",
      released.time, car.speedKmh or 0, tostring(car.isInPit), tostring(beingServiced(car)), car.fuel or 0, load, damage,
      U.CarDiag(car)))
end

function M.Reset()
  for i, job in pairs(jobs) do
    restoreCar(job)
    dropCamera(job)
    jobs[i] = nil
  end
  unhookScene()
  approaches, released = {}, nil
end

function M.Update(sim, dt)
  if not C.PIT_JACK_ENABLED then return end
  if sim.isSessionStarted ~= true or sim.isInMainMenu == true
      or S.rollingStartState == "staged" or S.rollingStartState == "rolling" then
    if next(jobs) then M.Reset() end
    approaches = {}
    return
  end
  if released then logAfterRelease(dt) end
  for i = 0, S.driverCount - 1 do
    local car = getCar(i)
    if car and i ~= S.safetyCarIndex then
      if jobs[i] then
        updateJob(i, jobs[i], car, dt, sim)
      elseif not (i == 0 and S.playerRetired) then
        watch(i, car, dt)
      end
    end
  end
end

return M

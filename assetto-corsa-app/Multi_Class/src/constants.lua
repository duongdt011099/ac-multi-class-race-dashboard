-- Immutable tuning values and enums. Nothing in here changes at runtime.
local C = {}

C.DEBUG_ENABLED = true

-- Pass trace (ai/pass_trace.lua): while a faster-class car is within PASS_TRACE_RANGE_M behind a
-- slower-class car (or up to PASS_TRACE_PAST_M past it), one CSV row per pair every
-- PASS_TRACE_EVERY_S goes to pass_trace.csv next to debug.log: both cars' positions, the track
-- edges, what the AI layer asked for and what it set. Rewritten on every game start; capped in size.
C.PASS_TRACE_ENABLED   = true
C.PASS_TRACE_EVERY_S   = 0.2
C.PASS_TRACE_RANGE_M   = 200
C.PASS_TRACE_PAST_M    = 30
C.PASS_TRACE_MAX_BYTES = 60 * 1024 * 1024

-- ui.MediaPlayer:setVolume only accepts 0..1 (values above 1 are not amplification), so 1.0 is the loudest.
C.AUDIO_VOLUME = 1.0

-- Timed race mode (see timed_race.lua). The dashboard enforces the same limits.
C.TIMED_RACE_MIN_MINUTES = 5
C.TIMED_RACE_MAX_MINUTES = 24 * 60
-- After the leader takes the flag the remaining cars get this long to finish; a stuck car must not
-- hold the result back forever.
C.TIMED_RACE_FINISH_TIMEOUT_SECONDS = 600
-- A car that has taken the flag is teleported to the pits after this delay.
C.TIMED_RACE_PIT_DELAY_SECONDS = 5.0
-- After a race result is saved the game closes this many seconds later (when the option is on).
C.AUTO_EXIT_DELAY_SECONDS = 5.0

C.RACE_POS_STABLE_FRAMES = 2
C.EXPORT_RETRY_SECONDS   = 2

-- Rolling starts are automatic in race sessions. Dashboard-launched races with a usable
-- fast_lane.ai receive one extra AC lap; the Lua result writer removes that formation segment.
--
-- The procedure mirrors the proven rapidough1s rolling-start app: the field is held on the grid,
-- released in two-car rows on a timer, runs single file up to the formation point and then stacks
-- into two columns for the start. The only addition is a per-class time gap so the classes stay
-- separated. Speeds are the reference defaults.
C.ROLLING_START_FORMATION_SPEED_KMH = 100
C.ROLLING_START_SPEED_KMH           = 80
-- Percentage of track progress where a car that has already crossed the line stacks into two
-- columns (double file) for the rolling start.
C.ROLLING_START_FORMATION_POINT     = 0.67
-- On long tracks (e.g. Le Mans, 13 km) 67% would leave the double file running for kilometres, so
-- above this length the double file runs a fixed distance before the line instead.
C.ROLLING_START_LONG_TRACK_METERS   = 7000
C.ROLLING_START_LONG_TRACK_DOUBLE_FILE_METERS = 2000
-- Hairpin avoidance (rolling/track_shape.lua): when the AI line turns HAIRPIN_DEG or more within
-- HAIRPIN_WINDOW_M between the double-file point and the line (Long Beach's last hairpin: ~157 deg;
-- Imola, Barcelona and COTA stay below 100), the double file starts HAIRPIN_EXIT_M after that corner,
-- provided MIN_DOUBLE_FILE_M of double file is still left. The line is sampled every STEP_M.
C.ROLLING_START_HAIRPIN_AVOID_ENABLED = true
C.ROLLING_START_HAIRPIN_DEG          = 120
C.ROLLING_START_HAIRPIN_WINDOW_M     = 60
C.ROLLING_START_HAIRPIN_EXIT_M       = 20
C.ROLLING_START_MIN_DOUBLE_FILE_M    = 200
C.ROLLING_START_SHAPE_STEP_M         = 5
C.AUTOPILOT_OFF_WARNING_SECONDS     = 10.0
C.AUTOPILOT_HANDOVER_METERS         = 300.0   -- autopilot hands the car back this far before the start line
C.AUTOPILOT_LATE_HANDOVER_METERS    = 100.0   -- ...or later, up to this far before the line, while the car is not yet in its double-file slot
-- How long the blinking "You have control" banner stays up after the autopilot hands the car back, and
-- how long each of its two blink images shows.
C.CONTROL_BANNER_SECONDS            = 6.0
C.CONTROL_BANNER_BLINK_SECONDS      = 0.4
-- A car is considered to have rolled over the start line once its spline position drops below this.
C.ROLLING_START_ROLLED_OVER_SPLINE  = 0.3
-- Lateral distance of each column from the racing line, in metres. CSP keeps the AI on a lane with
-- the metre-based setAISplineAbsoluteOffset; single file is offset 0.
C.ROLLING_START_LANE_METERS         = 3.0
C.ROLLING_START_LANE_RAMP_MPS       = 1.5
-- Centred double file (rolling/centre.lua): the two columns sit either side of the track centre
-- (from the AI spline's side data) rather than either side of the racing line. The centre is
-- averaged over SAMPLES points up to LOOKAHEAD_M ahead; the shift from the racing line is capped at
-- MAX_SHIFT_M; on a narrow track each column is pulled in to keep EDGE_MARGIN_M (car centre to edge)
-- but never closer than MIN_LANE_M to the centre. CALIBRATION_VOTES frames of a side-by-side pair
-- learn which way a positive offset moves a car before centring switches on.
C.ROLLING_START_CENTRE_ENABLED          = true
C.ROLLING_START_CENTRE_SAMPLES          = 4
C.ROLLING_START_CENTRE_LOOKAHEAD_M      = 30.0
C.ROLLING_START_CENTRE_MAX_SHIFT_M      = 6.0
C.ROLLING_START_CENTRE_EDGE_MARGIN_M    = 2.0
C.ROLLING_START_CENTRE_MIN_LANE_M       = 1.8
C.ROLLING_START_CENTRE_CALIBRATION_VOTES = 30
-- Tyre-warming weave in single file: every cycle the car drives straight for STRAIGHT_SECONDS, then
-- swings gently left/right for WEAVE_SECONDS (AMPLITUDE_M each way, one swing per PERIOD_SECONDS).
C.ROLLING_START_WEAVE_STRAIGHT_SECONDS = 10.0
C.ROLLING_START_WEAVE_SECONDS          = 5.0
C.ROLLING_START_WEAVE_AMPLITUDE_M      = 1.6
C.ROLLING_START_WEAVE_PERIOD_SECONDS   = 3.5    -- was 2.4: over 1 g sideways, on cold tyres
-- Single-file cars may move sideways this many times faster than the normal lane ramp, so the
-- weave keeps its shape instead of being flattened by the rate limit.
C.ROLLING_START_WEAVE_LANE_RATE_SCALE  = 2.0
C.ROLLING_START_WEAVE_SLOPE            = 0.10   -- sideways speed at most this share of the car's own (~6 deg)
-- After a class goes green its lane offset eases back to the racing line at this rate, and its
-- caution level ramps from GREEN_CAUTION_FLOOR to 1 over GREEN_WINDOW_SECONDS (reference green-flag
-- transition). The floor was 0: at caution 0 the AI hardly brakes for the car ahead, and the pack
-- piled into the first corner.
C.ROLLING_START_GREEN_OFFSET_RAMP_MPS = 0.5
C.ROLLING_START_GREEN_WINDOW_SECONDS  = 10.0
C.ROLLING_START_GREEN_CAUTION_FLOOR   = 0.5
-- Minimum lap-fraction a class leader must have covered since leaving the grid before its next
-- start-line crossing counts as the race start. This keeps the green flag track-agnostic: tracks
-- whose grid sits before the line (first crossing immediate, green after a full lap) and tracks
-- whose grid sits after the line (first crossing is already ~a lap in, green right there) both go
-- green after a single formation lap.
C.ROLLING_START_GREEN_MIN_TRAVEL_LAP  = 0.5
-- The autopilot hands the car back once it is within this many metres of its own double-file slot
-- (ROW_M per row behind the class leader).
C.ROLLING_START_GREEN_MAX_SLOT_EXCESS_M = 20.0
-- A human driver further than this ahead of every other car of the class has driven off: that car
-- does not give its class green; the next car over the line does.
C.ROLLING_START_GREEN_RUNAWAY_GAP_M = 40.0
-- The front row waits for the rest of its class: while any class car is further behind than its
-- double-file slot (a single-file car counts in full), the front row slows from full speed (excess
-- WAIT_START_GAP_M or less) down to WAIT_MIN_SPEED_KMH (excess WAIT_FULL_GAP_M or more) so the tail
-- can close up. On short double-file zones (Long Beach: ~300 m after the hairpin) the class leaves
-- the corner 100 m+ long, so the wait has to bite hard: there it goes down to WAIT_HAIRPIN_SPEED_KMH.
-- Cars further back than WAIT_MAX_RANGE_M are ignored. MIN_SPEED was 25 everywhere: the whole class
-- concertinaed behind a crawling front row.
C.ROLLING_START_WAIT_START_GAP_M      = 10.0
C.ROLLING_START_WAIT_FULL_GAP_M       = 60.0
C.ROLLING_START_WAIT_MAX_RANGE_M      = 1200.0
C.ROLLING_START_WAIT_MIN_SPEED_KMH    = 45.0
C.ROLLING_START_WAIT_HAIRPIN_SPEED_KMH = 25.0
-- The front row lifts off completely while it is more than this above its wait speed.
C.ROLLING_START_WAIT_LIFT_MARGIN_KMH = 8.0
-- Only the front-row car that is ahead waits. The one trailing it closes up first, at the other's
-- speed plus PARTNER_GAIN_KMH per metre of gap, at most PARTNER_MAX_KMH more. Not steeper than this: its
-- whole lane follows it, and AI cars only shed ~1-1.5 m/s^2 when their top speed drops (at 0.4 / 12 it
-- took ~20 s to draw level). A partner further
-- ahead than PARTNER_RANGE_M is not chased (a human driver: GREEN_RUNAWAY_GAP_M).
C.ROLLING_START_PARTNER_MAX_KMH     = 16.0
C.ROLLING_START_PARTNER_GAIN_KMH    = 1.0
C.ROLLING_START_PARTNER_RANGE_M     = 150.0
-- Catch-up multiplier used by the phase-two spacing (reference GetLinearMultiplier default).
C.ROLLING_START_CATCHUP_LIMIT       = 1.5
-- Single-file run-up catch-up. Cars released later begin further back; the rear of the pack may
-- run up to PHASE1_CATCHUP times the formation speed to close on the car ahead before the
-- double-file zone, so the class is not still strung out when it stacks into columns. The boost
-- starts only beyond MIN_GAP metres and eases back to 1.0 by FULL_GAP, keeping it gentle enough
-- that a follower never overshoots into hard braking.
C.ROLLING_START_PHASE1_CATCHUP      = 1.3
C.ROLLING_START_PHASE1_MIN_GAP      = 25.0
-- Single-file leaders wait for the car behind: once the nearest moving car behind is further than
-- BEHIND_START_GAP metres the car slows, down to BEHIND_MIN_SPEED at BEHIND_FULL_GAP metres.
C.ROLLING_START_PHASE1_BEHIND_START_GAP = 40.0
C.ROLLING_START_PHASE1_BEHIND_FULL_GAP  = 150.0
C.ROLLING_START_PHASE1_BEHIND_MIN_SPEED = 35.0
C.ROLLING_START_PHASE1_FULL_GAP     = 140.0
-- Compaction before the double-file point: over the last COMPACT_PER_CAR_M per class car (clamped
-- to MIN_M..MAX_M) before the class front reaches the point, the single-file values above blend
-- into these, so a big class (10-20 cars) arrives closed up instead of strung out over 500 m:
-- follow gap MIN_GAP -> COMPACT_GAP_M, catch-up reaching COMPACT_CATCHUP by COMPACT_FULL_GAP_M,
-- and a car waits for the car behind from COMPACT_BEHIND_START_GAP (down to BEHIND_MIN_SPEED by
-- COMPACT_BEHIND_FULL_GAP).
C.ROLLING_START_COMPACT_ENABLED          = true
C.ROLLING_START_COMPACT_PER_CAR_M        = 60.0
C.ROLLING_START_COMPACT_MIN_M            = 400.0
C.ROLLING_START_COMPACT_MAX_M            = 1200.0
C.ROLLING_START_COMPACT_GAP_M            = 14.0
C.ROLLING_START_COMPACT_FULL_GAP_M       = 70.0
C.ROLLING_START_COMPACT_CATCHUP          = 1.5
C.ROLLING_START_COMPACT_BEHIND_START_GAP = 25.0
C.ROLLING_START_COMPACT_BEHIND_FULL_GAP  = 100.0
-- The class forms up together: when its first car reaches the double-file point, every class car up to
-- FORM_TOGETHER_M behind the point takes its lane too, so all rows close up at the same time. Each car
-- used to switch only at the point itself, queueing in single file behind the slowing front row (~20 s
-- for 18 GT3s at Imola). A hairpin inside that stretch is still taken in single file.
C.ROLLING_START_FORM_TOGETHER_M          = 350.0
-- Double file: rows are about ROW_M apart (the column spacing in rolling/spacing.lua). A car more
-- than 22 m behind the car two rows ahead runs up to DF_FAR_CATCHUP times the double-file speed,
-- reached at DF_FAR_CATCHUP_FULL_M behind, so a strung-out rear reaches its slot before the line.
-- ROW_M is the settled row spacing the slot checks expect (front row waiting for stragglers, the
-- autopilot handover). It was 8 m, but the proximity guard holds same-lane cars ~10 m apart and a
-- settled double file measures ~11.5-12 m per row, so a 16-car class always looked 25 m short and
-- the front row crawled at ~56 km/h instead of the 70 km/h rolling speed.
C.ROLLING_START_ROW_M                    = 12.0
C.ROLLING_START_DF_FAR_CATCHUP           = 1.7
C.ROLLING_START_DF_FAR_CATCHUP_FULL_M    = 120.0
-- Inside PHASE1_MIN_GAP the follower runs below the car ahead's speed, by GAP_GAIN km/h for every
-- metre it is short of the gap (capped at YIELD_KMH once alongside or past). Aiming at the ahead
-- car's speed or above let a slightly faster car creep alongside and pass, so the class reached
-- the double-file zone out of grid order. YIELD_FLOOR keeps a car that slipped past a slow/stalled
-- car rolling while it drops back.
C.ROLLING_START_PHASE1_GAP_GAIN_KMH = 2.0
C.ROLLING_START_PHASE1_YIELD_KMH    = 25.0
C.ROLLING_START_PHASE1_YIELD_FLOOR_KMH = 50.0
-- The floor only applies while the car that was passed is slower than this (stalled/crawling);
-- a car merely slowing for a corner gets its place handed back.
C.ROLLING_START_PHASE1_YIELD_FLOOR_CRAWL_KMH = 15.0
-- Single-file braking-distance cap: within BRAKE_RANGE_M a follower is capped to what braking at
-- BRAKE_DECEL (m/s^2) can shed before the follow gap, so it matches a car ahead braking for a corner.
C.ROLLING_START_PHASE1_BRAKE_RANGE_M = 120.0
C.ROLLING_START_PHASE1_BRAKE_DECEL   = 3.0
-- Double-file lane guard: whatever is physically ahead in a car's own lane caps its speed once the
-- centre-to-centre gap drops below GUARD_GAP, matching that car's speed at HOLD_GAP (about a car
-- length plus margin) and slowing GAIN km/h per metre closer, so a car never drives into the back
-- of another one even if the field arrives at the formation point out of order.
-- It was 8 m / 5.5 m (under a metre bumper to bumper): a column closing up after the double-file
-- point (Monza: GT3 pairing up through Ascari, the tail catching up on the back straight) only
-- reacted inside 8 m and ran into itself. Now it matches the proximity guard's 10 m following gap.
-- AI caution in double file (CSP: the distance the AI keeps from the car in front on its own). It was
-- 0.7, which keeps a bigger gap than the ~9-12 m rows the guards hold: every car braked on its own
-- with throttle and top speed still open, the one behind braked harder, and the column concertinaed
-- down the lane until the tail stopped, swerved out (the "peeking") and touched (Monza, every class,
-- where it finished closing up after Ascari). At 0 the AI keeps no gap of its own: the speed guards
-- (lane guard, proximity guard) do all the spacing.
C.ROLLING_START_DF_CAUTION          = 0.0
-- ... except in an emergency (rolling/formation.lua EmergencyCaution): inside CAUTION_GAP_M (centre to
-- centre) of the car in front, or closing on it with under CAUTION_TTC_S to contact, caution is
-- CAUTION_CLOSE so the AI brakes hard itself (at 0 it punted the car ahead: Monza GT3, autopilot car).
C.ROLLING_START_DF_CAUTION_CLOSE    = 1.0
C.ROLLING_START_DF_CAUTION_GAP_M    = 8.0
C.ROLLING_START_DF_CAUTION_TTC_S    = 2.5
-- The front row's wait target comes down at most this fast (km/h per second, ~2.2 m/s^2).
C.ROLLING_START_DF_FRONT_EASE_KMHS  = 8.0
C.ROLLING_START_LANE_GUARD_GAP      = 14.0
C.ROLLING_START_LANE_GUARD_HOLD_GAP = 9.0
C.ROLLING_START_LANE_GUARD_GAIN_KMH = 4.0
-- Beyond GUARD_GAP the lane guard also caps the speed to what braking at BRAKE_DECEL (m/s^2) can
-- shed before HOLD_GAP, out to BRAKE_RANGE_M. The far catch-up runs a strung-out car at up to 1.7x
-- the double-file speed on distance alone, so when the car ahead braked (front row waiting, the
-- autopilot car lifting) a follower closing at 60 km/h only reacted 8 m out and rear-ended it.
-- DECEL was 3.0, but an AI whose top speed drops only lifts (~1-1.5 m/s^2 in the logs), so the cap
-- came too late: a tail car arriving at ~100 km/h on a column doing 40 needs ~220 m at that rate.
C.ROLLING_START_LANE_GUARD_BRAKE_RANGE_M = 250.0
C.ROLLING_START_LANE_GUARD_BRAKE_DECEL   = 1.5
-- Slot approach: a car runs at most the speed of the front car of its lane plus what it can shed at
-- CLOSE_DECEL (m/s^2) before its own slot, SLOT_ROW_M per row behind that car. Following only the car
-- directly ahead, every row reacted later and harder than the one before it, and the tail ran into the
-- column; measured from the lane's front car all rows slow down together. A front car slower than
-- SLOT_MIN_KMH (stopped) counts as SLOT_MIN_KMH; the lane guard handles that.
C.ROLLING_START_SLOT_ROW_M               = 10.0
C.ROLLING_START_SLOT_CLOSE_DECEL         = 0.5
C.ROLLING_START_SLOT_MIN_KMH             = 20.0
-- Class guard: every car also watches the previous class's cars. Inside CLASS_GUARD_GAP metres it
-- is capped to that car's speed plus (gap - CLASS_HOLD_GAP) * GAIN km/h, so a class arriving at 100
-- km/h never runs into the previous class's tail after that tail slows to the double-file speed,
-- and the gap between classes is kept at roughly CLASS_HOLD_GAP metres or more.
C.ROLLING_START_CLASS_GUARD_GAP     = 70.0
C.ROLLING_START_CLASS_HOLD_GAP      = 30.0
C.ROLLING_START_CLASS_GUARD_GAIN_KMH = 2.5
-- Within CLASS_GUARD_BRAKE_RANGE_M the car is also capped to the speed from which it can brake at
-- CLASS_GUARD_BRAKE_DECEL m/s2 to that car's speed by CLASS_HOLD_GAP (a hairpin ahead: it starts
-- slowing when the previous class's tail does, not when it is already on top of it).
C.ROLLING_START_CLASS_GUARD_BRAKE_RANGE_M = 250.0
C.ROLLING_START_CLASS_GUARD_BRAKE_DECEL   = 1.5
-- Class gap in double file (KeepClassGap in rolling/formation.lua): the front row of every class
-- after the first keeps DF_CLASS_GAP_M behind the last car of the class ahead until that class goes
-- green. Inside GAP + BAND it is capped to that car's speed plus GAIN km/h per metre of gap error
-- (never below MIN_KMH), so each class takes its own green with the same clear gap ahead of it.
C.ROLLING_START_DF_CLASS_GAP_M        = 70.0
C.ROLLING_START_DF_CLASS_GAP_BAND_M   = 20.0
C.ROLLING_START_DF_CLASS_GAP_GAIN_KMH = 1.0
C.ROLLING_START_DF_CLASS_GAP_MIN_KMH  = 30.0
-- Beyond GAP + BAND the front row closes up instead: its speed is raised up to DF_CLASS_GAP_CATCHUP
-- times, reached CATCHUP_FULL_M past GAP + BAND. (The single-file run-up already closes the class
-- leader up to GAP behind the class ahead; this only catches what is left.)
C.ROLLING_START_DF_CLASS_GAP_CATCHUP        = 1.3
C.ROLLING_START_DF_CLASS_GAP_CATCHUP_FULL_M = 100.0
-- The class ahead also waits for the class behind (WaitForNextClass in rolling/formation.lua): once
-- the next class's front is more than GAP + BAND behind this class's tail, this class's front row
-- slows, down to DF_CLASS_GAP_MIN_KMH at NEXT_FULL_M beyond that. Without it a class that reached
-- the double-file point strung out (its front row waiting ~30 s at 30 km/h for its own tail) fell
-- 400 m behind the class ahead, which drove on. A next-class front further back than NEXT_MAX_M
-- (stalled, still launching) is ignored, so a broken car never holds the field.
C.ROLLING_START_DF_NEXT_CLASS_FULL_M  = 100.0
C.ROLLING_START_DF_NEXT_CLASS_MAX_M   = 700.0
-- Last-resort proximity guard: any formation car (the autopilot-driven human car included) never
-- closes on whatever is physically in front of it in its own path, whatever class or phase that car
-- is in. Distances are centre to centre, in metres.
C.ROLLING_START_PROX_GUARD_GAP       = 20.0   -- start matching the speed of the car ahead
C.ROLLING_START_PROX_HOLD_GAP        = 10.0   -- target following distance
C.ROLLING_START_PROX_STOP_GAP        = 7.0    -- closer than this: stop pushing and brake
C.ROLLING_START_PROX_GAIN_KMH        = 5.0    -- km/h of speed difference per metre of error
C.ROLLING_START_PROX_LATERAL_M       = 2.2    -- how far sideways still counts as "in front"
-- Formation gap guide (src/rolling/gap_guide.lua): the human car's slot in double file,
-- painted on the track behind the car ahead in the same lane, coloured by the centre-to-centre gap
-- to it. Closer than LANE_MIN_M is red (inside the AI lane guard), up to LANE_MAX_M green (the AI
-- settles at ~10-12 m), beyond that yellow (catch up).
-- A front-row car has no car ahead in its lane and gets no guide.
C.GAP_GUIDE_LANE_MIN_M       = 8.0
C.GAP_GUIDE_LANE_MAX_M       = 16.0
C.GAP_GUIDE_MAX_LENGTH_M     = 70.0   -- nothing is drawn further ahead than this
C.GAP_GUIDE_WIDTH_M          = 2.5    -- the slot box: width, corner radius, line thickness
C.GAP_GUIDE_CORNER_M         = 0.6
C.GAP_GUIDE_LINE_M           = 0.22
C.GAP_GUIDE_GLOW_M           = 2.0    -- how far the glow reaches behind the front edge
C.GAP_GUIDE_GLOW_ALPHA       = 0.85   -- its strength, relative to the outline
C.GAP_GUIDE_RUNG_STEP_M      = 1.5    -- the lines along the whole lane: spacing, width, thickness
C.GAP_GUIDE_RUNG_WIDTH_M     = 1.9
C.GAP_GUIDE_RUNG_DEPTH_M     = 0.20
C.GAP_GUIDE_RUNG_ALPHA       = 0.75
C.GAP_GUIDE_BARRIER_WIDTH_M  = 2.4    -- the red barrier shown when too close: size, corner radius,
C.GAP_GUIDE_BARRIER_HEIGHT_M = 1.0    -- frame thickness, strength of the fill inside the frame
C.GAP_GUIDE_BARRIER_CORNER_M = 0.25
C.GAP_GUIDE_BARRIER_LINE_M   = 0.07
C.GAP_GUIDE_BARRIER_ALPHA    = 0.45
C.GAP_GUIDE_BARRIER_FADE_SECONDS = 0.2
C.GAP_GUIDE_STEP_M           = 0.8    -- segment length of the box's sides (follows the track's curve)
C.GAP_GUIDE_LIFT_M           = 0.04   -- drawn this far above the road so it never flickers into it
C.GAP_GUIDE_CAMERA_PULL      = 0.12   -- share of the distance the paint is pulled to the camera, so that
                                      -- a road mesh above the physics surface does not cover it
C.GAP_GUIDE_ALPHA            = 1.0
C.GAP_GUIDE_PANEL_Y          = 0.16   -- top of the HUD panel, as a share of the screen height
C.GAP_GUIDE_FADE_SECONDS     = 0.35   -- colour change / show / hide blend time
-- Rolling start without the formation lap (rolling/short_start.lua): the first class's front row stands
-- LEAD_M past the double-file point, the rows ROW_M apart (centre to centre, room to pull away) and the
-- classes CLASS_GAP_M apart. A car counts as placed within TOLERANCE_M of its slot and is moved again
-- every RETRY_SECONDS until it is; cars still not there PLACE_MAX_SECONDS after the start are given up.
-- The human car is held on the brakes, BRAKE_SECONDS at a time, until its turn. LAP_CHECK_M past the
-- line AC's lap count is read to see whether it counted the first crossing.
C.SHORT_START_LEAD_M            = 5.0
C.SHORT_START_ROW_M             = 12.0
C.SHORT_START_CLASS_GAP_M       = 50.0
C.SHORT_START_LIFT_M            = 0.1
C.SHORT_START_TOLERANCE_M       = 3.0
C.SHORT_START_RETRY_SECONDS     = 0.5
C.SHORT_START_PLACE_MAX_SECONDS = 4.0
C.SHORT_START_BRAKE_SECONDS     = 0.3
C.SHORT_START_LAP_CHECK_M       = 100.0
C.SHORT_START_GO_BANNER_SECONDS = 4.0     -- "your turn, go" banner after the human car is let go
-- Where the field starts in single file (a hairpin is still to come), each class leader drives at most
-- LEAD_KMH until its last car follows within the row spacing plus LEAD_SLACK_M: there is no lap to
-- catch up on, and the double-file zone after the hairpin is short.
C.SHORT_START_LEAD_KMH          = 40.0
C.SHORT_START_LEAD_SLACK_M      = 40.0
-- Release cadence: the class leaves strictly in grid order, one car every CAR_SECONDS, so the
-- run-up is a true single file and the double-file rows pair P1+P2, P3+P4, ... Each class starts
-- CLASS_GAP_SECONDS after the previous class's final car, so the classes never bunch on the run-up.
C.ROLLING_START_CAR_SECONDS         = 0.7
-- A car is only released once the car ahead of it has actually started moving.
-- Rolling-start music: seconds before the end of the track that should line up with the green light
-- (0 = the track ends as the leader crosses the line; positive = it ends that many seconds after
-- the crossing, covering the wait for the class to close up before green), and the largest
-- playback-rate trim used to stay in sync.
C.ROLLING_MUSIC_END_LEAD_SECONDS = 6.0
-- Seconds into the song at which the first class's leader should cross the line. The music starts
-- this long before the estimated green (rolling.mp3 is 53.8 s, so the rest plays after the green
-- to the end of the song). Capped at the song length minus END_LEAD.
C.ROLLING_MUSIC_GREEN_AT_SECONDS = 30.0
C.ROLLING_MUSIC_RATE_RANGE       = 0.04
-- When the music has to start part-way through (a short double file, e.g. Long Beach), it fades in
-- over this many seconds instead of starting at full volume mid-song. A start from the beginning
-- (within FADE_IN_MIN_POSITION seconds of 0) plays at full volume straight away.
C.ROLLING_MUSIC_FADE_IN_SECONDS      = 4.0
C.ROLLING_MUSIC_FADE_IN_MIN_POSITION = 1.0
-- The rolling music is a 3D sound source standing at the start/finish line (like a PA system), so
-- the pack hears it faintly from far away and louder as it approaches the line. Inverse rolloff:
-- full volume within MIN_DISTANCE metres, then volume ~ MIN_DISTANCE / distance (e.g. 200 m -> 1.0,
-- 1 km -> 0.2, 2 km -> 0.1), no further fall-off past MAX_DISTANCE. HEIGHT lifts the speaker above
-- the racing line. Set ROLLING_MUSIC_3D = false to go back to plain 2D music.
C.ROLLING_MUSIC_3D              = true
C.ROLLING_MUSIC_MIN_DISTANCE_M  = 200
C.ROLLING_MUSIC_MAX_DISTANCE_M  = 4000
C.ROLLING_MUSIC_HEIGHT_M        = 8
C.ROLLING_START_RELEASE_MOVED_METERS     = 7
C.ROLLING_START_RELEASE_MOVED_KMH        = 15
C.ROLLING_START_RELEASE_WAIT_TIMEOUT     = 2.2    -- was 4.0, but false stalls cut it to 2.2: same pace
-- A reference car that has been crawling this long (stall watcher time) is skipped by the release
-- gate, so a stalled car does not hold the whole queue behind it.
C.ROLLING_START_RELEASE_STALL_SKIP_SECONDS = 1.0
-- A held car this close in front of (and in the lane of) a released car is released too.
C.ROLLING_START_BLOCKER_AHEAD_M            = 16.0
C.ROLLING_START_BLOCKER_LATERAL_M          = 2.0
-- A car just released is given this long to get going before it counts as stuck. It has to be
-- shorter than the release cadence, otherwise the gate never applies and every car is let out
-- while the one in front is still crawling.
C.ROLLING_START_RELEASE_GRACE_SECONDS    = 0.3
-- After this long the gate is ignored entirely, so the back of the grid is never left standing
-- long enough for AC to teleport it to the pits.
C.ROLLING_START_RELEASE_MAX_SECONDS      = 50.0
-- A car running this far behind its release slot gets a progressively looser gate, and none at all
-- from GATE_RELAX_END_SECONDS: the last cars in the field must leave well before AC (~70 s) sends
-- them to the pits.
C.ROLLING_START_GATE_RELAX_START_SECONDS = 4.0
C.ROLLING_START_GATE_RELAX_END_SECONDS   = 14.0
-- Launch ramp after release: throttle limit and top speed climb gradually so cold-tyre cars do not spin.
-- The start values are deliberately high: a car launched at 25 km/h with a quarter throttle creeps
-- along at 5-15 km/h, and the next car (released 0.7 s later) is then let out on top of it, which
-- makes its AI refuse to accelerate. That is how a single bad launch turns into a chain of stopped
-- cars. Starting at 45 km/h and half throttle gets every car properly rolling within a second.
C.ROLLING_START_LAUNCH_RAMP_SECONDS      = 6.0
C.ROLLING_START_LAUNCH_THROTTLE_START    = 0.45
C.ROLLING_START_LAUNCH_SPEED_START_KMH   = 45
C.ROLLING_START_LAUNCH_LANE_SCALE        = 0.5
-- After release a car holds its grid-side lane offset (instead of being pulled onto the racing line)
-- for this distance (or time), so it pulls away straight and stable before steering in.
C.ROLLING_START_STRAIGHT_RUN_M           = 20.0
C.ROLLING_START_STRAIGHT_RUN_MAX_SECONDS = 12.0
C.ROLLING_START_CLASS_GAP_SECONDS   = 3.0
-- A released car that is still crawling STALL_GRACE_SECONDS after its release has not launched.
-- Stage 1 hands it back full throttle (and skips the launch ramp), stage 2 gives it a small
-- velocity nudge. Without this the car sits on the grid and the cars behind drive past it.
C.ROLLING_START_TELEPORT_JUMP_METERS     = 60.0   -- one-frame position jump that means CSP teleported the car
C.ROLLING_START_STALL_SPEED_KMH          = 8.0
C.ROLLING_START_STALL_GRACE_SECONDS      = 2.5    -- was 1.2: every normal launch counted as a stall
C.ROLLING_START_STALL_STAGE1_SECONDS     = 1.0
C.ROLLING_START_STALL_STAGE2_SECONDS     = 3.0
C.ROLLING_START_STALL_NUDGE_MPS          = 4.0
-- Not a stall: a car still gaining speed (STALL_GAIN_KMH within the last STALL_GAIN_SECONDS), or one
-- the spacing guards are holding back (told to do under STALL_HELD_TARGET_KMH, or given no throttle)
-- for up to STALL_HELD_MAX_SECONDS. Cars waiting behind the car ahead used to be "recovered" with full
-- throttle and a push, and spun.
C.ROLLING_START_STALL_GAIN_KMH           = 1.0
C.ROLLING_START_STALL_GAIN_SECONDS       = 1.0
C.ROLLING_START_STALL_HELD_TARGET_KMH    = 15.0
C.ROLLING_START_STALL_HELD_MAX_SECONDS   = 20.0
-- Single-file throttle limit by speed: THROTTLE_START standing still, full at THROTTLE_FULL_KMH, so a
-- car never gets full throttle in the low gears on cold tyres. A stalled car being recovered gets at
-- least THROTTLE_STALLED. LAUNCH_GRIP is extra AI grip at the release, gone by the end of the ramp.
C.ROLLING_START_THROTTLE_START           = 0.50
C.ROLLING_START_THROTTLE_FULL_KMH        = 90.0
C.ROLLING_START_THROTTLE_STALLED         = 0.65
C.ROLLING_START_THROTTLE_SLIDING         = 0.30
C.ROLLING_START_LAUNCH_GRIP              = 1.15
-- From its grid slot to the racing line a car moves sideways at most MERGE_SLOPE of its own speed
-- (0.05 = ~3 degrees), never slower than MERGE_MIN_MPS.
C.ROLLING_START_MERGE_SLOPE              = 0.05
C.ROLLING_START_MERGE_MIN_MPS            = 0.15
-- A stalled car facing more than ~70 degrees off the track direction (cos < NUDGE_MIN_COS: spun) is
-- turned to face the track before the push, and only with no car within TURN_CLEAR_M; a push along a
-- spun car's heading sent it backwards into the field.
C.ROLLING_START_NUDGE_MIN_COS            = 0.35
C.ROLLING_START_TURN_CLEAR_M             = 6.0
-- Formation corners (formation.lua CornerCap): into a turn sharper than CORNER_MIN_DEG the target
-- speed is capped so the car brakes at CORNER_DECEL m/s2 to the corner speed, CORNER_FAST_KMH at
-- MIN_DEG down to CORNER_SLOW_KMH at CORNER_SLOW_DEG and sharper; held with a CORNER_THROTTLE limit
-- for CORNER_HOLD_SECONDS past the turn. Cold tyres: catch-up speed belongs on the straights.
C.ROLLING_START_CORNER_MIN_DEG           = 25
C.ROLLING_START_CORNER_SLOW_DEG          = 100
C.ROLLING_START_CORNER_FAST_KMH          = 110
C.ROLLING_START_CORNER_SLOW_KMH          = 55
C.ROLLING_START_CORNER_DECEL             = 4.0
C.ROLLING_START_CORNER_HOLD_SECONDS      = 2.5
C.ROLLING_START_CORNER_THROTTLE          = 0.7
-- AC resets an AI to the pits once its internal "stopped for" timer (physics.setAIStopCounter)
-- exceeds a few seconds. While a car is held on the grid we must keep that counter near zero, or
-- the longest-held cars at the back get teleported to the pits. This small value matches the
-- working rolling-start reference app.
C.ROLLING_START_STOP_COUNTER_HELD   = 0.5
-- Minimum track length required before the procedure is allowed to run.
C.ROLLING_START_MIN_TRACK_LENGTH_M  = 500
-- A starting-grid measurement (which side of its row a car sits on) is only trusted while the cars
-- are standing still on the grid. AC resets an in-place restart asynchronously, so the cars can
-- still be in the aborted attempt's formation when the measurement is taken, and the very same
-- geometry there would mirror every column of the field.
C.ROLLING_START_GRID_MAX_SPEED_KMH = 5.0

-- Full course yellow. A hazard (a car that was racing and then stops, crashes or crawls) puts the
-- whole track under yellow: a countdown clip plays, then every car is held to YELLOW_SPEED_KMH with
-- no closing on the car ahead until every hazard is gone, followed by a green countdown clip.
C.YELLOW_SPEED_KMH            = 80
-- Hazard detection. A car is "slow" below SLOW_KMH for SLOW_SECONDS, but that low-confidence rule is
-- skipped for SLOW_COOLDOWN_SECONDS after a green and when another car within CORNER_RADIUS_M is
-- also slow (under CORNER_FACTOR times its speed + 10): a queue in a slow corner. Under STOPPED_KMH
-- for STOPPED_SECONDS it is a hazard at once; a crash is a drop from DROP_FROM_KMH to under
-- DROP_TO_KMH within DROP_SECONDS. A hazard is released once above SLOW_KMH times RECOVER_FACTOR
-- for RECOVER_SECONDS, and lives at least MIN_ZONE_SECONDS. Detection is armed once the race leader
-- has completed MIN_LAP_COUNT laps (AC counts the formation lap as 1, so 2 means the first racing
-- lap is done).
C.YELLOW_SLOW_KMH             = 45
C.YELLOW_SLOW_SECONDS         = 3.0
C.YELLOW_SLOW_COOLDOWN_SECONDS = 30.0
C.YELLOW_CORNER_RADIUS_M      = 150
C.YELLOW_CORNER_FACTOR        = 1.5
C.YELLOW_RECOVER_FACTOR       = 1.15
C.YELLOW_RECOVER_SECONDS      = 1.5
C.YELLOW_MIN_ZONE_SECONDS     = 15.0
-- A stop/crash only calls the yellow once the car has stayed a hazard this long; a car that rejoins
-- and races normally before then (a spin or a slide on the grass) does not.
C.YELLOW_CONFIRM_SECONDS      = 20.0
C.YELLOW_STOPPED_KMH          = 20
C.YELLOW_STOPPED_SECONDS      = 0.15
C.YELLOW_DROP_FROM_KMH        = 110
C.YELLOW_DROP_TO_KMH          = 30
C.YELLOW_DROP_SECONDS         = 1.5
C.YELLOW_MOVING_KMH           = 60
C.YELLOW_MIN_LAP_COUNT        = 2
-- Once yellow, the field stays under it for at least MIN_HOLD_SECONDS before the green countdown.
C.YELLOW_MIN_HOLD_SECONDS      = 30.0
-- A hazard AI car still on track after the leader has covered one more lap is sent to the pits by
-- raising its stop counter (AC moves a long-stopped AI car there); the human car's own hazard is
-- ignored after PLAYER_HAZARD_MAX_S.
C.YELLOW_TOW_COUNTER          = 30.0
C.YELLOW_TOW_RETRY_SECONDS    = 5.0
C.YELLOW_PLAYER_HAZARD_MAX_S  = 90.0
-- Released AI cars raise their top speed by RELEASE_KMH_PER_S up to RELEASE_MAX_KMH before getting
-- full control back; the slow rule is not applied to them for RELEASE_GRACE_SECONDS after green.
C.YELLOW_RELEASE_KMH_PER_S    = 40
C.YELLOW_RELEASE_MAX_KMH      = 400
C.YELLOW_RELEASE_GRACE_SECONDS = 8.0
-- The limit never snaps to YELLOW_SPEED_KMH: every car gets its own limit that starts at the speed
-- it had when the yellow started and walks down to the target at RAMP_DOWN_MPS2 (a realistic GT
-- braking rate), so the field slows down gradually. The old code rewrote the whole velocity vector
-- at up to 15 m/s^2 without any tyre force: the cars kept their old yaw rate while losing speed,
-- turned tighter than their path and spun.
C.YELLOW_OVER_KMH             = 3.0
C.YELLOW_RAMP_DOWN_MPS2       = 6.0
-- The AI brakes with its own tyres: STOP_COUNTER is CSP's "AI brakes" timer (the same one the
-- rolling start uses to hold cars on the grid) and is refreshed every frame, BRAKE_HINT_SCALE caps
-- the brake pressure the AI may build up (BRAKE_HINT is the pedal-to-pressure scale in ai.ini, the
-- original value is read once per car and restored when the yellow ends). The velocity is only
-- eased down as a last resort, when the AI did not slow down in time (see NUDGE_*).
C.YELLOW_AI_STOP_COUNTER      = 0.2
-- The brake hint is the pedal-to-pressure scale, so this caps how much brake pressure the AI may
-- build up: enough to track RAMP_DOWN_MPS2 (a GT car brakes at roughly 10 m/s^2, so 0.7 leaves
-- headroom) but never a panic stop that would lock the wheels in a corner.
C.YELLOW_BRAKE_HINT_SCALE     = 0.7
C.YELLOW_NUDGE_GRACE_SECONDS  = 1.5
C.YELLOW_NUDGE_DECEL_MPS2     = 4.0
-- The gap factor (a car right behind another one gets a lower limit) is smoothed, so the target
-- limit never jumps when a car ahead comes closer.
C.YELLOW_GAP_SMOOTH_SECONDS   = 2.0
-- The human car is only braked (the velocity is never rewritten, so steering stays free): light
-- braking (MIN_BRAKE) from OVER_KMH over the limit, up to MAX_BRAKE at FULL_OVER_KMH.
C.YELLOW_PLAYER_OVER_KMH      = 1
C.YELLOW_PLAYER_FULL_OVER_KMH = 25
C.YELLOW_PLAYER_MIN_BRAKE     = 0.15
C.YELLOW_PLAYER_MAX_BRAKE     = 1.0
C.YELLOW_MIN_GAP_M            = 10
C.YELLOW_FULL_GAP_M           = 40
C.YELLOW_MIN_GAP_FACTOR       = 0.6
C.YELLOW_CAUTION              = 1.0
C.YELLOW_LOG_SECONDS          = 1.0
-- Length of yellow_flag.mp3 / green_flag.mp3. If a clip cannot play, a timer of this length (plus
-- AUDIO_FALLBACK_MARGIN) stands in for it. The green panel shows for GREEN_PANEL_SECONDS.
C.YELLOW_AUDIO_SECONDS        = 8.7
C.YELLOW_GREEN_AUDIO_SECONDS  = 8.1
C.YELLOW_AUDIO_FALLBACK_MARGIN = 1.0
-- With the flag sounds switched off there is no countdown clip: a "YELLOW IN n" banner counts this
-- many seconds down instead, and the limit starts when it reaches zero.
C.YELLOW_NO_AUDIO_COUNTDOWN_SECONDS = 5.0
C.YELLOW_GREEN_PANEL_SECONDS  = 4.0

-- Blue flag on the track's own flag panels (race_control/blue_flag.lua), never through
-- AC's racing flag, so the car's own dash screen does not show blue. While a faster car is within
-- LOOKAHEAD_M behind a car it is lapping, the nearest MAX_PANELS panels from MIN_AHEAD_M up to
-- AHEAD_OF_LAPPED_M ahead of the lapped car blink blue (so its driver sees them coming). Once the
-- faster car has passed, those panels show green for PASSED_GREEN_SECONDS.
C.BLUE_LOOKAHEAD_M            = 250
C.BLUE_PIT_LANE_OFFSET_M      = 6     -- a car this far (m) beyond the track edge is in the pit lane: no blue for it
C.BLUE_MIN_AHEAD_M            = 15     -- panels closer than this ahead of the lapped car are already being passed
C.BLUE_AHEAD_OF_LAPPED_M      = 400    -- how far ahead of the lapped car panels may blink blue
C.BLUE_MAX_PANELS             = 3
C.BLUE_PASSED_MAX_M           = 150    -- the faster car this far (m) ahead of the lapped car has passed it
C.BLUE_PASS_WATCH_SECONDS     = 4.0    -- a vanished lapping is watched this long for the pass (side by side)
C.BLUE_PASSED_GREEN_SECONDS   = 3.0    -- panels show green this long after the faster car has passed
C.BLUE_GROUP_STEP_M           = 20     -- spline sampling step when checking a group of boards (COTA)
C.BLUE_LAPPED_MIN_LAPS        = 0.5    -- race distance the human car must be ahead by to count as lapping
C.BLUE_LINE_SETTLE_SECONDS    = 2.0    -- a car is ignored this long after its lap count changes (line glitch)
C.BLUE_LINE_MARGIN            = 0.005  -- ... and while this close (lap fraction) to the start/finish line
C.BLUE_GRID_PROGRESS          = 0.9    -- a lap-0 car first seen past this lap fraction is on the grid, behind the line
C.BLUE_CONFIRM_SECONDS       = 0.75   -- a lapping must be seen this long before its panels go blue
C.BLUE_WIDE_GROUP_M           = 500    -- wider groups of boards light only for laps involving the human car
C.BLUE_SCAN_SECONDS           = 0.25
C.BLUE_HOLD_SECONDS           = 1.5    -- panels stay blue this long after the condition clears (no flicker)
C.BLUE_BLINK_SECONDS          = 0.35   -- half period of the blink
-- Panel colours (0-255) and emissive multiplier, as track configs write them (Imola 2024's values).
C.PANEL_BLUE_RGB              = { 0, 102, 255 }    -- racing blue flag, #0066FF
C.PANEL_BLUE_BRIGHTNESS       = 3.0
C.PANEL_OVERLAY_BRIGHTNESS    = 1.0    -- redrawn boards: 1 = the exact colour (#0066FF), higher = brighter/glowier
C.PANEL_YELLOW_RGB            = { 230, 185, 20 }
C.PANEL_GREEN_RGB             = { 30, 230, 10 }
C.PANEL_BRIGHTNESS            = 1.1
-- Chequered flag on the same panels (race_control/chequered_flag.lua): while a car on its last lap is within
-- APPROACH_M of the finish line, the panels from PANELS_BEFORE_M before the line to PANELS_AFTER_M past
-- it blink a black and white chequered pattern (same blink and hold times as the blue flag).
C.CHEQUERED_APPROACH_M        = 500
C.CHEQUERED_PANELS_BEFORE_M   = 500
C.CHEQUERED_PANELS_AFTER_M    = 100
C.PANEL_WHITE_RGB             = { 255, 255, 255 }
-- Rolling start: the track's flag panels (which AC lights green when the session starts) are held
-- dark through the formation, then shown green for this long when the first class gets the green.
C.START_GREEN_PANEL_SECONDS   = 5.0

-- Multi-class pass (ai/modifiers.lua): a faster-class AI car within RANGE_M of a slower-class car
-- (inside LATERAL_M sideways) with a clear side lowers its caution to CAUTION and raises aggression
-- to AGGRESSION so it commits to the pass instead of tailgating.
C.OVERTAKE_RANGE_M           = 70
C.OVERTAKE_LATERAL_M         = 2.5
C.OVERTAKE_CAUTION           = 0.5
C.OVERTAKE_AGGRESSION        = 0.8

-- AI enhancement (ai/*.lua). The field is scanned every FIELD_SCAN_SECONDS and
-- every car's AI settings are re-applied every APPLY_SECONDS; values ease toward their target at
-- SMOOTH_PER_SECOND (more caution / grip is taken at once). A car's base values are its own ai.ini
-- scaled by its class profile: PROFILE_DEFAULT, or CLASS_PROFILES[<lowercase class name>] -- grip,
-- caution, brake, lookahead and steer are multipliers/absolute levels as in tuning.lua, aggression
-- is added to the car's own. SAFE_START_SECONDS: extra caution right after the green.
C.AI_FIELD_SCAN_SECONDS      = 0.1
C.AI_APPLY_SECONDS           = 0.1
C.AI_SMOOTH_PER_SECOND       = 8.0
C.AI_SAFE_START_SECONDS      = 12.0
C.AI_SAFE_START_CAUTION      = 0.05   -- was 0.15: the field braked early into the first corners and the player went by
C.AI_ELASTICAUTION_ENABLED   = true
C.AI_ELASTICAUTION_RANGE_M   = 85
-- A slower-class car with a faster-class car within YIELD_RANGE_M behind it (or beside it) gives way:
-- its aggression drops by YIELD_AGGRESSION and its caution rises by YIELD_CAUTION, and it takes no
-- defending / clear-road boosts.
C.AI_YIELD_RANGE_M           = 25     -- was 70: lapped cars raced with less aggression most of the lap
C.AI_YIELD_AGGRESSION        = -0.12
C.AI_YIELD_CAUTION           = 0.0   -- no extra caution: a slower car braking early in front of a hypercar gets rear-ended
-- Closing safety: on a car ahead on the same line within CLOSE_RANGE_M, caution rises from 0 (at
-- CLOSE_TTC_S seconds to contact) to CLOSE_CAUTION (at contact). The class pass discount is off under
-- PASS_MIN_TTC_S and fades out as the gap closes.
C.AI_CLOSE_RANGE_M           = 150
C.AI_CLOSE_TTC_S             = 4.0
C.AI_CLOSE_CAUTION           = 0.6
C.AI_PASS_MIN_TTC_S          = 2.0
-- Class passing (ai/passing.lua): a faster-class car within ATTACK_M of a slower-class car on its
-- line, closing, steers OFFSET_M to the roomier side (at RATE_MPS; back at RETURN_MPS) and holds it
-- until the slower car is CLEAR_M behind (or MAX_SECONDS). While attacking it gets ATTACK_AGGRESSION,
-- loses ATTACK_CAUTION and gains ATTACK_GRIP, and keeps CLOSE_WHILE_PASSING of the closing caution.
C.AI_PASS_ATTACK_M           = 70
-- A class pass is looked for further ahead the faster the car closes: ATTACK_TTC_S of closing, up to ATTACK_MAX_M.
C.AI_PASS_ATTACK_TTC_S       = 4.0
C.AI_PASS_ATTACK_MAX_M       = 180
-- Speed-based pass length (passing.lua passFits): to get CLEAR_M ahead of the slower car with the speed
-- it has over it (the closing speed, plus REL_ACCEL m/s2 of harder acceleration), plus PULL_OUT_S to
-- get out of line, finished BRAKE_MARGIN_S before the next real turn.
C.AI_PASS_REL_ACCEL          = 4.0
C.AI_PASS_PULL_OUT_S         = 0.6
C.AI_PASS_BRAKE_MARGIN_S     = 0.8
-- Drivable track past the AI spline's side data, learned: the EDGE_PERCENTILE of how far (m) cars above
-- EDGE_MIN_KMH run past it (after EDGE_MIN_SAMPLES samples), at most EDGE_MAX_OVER_M.
C.AI_PASS_EDGE_MIN_KMH       = 100
C.AI_PASS_EDGE_PERCENTILE    = 0.97
C.AI_PASS_EDGE_MIN_SAMPLES   = 3000
C.AI_PASS_EDGE_MAX_OVER_M    = 1.0
C.AI_PASS_OFFSET_M           = 2.8
C.AI_PASS_OFFSET_MAX_M       = 4.5    -- round a car that is itself off the line on that side
C.AI_PASS_RATE_MPS           = 2.5
C.AI_PASS_RETURN_MPS         = 1.2
C.AI_PASS_CLEAR_M            = 12
C.AI_PASS_MAX_SECONDS        = 8.0
C.AI_PASS_SIDE_CHECK_M       = 16
-- Passing side by track room: the racing line must leave OFFSET_M (at least MIN_SEP_M of gap to the
-- car being passed) without coming closer than EDGE_MARGIN_M to the edge, over the stretch from that
-- car to ROOM_AHEAD_M beyond it. The roomier fitting side is taken; none fits = no pass.
C.AI_PASS_MIN_SEP_M          = 2.4
C.AI_PASS_EDGE_MARGIN_M      = 1.3
C.AI_PASS_ROOM_AHEAD_M       = 120
C.AI_PASS_ROOM_MIN_M         = 30     -- the room is measured only up to the next turn, never less than this
-- A pass that has started is only called off for room under ABORT_SEP_M for ABORT_SECONDS.
C.AI_PASS_ABORT_SEP_M        = 2.0
C.AI_PASS_ABORT_SECONDS      = 0.5
-- Cars closer than this across the track are on the same line (a car is about 2 m wide).
C.AI_SAME_LINE_M             = 2.1
-- Beside each other: at least this far apart across the track; a car up to SIDE_REACH_M to one side
-- blocks moving over there (closer than SIDE_BUSY_M does not count for a same-class try).
C.AI_SIDE_BY_SIDE_M          = 1.2
C.AI_PASS_SIDE_REACH_M       = 3.8
C.HAI_PASS_SIDE_BUSY_M       = 0.6
-- Open lane: the nearest car ahead within LANE_M sits OFF_M or more off the racing line for SECONDS:
-- the car behind drives by on the line. Held while it stays KEEP_M off. Not for a car crawling under
-- MIN_KMH (that is avoidance), nor one pulling away by SLOWER_KMH. LANE_CLEAR_CAUTION: caution taken
-- off an attacking car with nothing in its path.
C.AI_OPEN_LANE_M             = 70
C.AI_OPEN_LANE_OFF_M         = 2.2
C.AI_OPEN_LANE_KEEP_M        = 1.9
C.AI_OPEN_LANE_SECONDS       = 0.4
C.AI_OPEN_LANE_MIN_KMH       = 40
C.AI_OPEN_LANE_SLOWER_KMH    = 5
C.AI_LANE_CLEAR_CAUTION      = 0.3
-- Closing fast, the open lane is looked for TTC_S seconds ahead (at most MAX_M). A car under MIN_KMH
-- counts too when it is STOPPED_OFF_M off the line.
C.AI_OPEN_LANE_TTC_S         = 6.0
C.AI_OPEN_LANE_MAX_M         = 200
C.AI_OPEN_LANE_STOPPED_OFF_M = 3.0
-- The lane counts as clear when the next car in it is this many seconds away, and as safe (the game's
-- own avoidance off) with no car within NEAR_M closer than OPEN_LANE_OFF_M sideways and no turn in TURN_M.
C.AI_LANE_CLEAR_TTC_S        = 3.0
C.AI_LANE_SAFE_TURN_M        = 100
C.AI_LANE_SAFE_NEAR_M        = 80
C.AI_PLAYER_DIAG_M           = 120
C.AI_ATTACK_MIN_CAUTION      = 0.5    -- an attacking car never goes below this
C.AI_PASS_GAINING_KMH        = 2      -- a pass faster than this on a straight is not given up
-- A class pass only starts with a real speed advantage, and with time left to get out of line before
-- reaching the car ahead (seconds to contact at the current closing speed, 5 m short of it).
C.AI_PASS_CLASS_CLOSING_KMH  = 8
C.AI_PASS_START_TTC_S        = 1.2
-- Passing in a train: a faster car within TRAIN_M behind another faster car that is passing a
-- slower-class car follows it through on the same side (the slower car has already made way there),
-- instead of looking for a lane of its own.
C.AI_PASS_TRAIN_M            = 80
C.AI_PASS_TRAIN_TARGET_M     = 90     -- ...once the slower car itself is this close
-- Stuck behind a slower class: a faster-class car within HELD_M of it that is not closing (it has
-- already slowed to its speed) still goes for it after HELD_SECONDS, when all of these hold:
--   room     the straight ahead lasts PASS_TIME_S at the current speed (never less than STRAIGHT_M,
--            never more than STRAIGHT_MAX_M), or the next turn is a gentle one
--   ahead    the lane on the passing side is clear for LANE_AHEAD_M ahead
--   beside   no car on that side within PASS_SIDE_CLEAR_M (beside, just ahead or just behind)
--   behind   no car on that side within REAR_CLOSE_M behind, nor one within REAR_CHECK_M behind that
--            would reach it within REAR_TTC_S (a faster car coming down that lane)
-- On a straight (STRAIGHT_M) a class pass is not given up as stalled or timed out.
C.AI_PASS_HELD_M             = 70
C.AI_PASS_HELD_SECONDS       = 0.5
C.AI_PASS_TIME_S             = 4.0
C.AI_PASS_STRAIGHT_M         = 150
C.AI_PASS_STRAIGHT_MAX_M     = 350
C.AI_PASS_LANE_AHEAD_M       = 60
C.AI_PASS_SIDE_CLEAR_M       = 12
C.AI_PASS_REAR_CLOSE_M       = 20
C.AI_PASS_REAR_CHECK_M       = 100
C.AI_PASS_REAR_TTC_S         = 3.0
-- A faster-class car stuck that long without starting a pass logs why, every DIAG_EVERY_S.
C.AI_PASS_DIAG_STUCK_S       = 3.0
C.AI_PASS_DIAG_EVERY_S       = 5.0
-- Alongside (within HOLD_OVERLAP_M of the target): a corner or the time limit does not cancel the
-- pass, since steering back to the line then means steering into the car beside; up to EXTRA_S more.
C.AI_PASS_HOLD_OVERLAP_M     = 9
C.AI_PASS_HOLD_EXTRA_S       = 4.0
-- A new try on the same car within SIDE_MEMORY_S goes the same side (never switches sides on it).
C.AI_PASS_SIDE_MEMORY_S      = 8.0
C.AI_PASS_SIDE_FREE_M        = 0.6    -- ...unless it is back within this much of its line
-- On another car, the side of the last pass is taken again when it is free (no zig-zag through a pack).
C.AI_PASS_SIDE_KEEP_S        = 6.0
-- The slower-class car being passed edges this far away from the attacker's side, to leave it room.
C.AI_PASS_MAKE_ROOM_M        = 0.8
C.AI_PASS_MAKE_ROOM_RATE_MPS = 0.8
-- Making way (ai/passing.lua MakeWay): a slower-class car with a faster-class car within RANGE_M
-- behind, closing by CLOSING_KMH (or within CLOSE_M), moves EARLY_M to one side (picked away from a
-- real turn within TURN_M); once the faster car pulls out to pass, it moves MAKE_WAY_M away from it.
C.AI_MAKE_WAY_RANGE_M        = 60
C.AI_MAKE_WAY_CLOSING_KMH    = 5
C.AI_MAKE_WAY_CLOSE_M        = 20
C.AI_MAKE_WAY_TURN_M         = 100
C.AI_MAKE_WAY_EARLY_M        = 2.6    -- a full lane (was 0.8: that only took room away on the wide side)
C.AI_MAKE_WAY_M              = 1.8
-- A slower car with a car of its own (or a slower) class within BATTLE_M is racing it: it holds its line.
C.AI_MAKE_WAY_BATTLE_M       = 25
-- Time limit behind a slower class (ai/passing.lua UpdateLetBy): held up within RANGE_M of the same
-- slower-class car for AFTER_S, the slower car must let the faster one by: LET_BY_M off the line (not
-- started within TURN_M of a real turn) and, with the two LIFT_SEP_M apart sideways, at most THROTTLE
-- until it is SLOWER_KMH slower (never lifting below FLOOR_KMH). Given up after MAX_S, then left alone
-- for COOL_S. The count is forgotten FORGET_S after the slower car is out of range.
C.AI_LET_BY_RANGE_M          = 45
C.AI_LET_BY_AFTER_S          = 3.0
C.AI_LET_BY_MAX_S            = 12.0
C.AI_LET_BY_COOL_S           = 3.0
C.AI_LET_BY_FORGET_S         = 2.0
C.AI_LET_BY_MIN_KMH          = 50
C.AI_LET_BY_M                = 3.0
C.AI_LET_BY_RATE_MPS         = 2.0
C.AI_LET_BY_TURN_M           = 60
C.AI_LET_BY_LIFT_SEP_M       = 1.9
C.AI_LET_BY_THROTTLE         = 0.2
C.AI_LET_BY_SLOWER_KMH       = 35
C.AI_LET_BY_FLOOR_KMH        = 80
C.AI_ATTACK_AGGRESSION       = 0.25
-- Launch boost (ai/launch.lua): AC's AI never uses more throttle than its AI level, so after each
-- green (rolling-start green, standing start, restart after a yellow) a car runs at LAUNCH_LEVEL for
-- up to LAUNCH_SECONDS -- flat out -- until a real turn is within LAUNCH_TURN_M, then eases back to
-- its own level over LAUNCH_EASE_SECONDS before it brakes for that turn.
C.AI_LAUNCH_ENABLED          = true
C.AI_LAUNCH_LEVEL            = 1.0
C.AI_LAUNCH_SECONDS          = 12.0
C.AI_LAUNCH_TURN_M           = 250
C.AI_LAUNCH_EASE_SECONDS     = 1.5
C.AI_ATTACK_CAUTION          = 0.3
C.AI_ATTACK_GRIP             = 0.02
C.AI_CLOSE_WHILE_PASSING     = 0.35
-- CSP's own extra AI grip (physics.setExtraAIGrip: "120% by default"). The profiles' grip multiplies it.
-- It used to be taken as 1.0, which left every tuned AI car with a sixth less grip than the game's AI
-- drives for: spins and offs all over the field.
C.AI_BASE_GRIP               = 1.2
-- Slide catching (src/ai/slide.lua).
C.SLIDE_ENABLED              = true
C.SLIDE_ON_DEG               = 8
C.SLIDE_RATE_DEGS            = 40     -- still growing at least this fast
C.SLIDE_DEEP_DEG             = 12     -- this far round, even a slowly growing slide is caught
C.SLIDE_DEEP_RATE_DEGS       = 12
C.SLIDE_RATE_TAU             = 0.03
C.SLIDE_MIN_KMH              = 60
C.SLIDE_FORMATION_MIN_KMH    = 20
C.SLIDE_SPIN_DEG             = 60
C.SLIDE_GRIP                 = 1.2
C.SLIDE_HOLD_SECONDS         = 0.6
C.SLIDE_FADE_SECONDS         = 0.6
C.SLIDE_ONSET_MEMORY_SECONDS = 8.0
C.SLIDE_MISTAKE_SECONDS      = 3.0    -- a deliberate mistake is not caught for this long
-- Passing and fast corners (src/ai/fast_corner.lua): a corner of FAST_CORNER_MIN_TURN_RAD or more whose
-- tightest radius is between MIN_RADIUS_M (tighter: a braking zone) and MAX_RADIUS_M (wider: a kink),
-- coming within FAST_CORNER_SECONDS. A car not yet alongside goes back to its line for it.
C.FAST_CORNER_ENABLED        = true
C.FAST_CORNER_MIN_KMH        = 150
C.FAST_CORNER_SECONDS        = 3.0
C.FAST_CORNER_MIN_AHEAD_M    = 40
C.FAST_CORNER_MIN_TURN_RAD   = 0.35
C.FAST_CORNER_MIN_RADIUS_M   = 115
C.FAST_CORNER_MAX_RADIUS_M   = 450
C.FAST_CORNER_AFTER_SECONDS  = 0.5
C.AI_PROFILE_DEFAULT         = { grip = 1.0, caution = 1.0, brake = 1.0, aggression = 0.0, lookahead = 1.0, steer = 1.0 }
C.AI_CLASS_PROFILES          = {}
-- Stuck cars: under STUCK_KMH for STUCK_SECONDS (after GRACE_SECONDS of racing, under green, with no
-- car under QUEUE_KMH within AHEAD_M in front of it) is sent to the pits. In a race the crash guard
-- then holds it (CRASH_PIT_HOLD_SECONDS); in practice / qualifying it is held FREEZE_SECONDS.
C.AI_STUCK_KMH               = 35
C.AI_STUCK_SECONDS           = 10.0    -- was 14: later cars ran into wrecks still sitting there (keep > CRASH_MIN_HAZARD_SECONDS)
C.AI_STUCK_GRACE_SECONDS     = 20.0
C.AI_STUCK_AHEAD_M           = 60
C.AI_STUCK_QUEUE_KMH         = 60
C.AI_STUCK_FREEZE_SECONDS    = 10.0
-- Diagnostics: a car under SLOWLOG_KMH for SLOWLOG_SECONDS is logged once ("AI: ... slow at").
C.AI_SLOWLOG_KMH             = 60
C.AI_SLOWLOG_SECONDS         = 5.0
-- Start diagnostics ("AISTART:" lines): every EVERY seconds for the first SECONDS of a race.
C.AI_START_DIAG_SECONDS      = 45
C.AI_START_DIAG_EVERY        = 2.0

-- Enhanced AI (ai/persona.lua, ai/human.lua, ai/racecraft.lua, ai/strategy.lua): human-like
-- behaviour on top of the AI layer above. One switch in the app window (on by default) turns all of
-- it off; the class passing / modifiers above stay as they were. Levels are fractions of the car's
-- own AI level (the dashboard's driver skill): -0.01 = 1 % slower.
-- Personality, rolled at random for every session: SKILL_SPREAD = the slowest driver gives up this
-- much level (nobody is made faster than the dashboard set); AGGR/CAUTION_SPREAD = +/- offsets;
-- DRIFT = slow pace wander amplitude over DRIFT_PERIOD_MIN..MAX seconds.
C.HAI_SKILL_SPREAD           = 0.008   -- was 0.015: with every other penalty the chasing cars were seconds a lap off
C.HAI_AGGR_SPREAD            = 0.08
C.HAI_CAUTION_SPREAD         = 0.10
C.HAI_DRIFT                  = 0.004
C.HAI_DRIFT_PERIOD_MIN       = 60
C.HAI_DRIFT_PERIOD_MAX       = 180
-- Lapses in focus: every INTERVAL_MIN..MAX seconds (longer for focused drivers) a driver loses
-- DROP_MIN..MAX of level for DUR_MIN..MAX seconds; never side by side, defending or yielding.
C.HAI_LAPSE_INTERVAL_MIN     = 240
C.HAI_LAPSE_INTERVAL_MAX     = 720
C.HAI_LAPSE_DUR_MIN          = 1.0
C.HAI_LAPSE_DUR_MAX          = 3.0
C.HAI_LAPSE_DROP_MIN         = 0.02
C.HAI_LAPSE_DROP_MAX         = 0.045
-- Driving mistakes (CSP setAIBrakeMistake / setAITractionMistake): RATE_PER_HOUR per average driver,
-- scaled by the driver's error factor, fatigue and lapses. A drawn mistake is armed for ARM_SECONDS
-- and fires at the next hard braking (BRAKE_PEDAL above BRAKE_KMH) or full-throttle corner exit
-- (GAS_PEDAL under TRACTION_KMH). At most one mistake on track every GAP_SECONDS, none in the first
-- START_SECONDS of a race, none within PLAYER_GAP_M of the player, none side by side.
C.HAI_MISTAKE_RATE_PER_HOUR  = 1.0
C.HAI_MISTAKE_ARM_SECONDS    = 15
C.HAI_MISTAKE_GAP_SECONDS    = 45
C.HAI_MISTAKE_COOLDOWN       = 180
C.HAI_MISTAKE_START_SECONDS  = 60
C.HAI_MISTAKE_PLAYER_GAP_M   = 40
C.HAI_MISTAKE_BRAKE_PEDAL    = 0.6
C.HAI_MISTAKE_BRAKE_KMH      = 120
C.HAI_MISTAKE_GAS_PEDAL      = 0.8
C.HAI_MISTAKE_TRACTION_KMH   = 180
C.HAI_MISTAKE_BRAKE_TIME     = { 0.4, 0.9 }
C.HAI_MISTAKE_TRACTION_TIME  = { 0.3, 0.7 }
C.HAI_MISTAKE_TRACTION_SEV   = 1.4
-- Fatigue: over FATIGUE_SECONDS of one stint (reset at every pit stop) a driver loses up to
-- FATIGUE_LEVEL and makes up to FATIGUE_MISTAKES times more mistakes (times its stamina).
C.HAI_FATIGUE_SECONDS        = 3600
C.HAI_FATIGUE_LEVEL          = 0.008
C.HAI_FATIGUE_MISTAKES       = 1.0
-- Out-lap: after a pit stop the car runs OUTLAP_LEVEL slower until its tyres reach their working
-- temperature (within OUTLAP_TEMP_MARGIN degrees) or OUTLAP_MAX_SECONDS have passed.
C.HAI_OUTLAP_LEVEL           = 0.03    -- was 0.06
C.HAI_OUTLAP_MAX_SECONDS     = 90
C.HAI_OUTLAP_TEMP_MARGIN     = 5
-- Racecraft. Same-class overtakes: held up behind a car on its line within PASS_HELD_M for
-- PASS_HELD_SECONDS (or closing by PASS_CLOSING_KMH within PASS_RANGE_M), a driver pulls out to the
-- open side; a failed try waits PASS_RETRY_SECONDS.
-- PASS_HELD_GAP_S: the same distance as a time, whichever is more (35 m is only 0.45 s at 280 km/h).
-- PASS_HELD_GRACE_S: a gap or a car ahead lost for less than this does not restart the count.
C.HAI_PASS_HELD_M            = 35
C.HAI_PASS_HELD_GAP_S        = 0.8
C.HAI_PASS_HELD_GRACE_S      = 2.0
-- A held-up car pulls out only within START_GAP_S (at least START_MIN_M) and not losing ground: most
-- tries used to start 20-35 m back while dropping away, and 2 of 140 came off. Until then it closes up
-- in the tow. Within TUCKED_M there is nothing left to close: it may be up to TUCKED_LOSS_KMH slower.
C.HAI_PASS_START_GAP_S       = 0.35
C.HAI_PASS_START_MIN_M       = 15
C.HAI_PASS_TUCKED_M          = 12
C.HAI_PASS_TUCKED_LOSS_KMH   = 3
-- Ready to go but no room to pull out: look again after this long.
C.HAI_PASS_BLOCKED_SECONDS   = 0.5
C.HAI_PASS_HELD_SECONDS      = 2.0
C.HAI_PASS_CLOSING_KMH       = 12
C.HAI_PASS_RANGE_M           = 40
C.HAI_PASS_RETRY_SECONDS     = 4.0
C.HAI_PASS_HESITATE_SECONDS  = 1.5
-- A try needs MIN_STRAIGHT_S of road left before the braking zone (braking at BRAKE_DECEL m/s2).
C.HAI_PASS_MIN_STRAIGHT_S    = 2.0
C.HAI_PASS_BRAKE_DECEL       = 18.0
C.HAI_PASS_SIDE_CLEAR_M      = 25
-- Traffic behind (ai/racecraft.lua TrafficBehind): a car within REAR_CLOSE_M behind, or a faster class
-- / a car closing by REAR_CLOSING_KMH within LAPPER_CHECK_M, blocks lapses and mistakes; the second
-- also blocks same-class passes (no pulling out in front of a car coming to lap it).
C.HAI_REAR_CLOSE_M           = 50
C.HAI_LAPPER_CHECK_M         = 150
C.HAI_REAR_CLOSING_KMH       = 20
-- Start: for START_CALM_SECONDS after the green and the whole opening lap (until the leader has done
-- YELLOW_MIN_LAP_COUNT laps, as the yellow flag) there are no same-class passes and no defending, and
-- only a nearly stopped car counts as an obstacle.
C.HAI_START_CALM_SECONDS     = 30
-- Careful phase (every race, Enhanced AI on or off): no passing at all, class passes included, for
-- each car until it has done its own opening lap (YELLOW_MIN_LAP_COUNT), for RESTART_CALM_SECONDS
-- after every green following a yellow, and on a car's out-lap after the pits (a rejoin). With the
-- enhanced AI on the car also gets CAREFUL_CAUTION more caution and CAREFUL_AGGRESSION less
-- aggression. Slow cars only count as obstacles (HAI_START_OBSTACLE_KMH) for START_OBSTACLE_SECONDS:
-- the pack crawling away from the line, not a pile-up later on the lap.
C.HAI_RESTART_CALM_SECONDS   = 30
C.HAI_CAREFUL_CAUTION        = 0.15
C.HAI_CAREFUL_AGGRESSION     = 0.10
-- ...but that extra caution / less aggression only for the first CAREFUL_PENALTY_SECONDS after the
-- green or a restart (and on an out-lap), not the whole opening lap: a timid field on lap 1 let the
-- player pass ten cars. The no-passing rule above still holds for the whole opening lap.
C.HAI_CAREFUL_PENALTY_SECONDS = 6
-- Racing the player (ai/racecraft.lua PlayerBattle): within PLAYER_BATTLE_M of the player (same or a
-- slower class, same lap) an AI car gets PLAYER_AGGRESSION more aggression and, with no car within
-- PLAYER_CLEAR_AHEAD_M in front of it, PLAYER_CAUTION less caution.
C.HAI_PLAYER_BATTLE_M        = 40
C.HAI_PLAYER_AGGRESSION      = 0.30
C.HAI_PLAYER_CAUTION         = 0.10
C.HAI_PLAYER_CLEAR_AHEAD_M   = 25
-- Flat out against the player: the AI level caps the throttle (0.95 = 95% gas on every straight), so
-- with the player within PLAYER_FLAT_M behind (or PLAYER_FLAT_AHEAD_M ahead) and no real turn within
-- PLAYER_FLAT_TURN_M, the car runs at PLAYER_FLAT_LEVEL, then eases back to its own level for the turn.
C.HAI_PLAYER_FLAT_M          = 70
C.HAI_PLAYER_FLAT_AHEAD_M    = 30
C.HAI_PLAYER_FLAT_TURN_M     = 220
C.HAI_PLAYER_FLAT_LEVEL      = 1.0
-- Corner exit boost (every session, every AI car): AC's AI never presses the throttle further than its
-- AI level, so a 0.95 car exits every corner on 95% gas while the player is flat. On the gas (pedal
-- over EXIT_MIN_GAS, no brake) with the next turn sharper than EXIT_GENTLE_DEG further than its
-- braking distance (speed^2 / 2*EXIT_BRAKE_DECEL + EXIT_MARGIN_S of travel + EXIT_MARGIN_M), the level
-- is raised by (EXIT_LEVEL - own level); it drops back before the braking zone.
C.HAI_EXIT_BOOST_ENABLED     = true
C.HAI_EXIT_LEVEL             = 1.0
C.HAI_EXIT_MIN_GAS           = 0.3
C.HAI_EXIT_GENTLE_DEG        = 12
C.HAI_EXIT_BRAKE_DECEL       = 9.0
C.HAI_EXIT_MARGIN_S          = 1.0
C.HAI_EXIT_MARGIN_M          = 30
-- Cold tyres (ai/human.lua TyresCold: front core temperature more than OUTLAP_TEMP_MARGIN under the
-- optimum; the opening lap after a slow formation lap and every out-lap): COLD_CAUTION more caution,
-- COLD_BRAKE off the brake hint (brakes earlier), COLD_TYRE off the tyre hint (gentler corner entry),
-- no throttle boosts. Hypercars spun alone on their cold out-lap at the same corner.
-- Only for the first COLD_MAX_SECONDS of the race and on an out-lap: on a cold track the cores never
-- reach the optimum, and the AI drove the whole race on its cold-tyre settings.
C.HAI_COLD_MAX_SECONDS       = 110
C.HAI_COLD_CAUTION           = 0.15
C.HAI_COLD_BRAKE             = 0.04
C.HAI_COLD_TYRE              = 0.04
-- Safe following (ai/racecraft.lua FollowCap, every session): within FOLLOW_RANGE_M behind a car on its
-- line and closing by FOLLOW_MIN_CLOSING_KMH, the top speed is capped at what still leaves room to
-- slow to that car's speed at FOLLOW_DECEL m/s2 before FOLLOW_MARGIN_M (centre to centre).
C.HAI_FOLLOW_ENABLED         = true
C.HAI_FOLLOW_RANGE_M         = 150
C.HAI_FOLLOW_MIN_CLOSING_KMH = 15
C.HAI_FOLLOW_DECEL           = 7.0
C.HAI_FOLLOW_MARGIN_M        = 9
-- Off the racing line (ai/offline.lua). Going into a turn of TURN_DEG or more, a car FROM_M..FULL_M beside
-- its line (x OUTSIDE on the outside) takes it up to SLOWER slower than its model does on the line and
-- brakes that much earlier, with up to BRAKE / TYRE off its hints (all it gets until its model's normal
-- speeds have been learned: on the line, nobody within LEARN_GAP_M ahead).
C.OFFLINE_ENABLED            = true
C.OFFLINE_FROM_M             = 1.0
C.OFFLINE_FULL_M             = 3.0
C.OFFLINE_OUTSIDE            = 0.5
C.OFFLINE_SLOWER             = 0.10
C.OFFLINE_BRAKE              = 0.05
C.OFFLINE_TYRE               = 0.04
C.OFFLINE_TURN_DEG           = 20
C.OFFLINE_TURN_MIN_M         = 40
C.OFFLINE_DECEL              = 12.0
C.OFFLINE_CORNER_M           = 100
C.OFFLINE_MIN_KMH            = 70
C.OFFLINE_BIN_M              = 10
C.OFFLINE_LEARN_OFF_M        = 0.8
C.OFFLINE_LEARN_GAP_M        = 30
-- Coming back after running off (WHEELS or more wheels outside, MIN_OFF_M from the line, BEYOND_M past the edge): while a car on
-- the track is within BESIDE_M, less than GAP_S behind or arriving within TTC_S, the car stays OFFSET_M
-- (OFFSET_MAX_M where the track is wide) from the line on its own side, SLOWER_KMH slower than that car.
C.REJOIN_ENABLED             = true
C.REJOIN_WHEELS              = 3
C.REJOIN_MIN_OFF_M           = 2.0
C.REJOIN_BEYOND_M            = 1.0    -- this far past the track edge: a cut kerb is not running off
C.REJOIN_CROSSED_M           = 0.5    -- nearer the line than this: it is back, nothing left to hold
C.REJOIN_MIN_KMH             = 5
C.REJOIN_THREAT_KMH          = 30
C.REJOIN_BESIDE_M            = 12
C.REJOIN_GAP_S               = 1.0
C.REJOIN_TTC_S               = 3.5
C.REJOIN_OFFSET_M            = 4.0
C.REJOIN_OFFSET_MAX_M        = 6.0
C.REJOIN_EDGE_MARGIN_M       = 0.6
C.REJOIN_RATE_MPS            = 10
C.REJOIN_KMH                 = 50
C.REJOIN_SLOWER_KMH          = 15
C.REJOIN_MAX_SECONDS         = 6.0    -- keep under AI_STUCK_SECONDS

-- Danger zones (ai/danger.lua): corners where AI cars lose control, learned and saved per track.
-- An incident: trouble above MIN_KMH or a stop on track, at most one per car per REPEAT_SECONDS;
-- weight 1 alone (no car within SOLO_M), CONTACT_WEIGHT with cars around. Incidents within MERGE_M
-- of a zone of the same class add up to MAX_WEIGHT; zones fade by FADE each session and go under
-- MIN_WEIGHT. From BEFORE_M before a zone to AFTER_M past it a car gets (strength 0..1, full at
-- FULL_WEIGHT, OTHER_CLASS for the other classes) CAUTION more caution, BRAKE off the brake hint,
-- TYRE off the tyre hint, and no throttle boosts above NO_BOOST.
-- Kept small on purpose: with 23 zones at Monza the old values slowed every AI car on 62% of the lap.
C.DANGER_ENABLED             = true
C.DANGER_MIN_KMH             = 40
C.DANGER_REPEAT_SECONDS      = 30
C.DANGER_SOLO_M              = 15
C.DANGER_CONTACT_WEIGHT      = 0.0    -- was 0.5: a touch between cars says nothing about the corner
-- Cars running into a crash that happened at the same place this recently add nothing: one pile-up used
-- to fill a zone to its maximum and the class braked early there for good.
C.DANGER_PILEUP_SECONDS      = 20
C.DANGER_MERGE_M             = 80
C.DANGER_MAX_WEIGHT          = 3.0
C.DANGER_FADE                = 0.7
C.DANGER_MIN_WEIGHT          = 0.3
C.DANGER_BEFORE_M            = 180    -- was 300
C.DANGER_AFTER_M             = 40     -- was 80
C.DANGER_FULL_WEIGHT         = 3.0
C.DANGER_OTHER_CLASS         = 0.5
C.DANGER_CAUTION             = 0.10   -- was 0.35
C.DANGER_BRAKE               = 0.03   -- was 0.06
C.DANGER_TYRE                = 0.02   -- was 0.06
C.DANGER_NO_BOOST            = 0.9
C.HAI_START_OBSTACLE_SECONDS = 12
-- Crash ahead (ai/racecraft.lua HazardCap, every race): a car under HAZARD_KMH within HAZARD_M
-- ahead caps the top speed of a car closing on it (OBSTACLE_CLOSING_KMH) so it can brake at
-- HAZARD_DECEL m/s2 down to HAZARD_PASS_KMH by the time it gets there.
C.HAI_HAZARD_KMH             = 15     -- was 30: cars crawling through a chicane queue slowed the field
C.HAI_HAZARD_M               = 150    -- was 350: the whole field lifted for every off, like a local yellow
C.HAI_HAZARD_LAT             = 0.5    -- hazard within this much of the car's lateral position (-1..1 across the track)
C.HAI_HAZARD_DECEL           = 7.0
C.HAI_HAZARD_PASS_KMH        = 60
-- A car in trouble (ai/field.lua) also counts as a hazard, from the moment the crash starts: the
-- stopped-car rule alone fired with the follower 6-20 m away and the pack piled into it. Closing speed
-- needed for either kind of hazard: HAZARD_CLOSING_KMH.
C.HAI_HAZARD_CLOSING_KMH     = 25
-- Trouble: above TROUBLE_MIN_KMH, heading more than ~40 degrees off the direction of travel (cos <
-- TROUBLE_SLIP_COS; a spin, or going backwards) or a smoothed deceleration over TROUBLE_DECEL_KMHS
-- (about 3.7 g: an impact, harder than any braking). Latched for TROUBLE_HOLD_SECONDS.
C.HAI_TROUBLE_MIN_KMH        = 15
C.HAI_TROUBLE_SLIP_COS       = 0.77
C.HAI_TROUBLE_DECEL_KMHS     = 130
C.HAI_TROUBLE_HOLD_SECONDS   = 3.0
-- Defending: an attacker within DEFEND_GAP_M behind, closing by DEFEND_CLOSING_KMH and pulling out of line (DEFEND_PULL_LAT of the
-- track width) is covered once per attacker per lap, with the driver's defend probability: the car
-- moves DEFEND_OFFSET_M towards the attacker's side at DEFEND_RATE_MPS, holds at most
-- DEFEND_MAX_SECONDS, never under braking or with a turn closer than DEFEND_TURN_M.
-- Off: covering moves put the car behind (which does not react to them) into the defender.
C.HAI_DEFEND_ENABLED         = false
-- The player's moves are covered even with DEFEND_ENABLED off (the player reacts to it), from
-- PLAYER_GAP_M behind and with the driver's defend chance times PLAYER_MULT.
C.HAI_DEFEND_PLAYER          = true
C.HAI_DEFEND_PLAYER_GAP_M    = 18
C.HAI_DEFEND_PLAYER_MULT     = 1.3
C.HAI_DEFEND_GAP_M           = 14
C.HAI_DEFEND_CLOSING_KMH     = 3
C.HAI_DEFEND_PULL_LAT        = 0.12
C.HAI_DEFEND_OFFSET_M        = 1.6
C.HAI_DEFEND_RATE_MPS        = 1.0
C.HAI_DEFEND_MAX_SECONDS     = 4.0
C.HAI_DEFEND_TURN_M          = 60
-- Slipstream: within TOW_MIN_M..TOW_MAX_M behind a car on its line, over TOW_KMH on a straight
-- (no turn within TOW_STRAIGHT_M), after TOW_SECONDS the follower drops TOW_CAUTION of caution.
C.HAI_TOW_MIN_M              = 6
C.HAI_TOW_MAX_M              = 40
C.HAI_TOW_KMH                = 150
C.HAI_TOW_STRAIGHT_M         = 150
C.HAI_TOW_SECONDS            = 1.0
C.HAI_TOW_CAUTION            = 0.0    -- was 0.12: followers arrived in the braking zone too close
-- Dirty air: within DIRTY_GAP_M behind a car through a turn (closer than DIRTY_TURN_M, sharper than
-- DIRTY_TURN_DEG) the follower loses DIRTY_LEVEL and gains DIRTY_CAUTION.
C.HAI_DIRTY_GAP_M            = 20
C.HAI_DIRTY_TURN_M           = 60
C.HAI_DIRTY_TURN_DEG         = 20
C.HAI_DIRTY_LEVEL            = 0.0     -- was 0.01: slower because it follows closely = it never gets by
C.HAI_DIRTY_CAUTION          = 0.08
-- Final laps: in the last FINAL_LAPS laps (at most FINAL_SHARE of the race) a driver with a rival of
-- its class within FINAL_RANGE_M gains FINAL_AGGRESSION and defends FINAL_DEFEND_MULT more often.
C.HAI_FINAL_LAPS             = 3
C.HAI_FINAL_SHARE            = 0.2
C.HAI_FINAL_RANGE_M          = 80
C.HAI_FINAL_AGGRESSION       = 0.15
C.HAI_FINAL_DEFEND_MULT      = 1.4
-- Front radar: time to contact with the car ahead on the line under RADAR_WARN_TTC adds caution (up
-- to RADAR_CAUTION); under RADAR_LIFT_TTC, closing by at least RADAR_LIFT_CLOSING_KMH, the throttle
-- is limited to RADAR_LIFT_THROTTLE.
C.HAI_RADAR_WARN_TTC         = 2.5
C.HAI_RADAR_LIFT_TTC         = 1.2
C.HAI_RADAR_CAUTION          = 0.3
C.HAI_RADAR_LIFT_THROTTLE    = 0.35
C.HAI_RADAR_RANGE_M          = 80
-- Following into a braking zone closer than BRAKE_GAP_S: up to BRAKE_GAP_CAUTION more caution.
C.HAI_BRAKE_GAP_S            = 0.6
C.HAI_BRAKE_GAP_CAUTION      = 0.6
C.HAI_BRAKE_GAP_MIN_KMH      = 120
C.HAI_RADAR_LIFT_CLOSING_KMH = 15
-- Obstacle avoidance: a car under OBSTACLE_KMH (START_OBSTACLE_KMH during the start calm) and at
-- least OBSTACLE_CLOSING_KMH slower, within OBSTACLE_M ahead near the car's line, is gone round on the free side, AVOID_OFFSET_M at AVOID_RATE_MPS, with AVOID_CAUTION.
C.HAI_OBSTACLE_KMH           = 25
C.HAI_START_OBSTACLE_KMH     = 10
C.HAI_OBSTACLE_CLOSING_KMH   = 40
C.HAI_OBSTACLE_M             = 150
C.HAI_OBSTACLE_LAT           = 0.35
-- A slow car (not stopped, not in trouble) within CORNER_M of a turn sharper than CORNER_DEG, or
-- within QUEUE_M of another slow car, is corner traffic and not avoided. An avoid move is not started
-- towards a car within ALONGSIDE_M on that side.
C.HAI_OBSTACLE_CORNER_M      = 60
C.HAI_OBSTACLE_CORNER_DEG    = 25
C.HAI_OBSTACLE_QUEUE_M       = 30
C.HAI_AVOID_ALONGSIDE_M      = 10
C.HAI_AVOID_OFFSET_M         = 3.5    -- offset when the track has no side data
-- With side data the offset is worked out from where the wreck sits: AVOID_CLEAR_M centre to centre
-- past it (a car sideways is ~4.5 m long), at least AVOID_MIN_M, at most AVOID_MAX_M, never closer than
-- AVOID_EDGE_MARGIN_M to the edge; the side with room wins. A wreck blocks the path when it sits within
-- AVOID_BLOCK_M of the car's line. A car under OBSTACLE_STOPPED_KMH is an obstacle at any closing
-- speed, and one the car has sat behind (both crawling, nose to tail) for AVOID_WAIT_SECONDS too. A car
-- in trouble (spinning, crashing) is avoided when closing by AVOID_TROUBLE_CLOSING_KMH. Avoidance holds
-- until the car is past (AVOID_PAST_M once level).
C.HAI_AVOID_CLEAR_M          = 3.6
C.HAI_AVOID_MIN_M            = 2.5
C.HAI_AVOID_MAX_M            = 6.5
C.HAI_AVOID_EDGE_MARGIN_M    = 0.6
C.HAI_AVOID_BLOCK_M          = 3.0
C.HAI_OBSTACLE_STOPPED_KMH   = 8
C.HAI_AVOID_WAIT_SECONDS     = 1.5
C.HAI_AVOID_TROUBLE_CLOSING_KMH = 15
C.HAI_AVOID_PAST_M           = 7
-- A wreck that moves across is gone round on the other side while it is SWITCH_M or more away.
C.HAI_AVOID_SWITCH_M         = 20
C.HAI_AVOID_SWITCH_SECONDS   = 2.0
C.HAI_AVOID_RATE_MPS         = 2.5
C.HAI_AVOID_CAUTION          = 0.6
-- Practice / qualifying yield: a car with a faster car closing by YIELD_CLOSING_KMH within
-- YIELD_GAP_M behind moves YIELD_OFFSET_M aside and lifts YIELD_LEVEL until it has gone by.
C.HAI_YIELD_GAP_M            = 60
C.HAI_YIELD_CLOSING_KMH      = 8
C.HAI_YIELD_OFFSET_M         = 2.5
C.HAI_YIELD_RATE_MPS         = 1.2
C.HAI_YIELD_LEVEL            = 0.03
C.HAI_YIELD_MAX_SECONDS      = 10
-- Pit strategy (race only): each AI stops when its fuel (with FUEL_RESERVE_LAPS spare) or its tyres
-- (front wear reaching its strategist's TYRE_STOP_WEAR) will not last the next lap, unless the race
-- ends first. Strategists: "early" stops EARLY_LAPS sooner and undercuts a class rival within
-- UNDERCUT_GAP_S ahead, "late" stretches LATE_LAPS longer on fuel-safe tyres. No stop in the last
-- NO_STOP_LAPS laps, on the first lap, or under a yellow / safety car.
C.HAI_FUEL_RESERVE_LAPS      = 0.6
C.HAI_FUEL_MARGIN            = 1.05
C.HAI_TYRE_STOP_WEAR         = { early = 0.26, normal = 0.30, late = 0.35 }
C.HAI_EARLY_LAPS             = 1
C.HAI_LATE_LAPS              = 1
C.HAI_UNDERCUT_GAP_S         = 2.5
C.HAI_UNDERCUT_LAPS          = 3
C.HAI_NO_STOP_LAPS           = 2

-- Safety car (safetycar/safetycar.lua): placed AHEAD_M in front of the first row of the first class,
-- leads the formation lap at the race cars' formation speed, slowing when the leader is more than
-- WAIT_START_M behind (down to the single-file wait speed at WAIT_FULL_M).
C.SAFETY_CAR_AHEAD_M         = 50
-- Safety car top speed = formation speed * this, so the pole car (which now follows it) never has to run flat out.
C.SAFETY_CAR_SPEED_FACTOR    = 1.1
C.SAFETY_CAR_WAIT_START_M    = 120
C.SAFETY_CAR_WAIT_FULL_M     = 320
-- The field is held until the safety car is above RELEASE_SPEED_KMH (or MAX_SECONDS after it started).
C.SAFETY_CAR_RELEASE_SPEED_KMH = 20
-- The car is re-placed while it is further than TOLERANCE_M from its spot; the field waits at most
-- PLACE_MAX_SECONDS after the formation starts for it to be in position.
C.SAFETY_CAR_PLACE_TOLERANCE_M = 20
C.SAFETY_CAR_PLACE_MAX_SECONDS = 4
-- Retirement: the safety car drives into the pit lane (AI pit request) when the field is in double file,
-- keeps leading until it gets there, and is teleported to the pits only as a fallback after TIMEOUT.
C.SAFETY_CAR_PIT_TIMEOUT_SECONDS = 240
C.SAFETY_CAR_PIT_SPEED_KMH = 80
C.SAFETY_CAR_PARK_MAX_SECONDS = 25
C.SAFETY_CAR_RELEASE_MAX_SECONDS = 6
-- The pole car following the safety car never runs faster than it can and still settle FOLLOW_GAP_M
-- behind it at the safety car's current speed, braking at FOLLOW_DECEL (m/s^2). The plain catch-up
-- spacing used the formation speed instead of the safety car's, so right after the launch (while the
-- safety car was still ramping up) the pole car ran ~100 km/h and drove past it.
C.SAFETY_CAR_FOLLOW_GAP_M    = 30
C.SAFETY_CAR_FOLLOW_DECEL    = 2.5

-- The dashboard watches these subfolders and derives the session type from the
-- folder name, so every file must be named yyMMdd-HHmmss.json, or quick-race-yyMMdd-HHmmss.json
-- for the result of a quick race (see QUICK_RACE_FILE_PREFIX).
C.SUBFOLDER_PRACTICE   = "practice"
C.SUBFOLDER_QUALIFYING = "qualifying"
C.SUBFOLDER_RACE       = "race"

-- Result files of a quick race start with this, so the dashboard files them in the quick race history
-- instead of importing them into a championship race.
C.QUICK_RACE_FILE_PREFIX = "quick-race-"

-- ac.StateSession.type and ac.SimState.raceSessionType are ac.SessionType enums, which
-- survive the end of a session. The session *name* does not, which is why the export
-- used to fail whenever the car returned to the pits. Values are hardcoded as a fallback
-- for CSP builds that do not expose the enum table.
C.SESSION_TYPE_PRACTICE = (ac.SessionType and ac.SessionType.Practice) or 1
C.SESSION_TYPE_QUALIFY  = (ac.SessionType and ac.SessionType.Qualify) or 2
C.SESSION_TYPE_RACE     = (ac.SessionType and ac.SessionType.Race) or 3
C.SESSION_TYPE_HOTLAP   = (ac.SessionType and ac.SessionType.Hotlap) or 4


-- Crash guard (crashguard/crashguard.lua): an AI car that crashes into the pits is held there for
-- PIT_HOLD_SECONDS of race time, repaired and sent back out; the second crash locks it in the pit
-- lane for the rest of the race. A car that turns up in the pits TELEPORT_M or more from where the
-- previous scan saw it was teleported there (nothing drives that far in SCAN_SECONDS).
C.CRASH_GUARD_ENABLED       = true
C.CRASH_MAX_PIT_TRIPS       = 2      -- the Nth crash locks the car (1st = repaired and released)
C.CRASH_MIN_HAZARD_SECONDS  = 8.0    -- stopped/slow this long on track before the pits = a crash, not a pit stop
C.CRASH_SCAN_SECONDS        = 0.5
C.CRASH_PIT_HOLD_SECONDS    = 240.0
C.CRASH_TELEPORT_M          = 100.0
-- A repaired car is watched until it has left the pits: standing this long (not for its service or a
-- driver change), it is sent out again, every RESET_EVERY-th time after a fresh teleport to its box.
C.CRASH_EXIT_STILL_SECONDS  = 10.0
C.CRASH_EXIT_STILL_KMH      = 3.0
C.CRASH_EXIT_SERVICE_SECONDS = 60.0  -- a service that takes longer than this hangs
C.CRASH_EXIT_RESET_EVERY    = 3

-- Visible car limit (src/visible_cars.lua): the lowest number the player can choose, and the default.
C.VISIBLE_CARS_MIN = 10

-- Pit stop animation (src/pit/pit_stop.lua): the visible car goes up on its jacks while it is
-- serviced; the player's car is then turned towards the pit lane in the air, and dropped (free fall).
C.PIT_JACK_ENABLED      = true
C.PIT_JACK_LIFT         = 0.15    -- m
C.PIT_JACK_SPEED        = 0.05    -- m/s going up
C.PIT_SERVICE_GAP       = 0.4     -- s without tyres, fuel or repairs going on = the service is over
C.PIT_EXIT_ANGLE_DEG    = 47.0    -- nose towards the driving lane, from the direction of the box
C.PIT_TURN_SECONDS      = 3.0

-- Driver changes (src/drivers/): only for cars the dashboard sent a crew for, and only when it sent a
-- longest stint (none for races up to 30 minutes).
C.DRIVER_CHANGE_SECONDS       = 12.0   -- s a change takes with the car standing in its box
C.DRIVER_CHANGE_SPREAD        = 4.0    -- up to this much longer for an AI crew
C.DRIVER_CHOICE_SECONDS       = 60.0   -- the car is held in its box at most this long for the choice of a due change
C.DRIVER_PENALTY_SECONDS      = 30     -- for passing the limit, and again for every further lap
C.DRIVER_PENALTY_MAX          = 120    -- a car that reaches this is disqualified: last in class, no points
C.DRIVER_WARN_LAPS            = 2.0    -- the human is told to pit when this many laps are left in the stint
C.DRIVER_FALLBACK_LAP_SECONDS = 130.0  -- until a car has a lap time
C.DRIVER_EARLY_SHARE          = 0.5    -- an AI car in the pits anyway changes after this share of the longest stint
C.DRIVER_STOPS_SHARE          = 0.12   -- this share of the field is called in at the same time; more in a short race
C.DRIVER_STOPS_MIN            = 2
C.DRIVER_NOTICE_SECONDS       = 6.0
C.DRIVER_FINISH_FREE_SECONDS  = 600.0  -- with this much of the race left nobody has to change any more: no warning, no AI stop, no penalty

return C

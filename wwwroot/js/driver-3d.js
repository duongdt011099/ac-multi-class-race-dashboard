// The 3D racing drivers of the career (Components/Features/Career/CareerDriverFigure.razor and CareerCrewFigures.razor),
// shown from the waist up with the helmet under one arm. Suit, gloves and helmet have no model file: they are described
// with distance functions (how far is a point from the surface), turned into triangles once per visit, and painted in the
// shader, so another driver only needs other colours. Heads and hair come from models/drivers (see SOURCES.md there).
// Without WebGL 2 the drawing underneath stays visible. Units are metres; y is up and the driver looks along +z.
window.wecDriver3d = (function () {
    var BODY = 0, ARM = 1, GLOVE = 2, HELMET = 3, VISOR = 4, BLACK = 5;

    // ---------- Shapes ----------

    function mix(a, b, t) { return a + (b - a) * t; }
    // Math.hypot is many times slower, and this runs millions of times.
    function length(x, y, z) { return Math.sqrt(x * x + y * y + (z === undefined ? 0 : z * z)); }
    function clamp(v, lo, hi) { return v < lo ? lo : v > hi ? hi : v; }
    function smooth(lo, hi, v) { var t = clamp((v - lo) / (hi - lo), 0, 1); return t * t * (3 - 2 * t); }

    // Union with a soft seam of width k.
    function join(a, b, k) {
        var h = Math.max(k - Math.abs(a - b), 0) / k;
        return Math.min(a, b) - h * h * k * 0.25;
    }

    // A limb: a line from a to b whose radius goes from ra to rb.
    function limb(x, y, z, a, b, ra, rb) {
        var dx = b[0] - a[0], dy = b[1] - a[1], dz = b[2] - a[2];
        var px = x - a[0], py = y - a[1], pz = z - a[2];
        var t = clamp((px * dx + py * dy + pz * dz) / (dx * dx + dy * dy + dz * dz), 0, 1);
        return length(px - dx * t, py - dy * t, pz - dz * t) - mix(ra, rb, t);
    }

    function ellipsoid(x, y, z, c, r) {
        var px = x - c[0], py = y - c[1], pz = z - c[2];
        var k0 = length(px / r[0], py / r[1], pz / r[2]);
        var k1 = length(px / (r[0] * r[0]), py / (r[1] * r[1]), pz / (r[2] * r[2]));
        return k1 < 1e-6 ? -Math.min(r[0], r[1], r[2]) : k0 * (k0 - 1) / k1;
    }

    // Intersection with a rounded edge.
    function meet(a, b, k) { return -join(-a, -b, k); }

    // Smooth noise, 0 to 1.
    var RANDOM = Float32Array.from({ length: 4096 }, function (_, i) { var v = Math.sin(i * 12.9898 + 1) * 43758.5453; return v - Math.floor(v); });
    function hash(x, y, z) { return RANDOM[(x * 73 + y * 179 + z * 1283) & 4095]; }
    function noise(x, y, z) {
        var ix = Math.floor(x), iy = Math.floor(y), iz = Math.floor(z), fx = x - ix, fy = y - iy, fz = z - iz;
        fx *= fx * (3 - 2 * fx); fy *= fy * (3 - 2 * fy); fz *= fz * (3 - 2 * fz);
        return mix(
            mix(mix(hash(ix, iy, iz), hash(ix + 1, iy, iz), fx), mix(hash(ix, iy + 1, iz), hash(ix + 1, iy + 1, iz), fx), fy),
            mix(mix(hash(ix, iy, iz + 1), hash(ix + 1, iy, iz + 1), fx), mix(hash(ix, iy + 1, iz + 1), hash(ix + 1, iy + 1, iz + 1), fx), fy), fz);
    }

    // Cloth that bunches up: soft round ridges with narrow valleys between them, never quite regular.
    // t is the distance along the cloth in metres, width that of one ridge.
    function ridges(t, width, x, y, z) {
        var bend = noise(x * 17 + 5, y * 17, z * 17) * 2.6 + Math.sin(x * 63 + y * 47 - z * 71) * 0.3;
        return (Math.abs(Math.sin(t * Math.PI / width + bend)) - 0.64) * (0.25 + 0.95 * noise(x * 11, y * 11 + 3, z * 11));
    }

    function trunk(x, y, z) {
        var d = limb(x / 1.13, y, z / 0.84, [0, 1.05, 0], [0, 1.33, 0], 0.11, 0.138) * 0.88;
        d = join(d, limb(x, y, z, [-0.126, 1.378, -0.012], [0.126, 1.378, -0.012], 0.06, 0.06), 0.09);
        // The shoulders rise towards the neck.
        d = join(d, limb(x / 1.25, y, z, [0, 1.35, -0.016], [0, 1.4, -0.018], 0.088, 0.066), 0.075);
        return join(d, ellipsoid(x, y, z, [0, 0.9, -0.005], [0.16, 0.19, 0.126]), 0.08);
    }

    function bodyFolds(x, y, z) {
        var side = Math.abs(x), d = 0;
        // Flat at the waistband.
        if (y > 0.985) {
            var loose = smooth(0.995, 1.035, y);
            // Pulled from the armpits to the middle, and pushed together above the waistband.
            d += 0.0052 * smooth(1.44, 1.34, y) * smooth(1.02, 1.16, y) * smooth(0.02, 0.12, side) * ridges(y - side * 0.75, 0.042, x, y, z);
            d += 0.0066 * loose * smooth(1.18, 1.06, y) * ridges(y + side * 0.12, 0.034, x, y, z);
        } else {
            d += 0.0042 * smooth(0.96, 0.88, y) * ridges(y + side * 0.9, 0.036, x, y, z);
            d += 0.0036 * smooth(0.975, 0.93, y) * ridges(y * 0.55 + x * 0.8, 0.06, x, y, z);
        }
        return d;
    }

    // Distance from the middle of the neck. The neck is flatter at the back and leans forward, and the collar follows it.
    function around(x, y, z) {
        var q = z + 0.014;
        return length(x, q < 0 ? q * Math.max(1.3 + (y - 1.44) * 6, 1) : q);
    }

    // The body without its collar; hollow where the neck goes in.
    function figure(x, y, z) {
        return meet(trunk(x, y, z), -Math.max(around(x, y, z) - 0.073, 1.435 - y), 0.004);
    }

    // The stand-up collar: a band around the neck, higher at the back, a little open at the throat.
    function collar(x, y, z) {
        var rise = y - 1.44, r = around(x, y, z), top = 1.496 - (z + 0.014) * 0.2;
        var throat = z > 0 ? 0.008 * smooth(0.022, 0, Math.abs(x)) : 0;
        var d = Math.abs(r - 0.0815 + rise * 0.04) - 0.0044 * (1 + 0.6 * smooth(0, -0.05, z + 0.014));
        // One end laps over the other in front.
        if (z > 0) d -= 0.0016 * smooth(-0.014, -0.01, x) * smooth(0.036, 0.032, x);
        return meet(d, Math.max(y - top + throat, 1.415 - y), 0.004);
    }

    function body(x, y, z) { return figure(x, y, z) + bodyFolds(x, y, z); }

    // Each arm: shoulder, elbow, wrist. One hangs down, the other reaches around the helmet.
    var DOWN = [[-0.17, 1.37, -0.012], [-0.236, 1.135, -0.028], [-0.25, 0.88, 0.05]];
    var HOLD = [[0.17, 1.37, -0.012], [0.36, 1.236, -0.052], [0.432, 1.026, 0.092]];

    function arm(points) {
        var s = points[0], e = points[1], w = points[2];
        return function (x, y, z) {
            var d = join(limb(x, y, z, s, e, 0.066, 0.056), limb(x, y, z, e, w, 0.056, 0.043), 0.022);
            // Into the shoulder, so the sleeve does not start as a ball.
            d = join(d, limb(x, y, z, s, [s[0] * 0.55, 1.386, -0.012], 0.062, 0.058), 0.03);
            // On top it runs smoothly into the body, whose own surface lies just above.
            return y > 1.33 ? join(d, trunk(x, y, z) + 0.004, 0.001 + 0.05 * smooth(1.35, 1.41, y)) : d;
        };
    }

    // The sleeve is pushed together inside the elbow and at the cuff, and hangs from the upper arm.
    function armFolds(points) {
        var where = sleeve(points), e = points[1];
        return function (x, y, z) {
            var at = where(x, y, z), t = at[0], elbow = smooth(0.17, 0.02, length(x - e[0], y - e[1], z - e[2]));
            return (0.0085 * elbow + 0.0045 * smooth(0.7, 0.92, t) + 0.0026) * ridges(t * 0.62 + at[1] * 0.012, 0.03, x, y, z)
                + 0.0045 * smooth(0.02, 0.12, t) * ridges(t * 0.62 - at[1] * 0.05, 0.062, x + 3, y, z);
        };
    }

    function cloth(plain, folds) { return function (x, y, z) { var d = plain(x, y, z); return Math.abs(d) > 0.03 ? d : d + folds(x, y, z); }; }

    // Where a point is along the sleeve (0 shoulder, 1 wrist) and how far it faces away from the body.
    function sleeve(points) {
        var s = points[0], e = points[1], w = points[2], out = s[0] < 0 ? -1 : 1;
        return function (x, y, z) {
            var upper = limb(x, y, z, s, e, 0.076, 0.063) < limb(x, y, z, e, w, 0.063, 0.046);
            var a = upper ? s : e, b = upper ? e : w;
            var dx = b[0] - a[0], dy = b[1] - a[1], dz = b[2] - a[2];
            var t = clamp(((x - a[0]) * dx + (y - a[1]) * dy + (z - a[2]) * dz) / (dx * dx + dy * dy + dz * dz), 0, 1);
            // Straight out from the bone, so that folds in the cloth do not bend the stripes.
            var n = [x - a[0] - dx * t, y - a[1] - dy * t, z - a[2] - dz * t], l = length(n[0], n[1], n[2]) || 1;
            n = [n[0] / l, n[1] / l, n[2] / l];
            // The outside of the upper arm becomes the front of the forearm.
            var facing = upper ? mix(n[0] * out, n[0] * out * 0.8 + n[2] * 0.6, t) : mix(n[0] * out * 0.8 + n[2] * 0.6, n[2], smooth(0, 0.3, t));
            return [upper ? t * 0.42 : 0.42 + t * 0.58, facing];
        };
    }

    // The hand lies against the side of the helmet, with the fingers around its lower edge.
    function glove(x, y, z) {
        x += 0.021;
        var d = limb(x, y, z, [0.45, 1.034, 0.086], [0.444, 0.992, 0.108], 0.045, 0.043);
        for (var i = 0; i < 4; i++) {
            var away = 0.082 + i * 0.0235, low = i === 0 || i === 3 ? 0.004 : 0;
            var finger = limb(x, y, z, [0.442, 0.985, away + 0.004], [0.418, 0.938 + low, away + 0.012], 0.0155, 0.014);
            finger = join(finger, limb(x, y, z, [0.418, 0.938 + low, away + 0.012], [0.372, 0.922 + low, away + 0.012], 0.014, 0.012), 0.006);
            d = join(d, finger, 0.007);
        }
        var thumb = join(limb(x, y, z, [0.448, 1.02, 0.118], [0.428, 1.03, 0.158], 0.021, 0.0165), limb(x, y, z, [0.428, 1.03, 0.158], [0.396, 1.024, 0.184], 0.0165, 0.013), 0.008);
        return join(d, thumb, 0.012);
    }

    // Where the helmet is held: its middle, and how far it is turned outwards. The shader undoes this to paint it.
    var HELD = [0.278, 1.082, 0.062], AT = [0, 1.7, 0], TURN = 0.3;
    function held(f) {
        var c = Math.cos(TURN), s = Math.sin(TURN);
        return function (x, y, z) { x -= HELD[0]; z -= HELD[2]; return f(x * c - z * s, y - HELD[1] + AT[1], x * s + z * c); };
    }

    function shell(x, y, z) {
        var d = ellipsoid(x, y, z, [0, 1.71, -0.01], [0.129, 0.142, 0.152]);
        // The chin bar juts out.
        d = join(d, ellipsoid(x, y, z, [0, 1.63, 0.046], [0.097, 0.07, 0.124]), 0.05);
        return d;
    }

    // What sits on the shell: the spoiler at the back and the air scoops on top.
    function fittings(x, y, z) {
        var side = Math.abs(x);
        var wing = meet(Math.abs(shell(x, y, z) - 0.009 - 0.022 * smooth(1.79, 1.745, y)) - 0.0052, Math.max(side - 0.062, y - 1.8, 1.742 - y, z + 0.05), 0.006);
        return Math.min(wing, ellipsoid(side, y, z, [0.04, 1.834, 0.036], [0.015, 0.011, 0.036]));
    }

    function helmet(x, y, z) {
        // Open at the bottom, with a rounded rim.
        return join(meet(shell(x, y, z), 1.566 + z * 0.06 - y, 0.02), fittings(x, y, z), 0.008);
    }

    // The eye opening, measured on the shell: across is the way around it from the middle.
    function opening(x, y, z) {
        var across = Math.abs(Math.atan2(x, z + 0.008)) * 0.14, drop = 0.018 * smooth(0.05, 0.2, across);
        var qx = across - 0.172, qy = Math.abs(y - 1.708 - drop * 0.4) - (0.033 - drop * 0.6);
        return length(Math.max(qx, 0), Math.max(qy, 0)) + Math.min(Math.max(qx, qy), 0) - 0.014;
    }

    function visor(x, y, z) {
        var s = shell(x, y, z);
        return Math.max(s - 0.0048, -(s + 0.008), opening(x, y, z));
    }

    function trimmings(x, y, z) {
        var s = shell(x, y, z), side = Math.abs(x);
        var gasket = Math.max(s - 0.0022, -(s + 0.008), opening(x, y, z) - 0.007);
        var pivot = Math.max(length(y - 1.712, z - 0.006) - 0.017, Math.abs(side - 0.13) - 0.007);
        // The posts the neck brace is clipped to.
        var post = ellipsoid(side, y, z, [0.121, 1.652, -0.05], [0.012, 0.011, 0.011]);
        return Math.min(gasket, pivot, post);
    }

    var PARTS = [
        { kind: BODY, f: cloth(figure, bodyFolds), plain: figure, folds: bodyFolds, lo: [-0.27, 0.8, -0.21], hi: [0.27, 1.52, 0.21], cell: 0.0056 },
        { kind: BODY, f: collar, lo: [-0.1, 1.4, -0.12], hi: [0.1, 1.54, 0.09], cell: 0.0027 },
        { kind: ARM, f: cloth(arm(DOWN), armFolds(DOWN)), plain: arm(DOWN), folds: armFolds(DOWN), uv: sleeve(DOWN), lo: [-0.37, 0.8, -0.12], hi: [-0.03, 1.49, 0.12], cell: 0.0048 },
        { kind: ARM, f: cloth(arm(HOLD), armFolds(HOLD)), plain: arm(HOLD), folds: armFolds(HOLD), uv: sleeve(HOLD), lo: [0.03, 0.95, -0.14], hi: [0.53, 1.49, 0.17], cell: 0.0048 },
        { kind: GLOVE, f: glove, uv: function (x, y, z) { return [y, z]; }, lo: [0.33, 0.89, 0.02], hi: [0.51, 1.09, 0.22], cell: 0.0036 },
        { kind: HELMET, f: held(helmet), lo: [0.12, 0.92, -0.16], hi: [0.5, 1.24, 0.27], cell: 0.0042 },
        { kind: VISOR, f: held(visor), lo: [0.12, 1.02, -0.13], hi: [0.5, 1.17, 0.27], cell: 0.0029 },
        { kind: BLACK, f: held(trimmings), lo: [0.12, 1.0, -0.14], hi: [0.5, 1.17, 0.27], cell: 0.0029 }
    ];

    // ---------- Triangles ----------

    // Surface nets: one point in every cell the surface passes through, neighbours joined into quads.
    function mesh(part, out) {
        var f = part.f, c = part.cell, lo = part.lo, STEP = 4;
        var n = [0, 1, 2].map(function (i) { return Math.ceil((part.hi[i] - lo[i]) / c / STEP) * STEP + 1; });
        var nx = n[0], ny = n[1], nz = n[2], row = nx, layer = nx * ny;
        var values = new Float32Array(layer * nz), ids = new Int32Array(layer * nz).fill(-1);
        var reach = c * STEP * 1.75, half = c * STEP / 2, x, y, z, i;

        // Whole blocks far from the surface only need their sign.
        for (var bz = 0; bz < nz; bz += STEP) for (var by = 0; by < ny; by += STEP) for (var bx = 0; bx < nx; bx += STEP) {
            var middle = f(lo[0] + bx * c + half, lo[1] + by * c + half, lo[2] + bz * c + half);
            var away = Math.abs(middle) > reach;
            for (z = bz; z < Math.min(bz + STEP, nz); z++) for (y = by; y < Math.min(by + STEP, ny); y++) for (x = bx; x < Math.min(bx + STEP, nx); x++) {
                values[x + y * row + z * layer] = away ? middle : f(lo[0] + x * c, lo[1] + y * c, lo[2] + z * c);
            }
        }

        var corners = [0, 1, row, row + 1, layer, layer + 1, layer + row, layer + row + 1];
        var edges = [[0, 1], [2, 3], [4, 5], [6, 7], [0, 2], [1, 3], [4, 6], [5, 7], [0, 4], [1, 5], [2, 6], [3, 7]];

        for (z = 0; z < nz - 1; z++) for (y = 0; y < ny - 1; y++) for (x = 0; x < nx - 1; x++) {
            var at = x + y * row + z * layer, inside = 0;
            for (i = 0; i < 8; i++) if (values[at + corners[i]] < 0) inside++;
            if (inside === 0 || inside === 8) continue;

            var sx = 0, sy = 0, sz = 0, count = 0;
            for (i = 0; i < 12; i++) {
                var a = edges[i][0], b = edges[i][1], va = values[at + corners[a]], vb = values[at + corners[b]];
                if ((va < 0) === (vb < 0)) continue;
                var t = va / (va - vb);
                sx += mix(a & 1, b & 1, t); sy += mix(a >> 1 & 1, b >> 1 & 1, t); sz += mix(a >> 2, b >> 2, t);
                count++;
            }

            var p = [lo[0] + (x + sx / count) * c, lo[1] + (y + sy / count) * c, lo[2] + (z + sz / count) * c];
            var g = gradient(f, p, c * 0.6), d = f(p[0], p[1], p[2]);
            // One step onto the true surface keeps small shapes crisp.
            if (Math.abs(d) < c) { p[0] -= g[0] * d; p[1] -= g[1] * d; p[2] -= g[2] * d; }
            ids[at] = out.count++;
            var uv = part.uv ? part.uv(p[0], p[1], p[2]) : [0, 0];
            out.vertices.push(p[0], p[1], p[2], g[0], g[1], g[2], uv[0], uv[1], 1, part.kind);
        }

        for (z = 1; z < nz - 1; z++) for (y = 1; y < ny - 1; y++) for (x = 1; x < nx - 1; x++) {
            var o = x + y * row + z * layer, sign = values[o] < 0;
            if (sign !== values[o + 1] < 0) quad(o, row, layer);
            if (sign !== values[o + row] < 0) quad(o, 1, layer);
            if (sign !== values[o + layer] < 0) quad(o, 1, row);
        }

        function quad(o, u, v) {
            var a = ids[o], b = ids[o - u], c = ids[o - v], d = ids[o - u - v];
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            out.indices.push(a, b, d, a, d, c);
        }
    }

    function gradient(f, p, h) {
        var x = f(p[0] + h, p[1], p[2]) - f(p[0] - h, p[1], p[2]);
        var y = f(p[0], p[1] + h, p[2]) - f(p[0], p[1] - h, p[2]);
        var z = f(p[0], p[1], p[2] + h) - f(p[0], p[1], p[2] - h);
        var l = length(x, y, z) || 1;
        return [x / l, y / l, z / l];
    }

    // Soft shade in folds and where the arms lie on the chest: look a little way out from the surface.
    async function shade(out) {
        var v = out.vertices, steps = [0.018, 0.045, 0.09, 0.15];
        for (var i = 0; i < v.length; i += 10) {
            var dark = 0;
            for (var s = 0; s < steps.length; s++) {
                var h = steps[s], x = v[i] + v[i + 3] * h, y = v[i + 1] + v[i + 4] * h, z = v[i + 2] + v[i + 5] * h, d = h;
                for (var p = 0; p < PARTS.length && d > 0; p++) {
                    var part = PARTS[p], lo = part.lo, hi = part.hi;
                    if (x < lo[0] - h || y < lo[1] - h || z < lo[2] - h || x > hi[0] + h || y > hi[1] + h || z > hi[2] + h) continue;
                    d = Math.min(d, (part.plain || part.f)(x, y, z));
                }
                dark += (h - Math.max(d, 0)) / h * [0.2, 0.28, 0.3, 0.22][s];
            }
            // The valleys between folds lie in shade.
            var own = PARTS.find(function (q) { return q.kind === v[i + 9] && q.folds && (q.kind !== ARM || Math.abs(q.plain(v[i], v[i + 1], v[i + 2])) < 0.02); });
            if (own) dark += clamp(own.folds(v[i], v[i + 1], v[i + 2]) * 62, -0.12, 0.4);
            v[i + 8] = clamp(1 - dark, 0.08, 1);
            if (i % 100000 === 0) await pause();
        }
    }

    var shape = null;

    function pause() { return new Promise(function (r) { setTimeout(r, 0); }); }

    // Built part by part, with a breath in between so that the page keeps responding.
    function build() {
        if (shape) return shape;
        shape = (async function () {
            var out = { vertices: [], indices: [], count: 0 };
            for (var i = 0; i < PARTS.length; i++) {
                mesh(PARTS[i], out);
                await pause();
            }
            await shade(out);
            return { vertices: new Float32Array(out.vertices), indices: new Uint32Array(out.indices) };
        })();
        return shape;
    }

    // ---------- Heads ----------

    // models/drivers/heads.bin: a JSON table, then for every head its face, eyes, brows, lashes and each way to wear the
    // hair, already fitted to it. One point is x, y, z (16 bit), normal (8 bit) and texture place (16 bit).
    var heads = null;
    function loadHeads() {
        return heads = heads || fetch('models/drivers/heads.bin').then(function (r) {
            if (!r.ok) throw new Error('heads.bin ' + r.status);
            return r.arrayBuffer();
        }).then(function (data) {
            var size = new DataView(data).getUint32(0, true);
            return { table: JSON.parse(new TextDecoder().decode(new Uint8Array(data, 4, size))), data: data, start: 4 + size };
        }).catch(function (e) { heads = null; throw e; });
    }

    // Heads are a little larger than life, which suits the padded shoulders of the suit; the neck stays inside the collar.
    function place(points, scale, skin) {
        for (var i = 0; i < points.length; i += 8) {
            var x = points[i] * scale, y = points[i + 1] * scale + 1.6, z = points[i + 2] * scale, by = smooth(1.44, 1.53, y);
            x += x * 0.11 * by; z += z * 0.11 * by; y += ((y - 1.5) * 0.11 + 0.014) * by;
            if (skin) {
                // Only the neck: whatever lies further forward or higher is chin and jaw.
                var out = length(x, z + 0.014), most = 0.0705 + 0.14 * smooth(1.503, 1.56, y);
                most = mix(most, Math.max(most, out), smooth(0.076, 0.092, z));
                // At the sides, where the neck widens into the shoulders, it goes down into the collar.
                y -= (0.08 * smooth(1.5, 1.47, y) + 5 * clamp(out - most, 0, 0.02)) * smooth(1.53, 1.505, y) * smooth(0.045, 0.02, z);
                if (out > most) { x *= most / out; z = (z + 0.014) * most / out - 0.014; }
            }
            points[i] = x / scale; points[i + 1] = (y - 0.004 * by - 1.6) / scale; points[i + 2] = z / scale;
        }
    }

    function clothed(x, y, z) { return Math.min(trunk(x, y, z), limb(x, y, z, [0, 1.4, -0.014], [0, 1.425, -0.018], 0.088, 0.086)); }

    // Long hair lies on the suit instead of running through it.
    function drape(points, scale) {
        for (var i = 0; i < points.length; i += 8) {
            var p = [points[i] * scale, points[i + 1] * scale + 1.6, points[i + 2] * scale];
            if (p[1] > 1.52) continue;
            for (var n = 0; n < 3; n++) {
                var d = clothed(p[0], p[1], p[2]) - 0.01;
                if (d > 0) break;
                var g = gradient(clothed, p, 0.004);
                p[0] -= g[0] * d; p[1] -= g[1] * d; p[2] -= g[2] * d;
            }
            points[i] = p[0] / scale; points[i + 1] = (p[1] - 1.6) / scale; points[i + 2] = p[2] / scale;
        }
    }

    var IMAGES = { eye: 'eye', brow: 'brow', lash: 'lash' };

    // The buffers and pictures of one canvas, made when a driver first needs them.
    function wardrobe(gl, file, changed) {
        var table = file.table, meshes = {}, pictures = {};
        return {
            scale: table.scale,
            has: function (face) { return !!table.heads[face]; },
            mesh: function (face, part) {
                var key = face + part, info = table.meshes[part];
                if (meshes[key]) return meshes[key];
                var points = new Int16Array(file.data.slice(file.start + table.heads[face][part], file.start + table.heads[face][part] + info.verts * 16));
                place(points, table.scale, part === 'head');
                if (/^(long|pony|bob)/.test(part)) drape(points, table.scale);
                var array = gl.createVertexArray();
                gl.bindVertexArray(array);
                gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
                gl.bufferData(gl.ARRAY_BUFFER, points, gl.STATIC_DRAW);
                gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
                gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array(file.data, file.start + info.index, info.count), gl.STATIC_DRAW);
                gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.SHORT, false, 16, 0);
                gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.BYTE, true, 16, 8);
                gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 2, gl.UNSIGNED_SHORT, true, 16, 12);
                gl.bindVertexArray(null);
                return meshes[key] = { array: array, count: info.count };
            },
            // Null until the picture is there; the driver is drawn again then.
            picture: function (name) {
                if (name in pictures) return pictures[name];
                pictures[name] = null;
                var image = new Image();
                image.onload = function () {
                    if (gl.isContextLost()) return;
                    var made = gl.createTexture();
                    gl.bindTexture(gl.TEXTURE_2D, made);
                    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
                    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image);
                    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
                    gl.generateMipmap(gl.TEXTURE_2D);
                    var sharp = gl.getExtension('EXT_texture_filter_anisotropic');
                    if (sharp) gl.texParameteri(gl.TEXTURE_2D, sharp.TEXTURE_MAX_ANISOTROPY_EXT, 4);
                    pictures[name] = made;
                    changed();
                };
                image.src = 'models/drivers/' + (IMAGES[name] || name) + '.webp';
                return null;
            }
        };
    }

    // ---------- Drawing ----------

    // The studio the drivers stand in, for suits and faces alike.
    var ROOM = `
        // The studio the driver stands in: soft light from above, two tall lamps and a low rim light.
        vec3 room(vec3 r, float blur) {
            vec3 c = mix(vec3(.035, .04, .055), vec3(.26, .3, .38), smoothstep(-.5, 1., r.y));
            float a = atan(r.x, r.z);
            float lampA = smoothstep(.3 + blur, .12, abs(a + .85)) * smoothstep(-.35 - blur, .0, r.y) * smoothstep(.95 + blur, .6, r.y);
            float lampB = smoothstep(.16 + blur, .05, abs(a - 1.15)) * smoothstep(-.5 - blur, -.1, r.y) * smoothstep(.9 + blur, .5, r.y);
            float top = smoothstep(.72 - blur, .95, r.y);
            return c + vec3(1.9, 1.85, 1.75) * lampA + vec3(.9, 1.15, 1.6) * lampB + vec3(1.1) * top;
        }

        // Out of the light, and gone below the waist where nothing covers the cut.
        vec4 finish(vec3 c, float y, vec2 fade) {
            c = c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14);
            float a = smoothstep(fade.x, fade.y, y);
            return vec4(pow(clamp(c, 0., 1.), vec3(1. / 2.2)) * a, a);
        }`;

    function glsl(v) { return 'vec3(' + v.map(function (n) { return n.toFixed(4); }).join(',') + ')'; }
    var PLACE = '#define HELD ' + glsl(HELD) + '\n#define AT ' + glsl(AT) + '\n#define TURN ' + TURN.toFixed(4) + '\n';

    var VERTEX = `#version 300 es
        ${PLACE}        layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNormal; layout(location=2) in vec4 aData;
        uniform mat4 uView; uniform vec3 uAt; uniform float uYaw, uBreath, uFlip;
        out vec3 vObj, vPos, vNormal, vFace; out vec3 vData; flat out int vKind;
        mat3 turn(float a) { float c = cos(a), s = sin(a); return mat3(c, 0., -s, 0., 1., 0., s, 0., c); }
        void main() {
            vec3 p = aPos, n = aNormal; int kind = int(aData.w + .5);
            vObj = p; vFace = n; vData = aData.xyz; vKind = kind;
            if (kind >= 3) { vObj = turn(-TURN) * (p - HELD) + AT; vFace = turn(-TURN) * n; }
            vObj.x *= uFlip; vFace.x *= uFlip; p.x *= uFlip; n.x *= uFlip;
            float chest = smoothstep(.98, 1.3, p.y);
            p.z += uBreath * .005 * chest * step(0., p.z) * step(float(kind), 1.5);
            p.y += uBreath * .003 * chest;
            mat3 r = turn(uYaw);
            vPos = r * p + uAt; vNormal = r * n;
            gl_Position = uView * vec4(vPos, 1.);
        }`;

    var FRAGMENT = `#version 300 es
        ${PLACE}        precision highp float;
        in vec3 vObj, vPos, vNormal, vFace; in vec3 vData; flat in int vKind;
        uniform vec3 uSuit, uAccent, uTrim, uEye; uniform vec2 uFade; uniform int uStyle; uniform float uFlip; uniform sampler2D uText;
        out vec4 color;

        float line(float d, float w) { float a = fwidth(d) * .8; return 1. - smoothstep(w - a, w + a, abs(d)); }
        float above(float d) { float a = fwidth(d) * .8; return smoothstep(-a, a, d); }
        float box(vec2 p, vec2 c, vec2 h) { vec2 q = abs(p - c) - h; return above(-max(q.x, q.y)); }

        // One line of the lettering (0 is the name) in the rectangle at c.
        float words(vec2 p, vec2 c, vec2 h, float row) {
            vec2 u = (p - c) / h * .5 + .5;
            return u.x > 0. && u.x < 1. && u.y > 0. && u.y < 1. ? texture(uText, vec2(u.x, (row + 1. - u.y) / 4.)).a : 0.;
        }
        float inside(vec2 p, vec2 c, vec2 h) { return box(p, c, h); }
        float grain(vec2 p) { return fract(sin(dot(floor(p), vec2(12.9898, 78.233))) * 43758.5453); }

        // Elastic panels: dark and ribbed.
        vec3 stretch(vec3 c, float along) { return mix(uAccent * .35, vec3(.02), .5) * (.72 + .28 * smoothstep(-.6, .6, sin(along * 900.))); }

${ROOM}
        vec3 suit(vec3 p, vec3 n) {
            vec3 c = uSuit; float ax = abs(p.x);
            if (p.y > .985) {
                if (uStyle == 0) { float e = ax - .1 - (p.y - 1.) * .06; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .0035)); }
                else if (uStyle == 1) { float e = p.y - 1.25 - ax * .28; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e + .012, .005)); }
                else { float e = p.y - 1.27 - p.x * .95; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e + .02, .008)); }
                // Ribbed sides and lower back.
                float rib = max(above(.045 - abs(p.z)) * above(1.27 - p.y) * above(ax - .12), above(-p.z - .06) * above(1.1 - p.y));
                c = mix(c, stretch(c, p.y), rib);
                // Straps over the shoulders, to pull a driver out of the car by, sewn down along their edges.
                float strap = max(abs(p.z + .012) - .019, abs(ax - .122) - .036);
                if (n.y > .35) { c = mix(c, uAccent * .8, above(-strap)); c = mix(c, uTrim, line(strap + .003, .0011)); }
                // The collar: a seam at its foot, piping along the top, and the tab that closes it.
                float q = p.z + .014, round = length(vec2(p.x, q < 0. ? q * max(1.3 + (p.y - 1.44) * 6., 1.) : q)), top = 1.496 - (p.z + .014) * .2;
                float band = max(step(round, .0905) * step(1.436, p.y), step(round, .0765) * step(1.42, p.y));
                c = mix(c, uAccent, band); c = mix(c, uTrim, band * above(p.y - top + .0045 + .008 * smoothstep(.022, 0., ax) * step(0., p.z)));
                c *= 1. - .55 * line(round - .0925, .0016) * step(1.425, p.y) * (1. - band);
                if (p.z > .03) {
                    float tab = max(abs(p.x - .012) - .021, abs(p.y - 1.4585) - .0085);
                    c = mix(c, uAccent * .55 + .01, band * above(-tab)); c = mix(c, uTrim * .8, band * line(tab + .002, .0006));
                }
            } else {
                float e = min(.052 - abs(p.z), ax - .125);
                c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .004));
            }
            // The waistband, stitched on, with the name in the middle.
            float band = abs(p.y - .985) - .019;
            c = mix(c, uSuit, above(-band)); c *= 1. - .5 * line(band, .0011);
            c *= 1. - .3 * line(abs(p.y - .985) - .0155, .0007) * step(.35, fract(ax * 160.));
            // The zip under its flap, and stitched seams.
            if (n.z > 0. && p.y > 1.005) { c *= 1. - .6 * line(p.x - .008, .0011); c *= 1. - .25 * line(p.x + .008, .0009) * step(.4, fract(p.y * 160.)); }
            c *= 1. - .35 * line(ax - .168 + (p.y - 1.3) * .35, .0011) * step(1.27, p.y);
            if (n.z > .15) {
                float tag = box(p.xy, vec2(.079, 1.295), vec2(.046, .0145));
                c = mix(c, mix(vec3(.88), vec3(.015), words(p.xy, vec2(.079, 1.2945), vec2(.046, .0142), 0.)), tag);
                c = mix(c, uTrim, words(p.xy, vec2(-.079, 1.2945), vec2(.05, .0155), 1.));
                c = mix(c, uTrim, words(p.xy, vec2(0., .9845), vec2(.055, .0172), 0.));
                c = mix(c, uTrim, words(p.xy, vec2(0., 1.062), vec2(.085, .026), 3.));
            } else if (n.z < -.2) {
                vec2 q = vec2(-p.x, p.y);
                c = mix(c, uTrim, words(q, vec2(0., 1.315), vec2(.115, .036), 0.));
                c = mix(c, uTrim, words(q, vec2(0., 1.215), vec2(.095, .029), 3.));
            }
            return c;
        }

        vec3 sleeve(vec3 d, vec3 p, vec3 n) {
            float side = p.x > 0. ? 1. : -1.;
            vec3 cap = uStyle == 0 ? uAccent : uSuit, low = uStyle == 1 ? uAccent : uSuit;
            float e = d.x - (uStyle == 2 ? .3 + d.y * .07 : .27);
            vec3 c = mix(cap, low, above(e)); c = mix(c, uTrim, line(e, .008));
            c = mix(c, uStyle == 1 ? uSuit : uAccent, above(d.x - .72)); c = mix(c, uTrim, line(d.x - .72, .006));
            // Elastic under the arm, piping along its edge.
            float under = -.42 - d.y; c = mix(c, stretch(c, d.x * .62), above(under));
            c *= 1. - .4 * line(under, .012);
            c = mix(c, vec3(.02), above(d.x - .955));
            if (n.z > .1 && d.x < .3) {
                vec2 q = p.xy - vec2(side * .233, 1.315), t = vec2(q.x * .93 - q.y * side * .36, q.y * .93 + q.x * side * .36);
                c = mix(c, uTrim, words(t, vec2(0.), vec2(.042, .0135), 1.));
            }
            return c;
        }

        vec3 lid(vec3 p) {
            vec3 c = uSuit; float ax = abs(p.x);
            if (uStyle == 0) {
                float e = .034 - ax; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .004));
                float l = 1.643 - p.y - p.z * .12; c = mix(c, uAccent, above(l)); c = mix(c, uTrim, line(l, .004));
            } else if (uStyle == 1) {
                float e = p.y - 1.8 + p.z * .42 + ax * .25; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e + .012, .005));
                float l = 1.672 - p.y + p.z * .4 - .05; c = mix(c, uAccent, above(l)); c = mix(c, uTrim, line(l, .004));
            } else {
                float e = p.x + (p.y - 1.7) * .55 - .012; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .009));
            }
            if (p.z > .06) {
                // Air intakes: a mesh in the chin bar and a slit on either side.
                float mouth = box(p.xy, vec2(0., 1.626), vec2(.03, .0075));
                c = mix(c, vec3(.004) + .035 * step(.55, fract((p.x + p.y) * 210.)) + .035 * step(.55, fract((p.x - p.y) * 210.)), mouth);
                c = mix(c, vec3(.004), box(vec2(ax, p.y + ax * .16), vec2(.066, 1.638), vec2(.013, .0035)));
            }
            // The scoops on top are open to the front; the edge at the neck is rubber.
            c = mix(c, vec3(.004), step(1.832, p.y) * step(.06, p.z) * step(ax, .06) * step(.024, ax));
            c = mix(c, vec3(.012), above(1.574 + p.z * .06 - p.y));
            if (p.z < -.05 && p.y > 1.735) c = mix(c, vec3(.012), step(p.y, 1.752) * step(ax, .06));
            c *= 1. - .5 * line(p.y - 1.6 - p.z * .05, .0008) * step(p.z, .05);
            return c;
        }

        void main() {
            vec3 n = normalize(vNormal), face = normalize(vFace), v = normalize(uEye - vPos), p = vObj;
            float ao = vData.z, facing = clamp(dot(n, v), 0., 1.), fres = pow(1. - facing, 5.);
            vec3 base, c; float gloss = 0., rough = .5, sheen = 0.;

            if (vKind == 0) { base = suit(p, face); sheen = .3; }
            else if (vKind == 1) { base = mix(sleeve(vData, p, face), suit(p, face), above(.16 - abs(p.x)) * step(1.33, p.y)); sheen = .3; }
            else if (vKind == 2) {
                // Cuff, a panel on the back of the hand, and dark fingers.
                vec3 dark = vec3(.016, .017, .02); float h = vData.x;
                base = mix(dark, uAccent * .8, above(h - .985)); base = mix(base, uTrim * .85, line(h - .985, .003));
                base = mix(base, dark, above(h - 1.046));
                base *= 1. - .5 * line(fract(vData.y * 41.) - .5, .05) * step(h, .98);
                sheen = .15; gloss = .015; rough = .45;
            }
            else if (vKind == 3) { base = lid(p); gloss = .06; rough = .03; }
            else if (vKind == 4) {
                base = vec3(.004, .005, .008); gloss = .3; rough = .0;
                // The sun strip along the top of the visor.
                float bend = 1.722 - .018 * smoothstep(.05, .2, abs(atan(p.x, p.z + .008)) * .14) * .4, strip = above(p.y - bend);
                vec3 paint = mix(uAccent, uTrim, words(vec2(atan(p.x, p.z + .008) * .14, p.y - bend), vec2(0., .0095), vec2(.042, .0085), 1.));
                base = mix(base, paint, strip); gloss = mix(gloss, .06, strip); rough = strip * .05;
            }
            else { base = vec3(.01, .011, .013); gloss = .015; sheen = .03; }

            // Cloth: a fine weave, and dyes that are less pure than paint.
            if (vKind <= 1) {
                base = mix(base, vec3(dot(base, vec3(.3, .55, .15))), .04) * .86 + .006;
                base *= .95 + .1 * grain(vec2(p.x + p.z, p.y) * 900.);
            }

            // Key light from the upper left, a cool fill from the right and a rim from behind.
            vec3 key = normalize(vec3(-.55, .75, .75)), fill = normalize(vec3(.9, .1, .55)), back = normalize(vec3(.6, .5, -.9));
            float wrap = clamp(dot(n, key) * .8 + .2, 0., 1.);
            ao = vKind <= 1 ? ao * mix(ao, 1., .35) : ao;
            vec3 light = vec3(1.8, 1.72, 1.6) * wrap * wrap * mix(ao, 1., .12)
                + vec3(.42, .52, .72) * clamp(dot(n, fill), 0., 1.) * ao
                + mix(vec3(.12, .12, .14), vec3(.42, .46, .56), n.y * .5 + .5) * ao;
            c = base * light;
            c += (base * .6 + .06) * sheen * pow(1. - facing, 3.) * 2.2 * ao;
            c += vec3(.8, .9, 1.1) * pow(clamp(dot(n, back), 0., 1.), 2.) * pow(1. - facing, 2.) * .7 * ao;

            vec3 r = reflect(-v, n), mirror = room(r, rough * 2.);
            if (vKind == 4) mirror *= mix(vec3(.5, .75, 1.25), vec3(1.25, .7, .35), clamp((p.y - 1.68) * 14. + r.x * .35, 0., 1.));
            c += mirror * (gloss + (1. - gloss) * fres * step(.001, gloss) * (1. - rough)) * mix(ao, 1., .3);

            color = finish(c, vObj.y + (vKind >= 3 ? HELD.y - AT.y : 0.), uFade);
        }`;

    var HEAD_VERTEX = `#version 300 es
        layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNormal; layout(location=2) in vec2 aUv;
        uniform mat4 uView; uniform vec3 uAt; uniform float uYaw, uHead, uNod, uBreath, uFlip, uScale;
        out vec3 vObj, vPos, vNormal; out vec2 vUv;
        mat3 turn(float a) { float c = cos(a), s = sin(a); return mat3(c, 0., -s, 0., 1., 0., s, 0., c); }
        mat3 nod(float a) { float c = cos(a), s = sin(a); return mat3(1., 0., 0., 0., c, s, 0., -s, c); }
        void main() {
            vec3 p = aPos * uScale + vec3(0., 1.6, 0.), n = normalize(aNormal);
            p.x *= uFlip; n.x *= uFlip;
            vObj = p; vUv = aUv;
            // The neck bends: its foot stays in the collar.
            float hold = smoothstep(1.46, 1.56, p.y); vec3 pivot = vec3(0., 1.51, -.01);
            mat3 m = turn(uHead * hold) * nod(uNod * hold);
            p = m * (p - pivot) + pivot; n = m * n;
            p.y += uBreath * .003;
            mat3 r = turn(uYaw);
            vPos = r * p + uAt; vNormal = r * n;
            gl_Position = uView * vec4(vPos, 1.);
        }`;

    // uPart: 0 skin, 1 eye, 2 brows, 3 lashes, 4 hair.
    var HEAD_FRAGMENT = `#version 300 es
        precision highp float;
        in vec3 vObj, vPos, vNormal; in vec2 vUv;
        uniform vec3 uEye, uHair; uniform vec2 uFade; uniform int uPart; uniform bool uSolid; uniform float uBeard; uniform sampler2D uSkin;
        out vec4 color;
        ${ROOM}
        const float MOUTH = 1.5585;
        void main() {
            vec4 t = texture(uSkin, vUv);
            if (uPart > 1) { if (uSolid ? t.a < .55 : t.a < .02) discard; }
            vec3 v = normalize(uEye - vPos), n = normalize(vNormal), base = pow(t.rgb, vec3(2.2)), c;
            if (uPart == 4 && dot(n, v) < 0.) n = -n;
            vec3 key = normalize(vec3(-.55, .75, .75)), fill = normalize(vec3(.9, .1, .55)), back = normalize(vec3(.6, .5, -.9));
            float facing = clamp(dot(n, v), 0., 1.), k = dot(n, key);
            // Under the chin and in the collar it is dark.
            float ao = mix(.5, 1., smoothstep(-.95, .1, n.y)) * mix(.45, 1., smoothstep(1.485, 1.56, vObj.y));
            vec3 around = mix(vec3(.12, .12, .14), vec3(.42, .46, .56), n.y * .5 + .5);
            if (uPart == 0) {
                // Pale skin must not burn out under the lamps.
                base *= mix(1.08, .48, smoothstep(.05, .55, base.g)); base = mix(vec3(dot(base, vec3(.3, .55, .15))), base, 1.12);
                // A day's beard around the mouth and along the jaw.
                float drop = MOUTH - vObj.y + abs(vObj.x) * .12, lips = length(vec2(vObj.x / .031, (vObj.y - MOUTH) / .0105));
                float beard = uBeard * smoothstep(-.022, -.012, drop) * smoothstep(.062, .04, drop) * smoothstep(.9, 1.35, lips) * smoothstep(.0, .05, vObj.z)
                    * mix(smoothstep(.055, .03, abs(vObj.x)), 1., smoothstep(-.004, .02, drop));
                base *= mix(vec3(1.), vec3(.5, .52, .56) + .3 * fract(sin(dot(floor(vUv * vec2(900., 1700.)), vec2(12.99, 78.23))) * 43758.5), beard);
                // Light goes a little way into skin and comes out red.
                vec3 wrap = clamp((k + vec3(.42, .2, .14)) / (1. + vec3(.42, .2, .14)), 0., 1.);
                c = base * (vec3(1.75, 1.66, 1.55) * wrap * mix(ao, 1., .2) + vec3(.42, .5, .66) * clamp(dot(n, fill) * .8 + .2, 0., 1.) * ao + around * ao);
                vec3 h = normalize(key + v), h2 = normalize(fill + v);
                float fres = .028 + .5 * pow(1. - facing, 5.);
                c += (pow(clamp(dot(n, h), 0., 1.), 16.) * .09 + pow(clamp(dot(n, h), 0., 1.), 60.) * .09) * vec3(1., .95, .88) * ao;
                c += pow(clamp(dot(n, h2), 0., 1.), 26.) * vec3(.05, .06, .08) * ao + room(reflect(-v, n), .8) * fres * .22 * ao;
                c += vec3(.8, .9, 1.1) * pow(clamp(dot(n, back), 0., 1.), 2.) * pow(1. - facing, 2.) * .3 * ao * smoothstep(1.55, 1.62, vObj.y);
            } else if (uPart == 1) {
                // The lids shade the upper half of the eye.
                float lid = mix(1., .45, smoothstep(-.1, .55, n.y));
                base = mix(vec3(dot(base, vec3(.3, .55, .15))), base, .6);
                c = base * (vec3(1.05) * clamp(k * .7 + .3, 0., 1.) + .4) * lid * .85;
                c += pow(clamp(dot(reflect(-v, n), key), 0., 1.), 160.) * 1.4 + room(reflect(-v, n), .1) * .025;
            } else {
                float grey = dot(base, vec3(.3, .55, .15)), strand = clamp(grey / max(dot(pow(textureLod(uSkin, vUv, 5.).rgb, vec3(2.2)), vec3(.3, .55, .15)), .002), .25, 2.4);
                base = mix(vec3(dot(uHair, vec3(.3, .55, .15))), uHair, .85) * mix(1., .5, smoothstep(.08, .45, uHair.g)) * (uPart == 4 ? mix(.45, 1.15, clamp(strand * .5, 0., 1.)) : .5);
                float wrap = clamp(k * .75 + .25, 0., 1.);
                c = base * (vec3(1.8, 1.72, 1.6) * wrap + vec3(.42, .52, .72) * clamp(dot(n, fill), 0., 1.) + around) * ao;
                if (uPart == 4) {
                    // Hair shines in a band across the strands, which run down.
                    vec3 h = normalize(key + v), way = normalize(vec3(0., -1., 0.) - n * dot(vec3(0., -1., 0.), n) + 1e-4);
                    float s = sqrt(max(0., 1. - pow(dot(way, h), 2.)));
                    c += (uHair * .8 + .05) * pow(s, 48.) * wrap * .55 * clamp(strand, .4, 1.6);
                    c += (uHair + .05) * pow(1. - facing, 3.) * clamp(dot(n, back) + .4, 0., 1.) * .8;
                }
            }
            color = finish(c, vObj.y, uFade);
            if (uPart > 1 && !uSolid) color *= t.a;
        }`;

    function program(gl, vertex, fragment) {
        var made = gl.createProgram();
        [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]].forEach(function (s) {
            var shader = gl.createShader(s[0]);
            gl.shaderSource(shader, s[1]);
            gl.compileShader(shader);
            gl.attachShader(made, shader);
        });
        gl.linkProgram(made);
        if (!gl.getProgramParameter(made, gl.LINK_STATUS)) {
            console.warn('Driver model: ' + (gl.getProgramInfoLog(made) || '') + gl.getAttachedShaders(made).map(function (s) { return gl.getShaderInfoLog(s) || ''; }).join(' '));
            return null;
        }
        return made;
    }

    function linear(hex) {
        return [1, 3, 5].map(function (i) { return Math.pow(parseInt(hex.substr(i, 2), 16) / 255, 2.2); });
    }

    // The lettering: the driver's name, and the made-up brands on suit, helmet and brace.
    function lettering(name) {
        var canvas = document.createElement('canvas');
        canvas.width = 512; canvas.height = 640;
        var ctx = canvas.getContext('2d');
        ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        [name, 'APEXLINE', 'KESTREL', 'PINNACLE'].forEach(function (text, row) {
            var size = 130, style = row === 1 ? 'italic 900 ' : '800 ';
            do { ctx.font = style + size + 'px "Arial Narrow", Arial, sans-serif'; size -= 6; } while (size > 30 && ctx.measureText(text).width > 470);
            ctx.fillText(text, 256, 160 * row + 86);
        });
        return canvas;
    }

    // From the hips to just above the hair. A crew shares one picture, so its width decides how close the camera comes;
    // a single driver may be cut at the elbows and stands at the top of the picture.
    var PLACE_WIDTH = 0.68, FLOOR = 0.94, TOP = 1.842;
    function view(width, height, places) {
        var aspect = width / height, tall = places ? Math.max(TOP - FLOOR, places * PLACE_WIDTH / aspect) : Math.max(TOP - FLOOR, 0.7 / aspect), lens = 0.2;
        var y = places ? FLOOR + tall / 2 : TOP - tall / 2, far = tall / 2 / lens, near = 0.5, end = far + 4, s = 1 / lens;
        // The camera is at eye height; the picture is moved instead of tilted.
        var eye = [0, 1.45, far], shift = (y - eye[1]) / (tall / 2);
        return {
            eye: eye, tall: tall, top: y + tall / 2,
            matrix: new Float32Array([s / aspect, 0, 0, 0, 0, s, 0, 0, 0, shift, (end + near) / (near - end), -1,
                0, -eye[1] * s - shift * far, (2 * end * near) / (near - end) + far * (end + near) / (end - near), far])
        };
    }

    // ---------- Component ----------

    async function attach(canvas, look) {
        if (!canvas || canvas.__driver) return;
        var shown = false;
        try { shown = await start(canvas, look); } catch (e) { console.warn('Driver model: ' + e); }
        if (!shown) canvas.parentElement && (canvas.parentElement.dataset.model = 'off');
    }

    // True when the model is drawn, or no longer wanted. A look with a crew shows several drivers side by side, 
    // shoulder to shoulder; an empty place in the crew stays free.
    async function start(canvas, look) {
        var state = canvas.__driver = { look: look };
        var gl = canvas.getContext('webgl2', { alpha: true, antialias: true, powerPreference: 'low-power' });
        if (!gl) return false;

        var loaded = await Promise.all([build(), loadHeads()]), data = loaded[0];
        if (state.gone) return true;
        var used = program(gl, VERTEX, FRAGMENT), head = program(gl, HEAD_VERTEX, HEAD_FRAGMENT);
        if (!used || !head) return false;

        function places(of, names) { var found = {}; names.forEach(function (name) { found[name] = gl.getUniformLocation(of, name); }); return found; }
        var u = places(used, ['uView', 'uAt', 'uYaw', 'uBreath', 'uFlip', 'uSuit', 'uAccent', 'uTrim', 'uEye', 'uFade', 'uStyle']);
        var w = places(head, ['uView', 'uAt', 'uYaw', 'uHead', 'uNod', 'uBreath', 'uFlip', 'uScale', 'uEye', 'uFade', 'uHair', 'uPart', 'uSolid', 'uBeard']);
        var closet = wardrobe(gl, loaded[1], function () { wake(); });
        var body = gl.createVertexArray();
        gl.bindVertexArray(body);
        gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ARRAY_BUFFER, data.vertices, gl.STATIC_DRAW);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, data.indices, gl.STATIC_DRAW);
        [[0, 3, 0], [1, 3, 12], [2, 4, 24]].forEach(function (a) { gl.enableVertexAttribArray(a[0]); gl.vertexAttribPointer(a[0], a[1], gl.FLOAT, false, 40, a[2]); });
        gl.bindVertexArray(null);
        gl.enable(gl.DEPTH_TEST);
        gl.depthFunc(gl.LEQUAL);
        gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        gl.clearColor(0, 0, 0, 0);

        var still = matchMedia('(prefers-reduced-motion: reduce)').matches;
        var figures = [], grabbed = null, visible = true, frame = 0, rest = 0, last = 0;

        state.dress = function () {
            var old = figures;
            grabbed = null;
            figures = (state.look.crew || [state.look]).map(function (l, i) {
                // Who is still there keeps standing; only a new driver turns in.
                var same = old[i] && l && state.look.crew && JSON.stringify(old[i].look) === JSON.stringify(l);
                if (same) return old[i];
                if (old[i]) gl.deleteTexture(old[i].text);
                if (!l) return null;
                var text = gl.createTexture();
                gl.bindTexture(gl.TEXTURE_2D, text);
                gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, lettering(l.label));
                gl.generateMipmap(gl.TEXTURE_2D);
                return { look: l, text: text, turned: 0, speed: 0, entered: performance.now() + i * 140 };
            });
            old.slice(figures.length).forEach(function (f) { if (f) gl.deleteTexture(f.text); });
            wake();
        };

        // Where a driver stands and how they are turned at this moment.
        function pose(f, i, now, t, step, camera) {
            if (!grabbed || grabbed.figure !== f) { f.turned += f.speed * step; f.speed *= Math.exp(-3 * step); }
            var many = figures.length, crew = !!state.look.crew, apart = crew ? clamp(camera.tall * canvas.width / canvas.height / many, PLACE_WIDTH, 0.86) : 0, middle = i - (many - 1) / 2, own = t + i * 2.7;
            var arrive = still ? 0 : Math.pow(1 - clamp((now - f.entered) / 900, 0, 1), 3);
            // In a crew the outer drivers turn inwards, with the helmet on the inner side.
            var side = crew ? (middle > 0 ? -1 : 1) : f.look.mirrored ? -1 : 1, rest = crew ? -Math.sign(middle) * 0.2 : -side * 0.16;
            return {
                look: f.look, text: f.text, side: side, breath: Math.sin(own * 1.5),
                at: [crew ? middle * apart : -side * 0.07, 0, crew && middle === 0 ? 0.09 : 0],
                yaw: rest + Math.sin(own * 0.45) * 0.07 + f.turned - arrive * 1.6,
                head: -rest * 0.6 + Math.sin(own * 0.31 + 1) * 0.1, nod: Math.sin(own * 0.53) * 0.02
            };
        }

        function draw(now) {
            frame = 0;
            var width = Math.round(canvas.clientWidth * Math.min(devicePixelRatio, 2)), height = Math.round(canvas.clientHeight * Math.min(devicePixelRatio, 2));
            if (width && height) {
                if (canvas.width !== width || canvas.height !== height) { canvas.width = width; canvas.height = height; }
                var step = Math.min((now - last) / 1000, 0.05), t = still ? 0 : now / 1000;
                last = now;
                var crew = !!state.look.crew, camera = view(width, height, crew ? figures.length : 0);
                gl.viewport(0, 0, width, height);
                gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
                var shown = figures.map(function (f, i) { return f && pose(f, i, now, t, step, camera); }).filter(Boolean);
                // In a tall picture the body ends before the picture does, so it fades out.
                var fade = camera.top - camera.tall > 0.84 ? [0, 0.01] : [0.95, 1.2];

                gl.useProgram(used);
                gl.bindVertexArray(body);
                gl.uniformMatrix4fv(u.uView, false, camera.matrix); gl.uniform3fv(u.uEye, camera.eye); gl.uniform2fv(u.uFade, fade);
                shown.forEach(function (s) {
                    gl.bindTexture(gl.TEXTURE_2D, s.text);
                    gl.uniform3fv(u.uSuit, linear(s.look.suit)); gl.uniform3fv(u.uAccent, linear(s.look.accent)); gl.uniform3fv(u.uTrim, linear(s.look.trim));
                    gl.uniform1i(u.uStyle, s.look.style); gl.uniform1f(u.uFlip, s.side); gl.uniform1f(u.uYaw, s.yaw); gl.uniform1f(u.uBreath, s.breath); gl.uniform3fv(u.uAt, s.at);
                    gl.drawElements(gl.TRIANGLES, data.indices.length, gl.UNSIGNED_INT, 0);
                });

                gl.useProgram(head);
                gl.uniformMatrix4fv(w.uView, false, camera.matrix); gl.uniform3fv(w.uEye, camera.eye); gl.uniform2fv(w.uFade, fade); gl.uniform1f(w.uScale, closet.scale);
                // First everything solid, then the soft ends of the hair over it.
                [true, false].forEach(function (solid) {
                    gl.uniform1i(w.uSolid, solid ? 1 : 0);
                    if (!solid) { gl.enable(gl.BLEND); gl.depthMask(false); }
                    shown.forEach(function (s) {
                        gl.uniform1f(w.uFlip, s.side); gl.uniform1f(w.uYaw, s.yaw); gl.uniform1f(w.uHead, s.head); gl.uniform1f(w.uNod, s.nod); gl.uniform1f(w.uBreath, s.breath);
                        gl.uniform3fv(w.uAt, s.at); gl.uniform1f(w.uBeard, s.look.stubble ? 1 : 0); gl.uniform3fv(w.uHair, linear(s.look.hairColor || '#2a1c14'));
                        var face = closet.has(s.look.face) ? s.look.face : 'european-male';
                        var parts = [[0, 'head', face], [1, 'eye', 'eye'], [2, 'brow', 'brow'], [3, 'lash', 'lash']];
                        if (s.look.hair && s.look.hair !== 'bald') parts.push([4, s.look.hair, s.look.hair]);
                        parts.forEach(function (part) {
                            if (!solid && part[0] < 2) return;
                            var picture = closet.picture(part[2]);
                            if (!picture) return;
                            var mesh = closet.mesh(face, part[1]);
                            gl.bindTexture(gl.TEXTURE_2D, picture);
                            gl.uniform1i(w.uPart, part[0]);
                            gl.bindVertexArray(mesh.array);
                            gl.drawElements(gl.TRIANGLES, mesh.count, gl.UNSIGNED_SHORT, 0);
                        });
                    });
                    if (!solid) { gl.disable(gl.BLEND); gl.depthMask(true); }
                });
                gl.bindVertexArray(null);
                state.camera = camera;
                canvas.parentElement.dataset.model = 'on';
            }
            var moving = grabbed || figures.some(function (f) { return f && (Math.abs(f.speed) > 0.01 || (!still && now - f.entered < 900)); });
            if (moving || !state.look.crew) { if (moving || !still) wake(); }
            // A whole crew is three times the work: breathing needs no more than 30 pictures a second.
            else if (!still && figures.some(Boolean)) rest = setTimeout(wake, 33);
        }

        // Head and shoulders of the driver as they stand now. The picture is only there right after drawing.
        state.photo = function (target) {
            cancelAnimationFrame(frame);
            draw(performance.now());
            var side = canvas.height * 0.44 / state.camera.tall, wide = side * target.width / target.height;
            target.getContext('2d').drawImage(canvas, (canvas.width - wide) / 2, 0, wide, side, 0, 0, target.width, target.height);
        };

        function wake() { clearTimeout(rest); if (!frame && visible && !state.gone) frame = requestAnimationFrame(draw); }

        state.watch = new IntersectionObserver(function (entries) { visible = entries[entries.length - 1].isIntersecting; wake(); });
        state.watch.observe(canvas);
        state.size = new ResizeObserver(wake);
        state.size.observe(canvas);
        state.stop = function () {
            cancelAnimationFrame(frame);
            clearTimeout(rest);
            state.watch.disconnect();
            state.size.disconnect();
            var lose = gl.getExtension('WEBGL_lose_context');
            if (lose) lose.loseContext();
        };

        canvas.addEventListener('pointerdown', function (e) {
            var figure = figures[clamp(Math.floor(e.offsetX / canvas.clientWidth * figures.length), 0, figures.length - 1)];
            if (!figure) return;
            grabbed = { figure: figure, x: e.clientX, at: e.timeStamp }; figure.speed = 0; canvas.setPointerCapture(e.pointerId); wake();
        });
        canvas.addEventListener('pointermove', function (e) {
            if (!grabbed) return;
            var by = (e.clientX - grabbed.x) * 0.011, time = Math.max(e.timeStamp - grabbed.at, 1) / 1000;
            grabbed.figure.turned += by; grabbed.figure.speed = clamp(by / time, -9, 9) * 0.6; grabbed.x = e.clientX; grabbed.at = e.timeStamp; wake();
        });
        ['pointerup', 'pointercancel'].forEach(function (name) { canvas.addEventListener(name, function (e) { if (grabbed && e.timeStamp - grabbed.at > 90) grabbed.figure.speed = 0; grabbed = null; wake(); }); });

        state.dress();
        return true;
    }

    function update(canvas, look) {
        var state = canvas && canvas.__driver;
        if (!state) return;
        state.look = look;
        if (state.dress) state.dress();
    }

    function detach(canvas) {
        var state = canvas && canvas.__driver;
        if (!state) return;
        state.gone = true;
        if (state.stop) state.stop();
        delete canvas.__driver;
    }

    // Copies the driver on the page into another canvas. False when there is no model to copy.
    function photo(target) {
        var source = document.querySelector('.wec-figure-box[data-model="on"] canvas');
        if (!target || !source || !source.__driver || !source.__driver.photo) return false;
        source.__driver.photo(target);
        return true;
    }

    return { photo: photo, attach: attach, update: update, detach: detach };
})();

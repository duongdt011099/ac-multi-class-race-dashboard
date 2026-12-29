// The 3D racing driver of the career market (Components/Features/Career/CareerDriverFigure.razor).
// There is no model file: the body is described with distance functions (how far is a point from the
// surface), turned into triangles once per visit, and drawn with WebGL. Suit and helmet designs are
// painted in the shader, so another driver only needs other colours. Without WebGL 2 the drawing
// underneath stays visible. Units are metres; y is up and the driver looks along +z.
window.wecDriver3d = (function () {
    var BODY = 0, ARM = 1, GLOVE = 2, HELMET = 3, VISOR = 4, BLACK = 5, CARBON = 7, TETHER = 8, BOOT = 9;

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
        var d = limb(x / 1.2, y, z / 0.84, [0, 1.05, 0], [0, 1.33, 0], 0.119, 0.15) * 0.88;
        d = join(d, limb(x, y, z, [-0.155, 1.392, -0.012], [0.155, 1.392, -0.012], 0.066, 0.066), 0.09);
        // The neck runs into the shoulders.
        d = join(d, limb(x, y, z, [0, 1.4, -0.014], [0, 1.47, -0.008], 0.104, 0.07), 0.05);
        return join(d, ellipsoid(x, y, z, [0, 0.93, -0.005], [0.174, 0.125, 0.134]), 0.08);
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
            d += 0.0042 * smooth(0.7, 0.8, y) * smooth(0.96, 0.88, y) * ridges(y + side * 0.9, 0.036, x, y, z);
            d += 0.0058 * smooth(0.13, 0.02, Math.abs(y - 0.5)) * ridges(y - side * 0.35, 0.037, x, y, z);
            d += 0.0066 * smooth(0.32, 0.2, y) * smooth(0.145, 0.175, y) * ridges(y + z * 0.25, 0.034, x, y, z);
            d += 0.0036 * smooth(0.975, 0.93, y) * ridges(y * 0.55 + x * 0.8, 0.06, x, y, z);
        }
        return d;
    }

    function figure(x, y, z) {
        var d = trunk(x, y, z), side = Math.abs(x);
        d = join(d, limb(x, y, z, [0, 1.44, -0.008], [0, 1.492, -0.004], 0.084, 0.073), 0.012);
        var leg = limb(side, y, z, [0.093, 0.9, 0], [0.118, 0.52, 0.02], 0.102, 0.077);
        leg = join(leg, limb(side, y, z, [0.118, 0.52, 0.02], [0.137, 0.12, -0.02], 0.077, 0.055), 0.03);
        return meet(join(d, leg, 0.03), 0.143 - y, 0.01);
    }

    function body(x, y, z) { return figure(x, y, z) + bodyFolds(x, y, z); }

    // Each arm: shoulder, elbow, wrist. The first lies on top, the second goes under it, its hand tucked away.
    var FRONT = [[-0.198, 1.386, -0.012], [-0.29, 1.165, 0.07], [0.115, 1.226, 0.182]];
    var BACK = [[0.198, 1.386, -0.012], [0.29, 1.15, 0.062], [-0.16, 1.174, 0.112]];

    function arm(points) {
        var s = points[0], e = points[1], w = points[2];
        return function (x, y, z) {
            var d = join(limb(x, y, z, s, e, 0.074, 0.063), limb(x, y, z, e, w, 0.063, 0.046), 0.022);
            // Into the shoulder, so the sleeve does not start as a ball.
            return join(d, limb(x, y, z, s, [s[0] * 0.55, 1.4, -0.012], 0.07, 0.064), 0.03);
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

    function glove(x, y, z) {
        var d = limb(x, y, z, [0.1, 1.224, 0.178], [0.205, 1.238, 0.148], 0.038, 0.034);
        d = join(d, limb(x, y, z, [0.078, 1.22, 0.171], [0.112, 1.225, 0.181], 0.05, 0.047), 0.008);
        for (var i = 0; i < 4; i++) {
            var up = -0.036 + i * 0.0245, reach = i === 0 ? -0.012 : i === 3 ? -0.006 : 0;
            var finger = limb(x, y, z, [0.2, 1.24 + up, 0.15], [0.256 + reach, 1.246 + up, 0.123], 0.0145, 0.0135);
            finger = join(finger, limb(x, y, z, [0.256 + reach, 1.246 + up, 0.123], [0.301 + reach, 1.248 + up, 0.078], 0.0135, 0.012), 0.006);
            d = join(d, finger, 0.007);
        }
        var thumb = join(limb(x, y, z, [0.15, 1.252, 0.17], [0.192, 1.292, 0.142], 0.02, 0.0155), limb(x, y, z, [0.192, 1.292, 0.142], [0.232, 1.303, 0.112], 0.0155, 0.013), 0.008);
        return join(d, thumb, 0.012);
    }

    // The head is described a little higher than it sits, so that the neck disappears in the collar.
    var DROP = 0.052;
    function lowered(f) { return function (x, y, z) { return f(x, y + DROP, z); }; }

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

    function neck(x, y, z) { return limb(x, y, z, [0, 1.44, -0.008], [0, 1.62, 0.004], 0.064, 0.07) + 0.0018 * ridges(y, 0.022, x, y, z); }

    // The neck brace (a HANS device): two pads run over the shoulders and down the chest, and carry a high
    // collar behind the helmet.
    function brace(x, y, z) {
        var side = Math.abs(x), t = trunk(x, y, z), middle = 0.079 - 0.016 * smooth(1.46, 1.34, y);
        var pad = meet(Math.abs(t - 0.014) - 0.009, Math.max(Math.abs(side - middle) - 0.026, (z > 0 ? 1.325 : 1.4) - y), 0.012);
        var rise = y - 1.45, rx = 0.098 + rise * 0.34, rz = 0.098 + rise * 0.52;
        var ring = Math.abs((length(x / rx, (z + 0.014) / rz) - 1) * 0.1) - 0.0052;
        var top = 1.592 - 0.118 * smooth(-0.105, 0.02, z);
        return join(pad, meet(ring, Math.max(y - top, 1.438 - y, z - 0.03), 0.009), 0.02);
    }

    function tether(x, y, z) {
        var side = Math.abs(x);
        return Math.min(limb(side, y, z, [0.127, 1.52, -0.066], [0.127, 1.6, -0.05], 0.0065, 0.0065), ellipsoid(side, y, z, [0.126, 1.518, -0.066], [0.01, 0.013, 0.013]));
    }

    // A racing boot: thin soled, close around the foot, laced up to just above the ankle.
    function footline(z) { return 0.137 + (z + 0.02) * 0.12; }
    function foot(side, y, z) {
        var d = limb(side, y, z, [0.137, 0.2, -0.022], [0.137, 0.09, -0.024], 0.049, 0.041);
        d = join(d, ellipsoid(side, y, z, [0.135, 0.045, -0.044], [0.034, 0.048, 0.043]), 0.03);
        d = join(d, limb(side, y, z, [0.139, 0.078, 0], [0.154, 0.034, 0.115], 0.037, 0.024), 0.035);
        d = join(d, ellipsoid(side, y, z, [0.152, 0.028, 0.105], [0.0415, 0.028, 0.08]), 0.025);
        return join(d, ellipsoid(side, y, z, [0.142, 0.03, 0.02], [0.035, 0.032, 0.08]), 0.03);
    }

    function boots(x, y, z) {
        var side = Math.abs(x), d = foot(side, y, z);
        // The rolled collar, the tongue with its laces, and the strap over them.
        d = join(d, limb(side, y, z, [0.137, 0.166, -0.022], [0.137, 0.172, -0.022], 0.0525, 0.0525), 0.012);
        var across = Math.abs(side - footline(z)), lace = across < 0.017 && z > 0 && z < 0.1 && y > 0.045 ? 0.0022 * Math.max(0, Math.sin(z * 420)) : 0;
        var strap = Math.abs(y - 0.13 - (z + 0.02) * 0.3) - 0.0115;
        d = Math.min(d - lace, meet(d - 0.0035, strap, 0.004));
        d = meet(meet(d, 0.012 - y, 0.004), y - 0.186, 0.008);
        // The sole follows the outline of the foot.
        return Math.min(d, meet(foot(side, 0.03, z) - 0.0025, Math.max(-y, y - 0.0155), 0.004));
    }

    var PARTS = [
        { kind: BODY, f: cloth(figure, bodyFolds), plain: figure, folds: bodyFolds, lo: [-0.27, 0.07, -0.21], hi: [0.27, 1.52, 0.21], cell: 0.0062 },
        { kind: ARM, f: cloth(arm(FRONT), armFolds(FRONT)), plain: arm(FRONT), folds: armFolds(FRONT), uv: sleeve(FRONT), lo: [-0.38, 1.07, -0.11], hi: [0.18, 1.49, 0.26], cell: 0.0048 },
        { kind: ARM, f: cloth(arm(BACK), armFolds(BACK)), plain: arm(BACK), folds: armFolds(BACK), uv: sleeve(BACK), lo: [-0.22, 1.06, -0.11], hi: [0.38, 1.49, 0.21], cell: 0.0048 },
        { kind: GLOVE, f: glove, lo: [0.02, 1.15, 0.04], hi: [0.33, 1.34, 0.25], cell: 0.0036 },
        { kind: HELMET, f: lowered(helmet), lo: [-0.15, 1.488, -0.2], hi: [0.15, 1.83, 0.2], cell: 0.0042 },
        { kind: VISOR, f: lowered(visor), lo: [-0.15, 1.595, -0.05], hi: [0.15, 1.72, 0.19], cell: 0.0029 },
        { kind: BLACK, f: lowered(trimmings), lo: [-0.15, 1.58, -0.075], hi: [0.15, 1.725, 0.19], cell: 0.0029 },
        { kind: BLACK, f: lowered(neck), lo: [-0.09, 1.42, -0.1], hi: [0.09, 1.56, 0.1], cell: 0.006 },
        { kind: CARBON, f: brace, lo: [-0.17, 1.3, -0.2], hi: [0.17, 1.61, 0.19], cell: 0.0042 },
        { kind: TETHER, f: tether, uv: function (x, y) { return [smooth(1.525, 1.598, y), 0]; }, lo: [-0.15, 1.49, -0.09], hi: [0.15, 1.62, -0.03], cell: 0.003 },
        { kind: BOOT, f: boots, uv: function (x, y, z) { return [z, Math.abs(x) - footline(z)]; }, lo: [-0.22, -0.01, -0.11], hi: [0.22, 0.2, 0.2], cell: 0.0036 }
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

    // ---------- Drawing ----------

    var VERTEX = `#version 300 es
        layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNormal; layout(location=2) in vec4 aData;
        uniform mat4 uView; uniform float uYaw, uHead, uNod, uBreath, uFlip;
        out vec3 vObj, vPos, vNormal, vFace; out vec3 vData; flat out int vKind;
        mat3 turn(float a) { float c = cos(a), s = sin(a); return mat3(c, 0., -s, 0., 1., 0., s, 0., c); }
        mat3 nod(float a) { float c = cos(a), s = sin(a); return mat3(1., 0., 0., 0., c, s, 0., -s, c); }
        void main() {
            vec3 p = aPos, n = aNormal; int kind = int(aData.w + .5);
            p.x *= uFlip; n.x *= uFlip;
            vObj = p; vFace = n; vData = aData.xyz; vKind = kind;
            float chest = smoothstep(.98, 1.3, p.y);
            if (kind == 8 || (kind >= 3 && kind <= 6 && p.y > 1.5)) {
                mat3 m = turn(uHead) * nod(uNod); vec3 pivot = vec3(0., 1.51, -.01);
                // The tethers follow the helmet at their upper end only.
                float hold = kind == 8 ? aData.x : 1.;
                p = mix(p, m * (p - pivot) + pivot, hold); n = normalize(mix(n, m * n, hold));
            } else { p.z += uBreath * .005 * chest * step(0., p.z); }
            p.y += uBreath * .003 * chest;
            mat3 r = turn(uYaw);
            vPos = r * p; vNormal = r * n;
            gl_Position = uView * vec4(vPos, 1.);
        }`;

    var FRAGMENT = `#version 300 es
        precision highp float;
        in vec3 vObj, vPos, vNormal, vFace; in vec3 vData; flat in int vKind;
        uniform vec3 uSuit, uAccent, uTrim, uEye; uniform int uStyle; uniform float uFlip; uniform sampler2D uText;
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

        // The studio the driver stands in: soft light from above, two tall lamps and a low rim light.
        vec3 room(vec3 r, float blur) {
            vec3 c = mix(vec3(.035, .04, .055), vec3(.26, .3, .38), smoothstep(-.5, 1., r.y));
            float a = atan(r.x, r.z);
            float lampA = smoothstep(.3 + blur, .12, abs(a + .85)) * smoothstep(-.35 - blur, .0, r.y) * smoothstep(.95 + blur, .6, r.y);
            float lampB = smoothstep(.16 + blur, .05, abs(a - 1.15)) * smoothstep(-.5 - blur, -.1, r.y) * smoothstep(.9 + blur, .5, r.y);
            float top = smoothstep(.72 - blur, .95, r.y);
            return c + vec3(1.9, 1.85, 1.75) * lampA + vec3(.9, 1.15, 1.6) * lampB + vec3(1.1) * top;
        }

        vec3 suit(vec3 p, vec3 n) {
            vec3 c = uSuit; float ax = abs(p.x);
            if (p.y > .985) {
                if (uStyle == 0) { float e = ax - .1 - (p.y - 1.) * .06; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .0035)); }
                else if (uStyle == 1) { float e = p.y - 1.25 - ax * .28; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e + .012, .005)); }
                else { float e = p.y - 1.27 - p.x * .95; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e + .02, .008)); }
                // Ribbed sides and lower back.
                float rib = max(above(.045 - abs(p.z)) * above(1.27 - p.y) * above(ax - .12), above(-p.z - .06) * above(1.1 - p.y));
                c = mix(c, stretch(c, p.y), rib);
                c = mix(c, uAccent, above(p.y - 1.468)); c = mix(c, uTrim, line(p.y - 1.468, .002));
                if (n.z > 0.) c = mix(c, uTrim, box(p.xy, vec2(-.012, 1.478), vec2(.02, .007)));
            } else {
                float e = min(.052 - abs(p.z), ax - .125);
                c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .004));
                // A panel down the shin, and the elastic cuff.
                float shin = min(.4 - p.y + (.118 - ax) * 1.25, .152 - ax);
                c = mix(c, uAccent, max(above(shin), above(.262 - p.y))); c = mix(c, uTrim, line(.4 - p.y + (.118 - ax) * 1.25 + .012, .011) * step(ax, .152));
                c = mix(c, stretch(c, p.y), above(.172 - p.y));
                // Knee panels.
                float knee = max(abs(p.y - .5) - .062, abs(ax - .118) - .05);
                if (n.z > 0.) { c = mix(c, c * .78, above(-knee)); c *= 1. - .45 * line(knee, .0012); }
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
                // Down the thigh.
                c = mix(c, uTrim, words(vec2(-p.y, p.x), vec2(-.705, .122), vec2(.105, .033), 2.));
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
            if (vKind >= 3 && vKind <= 6) p.y += .052;
            float ao = vData.z, facing = clamp(dot(n, v), 0., 1.), fres = pow(1. - facing, 5.);
            vec3 base, c; float gloss = 0., rough = .5, sheen = 0.;

            if (vKind == 0) { base = suit(p, face); sheen = .3; }
            else if (vKind == 1) { base = sleeve(vData, p, face); sheen = .3; }
            else if (vKind == 2) {
                // Cuff, back of the hand and dark fingers, with stitching over the knuckles.
                float x = p.x * uFlip; vec3 dark = vec3(.016, .017, .02);
                base = mix(uAccent * .8, dark, above(x - .196)); base = mix(base, uTrim * .85, line(x - .196, .003));
                base = mix(dark, base, above(face.z + face.y * .5 + .1));
                base = mix(dark, base, above(x - .118));
                base *= 1. - .5 * line(fract((p.y - x * .1) * 41.) - .5, .05) * step(.13, x) * step(x, .19);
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
            else if (vKind == 5) { base = vec3(.01, .011, .013); gloss = .015; sheen = .03; }
            else if (vKind == 7) {
                // Woven carbon under lacquer, with a padded rim along the shoulders.
                vec2 q = floor((p.y > 1.468 ? vec2(atan(p.x, -p.z) * .13, p.y) : vec2(p.x, p.y - p.z)) * 300.);
                float weave = step(2., mod(q.x + q.y, 4.));
                base = mix(vec3(.01), vec3(.027, .028, .032), weave); gloss = .04 + .015 * weave; rough = .12;
                // The pads over the shoulders are covered in rubber.
                float rubber = above(.02 + p.z) * step(p.y, 1.53);
                base = mix(base, vec3(.013), rubber); gloss = mix(gloss, .018, rubber); rough = mix(rough, .4, rubber);
                if (face.z < -.1 && p.y > 1.5) base = mix(base, vec3(.75), words(vec2(-p.x, p.y), vec2(0., 1.545), vec2(.05, .0155), 3.));
            }
            else if (vKind == 8) { base = vec3(.35, .02, .015); sheen = .1; }
            else {
                // The boots: suede in the colours of the suit; vData is the way along the foot and off its middle.
                float z = vData.x, off = vData.y, h = p.y;
                base = uSuit * .85;
                base = mix(base, uAccent * .85, above(z - .112 + abs(off) * .6)); base = mix(base, uTrim * .85, line(z - .112 + abs(off) * .6, .0022));
                base = mix(base, uAccent * .85, above(-.045 - z + h * .25)); base = mix(base, uTrim * .85, line(-.045 - z + h * .25, .0022));
                // Two stripes on either side.
                float slant = z - .035 - h * .7;
                base = mix(base, uTrim * .9, max(line(slant, .0045), line(slant - .017, .0045)) * step(.02, abs(off)) * step(h, .075));
                // Tongue and laces.
                float tongue = above(.0135 - abs(off)) * step(.002, z) * step(z, .1) * step(.045, h);
                base = mix(base, vec3(.018), tongue); base = mix(base, vec3(.62), tongue * smoothstep(.1, .5, sin(z * 420.)));
                float strap = abs(h - .13 - (z + .02) * .3) - .0095;
                base = mix(base, uTrim * .85, above(-strap)); base *= 1. - .5 * line(strap, .0012);
                base = mix(base, vec3(.02), above(h - .158));
                base = mix(base, vec3(.32), above(.0148 - h)); base = mix(base, vec3(.015), above(.006 - h));
                sheen = .16;
            }

            // Cloth: a fine weave, and dyes that are less pure than paint.
            if (vKind <= 1 || vKind == 9) {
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

            c = c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14);
            color = vec4(pow(clamp(c, 0., 1.), vec3(1. / 2.2)), 1.);
        }`;

    function program(gl) {
        var made = gl.createProgram();
        [[gl.VERTEX_SHADER, VERTEX], [gl.FRAGMENT_SHADER, FRAGMENT]].forEach(function (s) {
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

    // The closest view that shows the arms at any angle and the driver from helmet to shins.
    function view(width, height) {
        var aspect = width / height, tall = Math.max(1.5, 0.84 / aspect), top = 1.875, lens = 0.2;
        var y = top - tall / 2, far = tall / 2 / lens, near = 0.5, end = far + 4, s = 1 / lens;
        var eye = [0, y + 0.02, far];
        return {
            eye: eye,
            matrix: new Float32Array([s / aspect, 0, 0, 0, 0, s, 0, 0, 0, 0, (end + near) / (near - end), -1,
                0, -eye[1] * s, (2 * end * near) / (near - end) + eye[2] * (end + near) / (end - near), eye[2]])
        };
    }

    // ---------- Component ----------

    async function attach(canvas, look) {
        if (!canvas || canvas.__driver) return;
        var shown = false;
        try { shown = await start(canvas, look); } catch (e) { console.warn('Driver model: ' + e); }
        if (!shown) canvas.parentElement && (canvas.parentElement.dataset.model = 'off');
    }

    // True when the model is drawn, or no longer wanted.
    async function start(canvas, look) {
        var state = canvas.__driver = { look: look };
        var gl = canvas.getContext('webgl2', { alpha: true, antialias: true, powerPreference: 'low-power' });
        if (!gl) return false;

        var data = await build();
        if (state.gone) return true;
        var used = program(gl);
        if (!used) return false;

        gl.useProgram(used);
        var u = {};
        ['uView', 'uYaw', 'uHead', 'uNod', 'uBreath', 'uFlip', 'uSuit', 'uAccent', 'uTrim', 'uEye', 'uStyle'].forEach(function (name) { u[name] = gl.getUniformLocation(used, name); });
        gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ARRAY_BUFFER, data.vertices, gl.STATIC_DRAW);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, data.indices, gl.STATIC_DRAW);
        [[0, 3, 0], [1, 3, 12], [2, 4, 24]].forEach(function (a) { gl.enableVertexAttribArray(a[0]); gl.vertexAttribPointer(a[0], a[1], gl.FLOAT, false, 40, a[2]); });
        gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
        gl.enable(gl.DEPTH_TEST);
        gl.clearColor(0, 0, 0, 0);

        var still = matchMedia('(prefers-reduced-motion: reduce)').matches;
        var turned = 0, speed = 0, grabbed = null, visible = true, frame = 0, entered = 0, last = 0;

        state.dress = function () {
            var l = state.look;
            gl.uniform3fv(u.uSuit, linear(l.suit)); gl.uniform3fv(u.uAccent, linear(l.accent)); gl.uniform3fv(u.uTrim, linear(l.trim));
            gl.uniform1i(u.uStyle, l.style); gl.uniform1f(u.uFlip, l.mirrored ? -1 : 1);
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, lettering(l.label));
            gl.generateMipmap(gl.TEXTURE_2D);
            turned = 0; speed = 0; entered = performance.now();
            wake();
        };

        function draw(now) {
            frame = 0;
            var width = Math.round(canvas.clientWidth * Math.min(devicePixelRatio, 2)), height = Math.round(canvas.clientHeight * Math.min(devicePixelRatio, 2));
            if (width && height) {
                if (canvas.width !== width || canvas.height !== height) { canvas.width = width; canvas.height = height; }
                var step = Math.min((now - last) / 1000, 0.05), t = still ? 0 : now / 1000;
                last = now;
                if (!grabbed) { turned += speed * step; speed *= Math.exp(-3 * step); }
                var arrive = still ? 0 : Math.pow(1 - clamp((now - entered) / 900, 0, 1), 3);
                var camera = view(width, height), side = state.look.mirrored ? -1 : 1;
                gl.viewport(0, 0, width, height);
                gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
                gl.uniformMatrix4fv(u.uView, false, camera.matrix);
                gl.uniform3fv(u.uEye, camera.eye);
                gl.uniform1f(u.uYaw, side * 0.22 + Math.sin(t * 0.45) * 0.3 + turned - arrive * 2.2);
                gl.uniform1f(u.uHead, Math.sin(t * 0.31 + 1) * 0.16 - side * 0.1);
                gl.uniform1f(u.uNod, Math.sin(t * 0.53) * 0.03 + 0.02);
                gl.uniform1f(u.uBreath, Math.sin(t * 1.5));
                gl.drawElements(gl.TRIANGLES, data.indices.length, gl.UNSIGNED_INT, 0);
                canvas.parentElement.dataset.model = 'on';
            }
            if (!still || grabbed || Math.abs(speed) > 0.01) wake();
        }

        // Head and shoulders of the driver as they stand now. The picture is only there right after drawing.
        state.photo = function (target) {
            cancelAnimationFrame(frame);
            draw(performance.now());
            var side = canvas.height * 0.36, wide = side * target.width / target.height;
            target.getContext('2d').drawImage(canvas, (canvas.width - wide) / 2, canvas.height * 0.015, wide, side, 0, 0, target.width, target.height);
        };

        function wake() { if (!frame && visible && !state.gone) frame = requestAnimationFrame(draw); }

        state.watch = new IntersectionObserver(function (entries) { visible = entries[entries.length - 1].isIntersecting; wake(); });
        state.watch.observe(canvas);
        state.size = new ResizeObserver(wake);
        state.size.observe(canvas);
        state.stop = function () {
            cancelAnimationFrame(frame);
            state.watch.disconnect();
            state.size.disconnect();
            var lose = gl.getExtension('WEBGL_lose_context');
            if (lose) lose.loseContext();
        };

        canvas.addEventListener('pointerdown', function (e) { grabbed = { x: e.clientX, at: e.timeStamp }; speed = 0; canvas.setPointerCapture(e.pointerId); wake(); });
        canvas.addEventListener('pointermove', function (e) {
            if (!grabbed) return;
            var by = (e.clientX - grabbed.x) * 0.011, time = Math.max(e.timeStamp - grabbed.at, 1) / 1000;
            turned += by; speed = clamp(by / time, -9, 9) * 0.6; grabbed = { x: e.clientX, at: e.timeStamp };
        });
        ['pointerup', 'pointercancel'].forEach(function (name) { canvas.addEventListener(name, function (e) { if (grabbed && e.timeStamp - grabbed.at > 90) speed = 0; grabbed = null; wake(); }); });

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

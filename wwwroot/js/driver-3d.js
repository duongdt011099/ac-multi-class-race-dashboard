// The 3D racing driver of the career market (Components/Features/Career/CareerDriverFigure.razor).
// There is no model file: the body is described with distance functions (how far is a point from the
// surface), turned into triangles once per visit, and drawn with WebGL. Suit and helmet designs are
// painted in the shader, so another driver only needs other colours. Without WebGL 2 the drawing
// underneath stays visible. Units are metres; y is up and the driver looks along +z.
window.wecDriver3d = (function () {
    var BODY = 0, ARM = 1, GLOVE = 2, HELMET = 3, VISOR = 4, BLACK = 5, METAL = 6;

    // ---------- Shapes ----------

    function mix(a, b, t) { return a + (b - a) * t; }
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
        return Math.hypot(px - dx * t, py - dy * t, pz - dz * t) - mix(ra, rb, t);
    }

    function ellipsoid(x, y, z, c, r) {
        var px = x - c[0], py = y - c[1], pz = z - c[2];
        var k0 = Math.hypot(px / r[0], py / r[1], pz / r[2]);
        var k1 = Math.hypot(px / (r[0] * r[0]), py / (r[1] * r[1]), pz / (r[2] * r[2]));
        return k1 < 1e-6 ? -Math.min(r[0], r[1], r[2]) : k0 * (k0 - 1) / k1;
    }

    function trunk(x, y, z) {
        var d = limb(x / 1.2, y, z / 0.84, [0, 1.05, 0], [0, 1.33, 0], 0.122, 0.148) * 0.88;
        d = join(d, limb(x, y, z, [-0.155, 1.4, -0.012], [0.155, 1.4, -0.012], 0.062, 0.062), 0.09);
        return join(d, ellipsoid(x, y, z, [0, 0.93, -0.005], [0.172, 0.125, 0.13]), 0.08);
    }

    // Loose cloth folds where a suit bunches up.
    function folds(x, y, z, amount) {
        return amount <= 0 ? 0 : amount * (Math.sin(y * 105 + x * 34 + Math.sin(z * 40 + x * 21) * 1.6) * 0.6 + Math.sin(y * 61 - x * 47 + z * 30) * 0.4);
    }

    function body(x, y, z) {
        var d = trunk(x, y, z), side = Math.abs(x);
        d = join(d, limb(x, y, z, [0, 1.43, -0.008], [0, 1.487, -0.004], 0.086, 0.076), 0.025);
        var leg = limb(side, y, z, [0.092, 0.9, 0], [0.118, 0.52, 0.018], 0.098, 0.074);
        leg = join(leg, limb(side, y, z, [0.118, 0.52, 0.018], [0.136, 0.13, -0.012], 0.074, 0.062), 0.03);
        d = join(d, leg, 0.035);
        var bunch = 0.0042 * (smooth(0.12, 0.02, Math.abs(y - 0.5)) + smooth(0.14, 0.03, Math.abs(y - 1.09)) + smooth(0.1, 0.02, Math.abs(y - 0.24)) + 0.7 * smooth(0.08, 0.01, Math.abs(y - 0.83)));
        return d + folds(x, y, z, bunch);
    }

    // Each arm: shoulder, elbow, wrist. The first lies on top, the second goes under it.
    var FRONT = [[-0.2, 1.392, -0.012], [-0.288, 1.165, 0.062], [0.115, 1.226, 0.182]];
    var BACK = [[0.2, 1.392, -0.012], [0.288, 1.15, 0.062], [-0.14, 1.142, 0.122]];

    function arm(points) {
        var s = points[0], e = points[1], w = points[2];
        return function (x, y, z) {
            var d = join(limb(x, y, z, s, e, 0.071, 0.057), limb(x, y, z, e, w, 0.057, 0.043), 0.02);
            var near = Math.hypot(x - e[0], y - e[1], z - e[2]);
            return d + folds(x, y, z, 0.0045 * smooth(0.17, 0.03, near) + 0.0016);
        };
    }

    // Where a point is along the sleeve (0 shoulder, 1 wrist) and how far it faces away from the body.
    function sleeve(points) {
        var s = points[0], e = points[1], w = points[2], out = s[0] < 0 ? -1 : 1;
        return function (x, y, z) {
            var upper = limb(x, y, z, s, e, 0.071, 0.057) < limb(x, y, z, e, w, 0.057, 0.043);
            var a = upper ? s : e, b = upper ? e : w;
            var dx = b[0] - a[0], dy = b[1] - a[1], dz = b[2] - a[2];
            var t = clamp(((x - a[0]) * dx + (y - a[1]) * dy + (z - a[2]) * dz) / (dx * dx + dy * dy + dz * dz), 0, 1);
            // Straight out from the bone, so that folds in the cloth do not bend the stripes.
            var n = [x - a[0] - dx * t, y - a[1] - dy * t, z - a[2] - dz * t], l = Math.hypot(n[0], n[1], n[2]) || 1;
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
        var d = ellipsoid(x, y, z, [0, 1.708, -0.008], [0.13, 0.144, 0.152]);
        d = join(d, ellipsoid(x, y, z, [0, 1.632, 0.04], [0.103, 0.082, 0.122]), 0.055);
        d = join(d, limb(x, y, z, [-0.05, 1.79, -0.118], [0.05, 1.79, -0.118], 0.011, 0.011), 0.035);
        return d;
    }

    function helmet(x, y, z) {
        // Open at the bottom, with a rounded rim.
        return -join(-shell(x, y, z), -(1.566 + z * 0.06 - y), 0.02);
    }

    // The eye opening, measured on the shell: across is the way around it from the middle.
    function opening(x, y, z) {
        var across = Math.abs(Math.atan2(x, z + 0.008)) * 0.14, drop = 0.018 * smooth(0.05, 0.2, across);
        var qx = across - 0.172, qy = Math.abs(y - 1.708 - drop * 0.4) - (0.033 - drop * 0.6);
        return Math.hypot(Math.max(qx, 0), Math.max(qy, 0)) + Math.min(Math.max(qx, qy), 0) - 0.014;
    }

    function visor(x, y, z) {
        var s = shell(x, y, z);
        return Math.max(s - 0.0048, -(s + 0.008), opening(x, y, z));
    }

    function trimmings(x, y, z) {
        var s = shell(x, y, z), side = Math.abs(x);
        var gasket = Math.max(s - 0.0022, -(s + 0.008), opening(x, y, z) - 0.007);
        var pivot = Math.max(Math.hypot(y - 1.712, z - 0.006) - 0.017, Math.abs(side - 0.13) - 0.007);
        var neck = limb(x, y, z, [0, 1.44, -0.008], [0, 1.6, 0.004], 0.07, 0.074);
        return Math.min(gasket, pivot, neck);
    }

    function belt(x, y, z) { return Math.max(trunk(x, y, z) - 0.007, Math.abs(y - 0.99) - 0.019); }

    function boots(x, y, z) {
        var side = Math.abs(x);
        var d = limb(side, y, z, [0.136, 0.17, -0.012], [0.138, 0.07, -0.022], 0.066, 0.052);
        return Math.max(join(d, limb(side, y, z, [0.138, 0.05, -0.03], [0.158, 0.04, 0.14], 0.047, 0.04), 0.03), -y);
    }

    function buckle(x, y, z) {
        return Math.max(trunk(x, y, z) - 0.012, Math.abs(y - 0.99) - 0.022, Math.abs(x) - 0.026, -z);
    }

    var PARTS = [
        { kind: BODY, f: body, lo: [-0.26, 0.08, -0.2], hi: [0.26, 1.52, 0.2], cell: 0.0085 },
        { kind: ARM, f: arm(FRONT), uv: sleeve(FRONT), lo: [-0.37, 1.08, -0.1], hi: [0.18, 1.48, 0.25], cell: 0.0062 },
        { kind: ARM, f: arm(BACK), uv: sleeve(BACK), lo: [-0.2, 1.07, -0.1], hi: [0.37, 1.48, 0.2], cell: 0.0062 },
        { kind: GLOVE, f: glove, lo: [0.02, 1.15, 0.04], hi: [0.33, 1.34, 0.25], cell: 0.0036 },
        { kind: HELMET, f: lowered(helmet), lo: [-0.15, 1.488, -0.18], hi: [0.15, 1.82, 0.19], cell: 0.0048 },
        { kind: VISOR, f: lowered(visor), lo: [-0.15, 1.578, -0.08], hi: [0.15, 1.738, 0.19], cell: 0.0036 },
        { kind: BLACK, f: lowered(trimmings), lo: [-0.15, 1.4, -0.1], hi: [0.15, 1.738, 0.19], cell: 0.0044 },
        { kind: BLACK, f: belt, lo: [-0.22, 0.95, -0.17], hi: [0.22, 1.03, 0.17], cell: 0.006 },
        { kind: BLACK, f: boots, lo: [-0.24, -0.01, -0.11], hi: [0.24, 0.26, 0.2], cell: 0.0075 },
        { kind: METAL, f: buckle, lo: [-0.04, 0.95, 0.05], hi: [0.04, 1.03, 0.17], cell: 0.004 }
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
            var far = Math.abs(middle) > reach;
            for (z = bz; z < Math.min(bz + STEP, nz); z++) for (y = by; y < Math.min(by + STEP, ny); y++) for (x = bx; x < Math.min(bx + STEP, nx); x++) {
                values[x + y * row + z * layer] = far ? middle : f(lo[0] + x * c, lo[1] + y * c, lo[2] + z * c);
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
        var l = Math.hypot(x, y, z) || 1;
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
                    d = Math.min(d, part.f(x, y, z));
                }
                dark += (h - Math.max(d, 0)) / h * [0.2, 0.28, 0.3, 0.22][s];
            }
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
        out vec3 vObj, vPos, vNormal; out vec3 vData; flat out int vKind;
        mat3 turn(float a) { float c = cos(a), s = sin(a); return mat3(c, 0., -s, 0., 1., 0., s, 0., c); }
        mat3 nod(float a) { float c = cos(a), s = sin(a); return mat3(1., 0., 0., 0., c, s, 0., -s, c); }
        void main() {
            vec3 p = aPos, n = aNormal; int kind = int(aData.w + .5);
            p.x *= uFlip; n.x *= uFlip;
            vObj = p; vData = aData.xyz; vKind = kind;
            float chest = smoothstep(.98, 1.3, p.y);
            if (kind >= 3 && p.y > 1.5) {
                mat3 m = turn(uHead) * nod(uNod); vec3 pivot = vec3(0., 1.51, -.01);
                p = m * (p - pivot) + pivot; n = m * n;
            } else { p.z += uBreath * .005 * chest * step(0., p.z); }
            p.y += uBreath * .003 * chest;
            mat3 r = turn(uYaw);
            vPos = r * p; vNormal = r * n;
            gl_Position = uView * vec4(vPos, 1.);
        }`;

    var FRAGMENT = `#version 300 es
        precision highp float;
        in vec3 vObj, vPos, vNormal; in vec3 vData; flat in int vKind;
        uniform vec3 uSuit, uAccent, uTrim, uEye; uniform int uStyle; uniform sampler2D uText;
        out vec4 color;

        float line(float d, float w) { float a = fwidth(d) * .8; return 1. - smoothstep(w - a, w + a, abs(d)); }
        float above(float d) { float a = fwidth(d) * .8; return smoothstep(-a, a, d); }
        float box(vec2 p, vec2 c, vec2 h) { vec2 q = abs(p - c) - h; return above(-max(q.x, q.y)); }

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
                if (uStyle == 0) { float e = ax - .098 - (p.y - 1.) * .05; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .0045)); }
                else if (uStyle == 1) { float e = p.y - 1.275 - ax * .28; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e + .012, .006)); }
                else { float e = p.y - 1.27 - p.x * .95; c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e + .02, .009)); }
                c = mix(c, uTrim, above(p.y - 1.474));
            } else {
                float e = ax - mix(.198, .158, smoothstep(.9, .5, p.y));
                c = mix(c, uAccent, above(e)); c = mix(c, uTrim, line(e, .0045));
            }
            if (n.z > 0.) c = mix(c, c * .35, line(p.x, .0016) * step(1., p.y));
            // Name on the chest and across the shoulders, always readable whichever arm is on top.
            if (n.z > .2) {
                float s = p.x > 0. ? 1. : -1.;
                vec2 u = (vec2(ax, p.y) - vec2(.034, 1.322)) / vec2(.088, .027);
                if (u.x > 0. && u.x < 1. && u.y > 0. && u.y < 1.) {
                    if (s > 0.) { vec4 t = texture(uText, vec2(u.x, 1. - u.y)); c = mix(vec3(.93), vec3(.02), t.a); }
                    else { float k = step(.5, fract((u.x - u.y * .35) * 2.5)); c = mix(uTrim, vec3(.03), k); }
                }
            } else if (n.z < -.2) {
                vec2 u = (vec2(-p.x, p.y) - vec2(-.115, 1.3)) / vec2(.23, .069);
                if (u.x > 0. && u.x < 1. && u.y > 0. && u.y < 1.) c = mix(c, uTrim, texture(uText, vec2(u.x, 1. - u.y)).a);
            }
            return c;
        }

        vec3 sleeve(vec3 d) {
            vec3 c = uStyle == 1 ? uAccent : uSuit;
            if (uStyle == 2) { c = mix(uAccent, c, above(d.x - .27)); c = mix(c, uTrim, line(d.x - .27, .012)); }
            float e = d.y - .8;
            c = mix(c, uStyle == 1 ? uSuit : uAccent, above(e) * step(.05, d.x)); c = mix(c, uTrim, line(e, .05) * step(.05, d.x));
            return mix(c, uAccent, above(d.x - .93));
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
            if (p.z > .08) {
                float slot = max(box(p.xy, vec2(0., 1.632), vec2(.034, .0035)), box(p.xy, vec2(0., 1.618), vec2(.028, .0035)));
                c = mix(c, vec3(.006), slot);
            }
            return c;
        }

        void main() {
            vec3 n = normalize(vNormal), v = normalize(uEye - vPos), p = vObj;
            if (vKind >= 3) p.y += .052;
            float ao = vData.z, facing = clamp(dot(n, v), 0., 1.), fres = pow(1. - facing, 5.);
            vec3 base, c; float gloss = 0., rough = .5, sheen = 0.;

            if (vKind == 0) { base = suit(p, dFdx(p) == vec3(0.) ? n : normalize(cross(dFdx(p), dFdy(p))) ); sheen = .22; }
            else if (vKind == 1) { base = sleeve(vData); sheen = .22; }
            else if (vKind == 2) { base = vec3(.012, .0125, .015); sheen = .03; gloss = .02; rough = .4; }
            else if (vKind == 3) { base = lid(p); gloss = .06; rough = .03; }
            else if (vKind == 4) { base = vec3(.004, .005, .008); gloss = .3; rough = .0; }
            else if (vKind == 5) { base = vec3(.01, .011, .013); gloss = .015; sheen = .03; }
            else { base = vec3(.5, .52, .56); gloss = .5; rough = .15; }

            // Key light from the upper left, a cool fill from the right and a rim from behind.
            vec3 key = normalize(vec3(-.55, .75, .75)), fill = normalize(vec3(.9, .1, .55)), back = normalize(vec3(.6, .5, -.9));
            float wrap = clamp(dot(n, key) * .8 + .2, 0., 1.);
            vec3 light = vec3(2.1, 2.02, 1.9) * wrap * wrap * mix(ao, 1., .25)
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

    function nameImage(text) {
        var canvas = document.createElement('canvas');
        canvas.width = 512; canvas.height = 154;
        var ctx = canvas.getContext('2d'), size = 130;
        ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        do { ctx.font = '800 ' + size + 'px "Arial Narrow", Arial, sans-serif'; size -= 6; } while (size > 30 && ctx.measureText(text).width > 480);
        ctx.fillText(text, 256, 84);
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
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, nameImage(l.label));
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

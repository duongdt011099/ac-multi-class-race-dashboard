// The 3D trophies and the cabinet they stand in (Components/Features/Achievements/TrophyStage.razor).
// Like the driver in driver-3d.js there is no model file: every surface is described with a formula,
// turned into triangles once and drawn with WebGL. Metals, glass and lamps are painted in the shaders.
// Without WebGL 2 the drawing underneath is shown instead. y is up and the viewer stands at +z.
window.wecTrophy3d = (function () {
    var METAL = 0, STONE = 1, PLATE = 2, INSIDE = 3, CRYSTAL = 4;
    var FRAME = 0, BACK = 1, SHELF = 2, LAMP = 3, EDGE = 4;

    // One compartment of the cabinet.
    var WIDE = 1.08, HIGH = 1.4, FRONT = 0.34, REAR = -0.34, WALL = 0.02;

    function mix(a, b, t) { return a + (b - a) * t; }
    function clamp(v, lo, hi) { return v < lo ? lo : v > hi ? hi : v; }
    function smooth(lo, hi, v) { var t = clamp((v - lo) / (hi - lo), 0, 1); return t * t * (3 - 2 * t); }

    // ---------- Surfaces ----------

    // vertices: position, normal, uv, kind
    function shape() { return { vertices: [], indices: [], count: 0 }; }

    function put(out, p, n, u, v, kind) {
        out.vertices.push(p[0], p[1], p[2], n[0], n[1], n[2], u, v, kind);
        return out.count++;
    }

    function cross(a, b) { return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]; }
    function minus(a, b) { return [a[0] - b[0], a[1] - b[1], a[2] - b[2]]; }
    function unit(a) { var l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; }

    // A smooth surface f(u, v) with u and v from 0 to 1. The normals follow from the formula itself.
    function surface(out, f, nu, nv, kind, flip) {
        var first = out.count, h = 1e-3;
        for (var i = 0; i <= nu; i++) for (var j = 0; j <= nv; j++) {
            var u = i / nu, v = j / nv;
            var a = minus(f(Math.min(u + h, 1), v), f(Math.max(u - h, 0), v)), b = minus(f(u, v + h), f(u, v - h));
            var n = unit(cross(b, a));
            put(out, f(u, v), flip ? [-n[0], -n[1], -n[2]] : n, u, v, kind);
        }
        for (i = 0; i < nu; i++) for (j = 0; j < nv; j++) {
            var at = first + i * (nv + 1) + j;
            out.indices.push(at, at + 1, at + nv + 1, at + 1, at + nv + 2, at + nv + 1);
        }
    }

    // A smooth line through the points.
    function curve(points) {
        return function (t) {
            var x = clamp(t, 0, 1) * (points.length - 1), i = Math.min(Math.floor(x), points.length - 2), k = x - i;
            var a = points[Math.max(i - 1, 0)], b = points[i], c = points[i + 1], d = points[Math.min(i + 2, points.length - 1)];
            return b.map(function (_, s) {
                return 0.5 * (2 * b[s] + (c[s] - a[s]) * k + (2 * a[s] - 5 * b[s] + 4 * c[s] - d[s]) * k * k + (3 * b[s] - a[s] - 3 * c[s] + d[s]) * k * k * k);
            });
        };
    }

    // Turned on a lathe: the points are [radius, height] from the bottom up. ripple changes the radius around the axis.
    function lathe(out, points, kind, ripple) {
        var line = curve(points);
        surface(out, function (u, v) {
            var p = line(u), a = v * Math.PI * 2, r = Math.max(p[0], 0.0004) * (ripple ? ripple(a, p[1]) : 1);
            return [Math.sin(a) * r, p[1], Math.cos(a) * r];
        }, (points.length - 1) * 7, 72, kind);
    }

    // A handle: a bent rod in the plane of the cup, thinner at its ends.
    function handle(out, points, thick, side) {
        var line = curve(points);
        surface(out, function (u, v) {
            var p = line(u), a = line(Math.max(u - 0.01, 0)), b = line(Math.min(u + 0.01, 1));
            var tx = b[0] - a[0], ty = b[1] - a[1], l = Math.hypot(tx, ty) || 1, angle = v * Math.PI * 2;
            var r = thick * (0.62 + 0.38 * Math.sin(clamp(u, 0, 1) * Math.PI)), across = Math.cos(angle) * r;
            return [side * (p[0] - ty / l * across), p[1] + tx / l * across, Math.sin(angle) * r * 1.35];
        }, 44, 14, METAL, side > 0);
    }

    // Flat faces keep their own corners, so that they stay sharp.
    function facet(out, a, b, c, kind) {
        var n = unit(cross(minus(b, a), minus(c, a)));
        [a, b, c].forEach(function (p) { out.indices.push(put(out, p, n, 0, 0, kind)); });
    }

    function face(out, a, b, c, d, kind) {
        var n = unit(cross(minus(b, a), minus(c, a)));
        var at = [put(out, a, n, 0, 0, kind), put(out, b, n, 1, 0, kind), put(out, c, n, 1, 1, kind), put(out, d, n, 0, 1, kind)];
        out.indices.push(at[0], at[1], at[2], at[0], at[2], at[3]);
    }

    // ---------- Trophies ----------

    // The black stone foot with the name plate, slightly narrower towards the top.
    var FOOT = 0.2;
    function foot(out) {
        function ring(w, y, cut) {
            var c = w - cut;
            return [[-c, y, w], [c, y, w], [w, y, c], [w, y, -c], [c, y, -w], [-c, y, -w], [-w, y, -c], [-w, y, c]];
        }
        var rings = [ring(0.235, 0, 0.03), ring(0.235, 0.028, 0.03), ring(0.222, 0.036, 0.03), ring(0.208, FOOT - 0.01, 0.03), ring(0.198, FOOT, 0.03)];
        for (var r = 0; r < rings.length - 1; r++) for (var i = 0; i < 8; i++) {
            face(out, rings[r][i], rings[r][(i + 1) % 8], rings[r + 1][(i + 1) % 8], rings[r + 1][i], STONE);
        }
        var top = rings[rings.length - 1];
        for (i = 1; i < 7; i++) facet(out, top[0], top[i], top[i + 1], STONE);
        // The plate lies on the sloping front.
        var lean = function (y) { return mix(0.222, 0.208, (y - 0.036) / (FOOT - 0.046)) + 0.004; };
        face(out, [-0.168, 0.05, lean(0.05)], [0.168, 0.05, lean(0.05)], [0.168, 0.178, lean(0.178)], [-0.168, 0.178, lean(0.178)], PLATE);
    }

    function flutes(count, depth, from, to) {
        return function (a, y) { return 1 + depth * Math.abs(Math.sin(a * count / 2)) * smooth(to, from, y); };
    }

    // The classic cup of a race.
    function cup() {
        var out = shape();
        foot(out);
        lathe(out, [[0.001, 0.2], [0.13, 0.2], [0.138, 0.212], [0.13, 0.226]], METAL);
        lathe(out, [[0.13, 0.226], [0.095, 0.238], [0.055, 0.262], [0.034, 0.305], [0.028, 0.35]], METAL);
        lathe(out, [[0.028, 0.35], [0.05, 0.362], [0.058, 0.38], [0.05, 0.398], [0.028, 0.41]], METAL);
        lathe(out, [[0.028, 0.41], [0.04, 0.428], [0.1, 0.452], [0.152, 0.515], [0.168, 0.6]], METAL, flutes(20, 0.055, 0.5, 0.6));
        lathe(out, [[0.168, 0.6], [0.176, 0.606], [0.176, 0.616], [0.168, 0.622]], METAL);
        lathe(out, [[0.168, 0.622], [0.166, 0.7], [0.174, 0.79], [0.198, 0.87]], METAL);
        lathe(out, [[0.198, 0.87], [0.209, 0.876], [0.207, 0.887], [0.193, 0.884]], METAL);
        lathe(out, [[0.193, 0.884], [0.168, 0.79], [0.158, 0.66], [0.1, 0.5], [0.001, 0.47]], INSIDE);
        [-1, 1].forEach(function (side) {
            handle(out, [[0.165, 0.79], [0.205, 0.835], [0.262, 0.845], [0.305, 0.79], [0.298, 0.7], [0.25, 0.62], [0.195, 0.575], [0.145, 0.53]], 0.0165, side);
            handle(out, [[0.262, 0.845], [0.268, 0.885], [0.3, 0.898], [0.322, 0.872], [0.306, 0.85]], 0.0085, side);
        });
        return out;
    }

    // The tall cup with a lid, for second and third place of a whole season.
    function urn() {
        var out = shape();
        foot(out);
        lathe(out, [[0.001, 0.2], [0.148, 0.2], [0.156, 0.213], [0.148, 0.228]], METAL);
        lathe(out, [[0.148, 0.228], [0.1, 0.244], [0.06, 0.275], [0.036, 0.325], [0.031, 0.37]], METAL, flutes(16, 0.06, 0.3, 0.24));
        lathe(out, [[0.031, 0.37], [0.062, 0.386], [0.07, 0.408], [0.06, 0.43], [0.031, 0.444]], METAL);
        lathe(out, [[0.031, 0.444], [0.05, 0.462], [0.115, 0.49], [0.166, 0.56], [0.182, 0.66]], METAL, flutes(24, 0.06, 0.54, 0.66));
        lathe(out, [[0.182, 0.66], [0.192, 0.667], [0.192, 0.68], [0.182, 0.687]], METAL);
        lathe(out, [[0.182, 0.687], [0.176, 0.76], [0.18, 0.84], [0.194, 0.89]], METAL);
        lathe(out, [[0.194, 0.89], [0.211, 0.897], [0.211, 0.914], [0.194, 0.92]], METAL);
        lathe(out, [[0.194, 0.92], [0.17, 0.962], [0.11, 0.996], [0.05, 1.012], [0.024, 1.03]], METAL, flutes(24, 0.04, 0.99, 0.93));
        lathe(out, [[0.024, 1.03], [0.02, 1.045], [0.04, 1.062], [0.05, 1.088], [0.036, 1.116], [0.012, 1.135], [0.001, 1.165]], METAL);
        [-1, 1].forEach(function (side) {
            handle(out, [[0.176, 0.83], [0.215, 0.885], [0.285, 0.9], [0.338, 0.84], [0.33, 0.735], [0.272, 0.65], [0.208, 0.605], [0.155, 0.56]], 0.019, side);
            handle(out, [[0.285, 0.9], [0.292, 0.945], [0.328, 0.958], [0.352, 0.928], [0.334, 0.904]], 0.0095, side);
        });
        return out;
    }

    // World champion: a crystal star carried by a twisted column.
    function star() {
        var out = shape();
        foot(out);
        lathe(out, [[0.001, 0.2], [0.15, 0.2], [0.158, 0.213], [0.15, 0.228]], METAL);
        lathe(out, [[0.15, 0.228], [0.105, 0.25], [0.07, 0.31], [0.05, 0.42], [0.046, 0.52], [0.056, 0.6], [0.084, 0.66]], METAL, function (a, y) {
            return 1 + 0.16 * Math.abs(Math.sin((a + (y - 0.2) * 5.5) * 3)) * smooth(0.23, 0.3, y) * smooth(0.67, 0.6, y);
        });
        lathe(out, [[0.084, 0.66], [0.1, 0.667], [0.1, 0.682], [0.084, 0.69]], METAL);
        lathe(out, [[0.084, 0.69], [0.06, 0.7], [0.03, 0.708], [0.001, 0.71]], METAL);
        // Three claws hold the star from below.
        [-1, 1].forEach(function (side) {
            handle(out, [[0.05, 0.68], [0.1, 0.7], [0.128, 0.75], [0.112, 0.8]], 0.012, side);
        });
        var middle = 0.945, points = [];
        for (var i = 0; i < 10; i++) {
            var a = i * Math.PI / 5, r = i % 2 ? 0.112 : 0.262;
            points.push([Math.sin(a) * r, middle + Math.cos(a) * r, 0]);
        }
        [1, -1].forEach(function (s) {
            for (var i = 0; i < 10; i++) {
                var p = points[i], q = points[(i + 1) % 10], rim = 0.02 * s, lift = 0.052 * s;
                // An inner star raised a little, then the ridge down to the rim.
                var pi = [p[0] * 0.52, middle + (p[1] - middle) * 0.52, lift], qi = [q[0] * 0.52, middle + (q[1] - middle) * 0.52, lift];
                var po = [p[0], p[1], rim * 0.5], qo = [q[0], q[1], rim * 0.5], top = [0, middle, 0.088 * s];
                if (s > 0) { facet(out, top, qi, pi, CRYSTAL); facet(out, pi, qi, po, CRYSTAL); facet(out, qi, qo, po, CRYSTAL); }
                else { facet(out, top, pi, qi, CRYSTAL); facet(out, pi, po, qi, CRYSTAL); facet(out, qi, po, qo, CRYSTAL); }
                if (s > 0) face(out, [p[0], p[1], 0.01], [q[0], q[1], 0.01], [q[0], q[1], -0.01], [p[0], p[1], -0.01], CRYSTAL);
            }
        });
        return out;
    }

    var MAKERS = { cup: cup, urn: urn, star: star }, made = {};

    function model(name) {
        if (!made[name]) {
            var out = MAKERS[name]();
            made[name] = { vertices: new Float32Array(out.vertices), indices: new Uint32Array(out.indices) };
        }
        return made[name];
    }

    // ---------- Cabinet ----------

    // Where each trophy stands. Every second shelf runs backwards, so the next trophy is always the neighbour.
    function plan(count) {
        var rows = count <= 3 ? 1 : count <= 12 ? 2 : 3, cols = Math.max(3, Math.ceil(count / rows));
        return {
            rows: rows, cols: cols, wide: cols * WIDE, high: rows * HIGH,
            spot: function (i) {
                var row = Math.floor(i / cols), col = i % cols;
                if (row % 2) col = cols - 1 - col;
                return [(col - (cols - 1) / 2) * WIDE, (rows - 1 - row) * HIGH, 0];
            },
            at: function (x, y) {
                var col = Math.round(x / WIDE + (cols - 1) / 2), row = rows - 1 - Math.floor(y / HIGH);
                if (col < 0 || col >= cols || row < 0 || row >= rows) return -1;
                var i = row * cols + (row % 2 ? cols - 1 - col : col);
                return i < count ? i : -1;
            }
        };
    }

    // vertices: position, normal, compartment x and y, lit, kind
    function cabinet(layout, count) {
        var out = shape(), cell = [0, 0, 0];

        function box(lo, hi, kind) {
            for (var axis = 0; axis < 3; axis++) for (var s = 0; s < 2; s++) {
                var u = (axis + 1) % 3, v = (axis + 2) % 3, n = [0, 0, 0], first = out.count;
                n[axis] = s ? 1 : -1;
                for (var k = 0; k < 4; k++) {
                    var p = [0, 0, 0];
                    p[axis] = s ? hi[axis] : lo[axis]; p[u] = k === 1 || k === 2 ? hi[u] : lo[u]; p[v] = k > 1 ? hi[v] : lo[v];
                    out.vertices.push(p[0], p[1], p[2], n[0], n[1], n[2], cell[0], cell[1], cell[2], kind); out.count++;
                }
                out.indices.push(first, first + 1, first + 2, first, first + 2, first + 3);
            }
        }

        var left = -layout.wide / 2, right = layout.wide / 2, half = WIDE / 2;
        for (var i = 0; i < layout.rows * layout.cols; i++) {
            var p = layout.spot(i), x = p[0], y = p[1];
            cell = [x, y, i < count ? 1 : 0.32];
            box([x - half + WALL, y, REAR - 0.02], [x + half - WALL, y + HIGH, REAR], BACK);
            box([x - half + WALL, y - 0.03, REAR], [x + half - WALL, y, FRONT - 0.012], SHELF);
            box([x - half, y, REAR], [x - half + WALL, y + HIGH, FRONT - 0.012], FRAME);
            box([x + half - WALL, y, REAR], [x + half, y + HIGH, FRONT - 0.012], FRAME);
            box([x - half + WALL, y + HIGH - 0.06, REAR], [x + half - WALL, y + HIGH - 0.03, FRONT - 0.012], FRAME);
            box([x - half + 0.07, y + HIGH - 0.068, 0.17], [x + half - 0.07, y + HIGH - 0.06, 0.2], LAMP);
            // A thin metal strip along the front of the shelf.
            box([x - half, y - 0.034, FRONT - 0.012], [x + half, y - 0.004, FRONT], EDGE);
        }

        cell = [0, -10, 0];
        for (var c = 0; c <= layout.cols; c++) box([left + c * WIDE - 0.02, 0, FRONT - 0.012], [left + c * WIDE + 0.02, layout.high, FRONT], FRAME);
        box([left - 0.07, -0.26, REAR - 0.05], [right + 0.07, -0.034, FRONT + 0.03], FRAME);
        box([left - 0.07, layout.high - 0.034, REAR - 0.05], [right + 0.07, layout.high + 0.12, FRONT + 0.03], FRAME);
        box([left - 0.07, -0.034, REAR - 0.05], [left, layout.high, FRONT + 0.03], FRAME);
        box([right, -0.034, REAR - 0.05], [right + 0.07, layout.high, FRONT + 0.03], FRAME);
        box([left - 0.07, layout.high + 0.12, REAR - 0.05], [right + 0.07, layout.high + 0.132, FRONT + 0.034], EDGE);
        box([left - 0.07, -0.05, FRONT + 0.03], [right + 0.07, -0.038, FRONT + 0.036], EDGE);
        return { vertices: new Float32Array(out.vertices), indices: new Uint32Array(out.indices) };
    }

    // ---------- Shaders ----------

    var TONE = `
        vec3 tone(vec3 c) { c = c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14); return pow(clamp(c, 0., 1.), vec3(1. / 2.2)); }`;

    var CASE_VERTEX = `#version 300 es
        layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNormal; layout(location=2) in vec4 aCell;
        uniform mat4 uView; out vec3 vPos, vNormal, vCell; flat out int vKind;
        void main() { vPos = aPos; vNormal = aNormal; vCell = aCell.xyz; vKind = int(aCell.w + .5); gl_Position = uView * vec4(aPos, 1.); }`;

    var CASE_FRAGMENT = `#version 300 es
        precision highp float;
        in vec3 vPos, vNormal, vCell; flat in int vKind;
        uniform vec3 uEye, uFocus; uniform float uSpread;
        out vec4 color;
        const float HIGH = ${HIGH.toFixed(3)}, REAR = ${REAR.toFixed(3)};
        const vec3 WARM = vec3(1.5, 1.08, .7);

        // The lamp is a strip under the board above.
        float lamp(vec3 p, vec3 n) {
            vec3 l = vec3(clamp(p.x, -.42, .42), HIGH - .08, .18) - p; float d = dot(l, l);
            return max(dot(n, l) / sqrt(d), 0.) / (d * 1.6 + .16);
        }

        vec3 panel(vec3 p) {
            // Upright slats with a soft pool of light behind the trophy.
            float s = abs(fract(p.x * 13.) - .5), a = fwidth(p.x * 13.);
            float gap = smoothstep(.41 - a, .47 + a, s);
            vec3 c = mix(vec3(.06, .054, .056), vec3(.01, .009, .01), gap);
            return c * (lamp(p, vec3(0., 0., 1.)) * 1.5 + .3 * exp(-dot(p.xy - vec2(0., .62), p.xy - vec2(0., .62)) * 3.)) * WARM;
        }

        void main() {
            vec3 n = normalize(vNormal), v = normalize(uEye - vPos), p = vPos - vec3(vCell.xy, 0.), c;
            float fres = pow(1. - clamp(dot(n, v), 0., 1.), 5.), stands = step(.5, vCell.z);
            if (vKind == 1) c = panel(p) * vCell.z;
            else if (vKind == 2 && n.y > .5) {
                float r = length(max(abs(p.xz) - vec2(.17), 0.));
                float shadow = mix(1., mix(.12, 1., smoothstep(0., .2, r)), stands);
                c = vec3(.05, .048, .05) * lamp(p, n) * WARM * shadow;
                // Polished: the back panel and the black foot are mirrored in it.
                vec3 m = reflect(-v, n); float t = (REAR - p.z) / min(m.z, -.02);
                vec3 hit = p + m * t; vec3 seen = panel(vec3(hit.x, clamp(hit.y, 0., HIGH), REAR));
                float across = p.x + m.x * max((.0 - p.z) / min(m.z, -.02), 0.);
                seen *= 1. - stands * .8 * smoothstep(.24, .2, abs(across)) * step(-.1, p.z);
                c += seen * (.35 + .5 * fres);
                c *= vCell.z;
            }
            else if (vKind == 3) c = vec3(6., 5.2, 4.1) * mix(.12, 1., stands);
            else if (vKind == 4) c = vec3(.36, .3, .2) * (.35 + .5 * abs(n.y) + .5 * n.z) + vec3(.3) * fres;
            else {
                float inside = step(-5., vCell.y);
                c = vec3(.02, .021, .026) * (.55 + .5 * n.y + .4 * n.z);
                c += vec3(.045, .046, .054) * lamp(p, n) * WARM * vCell.z * inside;
                c += vec3(.05, .055, .07) * fres;
            }
            // The compartment in view is the bright one.
            float near = exp(-dot(vPos.xy - uFocus.xy, vPos.xy - uFocus.xy) / uSpread);
            c *= mix(.34, 1.1, near);
            color = vec4(tone(c), 1.);
        }
        `.replace('void main()', TONE + '\n        void main()');

    var VERTEX = `#version 300 es
        layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNormal; layout(location=2) in vec3 aData;
        uniform mat4 uView; uniform vec3 uPlace; uniform float uYaw, uScale;
        out vec3 vPos, vNormal, vObj; out vec2 vUv; flat out int vKind;
        void main() {
            float c = cos(uYaw), s = sin(uYaw); mat3 r = mat3(c, 0., -s, 0., 1., 0., s, 0., c);
            vObj = aPos; vec3 q = r * aPos * uScale;
            vPos = q + uPlace; vNormal = r * aNormal; vUv = aData.xy; vKind = int(aData.z + .5);
            gl_Position = uView * vec4(vPos, 1.);
        }`;

    var FRAGMENT = `#version 300 es
        precision highp float;
        in vec3 vPos, vNormal, vObj; in vec2 vUv; flat in int vKind;
        uniform vec3 uEye, uMetal, uPlace; uniform float uDim, uTime; uniform sampler2D uText;
        out vec4 color;

        // What a polished surface sees: the lamp above, two tall lights in front, the lit back panel and the shelf.
        vec3 room(vec3 r, float blur) {
            vec3 c = mix(vec3(.035, .03, .028), vec3(.17, .165, .17), smoothstep(-.6, .7, r.y));
            float a = atan(r.x, r.z);
            c += vec3(2.7, 2.45, 2.1) * smoothstep(.62 - blur, .8 + blur, r.y) * smoothstep(1.001, .9, r.y);
            c += vec3(2.2, 2.1, 1.95) * smoothstep(.36 + blur, .2 - blur * .5, abs(a + .95)) * smoothstep(-.5 - blur, -.2, r.y) * smoothstep(.62 + blur, .4, r.y);
            c += vec3(.95, 1.2, 1.65) * smoothstep(.2 + blur, .08, abs(a - 1.1)) * smoothstep(-.6 - blur, -.2, r.y) * smoothstep(.7 + blur, .4, r.y);
            c += vec3(.42, .37, .3) * smoothstep(.25, .9, -r.z) * smoothstep(-.35, .25, r.y);
            c += vec3(.3, .26, .2) * smoothstep(-.3, -1., r.y);
            return c;
        }

        // A few looks through the glass, each colour bent a little differently.
        vec3 glass(vec3 n, vec3 v) {
            vec3 c = vec3(0.);
            for (int i = 0; i < 3; i++) {
                float k = 1. / (1.45 + .02 * float(i)); vec3 d = refract(-v, n, k);
                d = reflect(d, normalize(vec3(sin(vObj.x * 14. + float(i) * .12), cos(vObj.y * 12.), -1.5)));
                vec3 seen = room(normalize(d), .08); c[i] = dot(seen, vec3(.33)) * .75 + .03;
            }
            return c * vec3(.32, .78, 1.15) + vec3(.01, .07, .14);
        }

        void main() {
            vec3 n = normalize(vNormal), v = normalize(uEye - vPos), c;
            if (vKind != 4 && dot(n, v) < 0.) n = -n;
            float facing = clamp(dot(n, v), 0., 1.), fres = pow(1. - facing, 5.);
            vec3 r = reflect(-v, n);
            if (vKind == 1) {
                float flake = fract(sin(dot(floor(vObj * 260.), vec3(12.9, 78.2, 37.7))) * 43758.5);
                c = vec3(.012, .012, .014) + vec3(.03) * step(.985, flake) + room(r, .06) * (.055 + .5 * fres);
            } else if (vKind == 4) {
                c = glass(n, v) + room(r, .02) * (.09 + .9 * fres);
                float glint = pow(clamp(dot(r, normalize(vec3(sin(uTime * .6) * .6, .55, .8))), 0., 1.), 60.);
                c += vec3(1.6, 1.8, 2.) * glint;
            } else {
                float rough = vKind == 2 ? .22 : vKind == 3 ? .3 : .03;
                vec3 f = uMetal + (1. - uMetal) * fres;
                // Fine brushing on the plate.
                if (vKind == 2) r = normalize(r + vec3(0., .12 * (fract(sin(floor(vUv.y * 190.) * 91.7) * 437.5) - .5), 0.));
                c = room(r, rough) * f;
                c += uMetal * vec3(.1, .095, .09) * (.6 + .4 * n.y);
                if (vKind == 3) c *= mix(.25, .8, smoothstep(.45, .9, vObj.y));
                // The shelf and the foot take light away from below.
                c *= mix(.55, 1., smoothstep(-.9, .1, n.y));
                if (vKind == 2) {
                    c = c * .75 + uMetal * .2;
                    vec2 e = abs(vUv - .5) * vec2(2.7, 1.); float frame = max(e.x - 1.28, e.y - .43);
                    c *= mix(1., .5, smoothstep(.014, .004, abs(frame)));
                    c = mix(c, c * .06, texture(uText, vec2(vUv.x, 1. - vUv.y)).a);
                }
            }
            color = vec4(tone(c * uDim), 1.);
        }
        `.replace('void main()', TONE + '\n        void main()');

    function program(gl, vertex, fragment, names) {
        var used = gl.createProgram();
        [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]].forEach(function (s) {
            var shader = gl.createShader(s[0]);
            gl.shaderSource(shader, s[1]);
            gl.compileShader(shader);
            gl.attachShader(used, shader);
        });
        gl.linkProgram(used);
        if (!gl.getProgramParameter(used, gl.LINK_STATUS)) {
            throw new Error((gl.getProgramInfoLog(used) || '') + gl.getAttachedShaders(used).map(function (s) { return gl.getShaderInfoLog(s) || ''; }).join(' '));
        }
        var u = { program: used };
        names.forEach(function (n) { u[n] = gl.getUniformLocation(used, n); });
        return u;
    }

    function buffer(gl, data, stride, parts) {
        var array = gl.createVertexArray();
        gl.bindVertexArray(array);
        gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ARRAY_BUFFER, data.vertices, gl.STATIC_DRAW);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, data.indices, gl.STATIC_DRAW);
        parts.forEach(function (size, i) {
            gl.enableVertexAttribArray(i);
            gl.vertexAttribPointer(i, size, gl.FLOAT, false, stride * 4, i * 12);
        });
        return { array: array, count: data.indices.length };
    }

    // The words engraved on the name plate: a small line, the name in large letters, the year.
    function engraving(gl, lines) {
        var canvas = document.createElement('canvas'), wide = canvas.width = 768, ctx;
        canvas.height = 292;
        ctx = canvas.getContext('2d');
        ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        [[lines[0], 78, 44, 0.9], [lines[1], 152, 84, 1], [lines[2], 224, 44, 0.9]].forEach(function (l) {
            var size = l[2], text = String(l[0] || '').toUpperCase();
            do { ctx.font = '800 ' + size + 'px "Arial Narrow", Arial, sans-serif'; size -= 3; } while (size > 22 && ctx.measureText(text).width > wide - 110);
            ctx.globalAlpha = l[3];
            ctx.fillText(text, wide / 2, l[1], wide - 90);
        });
        var texture = gl.createTexture();
        gl.bindTexture(gl.TEXTURE_2D, texture);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, canvas);
        gl.generateMipmap(gl.TEXTURE_2D);
        return texture;
    }

    // ---------- Camera ----------

    var LENS = 0.26;

    function camera(eye, target, aspect) {
        var z = unit(minus(eye, target)), x = unit(cross([0, 1, 0], z)), y = cross(z, x), s = 1 / LENS, near = 0.2, far = 120;
        var dot = function (a) { return -(a[0] * eye[0] + a[1] * eye[1] + a[2] * eye[2]); };
        var a = (far + near) / (near - far), b = 2 * far * near / (near - far), tz = dot(z);
        return new Float32Array([
            x[0] * s / aspect, y[0] * s, z[0] * a, -z[0],
            x[1] * s / aspect, y[1] * s, z[1] * a, -z[1],
            x[2] * s / aspect, y[2] * s, z[2] * a, -z[2],
            dot(x) * s / aspect, dot(y) * s, tz * a + b, -tz
        ]);
    }

    var METALS = { Gold: [1, 0.6, 0.13], Silver: [0.88, 0.9, 0.94], Bronze: [0.8, 0.34, 0.12], Diamond: [1, 0.64, 0.2] };

    // ---------- Component ----------

    // options: items [{ model, tier, scale, lines }], index (-1 for the whole cabinet), cabinet
    async function attach(canvas, page, options) {
        if (!canvas || canvas.__trophy) return;
        var shown = false;
        try { shown = await start(canvas, page, options); } catch (e) { console.warn('Trophy model: ' + e); }
        if (!shown && canvas.parentElement) canvas.parentElement.dataset.model = 'off';
    }

    async function start(canvas, page, options) {
        var state = canvas.__trophy = { index: options.index }, items = options.items;
        var gl = canvas.getContext('webgl2', { alpha: true, antialias: true, powerPreference: 'low-power' });
        if (!gl) return false;

        // A breath between the models keeps the page and its spinner moving.
        var models = {};
        for (var i = 0; i < items.length; i++) if (!models[items[i].model]) {
            await new Promise(function (r) { setTimeout(r, 0); });
            if (state.gone) return true;
            models[items[i].model] = buffer(gl, model(items[i].model), 9, [3, 3, 3]);
        }

        var metal = program(gl, VERTEX, FRAGMENT, ['uView', 'uPlace', 'uYaw', 'uScale', 'uEye', 'uMetal', 'uDim', 'uTime']);
        var layout = plan(options.cabinet ? items.length : 1), wood, box;
        if (options.cabinet) {
            wood = program(gl, CASE_VERTEX, CASE_FRAGMENT, ['uView', 'uEye', 'uFocus', 'uSpread']);
            box = buffer(gl, cabinet(layout, items.length), 10, [3, 3, 4]);
        }
        var plates = items.map(function (item) { return engraving(gl, item.lines); });
        gl.enable(gl.DEPTH_TEST);
        gl.clearColor(0, 0, 0, 0);

        var still = matchMedia('(prefers-reduced-motion: reduce)').matches;
        var turned = 0, speed = 0, grabbed = null, visible = true, frame = 0, last = 0, begun = performance.now(), aspect = 1;
        var from = null, to = null, moved = 0, takes = 1, now = null;

        // The camera's place for one trophy, or for the whole cabinet.
        function aim() {
            if (!options.cabinet) return { x: 0, y: 0.6, far: Math.max(1.36, 0.8 / aspect) / 2 / LENS, tilt: 0.06, spread: 1 };
            if (state.index < 0) {
                var tall = Math.max(layout.high + 0.62, (layout.wide + 0.5) / aspect);
                return { x: 0, y: layout.high / 2 - 0.06, far: tall / 2 / LENS + FRONT, tilt: 0.05, spread: 500 };
            }
            var p = layout.spot(state.index);
            return { x: p[0], y: p[1] + 0.64, far: Math.max(1.5, 0.95 / aspect) / 2 / LENS + 0.3, tilt: 0.09, spread: 1.1 };
        }

        function travel(quick) {
            to = aim(); from = now || to; moved = performance.now();
            var way = Math.hypot(to.x - from.x, to.y - from.y, (to.far - from.far) * 0.4);
            takes = still || quick || way < 0.01 ? 1 : clamp(650 + way * 330, 800, 2200);
            // Step back a little on the way, as someone walking along the cabinet would.
            from.back = state.index < 0 ? 0 : Math.min(way * 0.32, 1.6);
        }

        function step(time) {
            var t = clamp((time - moved) / takes, 0, 1), k = t * t * t * (t * (t * 6 - 15) + 10), hop = Math.sin(k * Math.PI) * (from.back || 0);
            now = { x: mix(from.x, to.x, k), y: mix(from.y, to.y, k), far: mix(from.far, to.far, k) + hop, tilt: mix(from.tilt, to.tilt, k), spread: mix(from.spread, to.spread, k * k), lean: (to.x - from.x) * Math.sin(k * Math.PI) * 0.12 };
            return t < 1;
        }

        function draw(time) {
            frame = 0;
            var ratio = Math.min(devicePixelRatio, 2), width = Math.round(canvas.clientWidth * ratio), height = Math.round(canvas.clientHeight * ratio), moving = false;
            if (width && height) {
                if (canvas.width !== width || canvas.height !== height) {
                    canvas.width = width; canvas.height = height; aspect = width / height;
                    travel(true);
                }
                var passed = Math.min((time - last) / 1000, 0.05), t = still ? 0 : (time - begun) / 1000;
                last = time;
                if (!grabbed) { turned += speed * passed; speed *= Math.exp(-3 * passed); }
                moving = step(time);
                var target = [now.x, now.y, 0], eye = [now.x + Math.sin(t * 0.22) * 0.05 * now.far - now.lean, now.y + now.tilt * now.far, now.far], view = camera(eye, target, aspect);

                gl.viewport(0, 0, width, height);
                gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
                if (options.cabinet) {
                    gl.useProgram(wood.program);
                    gl.uniformMatrix4fv(wood.uView, false, view); gl.uniform3fv(wood.uEye, eye);
                    gl.uniform3f(wood.uFocus, now.x, now.y, 0); gl.uniform1f(wood.uSpread, now.spread);
                    gl.bindVertexArray(box.array);
                    gl.drawElements(gl.TRIANGLES, box.count, gl.UNSIGNED_INT, 0);
                }

                gl.useProgram(metal.program);
                gl.uniformMatrix4fv(metal.uView, false, view); gl.uniform3fv(metal.uEye, eye); gl.uniform1f(metal.uTime, t);
                var reach = (now.far + 1) * LENS * aspect + 0.6;
                items.forEach(function (item, i) {
                    var p = options.cabinet ? layout.spot(i) : [0, 0, 0];
                    if (Math.abs(p[0] - now.x) > reach) return;
                    var chosen = i === state.index, dx = p[0] - now.x, dy = p[1] + 0.64 - now.y;
                    // In the popup the trophy turns round all the time, in the cabinet it only shows its sides.
                    var yaw = options.cabinet ? Math.sin(t * 0.5 + i * 1.7) * 0.22 + (chosen ? turned : 0) : t * 0.6 + turned;
                    gl.uniform3f(metal.uPlace, p[0], p[1], p[2]);
                    gl.uniform1f(metal.uYaw, yaw); gl.uniform1f(metal.uScale, item.scale);
                    gl.uniform3fv(metal.uMetal, METALS[item.tier]);
                    gl.uniform1f(metal.uDim, options.cabinet ? mix(0.42, 1.05, Math.exp(-(dx * dx + dy * dy) / now.spread)) : 1.1);
                    gl.bindTexture(gl.TEXTURE_2D, plates[i]);
                    gl.bindVertexArray(models[item.model].array);
                    gl.drawElements(gl.TRIANGLES, models[item.model].count, gl.UNSIGNED_INT, 0);
                });
                canvas.parentElement.dataset.model = 'on';
            }
            if (!still || moving || grabbed || Math.abs(speed) > 0.01) wake();
        }

        function wake() { if (!frame && visible && !state.gone) frame = requestAnimationFrame(draw); }

        state.show = function (index) {
            if (index === state.index) return;
            state.index = index; turned = 0; speed = 0;
            travel(false);
            wake();
        };

        // The trophy under the pointer.
        function under(e) {
            if (!options.cabinet || !now) return -1;
            var r = canvas.getBoundingClientRect(), half = now.far * LENS;
            return layout.at(now.x + ((e.clientX - r.left) / r.width * 2 - 1) * half * aspect, now.y - ((e.clientY - r.top) / r.height * 2 - 1) * half);
        }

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

        canvas.addEventListener('pointerdown', function (e) { grabbed = { x: e.clientX, at: e.timeStamp, start: e.clientX }; speed = 0; canvas.setPointerCapture(e.pointerId); wake(); });
        canvas.addEventListener('pointermove', function (e) {
            if (!grabbed) { var over = under(e); canvas.style.cursor = over >= 0 && over !== state.index ? 'pointer' : ''; return; }
            var by = (e.clientX - grabbed.x) * 0.011, time = Math.max(e.timeStamp - grabbed.at, 1) / 1000;
            turned += by; speed = clamp(by / time, -9, 9) * 0.6; grabbed.x = e.clientX; grabbed.at = e.timeStamp;
        });
        canvas.addEventListener('pointerup', function (e) {
            if (!grabbed) return;
            var over = Math.abs(e.clientX - grabbed.start) < 5 ? under(e) : -1;
            if (e.timeStamp - grabbed.at > 90) speed = 0;
            grabbed = null;
            if (over >= 0 && over !== state.index && page) page.invokeMethodAsync('Pick', over);
            wake();
        });
        canvas.addEventListener('pointercancel', function () { grabbed = null; });

        travel(true);
        wake();
        return true;
    }

    function show(canvas, index) {
        var state = canvas && canvas.__trophy;
        if (!state) return;
        if (state.show) state.show(index); else state.index = index;
    }

    function detach(canvas) {
        var state = canvas && canvas.__trophy;
        if (!state) return;
        state.gone = true;
        if (state.stop) state.stop();
        delete canvas.__trophy;
    }

    return { attach: attach, show: show, detach: detach };
})();

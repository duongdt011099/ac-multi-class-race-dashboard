// The 3D rooms of the career garage (Components/Features/Career/CareerGarageStage.razor): a showroom for the parts of
// the car, one room per facility that fills up with every level, and a map of the way an ordered part takes.
// There are no model files: everything is put together from simple solids and drawn screens in code. Lengths are in
// metres, y is up, and the camera stands inside the room looking at -z.
// The light: every picture is the mean of up to ENOUGH samples. Each sample has one point of one lamp with its shadow,
// one direction for the light the room throws back, a slightly tilted floor mirror and a slightly moved camera, which
// together give soft shadows, soft reflections and depth of field. When all are taken, drawing stops until something
// changes. A small picture of the room itself (a cube map) is what metal reflects.
window.wecGarage3d = (function () {
    var PI = Math.PI, TAU = PI * 2;
    function mix(a, b, t) { return a + (b - a) * t; }
    function clamp(v, lo, hi) { return v < lo ? lo : v > hi ? hi : v; }
    function cross(a, b) { return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]; }
    function minus(a, b) { return [a[0] - b[0], a[1] - b[1], a[2] - b[2]]; }
    function plus(a, b, k) { return [a[0] + b[0] * k, a[1] + b[1] * k, a[2] + b[2] * k]; }
    function dot(a, b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
    function unit(a) { var l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; }

    // ---------- Matrices, column by column ----------

    var ONE = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
    function mul(a, b) {
        var o = new Array(16);
        for (var c = 0; c < 4; c++) for (var r = 0; r < 4; r++) o[c * 4 + r] = a[r] * b[c * 4] + a[4 + r] * b[c * 4 + 1] + a[8 + r] * b[c * 4 + 2] + a[12 + r] * b[c * 4 + 3];
        return o;
    }
    function move(x, y, z) { return [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1]; }
    function size(x, y, z) { return [x, 0, 0, 0, 0, y, 0, 0, 0, 0, z, 0, 0, 0, 0, 1]; }
    function turnX(a) { var c = Math.cos(a), s = Math.sin(a); return [1, 0, 0, 0, 0, c, s, 0, 0, -s, c, 0, 0, 0, 0, 1]; }
    function turnY(a) { var c = Math.cos(a), s = Math.sin(a); return [c, 0, -s, 0, 0, 1, 0, 0, s, 0, c, 0, 0, 0, 0, 1]; }
    function turnZ(a) { var c = Math.cos(a), s = Math.sin(a); return [c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]; }
    function all() { return Array.prototype.reduce.call(arguments, mul); }

    // ---------- Materials: colour, metal, roughness, glow and the pattern the shader draws on it ----------

    var PLAIN = 0, CASTING = 1, BRUSHED = 2, WEAVE = 3, BRICK = 4, EPOXY = 5, GRAIN = 6, PLASTER = 8, CLOTH = 9, SCREEN = 10, PRINT = 11, SHUTTER = 12, TILES = 14, BACKDROP = 17, STUDIO = [0.0035, 0.004, 0.005];

    function hex(c) { var n = parseInt(String(c || '#888888').slice(1), 16); return [n >> 16 & 255, n >> 8 & 255, n & 255].map(function (v) { return Math.pow(v / 255, 2.2); }); }
    function paint(color, metal, rough, glow, kind) { return { c: typeof color === 'string' ? hex(color) : color, m: [metal || 0, rough === undefined ? 0.5 : rough, glow || 0, kind || 0] }; }
    // The team's colours as paint: never brighter than paint can be.
    function coat(color, rough, metal) { var c = hex(color).map(function (v) { return 0.015 + v * 0.75; }); return paint(c, metal || 0, rough === undefined ? 0.3 : rough); }
    var ALLOY = paint('#c4c8ce', 1, 0.3, 0, BRUSHED), STEEL = paint('#dadde2', 1, 0.14), CAST = paint('#a9adb3', 0.6, 0.42, 0, CASTING), IRON = paint('#5c6068', 0.6, 0.36, 0, CASTING),
        BLACK = paint('#17181b', 0, 0.42), RUBBER = paint('#101012', 0, 0.75, 0, CASTING), CARBON = paint('#1d1f23', 0.4, 0.22, 0, WEAVE), BURNT = paint('#b38d6c', 1, 0.24, 0, BRUSHED),
        BLUED = paint('#7b7f9e', 1, 0.22), GOLD = paint('#d9a950', 1, 0.24), HOLE = paint('#050506', 0, 0.9),
        WALL = paint('#c6c8c9', 0, 0.62, 0, BRICK), SMOOTH = paint('#b9bcc0', 0, 0.7, 0, PLASTER), DARKWALL = paint('#2a2c31', 0, 0.55, 0, PLASTER), FLOOR = paint('#54575c', 0, 0.16, 0, EPOXY), CEILING = paint('#9a9da1', 0, 0.85, 0, TILES),
        PROFILE = paint('#33363c', 0.8, 0.4), WHITE = paint('#e4e6e8', 0, 0.35), GREY = paint('#7c8087', 0, 0.45), WOOD = paint('#a07a50', 0, 0.55, 0, GRAIN), OAK = paint('#c09a6c', 0, 0.45, 0, GRAIN), CARD = paint('#a98357', 0, 0.85, 0, PLASTER),
        CLOTHS = paint('#24262b', 0, 0.9, 0, CLOTH), YELLOW = paint('#d99a12', 0, 0.35), LED = paint('#cfe4ff', 0, 0.4, 7), WINDOW = paint('#0b0e12', 0.2, 0.04), GLASS = WINDOW, LEAF = paint('#2e5a2c', 0, 0.6);

    // ---------- Solids ----------

    // A mesh collects vertices: position, normal, colour, material, place on the sheet of drawings. `at` places what is
    // drawn inside it.
    var STRIDE = 15;
    function Mesh() { this.v = []; this.i = []; this.n = 0; this.t = ONE; this.p = ALLOY; }
    var M = Mesh.prototype;

    M.at = function (matrix, draw) { var old = this.t; this.t = mul(old, matrix); draw.call(this, this); this.t = old; return this; };
    M.use = function (material) { this.p = material; return this; };
    M.put = function (p, n, u, w) {
        var t = this.t, c = this.p.c, m = this.p.m;
        var q = unit([t[0] * n[0] + t[4] * n[1] + t[8] * n[2], t[1] * n[0] + t[5] * n[1] + t[9] * n[2], t[2] * n[0] + t[6] * n[1] + t[10] * n[2]]);
        this.v.push(t[0] * p[0] + t[4] * p[1] + t[8] * p[2] + t[12], t[1] * p[0] + t[5] * p[1] + t[9] * p[2] + t[13], t[2] * p[0] + t[6] * p[1] + t[10] * p[2] + t[14],
            q[0], q[1], q[2], c[0], c[1], c[2], m[0], m[1], m[2], m[3], u || 0, w || 0);
        return this.n++;
    };
    M.quad = function (a, b, c, d, n) {
        n = n || unit(cross(minus(b, a), minus(d, a)));
        var at = this.put(a, n); this.put(b, n); this.put(c, n); this.put(d, n);
        this.i.push(at, at + 1, at + 2, at, at + 2, at + 3);
        return this;
    };

    // A box around the origin with rounded edges.
    M.box = function (w, h, d, r) {
        var half = [w / 2, h / 2, d / 2];
        r = Math.min(r === undefined ? 0.02 : r, half[0], half[1], half[2]);
        for (var a = 0; a < 3; a++) for (var side = -1; side <= 1; side += 2) {
            var b = (a + 1) % 3, c = (a + 2) % 3, first = this.n;
            var us = [-half[b], r - half[b], half[b] - r, half[b]], vs = [-half[c], r - half[c], half[c] - r, half[c]];
            for (var i = 0; i < 4; i++) for (var j = 0; j < 4; j++) {
                var p = [0, 0, 0]; p[a] = side * half[a]; p[b] = us[i]; p[c] = vs[j];
                var inner = p.map(function (v, k) { return clamp(v, r - half[k], half[k] - r); }), n = minus(p, inner);
                if (!r) { n = [0, 0, 0]; n[a] = side; }
                n = unit(n);
                this.put(plus(inner, n, r), n);
            }
            for (i = 0; i < 3; i++) for (j = 0; j < 3; j++) { var q = first + i * 4 + j; this.i.push(q, q + 1, q + 5, q, q + 5, q + 4); }
        }
        return this;
    };
    M.boxAt = function (x, y, z, w, h, d, r) { return this.at(move(x, y, z), function (m) { m.box(w, h, d, r); }); };

    // Turned around the y axis: the points are [radius, height]. Every step keeps its own edge unless soft.
    M.lathe = function (points, seg, soft) {
        seg = seg || 40;
        for (var k = 0; k < points.length - 1; k++) {
            var a = points[k], b = points[k + 1], first = this.n;
            var na = unit([b[1] - a[1], a[0] - b[0], 0]), nb = na;
            if (soft) {
                var before = points[k - 1], after = points[k + 2];
                if (before) { var x = unit([a[1] - before[1], before[0] - a[0], 0]); na = unit(plus(x, na, 1)); }
                if (after) { var y = unit([after[1] - b[1], b[0] - after[0], 0]); nb = unit(plus(y, nb, 1)); }
            }
            for (var s = 0; s <= seg; s++) {
                var g = s / seg * TAU, cs = Math.cos(g), sn = Math.sin(g);
                this.put([a[0] * cs, a[1], a[0] * sn], [na[0] * cs, na[1], na[0] * sn]);
                this.put([b[0] * cs, b[1], b[0] * sn], [nb[0] * cs, nb[1], nb[0] * sn]);
            }
            for (s = 0; s < seg; s++) { var q = first + s * 2; this.i.push(q, q + 1, q + 3, q, q + 3, q + 2); }
        }
        return this;
    };
    M.cyl = function (r, h, seg, top) {
        var e = Math.min(r, h) * 0.12, t = top === undefined ? r : top;
        return this.lathe([[0, -h / 2], [r - e, -h / 2], [r, e - h / 2], [t, h / 2 - e], [Math.max(t - e, 0), h / 2], [0, h / 2]], seg || 28);
    };
    M.cylAt = function (x, y, z, r, h, axis, seg, top) {
        return this.at(mul(move(x, y, z), axis === 'x' ? turnZ(-PI / 2) : axis === 'z' ? turnX(PI / 2) : ONE), function (m) { m.cyl(r, h, seg, top); });
    };
    M.ball = function (x, y, z, r, flat) {
        var points = [];
        for (var i = 0; i <= 12; i++) { var a = -PI / 2 + i / 12 * PI; points.push([Math.max(Math.cos(a) * r, 0), Math.sin(a) * r * (flat || 1)]); }
        return this.at(move(x, y, z), function (m) { m.lathe(points, 20, true); });
    };

    // A smooth line through the points, as a pipe.
    M.tube = function (points, r, seg, steps) {
        var line = [], last = points.length - 1;
        seg = seg || 10; steps = steps || 8;
        for (var k = 0; k < last; k++) for (var s = 0; s < steps + (k === last - 1 ? 1 : 0); s++) {
            var u = s / steps, a = points[Math.max(k - 1, 0)], b = points[k], c = points[k + 1], d = points[Math.min(k + 2, last)];
            line.push(b.map(function (_, i) {
                return 0.5 * (2 * b[i] + (c[i] - a[i]) * u + (2 * a[i] - 5 * b[i] + 4 * c[i] - d[i]) * u * u + (3 * b[i] - a[i] - 3 * c[i] + d[i]) * u * u * u);
            }));
        }
        var first = this.n, side = null;
        for (k = 0; k < line.length; k++) {
            var along = unit(minus(line[Math.min(k + 1, line.length - 1)], line[Math.max(k - 1, 0)]));
            side = side || (Math.abs(along[1]) < 0.9 ? [0, 1, 0] : [1, 0, 0]);
            side = unit(plus(side, along, -dot(side, along)));
            var up = cross(along, side);
            for (s = 0; s <= seg; s++) {
                var g = s / seg * TAU, n = plus(plus([0, 0, 0], side, Math.cos(g)), up, Math.sin(g));
                this.put(plus(line[k], n, r), n);
            }
        }
        for (k = 0; k < line.length - 1; k++) for (s = 0; s < seg; s++) { var q = first + k * (seg + 1) + s; this.i.push(q, q + 1, q + seg + 2, q, q + seg + 2, q + seg + 1); }
        return this;
    };
    M.rod = function (a, b, r, seg) { return this.tube([a, b], r, seg, 1); };

    // An outline in x and y, pulled along z. It has to be visible as a whole from its middle.
    M.prism = function (outline, depth) {
        var cx = 0, cy = 0, h = depth / 2, m = this;
        outline.forEach(function (p) { cx += p[0] / outline.length; cy += p[1] / outline.length; });
        outline.forEach(function (p, i) {
            var q = outline[(i + 1) % outline.length], n = unit([q[1] - p[1], p[0] - q[0], 0]);
            m.quad([p[0], p[1], -h], [q[0], q[1], -h], [q[0], q[1], h], [p[0], p[1], h], n);
            [-1, 1].forEach(function (s) {
                var a = m.put([p[0], p[1], s * h], [0, 0, s]); m.put([q[0], q[1], s * h], [0, 0, s]); m.put([cx, cy, s * h], [0, 0, s]);
                m.i.push(a, a + 1, a + 2);
            });
        });
        return this;
    };

    // A piece of a ring, lying around the z axis.
    M.arc = function (r0, r1, from, to, depth) {
        var parts = Math.max(3, Math.ceil(Math.abs(to - from) / 0.12)), h = depth / 2;
        for (var i = 0; i < parts; i++) {
            var a = mix(from, to, i / parts), b = mix(from, to, (i + 1) / parts), ca = Math.cos(a), sa = Math.sin(a), cb = Math.cos(b), sb = Math.sin(b);
            var P = function (r, c, s, z) { return [r * c, r * s, z]; };
            this.quad(P(r1, ca, sa, -h), P(r1, cb, sb, -h), P(r1, cb, sb, h), P(r1, ca, sa, h), [(ca + cb) / 2, (sa + sb) / 2, 0]);
            this.quad(P(r0, ca, sa, -h), P(r0, cb, sb, -h), P(r0, cb, sb, h), P(r0, ca, sa, h), [-(ca + cb) / 2, -(sa + sb) / 2, 0]);
            this.quad(P(r0, ca, sa, h), P(r1, ca, sa, h), P(r1, cb, sb, h), P(r0, cb, sb, h), [0, 0, 1]);
            this.quad(P(r0, ca, sa, -h), P(r1, ca, sa, -h), P(r1, cb, sb, -h), P(r0, cb, sb, -h), [0, 0, -1]);
        }
        this.quad([r0 * Math.cos(from), r0 * Math.sin(from), -h], [r1 * Math.cos(from), r1 * Math.sin(from), -h], [r1 * Math.cos(from), r1 * Math.sin(from), h], [r0 * Math.cos(from), r0 * Math.sin(from), h]);
        return this.quad([r0 * Math.cos(to), r0 * Math.sin(to), -h], [r1 * Math.cos(to), r1 * Math.sin(to), -h], [r1 * Math.cos(to), r1 * Math.sin(to), h], [r0 * Math.cos(to), r0 * Math.sin(to), h]);
    };

    // A solid between two four-cornered ends: a wing, a fin, a sloping roof.
    M.hull = function (a, b) {
        for (var i = 0; i < 4; i++) { var j = (i + 1) % 4; this.quad(a[i], a[j], b[j], b[i]); }
        return this.quad(a[0], a[1], a[2], a[3]).quad(b[0], b[1], b[2], b[3]);
    };
    function around(count, draw) { for (var i = 0; i < count; i++) draw(i / count * TAU, i); }
    M.both = function (draw) { var m = this; [-1, 1].forEach(function (s) { draw.call(m, s); }); return this; };
    // A standing plate that shows a drawing from the sheet, front to +z.
    M.sheet = function (x, y, z, w, h, tile, glow, metal) {
        var u = tile % 4 / 4, v = (tile >> 2) * 288 / 2048, a = u + 0.0006, b = u + 0.2494, c = v + 0.0006, d = v + 288 / 2048 - 0.0006, n = [0, 0, 1];
        this.p = paint([1, 1, 1], metal || 0, glow ? 0.18 : 0.5, glow || 0, glow ? SCREEN : PRINT);
        var at = this.put([x - w / 2, y - h / 2, z], n, a, d); this.put([x + w / 2, y - h / 2, z], n, b, d); this.put([x + w / 2, y + h / 2, z], n, b, c); this.put([x - w / 2, y + h / 2, z], n, a, c);
        this.i.push(at, at + 1, at + 2, at, at + 2, at + 3);
        return this;
    };

    // ---------- Parts ----------

    // The finish shows how far a part has been developed.
    function finish(level) { return [paint('#8f959e', 1, 0.4), paint('#c8322b', 0.55, 0.28), paint('#d06a1e', 0.6, 0.27), paint('#2f6fd8', 0.7, 0.24), paint('#7a4bd8', 0.75, 0.22), GOLD][clamp(level || 0, 0, 5)]; }

    function engine(o) {
        var m = new Mesh(), fin = finish(o.level), cover = o.level ? fin : { Endurance: paint('#2c6e8f', 0.5, 0.35), Performance: paint('#b3261e', 0.4, 0.3) }[o.spec] || paint('#33363d', 0.5, 0.4);
        m.use(CAST).boxAt(0, -0.02, 0, 1.56, 0.5, 0.6, 0.05).boxAt(0, -0.36, 0, 1.4, 0.26, 0.44, 0.05);
        m.use(IRON).boxAt(0, -0.25, 0, 1.6, 0.035, 0.66, 0.01);
        for (var i = 0; i < 7; i++) [-1, 1].forEach(function (s) { m.use(CAST).boxAt(-0.66 + i * 0.22, -0.04, s * 0.31, 0.04, 0.38, 0.06, 0.012); m.use(STEEL).cylAt(-0.66 + i * 0.22, -0.22, s * 0.305, 0.02, 0.04, 'y', 8); });
        [-1, 1].forEach(function (s) {
            m.at(all(move(0, 0.2, s * 0.2), turnX(s * 0.72)), function () {
                m.use(ALLOY).boxAt(0, 0.12, 0, 1.52, 0.3, 0.34, 0.03);
                m.use(cover).boxAt(0, 0.33, 0, 1.46, 0.14, 0.32, 0.055);
                for (var k = 0; k < 9; k++) m.boxAt(-0.6 + k * 0.15, 0.41, 0, 0.03, 0.03, 0.22, 0.01);
                for (k = 0; k < 4; k++) { m.use(BLACK).cylAt(-0.54 + k * 0.36, 0.42, 0, 0.045, 0.07, 'y', 14); m.use(STEEL).cylAt(-0.68 + k * 0.45, 0.37, 0.14, 0.018, 0.06, 'y', 8).cylAt(-0.68 + k * 0.45, 0.37, -0.14, 0.018, 0.06, 'y', 8); }
            });
            // Four pipes into one.
            for (var k = 0; k < 4; k++) {
                var x = -0.54 + k * 0.36;
                m.use(BURNT).tube([[x, 0.2, s * 0.44], [x - 0.02, 0.16, s * 0.64], [x - 0.12, -0.04, s * 0.72], [mix(x, -0.75, 0.55), -0.2, s * (0.66 + k * 0.012)], [-0.82, -0.26, s * (0.56 + k * 0.035)]], 0.05, 12);
                m.use(STEEL).at(all(move(x, 0.21, s * 0.44), turnX(s * 0.72)), function () { m.boxAt(0, 0, 0, 0.17, 0.14, 0.03, 0.01); });
            }
            m.use(BLUED).cylAt(-0.98, -0.26, s * 0.61, 0.1, 0.36, 'x', 24, 0.085);
        });
        // The air intake between the banks.
        m.use(CARBON).boxAt(0, 0.62, 0, 1.36, 0.13, 0.3, 0.06);
        for (i = 0; i < 8; i++) m.use(ALLOY).at(move(-0.54 + (i >> 1) * 0.36 + (i % 2 ? 0.05 : -0.05), 0.72, i % 2 ? 0.075 : -0.075), function () { m.lathe([[0.045, -0.06], [0.047, 0.05], [0.058, 0.09], [0.08, 0.11], [0.074, 0.114], [0.05, 0.08], [0.04, -0.02], [0, -0.02]], 20, true); });
        m.use(fin).boxAt(0.4, 0.575, 0, 0.05, 0.05, 0.36, 0.01).boxAt(-0.4, 0.575, 0, 0.05, 0.05, 0.36, 0.01);
        // Belt drive at the front.
        [[0, -0.24, 0.15], [-0.22, 0.12, 0.09], [0.23, 0.14, 0.11], [0, 0.4, 0.08]].forEach(function (p) {
            m.use(IRON).cylAt(0.86, p[1], p[0], p[2], 0.09, 'x', 32); m.use(STEEL).cylAt(0.915, p[1], p[0], p[2] * 0.45, 0.04, 'x', 20);
        });
        m.use(RUBBER).tube([[0.87, -0.39, 0], [0.87, -0.28, -0.15], [0.87, 0.1, -0.31], [0.87, 0.24, -0.25], [0.87, 0.48, -0.03], [0.87, 0.48, 0.03], [0.87, 0.26, 0.3], [0.87, 0.1, 0.34], [0.87, -0.28, 0.15], [0.87, -0.39, 0]], 0.022, 8);
        m.use(ALLOY).cylAt(0.3, -0.36, 0.34, 0.075, 0.62, 'x', 24); m.use(fin).cylAt(0.64, -0.36, 0.34, 0.085, 0.05, 'x', 24);
        m.at(all(move(-0.82, -0.06, 0), turnZ(PI / 2)), function () { m.use(CAST).lathe([[0, 0], [0.38, 0], [0.4, 0.02], [0.4, 0.06], [0.38, 0.08], [0.1, 0.08], [0.1, 0.16], [0, 0.16]], 40); around(10, function (a) { m.use(STEEL).cylAt(Math.cos(a) * 0.35, 0.09, Math.sin(a) * 0.35, 0.02, 0.04, 'y', 8); }); });
        m.use(BLACK).tube([[0.6, 0.28, 0.2], [0.72, 0.5, 0.3], [0.5, 0.66, 0.24], [0.3, 0.64, 0.12]], 0.02, 8).tube([[0.6, 0.28, -0.2], [0.75, 0.46, -0.28], [0.55, 0.64, -0.24], [0.2, 0.62, -0.14]], 0.02, 8);
        return { groups: [{ mesh: m }], radius: 1.2, low: -0.5 };
    }

    function cog(teeth, r) {
        var out = [];
        around(teeth, function (a) { [[-0.32, 0.9], [-0.17, 1.03], [0.17, 1.03], [0.32, 0.9]].forEach(function (p) { var g = a + p[0] * TAU / teeth; out.push([Math.cos(g) * r * p[1], Math.sin(g) * r * p[1]]); }); });
        return out;
    }

    function gearbox(o) {
        var m = new Mesh(), upper = new Mesh(), lower = new Mesh(), fin = finish(o.level);
        // An open case, so that the gears show.
        m.use(CAST).boxAt(-0.1, -0.42, 0, 1.5, 0.08, 0.66, 0.03);
        [-1, 1].forEach(function (s) {
            m.use(CAST).boxAt(-0.1, -0.24, s * 0.31, 1.5, 0.36, 0.06, 0.02);
            m.use(fin).boxAt(-0.1, -0.05, s * 0.32, 1.54, 0.05, 0.1, 0.015);
            for (var i = 0; i < 8; i++) { m.use(CAST).boxAt(-0.76 + i * 0.19, -0.26, s * 0.35, 0.03, 0.3, 0.05, 0.01); m.use(STEEL).cylAt(-0.76 + i * 0.19, -0.015, s * 0.335, 0.02, 0.04, 'y', 8); }
            m.use(ALLOY).cylAt(-0.45, -0.2, s * 0.42, 0.17, 0.12, 'z', 32); m.use(IRON).cylAt(-0.45, -0.2, s * 0.52, 0.12, 0.1, 'z', 28);
            around(6, function (a) { m.use(STEEL).cylAt(-0.45 + Math.cos(a) * 0.135, -0.2 + Math.sin(a) * 0.135, s * 0.485, 0.016, 0.03, 'z', 8); });
        });
        [-0.86, 0.66].forEach(function (x) { m.use(CAST).boxAt(x, -0.02, 0, 0.07, 0.86, 0.66, 0.03); m.use(STEEL).cylAt(x, 0.2, 0, 0.13, 0.09, 'x', 28).cylAt(x, -0.2, 0, 0.13, 0.09, 'x', 28); });
        m.use(fin).boxAt(-0.1, 0.42, 0.27, 1.56, 0.06, 0.08, 0.02).boxAt(-0.1, 0.42, -0.27, 1.56, 0.06, 0.08, 0.02);
        m.at(all(move(0.7, 0, 0), turnZ(-PI / 2)), function () { m.use(CAST).lathe([[0.3, 0], [0.36, 0.05], [0.5, 0.34], [0.55, 0.36], [0.55, 0.42], [0.47, 0.42], [0.44, 0.34], [0.28, 0.04]], 48); around(12, function (a) { m.use(STEEL).cylAt(Math.cos(a) * 0.515, 0.43, Math.sin(a) * 0.515, 0.02, 0.03, 'y', 8); }); });
        m.use(BLACK).boxAt(-0.5, 0.52, 0, 0.36, 0.14, 0.24, 0.03); m.use(ALLOY).cylAt(-0.18, 0.52, 0, 0.055, 0.32, 'x', 20); m.use(fin).cylAt(-0.02, 0.52, 0, 0.065, 0.05, 'x', 20);
        m.use(BLACK).tube([[-0.6, 0.58, 0.1], [-0.75, 0.68, 0.2], [-0.95, 0.5, 0.3], [-0.95, 0.1, 0.36]], 0.018, 8);
        var ratios = [0.15, 0.18, 0.21, 0.235, 0.26, 0.285];
        upper.use(STEEL).cylAt(0.1, 0, 0, 0.045, 2, 'x', 20); lower.use(STEEL).cylAt(-0.1, 0, 0, 0.045, 1.6, 'x', 20);
        ratios.forEach(function (r, i) {
            var x = -0.7 + i * 0.235, teeth = Math.round(r * 105), other = 0.4 - r + 0.012;
            [[upper, r, teeth], [lower, other, Math.max(9, Math.round(teeth * other / r))]].forEach(function (g) {
                g[0].at(all(move(x, 0, 0), turnY(PI / 2)), function () { g[0].use(i % 2 ? STEEL : BURNT).prism(cog(g[2], g[1]), 0.1); });
                g[0].use(IRON).cylAt(x + 0.085, 0, 0, g[1] * 0.55, 0.07, 'x', 24);
            });
        });
        return { groups: [{ mesh: m }, { mesh: upper, pose: function (t) { return mul(move(0, 0.2, 0), turnX(t * 0.8)); } }, { mesh: lower, pose: function (t) { return mul(move(0, -0.2, 0), turnX(-t * 0.8)); } }], radius: 1.18, low: -0.46 };
    }

    function brakes(o) {
        var disc = new Mesh(), m = new Mesh(), fin = o.level ? finish(o.level) : paint('#e8b21d', 0.1, 0.3), face = paint('#5d6067', 0.85, 0.36);
        [-1, 1].forEach(function (s) { disc.use(face).at(all(move(0, 0, s * 0.065), turnX(PI / 2)), function () { disc.lathe([[0.46, -0.025], [0.97, -0.025], [0.98, -0.015], [0.98, 0.015], [0.97, 0.025], [0.46, 0.025], [0.46, -0.025]], 96); }); });
        around(44, function (a) { disc.use(IRON).at(all(turnZ(a), move(0.72, 0, 0), turnZ(0.35)), function () { disc.box(0.46, 0.014, 0.09, 0); }); });
        around(15, function (a) { for (var k = 0; k < 4; k++) disc.use(paint('#0c0c0e', 0, 0.9)).cylAt(Math.cos(a + k * 0.09) * (0.56 + k * 0.11), Math.sin(a + k * 0.09) * (0.56 + k * 0.11), 0, 0.02, 0.186, 'z', 12); });
        disc.use(fin).at(turnX(PI / 2), function () { disc.lathe([[0.47, -0.05], [0.5, -0.03], [0.5, 0.03], [0.44, 0.05], [0.36, 0.2], [0.33, 0.22], [0.15, 0.22], [0.15, 0.17], [0.31, 0.17], [0.4, -0.03], [0.47, -0.05]], 64); });
        around(12, function (a) { disc.use(STEEL).cylAt(Math.cos(a) * 0.475, Math.sin(a) * 0.475, 0, 0.026, 0.15, 'z', 10); });
        around(5, function (a) { disc.use(paint('#0c0c0e', 0, 0.9)).cylAt(Math.cos(a) * 0.24, Math.sin(a) * 0.24, 0.2, 0.035, 0.05, 'z', 14); });
        // The caliper with six pistons, at the back of the disc.
        var from = PI * 0.78, to = PI * 1.22;
        [-1, 1].forEach(function (s) {
            m.use(fin).at(move(0, 0, s * 0.215), function () { m.arc(0.6, 1.07, from, to, 0.15); });
            m.use(IRON).at(move(0, 0, s * 0.115), function () { m.arc(0.62, 0.96, from + 0.06, to - 0.06, 0.035); });
            for (var k = 0; k < 3; k++) { var a = mix(from, to, (k + 0.5) / 3); m.use(fin).cylAt(Math.cos(a) * 0.82, Math.sin(a) * 0.82, s * 0.29, 0.11 - k * 0.008, 0.05, 'z', 28); m.use(BLACK).cylAt(Math.cos(a) * 0.82, Math.sin(a) * 0.82, s * 0.315, 0.055, 0.02, 'z', 6); }
        });
        [0, 0.36, 0.64, 1].forEach(function (k) { var a = mix(from + 0.05, to - 0.05, k); m.use(fin).at(turnZ(a), function () { m.boxAt(1.05, 0, 0, 0.1, 0.12, 0.4, 0.02); }); m.use(STEEL).at(turnZ(a), function () { m.cylAt(1.06, 0, 0, 0.03, 0.62, 'z', 6); }); });
        m.use(BLACK).tube([[-0.72, 0.62, 0.2], [-0.62, 0.86, 0.12], [-0.3, 1.1, -0.1], [0.1, 1.16, -0.35]], 0.024, 10); m.use(GOLD).cylAt(-0.72, 0.62, 0.2, 0.04, 0.09, 'y', 6);
        return { groups: [{ mesh: disc, pose: function (t) { return turnZ(t * 0.5); } }, { mesh: m }], radius: 1.2, low: -1.02, yaw: 0.55 };
    }

    function suspension(o) {
        var m = new Mesh(), fin = o.level ? finish(o.level) : paint('#d8362c', 0.2, 0.35), helix = [];
        // Two wishbones from the chassis (left) to the upright (right).
        [[-0.62, 0.78], [0.42, 0.7]].forEach(function (w) {
            var y = w[0], x = w[1];
            [-1, 1].forEach(function (s) {
                m.use(CARBON).tube([[x, y, 0], [0, y + 0.03, s * 0.28], [-0.95, y + 0.08, s * 0.62]], 0.05, 14);
                m.use(ALLOY).cylAt(-0.98, y + 0.08, s * 0.63, 0.09, 0.14, 'z', 24); m.use(STEEL).cylAt(-0.98, y + 0.08, s * 0.63, 0.04, 0.2, 'z', 16);
            });
            m.use(STEEL).ball(x + 0.02, y, 0, 0.085); m.use(fin).cylAt(x + 0.02, y, 0, 0.1, 0.06, 'y', 24);
        });
        m.use(ALLOY).boxAt(0.84, -0.1, 0, 0.13, 1.16, 0.2, 0.05).boxAt(0.86, -0.1, 0, 0.16, 0.44, 0.44, 0.07);
        m.use(CAST).cylAt(1, -0.1, 0, 0.21, 0.16, 'x', 36); m.use(STEEL).cylAt(1.13, -0.1, 0, 0.09, 0.14, 'x', 28);
        around(5, function (a) { m.use(STEEL).cylAt(1.12, -0.1 + Math.cos(a) * 0.15, Math.sin(a) * 0.15, 0.024, 0.13, 'x', 10); });
        m.use(IRON).tube([[0.8, -0.3, 0.16], [0, -0.28, 0.44], [-0.95, -0.26, 0.5]], 0.03, 10);
        // Damper and spring.
        m.at(all(move(-0.14, 0.12, 0), turnZ(0.52)), function () {
            m.use(STEEL).cylAt(0, -0.38, 0, 0.045, 0.72, 'y', 20);
            m.use(fin).cylAt(0, 0.38, 0, 0.115, 0.72, 'y', 32); m.use(GOLD).cylAt(0, 0.02, 0, 0.135, 0.05, 'y', 32).cylAt(0, 0.66, 0, 0.17, 0.05, 'y', 32); m.use(ALLOY).cylAt(0, -0.62, 0, 0.18, 0.05, 'y', 32);
            for (var i = 0; i <= 96; i++) { var a = i / 96 * TAU * 6.5; helix.push([Math.cos(a) * 0.2, -0.58 + i / 96 * 1.2, Math.sin(a) * 0.2]); }
            m.use(fin.m[0] ? STEEL : paint('#e9ecef', 0.2, 0.3)).tube(helix, 0.034, 12, 2);
            m.use(ALLOY).cylAt(0, 0.82, 0, 0.08, 0.14, 'z', 24).cylAt(0, -0.76, 0, 0.08, 0.14, 'z', 24); m.use(STEEL).cylAt(0, 0.82, 0, 0.035, 0.24, 'z', 14).cylAt(0, -0.76, 0, 0.035, 0.24, 'z', 14);
            m.use(BLACK).cylAt(0.24, 0.52, 0, 0.06, 0.42, 'y', 20); m.use(GOLD).cylAt(0.24, 0.75, 0, 0.045, 0.05, 'y', 12).tube([[0.1, 0.72, 0], [0.18, 0.8, 0], [0.24, 0.76, 0]], 0.02, 8);
        });
        m.use(IRON).boxAt(-1.06, -0.04, 0, 0.09, 1.5, 1.46, 0.03);
        return { groups: [{ mesh: m }], radius: 1.34, low: -0.8, yaw: 0.3 };
    }

    function electronics(o) {
        var m = new Mesh(), fin = finish(o.level), screen = new Mesh(), i;
        m.use(o.level ? fin : ALLOY).boxAt(-0.1, 0, 0, 1.4, 0.3, 0.94, 0.05);
        for (i = 0; i < 15; i++) m.boxAt(-0.7 + i * 0.085, 0.18, 0, 0.03, 0.09, 0.8, 0.008);
        [[-0.72, -0.5], [0.52, -0.5], [-0.72, 0.5], [0.52, 0.5]].forEach(function (p) { m.use(CAST).boxAt(p[0], -0.11, p[1], 0.18, 0.06, 0.16, 0.02); m.use(STEEL).cylAt(p[0], -0.07, p[1] * 1.03, 0.035, 0.05, 'y', 6); });
        var wires = ['#e0b52c', '#c43a30', '#2f7fd0', '#3aa35a', '#d9dde3', '#d0702a'];
        [-0.28, 0.02, 0.32].forEach(function (z, k) {
            m.use(BLACK).boxAt(0.68, 0, z, 0.2, 0.17, 0.22, 0.02); m.use(GOLD).boxAt(0.8, 0, z, 0.05, 0.11, 0.16, 0.01);
            m.use(BLACK).boxAt(0.88, 0, z, 0.14, 0.15, 0.2, 0.03);
            for (var w = 0; w < 6; w++) { var dz = (w % 3 - 1) * 0.045, dy = w < 3 ? 0.03 : -0.03; m.use(paint(wires[(w + k) % 6], 0, 0.45)).tube([[0.94, dy, z + dz], [1.1, dy * 1.2, z + dz], [1.22, 0.05 + dy, z * 0.7 + dz], [1.16, 0.26 + dy, z * 0.4 + dz + 0.05], [0.95, 0.44 + dy, z * 0.25 + dz], [0.62, 0.56 + dy, dz]], 0.017, 7); }
        });
        // The display of the steering wheel stands on the unit.
        m.at(all(move(0, 0.66, 0), turnX(-0.3)), function () {
            m.use(CARBON).boxAt(0, 0, 0, 1.06, 0.62, 0.1, 0.06);
            [-1, 1].forEach(function (s) { m.use(RUBBER).tube([[s * 0.5, 0.24, 0], [s * 0.7, 0.22, 0], [s * 0.76, 0, 0], [s * 0.7, -0.26, 0], [s * 0.5, -0.25, 0]], 0.06, 14); for (var k = 0; k < 3; k++) m.use(paint(wires[k + (s > 0 ? 0 : 3)], 0, 0.35, 0.15)).cylAt(s * 0.45, 0.17 - k * 0.15, 0.065, 0.035, 0.05, 'z', 16); });
            m.use(fin).cylAt(-0.16, -0.23, 0.065, 0.05, 0.05, 'z', 18).cylAt(0.16, -0.23, 0.065, 0.05, 0.05, 'z', 18);
            screen.t = m.t;
            screen.use(paint('#07131d', 0, 0.2, 0.3)).boxAt(0, 0.05, 0.055, 0.66, 0.36, 0.01, 0.004);
            for (i = 0; i < 12; i++) screen.use(paint(i < 6 ? '#25d366' : i < 10 ? '#ff3b30' : '#3f8cff', 0, 0.4, 1.6)).boxAt(-0.27 + i * 0.049, 0.265, 0.06, 0.03, 0.022, 0.02, 0.006);
            for (i = 0; i < 9; i++) screen.use(paint('#46e0ff', 0, 0.4, 1.2)).boxAt(-0.27 + i * 0.035, -0.02 + i * 0.008, 0.064, 0.022, 0.05 + i * 0.016, 0.005, 0.001);
            screen.use(paint('#ffffff', 0, 0.4, 1.3)).boxAt(0.18, 0.12, 0.064, 0.12, 0.02, 0.005, 0.001).boxAt(0.23, 0.07, 0.064, 0.02, 0.1, 0.005, 0.001).boxAt(0.18, 0.02, 0.064, 0.12, 0.02, 0.005, 0.001);
            screen.use(paint('#ffc02e', 0, 0.4, 1.2)).boxAt(0.16, -0.07, 0.064, 0.2, 0.02, 0.005, 0.001);
        });
        return { groups: [{ mesh: m }, { mesh: screen }], radius: 1.22, low: -0.17, middle: 0.38 };
    }

    var PARTS = { Engine: engine, Gearbox: gearbox, Brakes: brakes, Suspension: suspension, Electronics: electronics };

    // ---------- The sheet of drawings: screens, posters, the whiteboard and the name of the team ----------

    var RACE = 0, CAD = 1, TRACK = 2, BARS = 3, TABLE = 4, FACTORY = 21, TO = 6, OFF = -1, SOCIAL = 8, HEAT = 9, BOARD = 10, POSTER = 11, EXIT = 13, WORLD = 14, HAZARD = 15, LABEL = 16, KEYS = 17, SERVER = 18, POSTER2 = 19, MARK = 20;

    function sheet(o) {
        var canvas = document.createElement('canvas'), c, W = 512, H = 288, base = o.base, accent = o.accent, seed = 7;
        canvas.width = canvas.height = 2048; c = canvas.getContext('2d', { willReadFrequently: true });
        function rnd() { seed = (seed * 16807) % 2147483647; return seed / 2147483647; }
        function tile(i, back, draw) { c.save(); c.translate(i % 4 * W, (i >> 2) * H); c.beginPath(); c.rect(0, 0, W, H); c.clip(); c.fillStyle = back; c.fillRect(0, 0, W, H); draw(); c.restore(); }
        function box(x, y, w, h, f) { c.fillStyle = f; c.fillRect(x, y, w, h); }
        function text(s, x, y, px, f, align, weight) { c.font = (weight || 700) + ' ' + px + 'px "Arial Narrow", Arial, sans-serif'; c.fillStyle = f; c.textAlign = align || 'left'; c.textBaseline = 'middle'; c.fillText(s, x, y); }
        function path(points, stroke, w, close) { c.beginPath(); points.forEach(function (p, i) { if (i) c.lineTo(p[0], p[1]); else c.moveTo(p[0], p[1]); }); if (close) c.closePath(); c.strokeStyle = stroke; c.lineWidth = w; c.stroke(); }
        function trace(y, h, color, rough) { var p = [], v = 0.5; for (var x = 14; x < W - 14; x += 3) { v = clamp(v + (rnd() - 0.5) * rough, 0, 1); p.push([x, y + h * v]); } path(p, color, 1.8); }
        function grid(step) { for (var x = 0; x < W; x += step) box(x, 0, 1, H, 'rgba(120,150,190,.12)'); for (var y = 0; y < H; y += step) box(0, y, W, 1, 'rgba(120,150,190,.12)'); }
        function head(title) { box(0, 0, W, 22, '#141a24'); box(0, 0, 6, 22, base); text(title, 14, 12, 13, '#aebbd0'); for (var i = 0; i < 4; i++) box(W - 20 - i * 16, 8, 9, 6, i ? '#2f3c50' : '#3ddc84'); }
        var circuit = [[90, 200], [70, 120], [120, 60], [210, 74], [250, 130], [310, 120], [330, 60], [410, 56], [440, 120], [400, 170], [420, 220], [330, 244], [250, 206], [170, 240]];
        function bends(points, stroke, w) { c.beginPath(); points.forEach(function (p, i) { var q = points[(i + 1) % points.length], m = [(p[0] + q[0]) / 2, (p[1] + q[1]) / 2]; if (!i) { var l = points[points.length - 1]; c.moveTo((l[0] + p[0]) / 2, (l[1] + p[1]) / 2); } c.quadraticCurveTo(p[0], p[1], m[0], m[1]); }); c.closePath(); c.strokeStyle = stroke; c.lineWidth = w; c.stroke(); }

        tile(RACE, '#070b12', function () { grid(32); head('TELEMETRY'); [['#46e0ff', 0.2], ['#ffcf3f', 0.34], ['#ff4d5e', 0.14], ['#3ddc84', 0.26]].forEach(function (l, i) { box(12, 32 + i * 63, W - 24, 56, 'rgba(90,120,160,.08)'); trace(36 + i * 63, 48, l[0], l[1]); }); });
        tile(CAD, '#0d1420', function () {
            grid(24); head('PART DESIGN');
            c.translate(250, 152); for (var k = 0; k < 9; k++) { c.beginPath(); c.ellipse(-70 + k * 17, 0, 24, 88 - Math.abs(k - 4) * 6, 0, 0, TAU); c.strokeStyle = 'rgba(90,190,255,' + (0.35 + k * 0.06) + ')'; c.lineWidth = 1.4; c.stroke(); }
            for (k = 0; k < 14; k++) { var a = k / 14 * TAU; path([[-70 + Math.cos(a) * 24, Math.sin(a) * 64], [66 + Math.cos(a) * 24, Math.sin(a) * 64]], 'rgba(90,190,255,.5)', 1); }
            c.translate(-250, -152); box(400, 34, 100, 240, 'rgba(20,30,46,.9)'); for (k = 0; k < 11; k++) { box(410, 46 + k * 20, 30 + rnd() * 46, 5, '#5d7390'); box(410, 54 + k * 20, 20 + rnd() * 50, 3, '#33445a'); }
        });
        tile(TRACK, '#080c12', function () { head('LIVE TRACK'); bends(circuit, '#2a3546', 13); bends(circuit, '#dfe7f2', 3); circuit.forEach(function (p, i) { if (i % 2) return; c.beginPath(); c.arc(p[0], p[1], 6, 0, TAU); c.fillStyle = [base, '#46e0ff', '#ffcf3f', '#3ddc84'][i / 2 % 4]; c.fill(); }); });
        tile(BARS, '#0b0f16', function () { head('RESULTS'); for (var i = 0; i < 14; i++) { var h = 30 + rnd() * 130 + i * 4; box(24 + i * 34, 262 - h, 22, h, i % 3 ? '#3a74d8' : base); } path([[24, 210], [120, 170], [220, 184], [320, 110], [420, 90], [490, 50]], '#ffcf3f', 3); });
        tile(TABLE, '#0a0d13', function () { head('TIMING'); for (var i = 0; i < 12; i++) { box(8, 28 + i * 21, W - 16, 18, i % 2 ? '#111824' : '#0d131c'); box(8, 28 + i * 21, 4, 18, ['#e10600', '#0057b8', '#3fa34d', base][i % 4]); text(String(i + 1), 26, 38 + i * 21, 12, '#fff'); box(48, 34 + i * 21, 60 + rnd() * 90, 6, '#c3cddd'); [250, 320, 390, 450].forEach(function (x, k) { box(x, 34 + i * 21, 44, 6, rnd() < 0.18 ? '#b45cff' : rnd() < 0.3 ? '#3ddc84' : '#64748b'); }); } });
        tile(SOCIAL, '#0e1118', function () { head('MEDIA'); for (var i = 0; i < 8; i++) { var x = 12 + i % 4 * 124, y = 34 + (i >> 2) * 124, g = c.createLinearGradient(x, y, x + 116, y + 84); g.addColorStop(0, [base, '#23395d', accent, '#3b3f49'][i % 4]); g.addColorStop(1, '#0b0d12'); c.fillStyle = g; c.fillRect(x, y, 116, 84); box(x, y + 90, 80, 6, '#9fb0c8'); box(x, y + 101, 50, 5, '#48566b'); c.beginPath(); c.arc(x + 104, y + 98, 6, 0, TAU); c.fillStyle = '#ff4d6d'; c.fill(); } });
        tile(HEAT, '#06080d', function () { head('AIRFLOW'); for (var y = 0; y < 26; y++) { var p = []; for (var x = 0; x <= 52; x++) { var d = Math.hypot((x - 26) / 12, (y - 14) / 5); p.push([x * 10, 26 + y * 10 + Math.sin(x * 0.2) * 3 + (y < 14 ? -1 : 1) * 26 * Math.exp(-d * d)]); } path(p, 'hsl(' + (220 - Math.abs(13 - y) * -4 - 170 * Math.exp(-Math.pow((y - 14) / 5, 2))) + ',90%,58%)', 2); } c.fillStyle = '#0c1018'; c.beginPath(); c.ellipse(262, 168, 92, 30, 0, 0, TAU); c.fill(); });
        tile(BOARD, '#eef0f1', function () { bends(circuit.map(function (p) { return [p[0] * 0.55 + 10, p[1] * 0.7 + 20]; }), '#22416e', 3); [0, 1, 2, 3, 4, 5].forEach(function (i) { path([[300, 40 + i * 24], [316, 36 + i * 24], [334, 42 + i * 24], [360 + rnd() * 100, 38 + i * 24]], i % 3 ? '#333' : '#b3261e', 2.4); }); path([[290, 262], [290, 196]], '#333', 2); path([[290, 262], [480, 262]], '#333', 2); path([[292, 250], [330, 236], [370, 240], [420, 210], [476, 200]], '#1d7a3c', 3); [[60, 246, '#f7d64a'], [110, 240, '#f59db4'], [160, 248, '#9ed3f5']].forEach(function (n) { box(n[0], n[1] - 18, 36, 34, n[2]); box(n[0] + 6, n[1] - 8, 22, 2, '#555'); box(n[0] + 6, n[1], 16, 2, '#555'); }); });
        function stripes() { c.save(); c.transform(1, 0, -0.45, 1, 0, 0); box(330, 0, 90, H, base); box(432, 0, 26, H, accent); box(468, 0, 8, H, '#fff'); c.restore(); }
        function fit(s, x, y, px, f, room, align) { do { c.font = 'italic 900 ' + px + 'px "Arial Narrow", Arial, sans-serif'; px -= 2; } while (c.measureText(s).width > room && px > 12); c.fillStyle = f; c.textAlign = align || 'left'; c.textBaseline = 'middle'; c.fillText(s, x, y); }
        var name = String(o.team || 'RACING').toUpperCase(), mark = name.split(/\s+/).map(function (w) { return w[0]; }).join('').slice(0, 2);
        tile(POSTER, '#0f1116', function () { stripes(); fit(name, 26, 60, 46, '#fff', 300); fit('ENDURANCE', 26, 100, 26, '#9aa3b2', 280); path([[60, 214], [96, 190], [190, 184], [230, 160], [310, 160], [350, 188], [430, 198], [436, 222], [60, 222]], '#e8ebef', 4, true); [120, 372].forEach(function (x) { c.beginPath(); c.arc(x, 220, 21, 0, TAU); c.fillStyle = '#0f1116'; c.fill(); c.strokeStyle = '#e8ebef'; c.lineWidth = 5; c.stroke(); }); });
        tile(EXIT, '#0c6b34', function () { box(330, 60, 110, 170, '#e9fff1'); c.strokeStyle = '#e9fff1'; c.lineWidth = 22; c.lineCap = 'round'; c.beginPath(); c.arc(190, 70, 12, 0, TAU); c.stroke(); path([[180, 110], [150, 170], [190, 200], [170, 250]], '#e9fff1', 22); path([[150, 170], [90, 200]], '#e9fff1', 20); path([[180, 116], [240, 150]], '#e9fff1', 16); });
        tile(WORLD, '#07101a', function () { head('SHIPMENTS'); c.fillStyle = '#34608a'; for (var lat = -54; lat < 78; lat += 3) for (var lon = -180; lon < 180; lon += 3) if (dry(lon, lat)) { c.beginPath(); c.arc(256 + lon * 1.4, 172 - lat * 1.45, 1.8, 0, TAU); c.fill(); } [[448, 121, 256, 102], [191, 206, 256, 102], [140, 111, 256, 102]].forEach(function (a) { c.beginPath(); c.moveTo(a[0], a[1]); c.quadraticCurveTo((a[0] + a[2]) / 2, Math.min(a[1], a[3]) - 60, a[2], a[3]); c.strokeStyle = '#ffcf3f'; c.lineWidth = 2.5; c.stroke(); [0, 2].forEach(function (k) { c.beginPath(); c.arc(a[k], a[k + 1], 5, 0, TAU); c.fillStyle = base; c.fill(); }); }); });
        tile(HAZARD, '#d9a312', function () { c.fillStyle = '#17181a'; for (var x = -300; x < 560; x += 64) { c.beginPath(); c.moveTo(x, 288); c.lineTo(x + 32, 288); c.lineTo(x + 32 + 288, 0); c.lineTo(x + 288, 0); c.fill(); } });
        tile(LABEL, '#f1efe9', function () { box(0, 0, W, 70, base); fit(name, 24, 36, 48, '#fff', 460); for (var i = 0; i < 40; i++) box(30 + i * 7, 180, 1 + rnd() * 5, 80, '#17181a'); box(30, 94, 260, 16, '#555'); box(30, 124, 190, 14, '#888'); path([[380, 250], [380, 110], [350, 150], [380, 110], [410, 150]], '#17181a', 12); path([[450, 250], [450, 110], [425, 150], [450, 110], [475, 150]], '#17181a', 12); });
        tile(KEYS, '#0b0c0e', function () { for (var y = 0; y < 5; y++) for (var x = 0; x < 15; x++) box(12 + x * 33, 16 + y * 53, 28, 46, x === 13 && y === 2 ? base : '#202227'); });
        tile(SERVER, '#0a0b0d', function () { for (var y = 0; y < 9; y++) { box(8, 6 + y * 31, W - 16, 27, '#16181c'); for (var x = 0; x < 26; x++) box(20 + x * 12, 12 + y * 31, 7, 15, '#08090a'); for (x = 0; x < 9; x++) box(360 + x * 15, 16 + y * 31, 7, 7, rnd() < 0.6 ? '#2dff8a' : rnd() < 0.5 ? '#2a9dff' : '#1c2027'); } });
        tile(POSTER2, accent, function () { c.save(); c.transform(1, 0, -0.45, 1, 0, 0); box(200, 0, 130, H, base); box(342, 0, 20, H, '#fff'); c.restore(); fit(mark, 40, 150, 170, '#fff', 240); });
        Object.keys(FACTORIES).forEach(function (part, i) { tile(FACTORY + i, '#101216', function () { c.scale(1, 2.62); fit(FACTORIES[part][0], 256, 56, 78, '#fff', 460, 'center'); }); });
        tile(TO, '#101216', function () { c.scale(1, 2.62); box(0, 0, 14, 120, base); fit(HOME[0], 262, 56, 78, '#fff', 460, 'center'); });
        tile(MARK, '#0d0f13', function () { c.save(); c.transform(1, 0, -0.3, 1, 60, 0); box(60, 40, 330, 208, base); box(60, 214, 330, 34, accent); c.restore(); fit(mark, 262, 134, 170, '#fff', 300, 'center'); });
        return canvas;
    }

    // ---------- The map: where the parts come from ----------

    // Coastlines as longitude and latitude, drawn by hand; the map is made of tiles of 1.5 degrees, finer is not needed.
    var LAND = [
        [-168,66,-162,70,-156,71,-141,70,-128,70,-115,68,-108,68,-95,68,-94,72,-90,69,-82,69,-81,66,-87,64,-94,61,-94,58,-88,56.5,-82,55,-80,51.5,-79,54,-77,56,-78,62,-73,62,-69,59,-65,60,-62,57,-56,53,-56,51.5,-60,50,-66,50,-65,48.5,-61,46,-66,44,-70,43.5,-70,41.7,-74,40.5,-76,37,-75.7,35.3,-81,31.5,-80,27,-80.5,25.2,-82,27,-83,29.8,-89,30.2,-94,29.5,-97.3,27.5,-97.5,22,-95,18.6,-91,18.6,-90.3,21,-87,21.4,-88,16,-83.5,15,-83.5,11,-81,8.8,-78,9.4,-77.5,8,-80,7.3,-83,8.3,-86,11,-88,13,-94,16,-100,17,-105.5,20,-106,23,-109.5,26,-112.5,30,-114.7,31.7,-112,27.5,-109.8,23,-112,25,-115,28.5,-117,32.5,-120.5,34.5,-124,40,-124,47,-123,49,-128,51,-131,55,-135,58.5,-140,60,-147,61,-152,59.5,-158,56.5,-163,55,-158,58.5,-162,59.5,-165,61.5,-161,64.5],
        [-73,78,-60,82,-35,83.5,-20,81,-20,74,-25,70.5,-32,68,-40,65,-43,60,-48,61,-52,65,-54,70,-58,75],
        [-62,66,-68,63,-72,64.5,-78,65,-73,68,-84,70,-88,73.5,-80,73.5,-72,71,-66,68], [-117,69,-105,69,-104,73,-115,73], [-90,77,-78,76.5,-62,82,-75,83,-92,81],
        [-77.5,8,-75,11,-72,12,-62,10.5,-57,6,-51,4.5,-50,0,-44,-2.5,-37,-5,-35,-8,-39,-13,-39,-18,-41,-22,-48,-26,-49,-29,-53.5,-34,-57,-36,-58,-38.5,-62,-39,-65,-42,-66,-46,-69,-50,-68,-53,-71,-54,-75,-50,-73,-42,-73,-37,-71.5,-30,-70,-19,-76,-14,-81,-6,-80,-2.5,-80,1,-77.5,4],
        [-6,35.8,-1,35.5,10,37.3,11,34,15,32.3,20,31,23,32.7,29,31,32.5,31,34.5,28,37,22,39,16,43,12,51,11.8,48,5,42,-1.5,39.5,-5,40.5,-11,40.5,-15.5,35,-20,35.5,-24,32.8,-27,30,-31.5,26,-34,18.5,-34,15,-27,12,-18,13.5,-12,12,-5,9,-1,9.7,3.5,5,5.5,4,6.3,-4,5.2,-8,4.5,-13,8.5,-16.5,12.5,-17,15,-16,20,-14.5,26,-10,29.5,-9,32.5],
        [49.3,-12,50.3,-16,47,-25,44,-24.5,44.3,-17],
        [-9,43.2,-1.5,43.5,-1.2,46,-4.6,48.3,-1.6,48.7,1.7,50.8,4.5,52.5,8.3,53.8,8.2,57,10.6,57.6,10.5,54.3,14,54,19,54.4,21,56.5,24,57.2,23.5,59.2,29,60,23,60,21.3,61.5,25.3,65,22,65.7,17.3,61.5,18.8,59.9,16.5,57,14,55.4,12.5,56.5,10.7,59.3,8,58,5.3,59.5,5,62,11,64.5,15,68.3,20,70,28,71,40,67.7,33,66.5,38,64,40.5,64.7,44,66.5,44,68.2,54,68.5,60,69,68,68.5,68,73,73,71,80,73,87,75,104,77.7,113,74,128,73,140,72.5,160,69.7,170,70,180,69,180,65,177,62.4,164,60,162,56,157,51,156,57,163,62,155,59.3,143,59,135,54.7,141,53,140,48,135,43.5,130.5,42.3,127.5,39.5,129.4,36,126.3,34.5,126.6,37.5,125,39.6,121.5,39,122,40.5,118,39,122,37,119.3,35,121.8,31.5,120,26,114,22.4,108.5,21.5,106,19,109,12,106.5,9,105,9.5,100.5,13.4,99.5,10,103.5,1.5,101,3,98.4,8,97.5,16.5,94.5,16,91.5,22.5,87,21,80.2,15,80,11,77.5,8,73,17,72.5,21,67,24.7,61.5,25.1,57,26.8,51,29,48,30,50.5,26,51.5,25,54,24.2,56.3,26,59.8,22.5,55,17,45,12.8,42.7,16,39,21,35,28,34.3,31.3,36,36.5,30.5,36.5,27.3,37,26.5,40,35,42,41.5,41.5,37,45,39,47,35,46,33.5,44.5,31,46.5,28,43.5,28.8,41.2,23.5,40.3,24,38,22.5,36.5,19.5,41.5,13.6,45.5,12.4,44.3,18.4,40,16.3,38,15.5,40,12.3,41.7,8.8,44.3,3.2,43.1,0,40,-2,36.8,-5.5,36,-9,37],
        [-5,50,1.3,51.2,1.6,52.8,-0.3,54,-2,56,-2,57.7,-5,58.6,-6,56.5,-3,54.5,-4.7,52.5,-3,51.4], [-10,51.6,-6.3,52.2,-6,54.5,-8,55.3,-10,54], [-24,65.5,-22,64,-19,63.4,-14,65,-16,66.5,-21,66],
        [130,31.2,131.7,33.5,135.8,33.5,140.8,35.5,142,39.5,141.3,41.4,140,39.5,137,37,133,35.5,130.9,34], [140,42,143.3,42,145.4,43.3,141.8,45.4], [95.4,5.6,104,-2,105.8,-5.8,102,-4,98.5,1.7], [105.2,-6.8,108.5,-6.7,114.5,-7.7,114.3,-8.7,106.5,-7.4],
        [109,1.5,113,3,117,7,119,5,117.5,1,116,-4,110.2,-2.9], [119.5,-5.5,120.5,-3,121.8,-5,121,-1,125,1.5,120,1], [131,-1,138,-1.7,146,-6,150.5,-10.5,147,-9.5,143,-9,138,-8,133,-4], [120.5,18.5,122.2,18.5,124,12.8,126.3,8,125.5,6,122,7.5,123,10.5,120,14.5], [120,23,121.9,25,120.9,22], [80,9.6,81.8,7.5,80.4,6], [-85,22,-80,23,-74.3,20.2,-77.6,19.9,-82,22.2], [-74,19.8,-68.5,18.7,-71.5,17.8],
        [114,-22,122,-18,129,-15,131,-12,136.8,-12,135.7,-15,140.8,-17.5,142.5,-11,145.5,-15,153,-25,153,-30.5,150,-37.3,146.5,-39,140.5,-38,138,-35,135.5,-34.7,131,-31.5,124,-33,118,-35,115,-34.3,115.6,-31.5,113.5,-26], [145,-41,148.2,-41,147,-43.6], [173,-35,178.3,-37.7,175.3,-41.6,173.8,-39.3], [172.7,-40.6,174.2,-41.8,171,-45.8,168.3,-46.6,166.6,-45.8],
        [52,71,56,71,68,76.5,60,76], [11,79,20,77,27,80,15,80]
    ], SEA = [[47,45,53,46.5,53,41,54,37,50,37.3,49.5,40.5]];
    function within(p, x, y) { var c = false; for (var i = 0, j = p.length - 2; i < p.length; j = i, i += 2) if ((p[i + 1] > y) !== (p[j + 1] > y) && x < (p[j] - p[i]) * (y - p[i + 1]) / (p[j + 1] - p[i + 1]) + p[i]) c = !c; return c; }
    function dry(x, y) { return LAND.some(function (p) { return within(p, x, y); }) && !SEA.some(function (p) { return within(p, x, y); }); }

    // The tiles that are land. Looking them up takes a moment, so it is done once.
    var tilesOfLand = null;
    function land() {
        if (tilesOfLand) return tilesOfLand;
        tilesOfLand = [];
        for (var lat = -55.5, row = 0; lat < 80; row++) { for (var lon = -180 + (row % 2) * 0.75; lon < 180; lon += 1.5) if (dry(lon, lat)) tilesOfLand.push([lon, lat]); lat += 1.3 * Math.cos(lat * PI / 180); }
        return tilesOfLand;
    }

    // The more a part matters, the further away its factory is.
    var FACTORIES = { Engine: ['NAGOYA', 136.9, 35.2], Gearbox: ['SÃO PAULO', -46.6, -23.5], Suspension: ['DETROIT', -83, 42.3], Brakes: ['MONTRÉAL', -73.6, 45.5], Electronics: ['STOCKHOLM', 18, 59.3] }, HOME = ['LE MANS', 0.2, 48];
    var DEGREE = 0.036;
    function place(c) { return [(c[1] - 15) * DEGREE, 0.06, -(Math.log(Math.tan(PI / 4 + c[2] * PI / 360)) * 180 / PI - 30) * DEGREE]; }
    function route(c) { var a = place(c), b = place(HOME), l = Math.hypot(a[0] - b[0], a[2] - b[2]); return function (k) { return [mix(a[0], b[0], k), 0.1 + Math.sin(k * PI) * (0.16 + l * 0.2), mix(a[2], b[2], k)]; }; }

    // Line, line that is still ahead, and the flat map with its grid: drawn by the shader.
    var ROUTE = 15, MAP = 16;

    function shipping(o) {
        var r = shell(o, { w: 16, d: 12, h: 6, wall: paint('#15171b', 0, 0.7), ceiling: paint('#0b0c0e', 0, 0.9), floor: paint('#141c28', 0, 0.14, 0, MAP) }), tiles = new Mesh(), m = new Mesh(), line = new Mesh(), c = FACTORIES[o.part], from = place(c), to = place(HOME), way = route(c), i;
        land().forEach(function (cell) {
            var lon = cell[0], lat = cell[1], i, p = place(['', lon, lat]), v = ((lon * 12.9898 + lat * 78.233) % 1 + 1) % 1, y = 0.045 + v * 0.012, q = 0.0262, ring = [];
            for (i = 0; i < 6; i++) ring.push([p[0] + Math.sin(i * PI / 3) * q, y, p[2] + Math.cos(i * PI / 3) * q]);
            tiles.use(paint([0.24 + v * 0.07, 0.265 + v * 0.07, 0.31 + v * 0.07], 0, 0.42));
            var at = ring.map(function (t) { return tiles.put(t, [0, 1, 0]); }); for (i = 1; i < 5; i++) tiles.i.push(at[0], at[i], at[i + 1]);
            // The tiles are too many for shadows of their own: their sides are dark instead. Sides that face away are left out.
            tiles.use(paint([0.09, 0.1, 0.12], 0, 0.6));
            for (i = 0; i < 6; i++) if (i !== 2 && i !== 3) { var e = ring[i], f = ring[(i + 1) % 6]; tiles.quad([e[0], 0, e[2]], [f[0], 0, f[2]], f, e, [Math.sin((i + 0.5) * PI / 3), 0, Math.cos((i + 0.5) * PI / 3)]); }
        });
        // Every supplier has a thin line to the garage; the one with the order is thick and fills up with light.
        Object.keys(FACTORIES).forEach(function (k) { var f = FACTORIES[k], w = route(f), points = []; if (k === o.part) return; for (i = 0; i <= 24; i++) points.push(w(i / 24)); m.use(paint('#6d7c92', 0, 0.5)).tube(points, 0.0028, 6, 2); var g = place(f); m.use(paint('#9fb0c8', 0, 0.4)).cylAt(g[0], 0.075, g[2], 0.028, 0.03, 'y', 24); });
        var points = [], n = 96, seg = 14; for (i = 0; i <= n; i++) points.push(way(i / n));
        line.use(paint(coat(o.base).c.map(function (x) { return x + 0.04; }), 0, 0.4, 0, ROUTE)).tube(points, 0.0105, seg, 1);
        for (i = 0; i < line.n; i++) line.v[i * STRIDE + 13] = Math.floor(i / (seg + 1)) / n;
        // Models of the factory and of the garage.
        m.at(all(move(from[0], 0.06, from[2]), size(0.26, 0.26, 0.26)), function () {
            m.use(paint('#30343b', 0, 0.3)).cylAt(0, 0.03, 0, 1.05, 0.06, 'y', 64); m.use(paint('#eef3ff', 0, 0.4, 3)).at(move(0, 0.03, 0), function () { m.lathe([[1.055, -0.012], [1.055, 0.012]], 64); });
            m.use(WHITE).boxAt(0, 0.31, 0, 1.3, 0.5, 0.8, 0.01); for (i = 0; i < 4; i++) { var x = -0.65 + i * 0.325; m.use(WHITE).hull([[x, 0.56, -0.4], [x + 0.325, 0.56, -0.4], [x, 0.76, -0.4], [x, 0.76, -0.4]], [[x, 0.56, 0.4], [x + 0.325, 0.56, 0.4], [x, 0.76, 0.4], [x, 0.76, 0.4]]); m.use(WINDOW).boxAt(x + 0.16, 0.34, 0.402, 0.2, 0.18, 0.01, 0); }
            m.use(WHITE).cylAt(0.45, 0.75, -0.2, 0.06, 0.9, 'y', 20, 0.045).cylAt(0.25, 0.68, -0.2, 0.06, 0.76, 'y', 20, 0.045);
        });
        m.at(all(move(to[0], 0.06, to[2]), size(0.26, 0.26, 0.26)), function () {
            m.use(paint('#30343b', 0, 0.3)).cylAt(0, 0.03, 0, 1.05, 0.06, 'y', 64); m.use(paint(coat(o.base).c.map(function (x) { return x + 0.03; }), 0, 0.4, 5)).at(move(0, 0.03, 0), function () { m.lathe([[1.055, -0.014], [1.055, 0.014]], 64); });
            m.use(WHITE).boxAt(0, 0.32, -0.05, 1.3, 0.52, 0.8, 0.01).boxAt(0, 0.6, -0.02, 1.4, 0.05, 0.94, 0.01); m.use(coat(o.base)).boxAt(0, 0.51, 0.352, 1.3, 0.09, 0.02, 0.004); [-0.42, 0, 0.42].forEach(function (x) { m.use(paint('#ffe2b0', 0, 0.4, 1.6)).boxAt(x, 0.24, 0.352, 0.32, 0.34, 0.01, 0); });
        });
        // Names on small plates, turned to the visitor.
        [[from, FACTORY + Object.keys(FACTORIES).indexOf(o.part)], [to, TO]].forEach(function (s) { m.at(all(move(s[0][0], 0.46, s[0][2]), turnX(-0.5)), function () { m.use(BLACK).boxAt(0, 0, -0.006, 0.5, 0.115, 0.01, 0.003); m.sheet(0, 0, 0.0002, 0.49, 0.105, s[1], 1.3); }); m.use(PROFILE).cylAt(s[0][0], 0.33, s[0][2] - 0.02, 0.004, 0.24, 'y', 8); });
        var box = new Mesh(); box.use(paint('#1b1d22', 0, 0.3)).boxAt(0, 0, 0, 0.1, 0.075, 0.075, 0.006); box.use(paint('#ffffff', 0, 0.4, 3.5)).boxAt(0, 0, 0.0385, 0.07, 0.006, 0.002, 0).boxAt(0, 0.0385, 0, 0.07, 0.002, 0.006, 0);
        r.groups.push({ mesh: tiles, subject: true, tiles: true }, { mesh: m, subject: true }, { mesh: line, subject: true, dashed: true }, { mesh: box, subject: true, pose: function (yaw, k) { var a = way(k), b = way(Math.min(k + 0.02, 1)), d = way(Math.max(k - 0.02, 0)); return all(move(a[0], a[1], a[2]), turnY(-Math.atan2(b[2] - d[2], b[0] - d[0])), turnZ(Math.atan2(b[1] - d[1], Math.hypot(b[0] - d[0], b[2] - d[2])))); } });
        // Lamps in front of the map, above the visitor: they shine on the table without showing in it.
        [-3.5, 0, 3.5].forEach(function (x) { r.groups[0].mesh.use(paint('#ffffff', 0, 0.4, 5)).boxAt(x, 5.4, 3.4, 2.4, 0.03, 0.5, 0); r.lights.push([x - 1.2, 5.35, 3.4, x + 1.2, 5.35, 3.4]); }); r.lights.push([-4, 5.2, -4, 4, 5.2, -4]);
        var mid = [(from[0] + to[0]) / 2, 0.12, (from[2] + to[2]) / 2 + 0.05], reach = Math.max(1.5, Math.hypot(from[0] - to[0], (from[2] - to[2]) * 1.3));
        r.aim = mid; r.eye = [mid[0] + reach * 0.05, mid[1] + reach * 0.72, mid[2] + reach * 0.98]; r.tan = 0.36; r.focus = reach * 1.18; r.lens = 0.012; r.expose = 1.15; r.power = 34; r.swing = 0.4; r.route = true; r.enough = 112;
        return r;
    }

    // ---------- Furniture and machines. Each stands on the floor around the origin with its front to +z. ----------

    function put(m, x, z, yaw, draw) { var rest = Array.prototype.slice.call(arguments, 5); m.at(mul(move(x, 0, z), turnY(yaw || 0)), function () { draw.apply(null, [m].concat(rest)); }); }
    function frame(m, w, h, d, r, mat) { m.use(mat); [-1, 1].forEach(function (a) { [-1, 1].forEach(function (b) { m.boxAt(a * (w / 2 - r / 2), h / 2, b * (d / 2 - r / 2), r, h, r, 0.004); }); }); }
    function screen(m, x, y, z, w, tile, glow) { var h = w * 0.5625; m.use(BLACK).boxAt(x, y, z - 0.018, w + 0.022, h + 0.022, 0.034, 0.006); if (tile === OFF) { m.use(GLASS).boxAt(x, y, z, w, h, 0.004, 0); m.use(paint('#ff5a3c', 0, 0.4, 1.5)).boxAt(x + w * 0.46, y - h / 2 - 0.004, z + 0.001, 0.008, 0.003, 0.002, 0); return; } m.sheet(x, y, z + 0.0005, w, h, tile, glow || 1.15); }
    function monitor(m, x, top, z, w, tile, yaw) {
        m.at(all(move(x, top, z), turnY(yaw || 0)), function () { var h = w * 0.5625; screen(m, 0, 0.16 + h / 2, 0, w, tile); m.use(BLACK).boxAt(0, 0.14, -0.05, 0.05, 0.28, 0.02, 0.005).boxAt(0, 0.008, -0.03, 0.24, 0.016, 0.18, 0.006); });
    }
    function chair(m) {
        m.use(CLOTHS).boxAt(0, 0.48, 0, 0.5, 0.09, 0.48, 0.04); m.at(all(move(0, 0.82, 0.25), turnX(0.14)), function () { m.use(CLOTHS).boxAt(0, 0, 0, 0.46, 0.6, 0.07, 0.035); m.use(BLACK).boxAt(0, -0.28, 0.04, 0.08, 0.3, 0.03, 0.01); });
        m.use(IRON).cylAt(0, 0.28, 0, 0.028, 0.36, 'y', 16); around(5, function (a) { m.use(BLACK).rod([0, 0.11, 0], [Math.cos(a) * 0.29, 0.075, Math.sin(a) * 0.29], 0.018, 8); m.use(RUBBER).cylAt(Math.cos(a) * 0.29, 0.03, Math.sin(a) * 0.29, 0.03, 0.035, 'x', 14); });
        m.both(function (s) { m.use(BLACK).boxAt(s * 0.27, 0.68, 0.02, 0.05, 0.03, 0.26, 0.012).boxAt(s * 0.27, 0.58, 0.08, 0.03, 0.2, 0.04, 0.01); });
    }
    function desk(m, w, tiles, top, sit) {
        m.use(top || OAK).boxAt(0, 0.735, 0, w, 0.03, 0.75, 0.006); m.use(BLACK); m.both(function (s) { m.boxAt(s * (w / 2 - 0.08), 0.36, 0, 0.05, 0.72, 0.05, 0.006).boxAt(s * (w / 2 - 0.08), 0.015, 0, 0.06, 0.03, 0.68, 0.008).boxAt(s * (w / 2 - 0.08), 0.7, 0, 0.05, 0.03, 0.66, 0.006); });
        m.boxAt(0, 0.62, -0.28, w - 0.3, 0.12, 0.08, 0.01);
        var each = Math.min((w - 0.1) / tiles.length, 0.68);
        tiles.forEach(function (t, i) { var k = i - (tiles.length - 1) / 2; monitor(m, k * each, 0.75, -0.17 + Math.abs(k) * 0.05, each - 0.03, t, -k * 0.2); });
        m.at(all(move(0, 0.757, 0.16), turnX(-PI / 2)), function () { m.use(BLACK).box(0.44, 0.15, 0.014, 0.004); m.sheet(0, 0, 0.0085, 0.42, 0.13, KEYS); }); m.use(BLACK).ball(0.32, 0.765, 0.17, 0.034, 0.5);
        m.use(WHITE).cylAt(-w / 2 + 0.17, 0.795, 0.14, 0.038, 0.09, 'y', 24); m.use(PROFILE).boxAt(w / 2 - 0.3, 0.24, -0.1, 0.2, 0.44, 0.44, 0.01); m.use(LED).boxAt(w / 2 - 0.3, 0.44, 0.122, 0.06, 0.004, 0.003, 0);
        if (sit !== false) put(m, 0.06, 0.68, 0.35, chair);
    }
    function chest(m, w, mat, rows) {
        m.use(mat).boxAt(0, 0.52, 0, w, 0.82, 0.5, 0.015); m.use(BLACK).boxAt(0, 0.945, 0, w + 0.02, 0.03, 0.52, 0.008);
        var y = 0.89; for (var i = 0; i < rows; i++) { var h = (i < rows / 2 ? 0.6 : 1.4) * 0.74 / rows; m.use(mat).boxAt(0, y - h / 2, 0.253, w - 0.05, h - 0.012, 0.012, 0.003); m.use(ALLOY).boxAt(0, y - 0.022, 0.265, w - 0.08, 0.016, 0.016, 0.005); y -= h; }
        m.both(function (s) { [-0.18, 0.18].forEach(function (z) { m.use(RUBBER).cylAt(s * (w / 2 - 0.07), 0.055, z, 0.055, 0.035, 'x', 18); }); });
    }
    function bench(m, w) {
        frame(m, w - 0.06, 0.86, 0.66, 0.06, PROFILE); m.use(PROFILE).boxAt(0, 0.22, 0, w - 0.1, 0.03, 0.6, 0.005); m.use(WOOD).boxAt(0, 0.885, 0, w, 0.05, 0.74, 0.008);
        m.use(coat('#2d5f8f', 0.4)).boxAt(-w / 2 + 0.22, 0.95, 0.24, 0.13, 0.08, 0.2, 0.015).boxAt(-w / 2 + 0.22, 1, 0.3, 0.14, 0.07, 0.05, 0.01); m.use(STEEL).cylAt(-w / 2 + 0.22, 0.96, 0.4, 0.014, 0.2, 'z', 12).cylAt(-w / 2 + 0.22, 0.96, 0.49, 0.008, 0.18, 'x', 10);
        for (var i = 0; i < 3; i++) carton(m, -w / 2 + 0.35 + i * 0.5, 0.235, 0, 0.38, 0.22 + i % 2 * 0.08, 0.34, i % 2 ? '#30343b' : 0);
    }
    function carton(m, x, y, z, w, h, d, color) {
        m.use(color ? coat(color, 0.5) : CARD).boxAt(x, y + h / 2, z, w, h, d, 0.004);
        if (color) { m.boxAt(x, y + h - 0.02, z, w + 0.016, 0.03, d + 0.016, 0.004); return; }
        m.use(paint('#c9a876', 0, 0.3)).boxAt(x, y + h / 2, z, 0.05, h + 0.002, d + 0.002, 0); if (w > 0.25) m.sheet(x + w * 0.27, y + h * 0.55, z + d / 2 + 0.002, w * 0.34, w * 0.19, LABEL);
    }
    function pegs(m, w, h) {
        m.use(DARKWALL).boxAt(0, 0, 0.01, w, h, 0.02, 0.003); var n = Math.floor(w / 0.085);
        for (var i = 0; i < n; i++) { var x = -w / 2 + 0.06 + i * 0.085, l = 0.13 + i * 5 % 7 * 0.022; if (i % 9 === 8) continue;
            m.at(move(x, h * 0.4, 0.035), function () { m.use(i % 3 ? STEEL : ALLOY).boxAt(0, -l / 2, 0, 0.013, l, 0.006, 0.002); m.at(turnX(PI / 2), function () { m.lathe([[0.008, -0.004], [0.018, -0.004], [0.018, 0.004], [0.008, 0.004]], 14); }); m.boxAt(0, -l, 0, 0.026, 0.022, 0.007, 0.004); });
            if (i % 2 === 0) { m.use([coat('#c43a30', 0.35), BLACK, YELLOW][i / 2 % 3]).cylAt(x, -h * 0.12, 0.05, 0.014, 0.1, 'y', 14); m.use(STEEL).cylAt(x, -h * 0.12 - 0.12, 0.05, 0.004, 0.15, 'y', 8); }
            else { m.use(STEEL).cylAt(x, -h * 0.34, 0.045, 0.012 + i % 4 * 0.003, 0.05, 'z', 14); } }
    }
    function pallet(m) { m.use(WOOD); for (var i = 0; i < 7; i++) m.boxAt(-0.54 + i * 0.18, 0.13, 0, 0.13, 0.022, 0.8, 0.003); [-0.36, 0, 0.36].forEach(function (z) { m.boxAt(0, 0.108, z, 1.2, 0.022, 0.1, 0.003).boxAt(0, 0.011, z, 1.2, 0.022, 0.1, 0.003); [-0.54, 0, 0.54].forEach(function (x) { m.boxAt(x, 0.06, z, 0.12, 0.078, 0.1, 0.003); }); }); }
    function rack(m, w, h, floors, seed) {
        m.both(function (s) { [-0.4, 0.4].forEach(function (z) { m.use(coat('#1f4f9c', 0.4)).boxAt(s * w / 2, h / 2, z, 0.08, h, 0.06, 0.006); }); for (var y = 0.3; y < h - 0.5; y += 0.6) m.rod([s * w / 2, y, -0.4], [s * w / 2, y + 0.6, 0.4], 0.013, 6); });
        for (var f = 0; f < floors; f++) {
            var y = 0.12 + f * (h - 0.35) / (floors - 1 || 1); m.use(coat('#d8661a', 0.4)).boxAt(0, y, 0.42, w, 0.1, 0.045, 0.006).boxAt(0, y, -0.42, w, 0.1, 0.045, 0.006); m.use(WOOD).boxAt(0, y + 0.06, 0, w - 0.1, 0.02, 0.82, 0.003);
            if (f === floors - 1 && seed % 2) continue;
            for (var x = -w / 2 + 0.36, i = 0; x < w / 2 - 0.25; i++) { var q = (seed * 7 + f * 5 + i * 3) % 7, bw = 0.4 + q % 3 * 0.09, bh = 0.26 + q % 4 * 0.07; if (q !== 6) { carton(m, x, y + 0.07, 0.04, bw, bh, 0.6, q === 5 ? '#23272e' : q === 3 ? '#3b5f86' : 0); if (q % 3 === 0 && bh < 0.4) carton(m, x + 0.02, y + 0.07 + bh, 0, bw * 0.75, 0.18, 0.45); } x += bw + 0.1; }
        }
    }
    function cnc(m, o, w) {
        m.use(paint('#d5d8db', 0, 0.35)).boxAt(0, 1.05, -0.1, w, 2.1, 1.5, 0.05); m.use(coat(o.base)).boxAt(0, 0.2, 0.655, w - 0.02, 0.36, 0.02, 0.008).boxAt(0, 2.0, 0.655, w - 0.02, 0.06, 0.02, 0.006);
        m.use(BLACK).boxAt(-0.2, 1.22, 0.655, w - 0.75, 1.1, 0.025, 0.02); m.use(WINDOW).boxAt(-0.2, 1.24, 0.67, w - 0.92, 0.9, 0.012, 0.006); m.use(LED).boxAt(-0.2, 1.72, 0.672, w - 1.2, 0.012, 0.012, 0); m.use(ALLOY).cylAt(0.12 - 0.2, 1.2, 0.71, 0.014, 0.6, 'y', 14);
        m.at(all(move(w / 2 - 0.26, 1.35, 0.72), turnY(-0.25)), function () { m.use(PROFILE).boxAt(0, 0, 0, 0.42, 0.66, 0.1, 0.02); m.sheet(0, 0.16, 0.0515, 0.34, 0.19, CAD, 1.4); m.at(move(0, -0.15, 0.052), function () { m.sheet(0, 0, 0, 0.32, 0.2, KEYS); }); m.use(paint('#c21a14', 0, 0.3)).cylAt(0.13, -0.28, 0.06, 0.028, 0.03, 'z', 20); });
        m.use(paint('#38e07a', 0, 0.3, 3)).cylAt(-w / 2 + 0.15, 2.2, 0.4, 0.03, 0.07, 'y', 16); m.use(paint('#6b4a12', 0, 0.3)).cylAt(-w / 2 + 0.15, 2.27, 0.4, 0.03, 0.07, 'y', 16); m.use(paint('#5a1512', 0, 0.3)).cylAt(-w / 2 + 0.15, 2.34, 0.4, 0.03, 0.07, 'y', 16);
    }
    function printer(m) { frame(m, 0.8, 1.7, 0.75, 0.05, BLACK); m.use(BLACK).boxAt(0, 0.35, 0, 0.78, 0.68, 0.72, 0.015).boxAt(0, 1.68, 0, 0.8, 0.08, 0.75, 0.015); m.use(WINDOW).boxAt(0, 1.17, -0.34, 0.72, 0.95, 0.01, 0); m.use(LED).boxAt(0, 1.62, 0.3, 0.6, 0.015, 0.015, 0); m.use(STEEL).cylAt(0, 1.32, 0, 0.012, 0.72, 'x', 12); m.use(IRON).boxAt(0.05, 1.3, 0.02, 0.1, 0.12, 0.1, 0.01); m.use(ALLOY).boxAt(0, 0.8, 0, 0.6, 0.02, 0.55, 0.005); m.use(CARBON).cylAt(0.02, 0.98, 0, 0.17, 0.34, 'y', 36, 0.11); m.at(all(move(0, 0.55, 0.365), turnX(-0.1)), function () { m.sheet(0, 0, 0, 0.26, 0.146, CAD, 1.4); }); }
    function robot(m, o, a, b) {
        var c = coat('#e06a12', 0.35); m.use(IRON).cylAt(0, 0.08, 0, 0.32, 0.16, 'y', 40); m.use(c).cylAt(0, 0.36, 0, 0.23, 0.42, 'y', 40, 0.19); m.use(BLACK).cylAt(0, 0.62, 0, 0.19, 0.4, 'z', 36);
        m.at(all(move(0, 0.62, 0), turnZ(a)), function () { m.use(c).boxAt(0, 0.45, 0, 0.2, 0.86, 0.2, 0.07); m.use(BLACK).cylAt(0, 0.92, 0, 0.14, 0.34, 'z', 36).tube([[0.1, 0.05, 0.14], [0.17, 0.4, 0.15], [0.1, 0.85, 0.16]], 0.022, 10);
            m.at(all(move(0, 0.92, 0), turnZ(b)), function () { m.use(c).boxAt(0, 0.12, 0, 0.24, 0.26, 0.2, 0.06); m.use(c).at(move(0, 0.55, 0), function () { m.cyl(0.085, 0.68, 32, 0.06); }); m.use(BLACK).cylAt(0, 0.92, 0, 0.07, 0.17, 'z', 28); m.use(ALLOY).cylAt(0, 1.02, 0, 0.045, 0.12, 'y', 24); m.use(IRON).boxAt(0, 1.1, 0, 0.16, 0.05, 0.08, 0.01).boxAt(-0.06, 1.17, 0, 0.025, 0.12, 0.05, 0.005).boxAt(0.06, 1.17, 0, 0.025, 0.12, 0.05, 0.005); }); });
    }
    function autoclave(m, o) {
        [-0.75, 0.45].forEach(function (z) { m.use(PROFILE).boxAt(0, 0.22, z - 0.5, 1.3, 0.44, 0.16, 0.02); });
        m.at(all(move(0, 1.15, -0.5), turnX(PI / 2)), function () { m.use(paint('#cfd3d7', 0.2, 0.35)).lathe([[0, -1.25], [0.5, -1.2], [0.86, -1], [0.9, -0.9], [0.9, 1]], 64, true); m.use(IRON).lathe([[0.9, 0.86], [1, 0.86], [1, 0.98], [0.78, 0.98]], 64); m.use(coat(o.base)).lathe([[0.905, 0.3], [0.905, 0.5]], 64); m.use(CAST).lathe([[1, 1.0], [1, 1.1], [0.93, 1.13], [0.5, 1.28], [0, 1.33]], 64); around(18, function (a) { m.use(STEEL).cylAt(Math.cos(a) * 0.96, 1.05, Math.sin(a) * 0.96, 0.028, 0.18, 'y', 12); }); m.use(STEEL).cylAt(0, 1.38, 0, 0.05, 0.1, 'y', 24); around(3, function (a) { m.use(STEEL).rod([0, 1.42, 0], [Math.cos(a) * 0.24, 1.42, Math.sin(a) * 0.24], 0.012, 8); }); });
        m.use(PROFILE).boxAt(1.22, 0.85, 0.35, 0.36, 1.7, 0.3, 0.02); m.sheet(1.22, 1.4, 0.502, 0.28, 0.157, BARS, 1.4); m.use(STEEL).tube([[0.5, 1.95, -0.8], [0.6, 2.5, -0.8], [1.2, 2.6, -0.9], [1.22, 1.7, 0.25]], 0.035, 14);
    }
    function server(m, n) { for (var i = 0; i < n; i++) { var x = (i - (n - 1) / 2) * 0.64; m.use(BLACK).boxAt(x, 1.02, 0, 0.61, 2.04, 0.8, 0.01); for (var k = 0; k < 5; k++) m.sheet(x, 0.32 + k * 0.35, 0.402, 0.54, 0.31, SERVER, 1); } }
    function board(m, w, tile) { var h = w * 0.5625; m.use(ALLOY).boxAt(0, 0, 0.012, w + 0.05, h + 0.05, 0.024, 0.006); m.sheet(0, 0, 0.0245, w, h, tile); m.use(ALLOY).boxAt(0, -h / 2 - 0.03, 0.05, w * 0.6, 0.012, 0.07, 0.003); }
    function plant(m) { m.use(WHITE).at(move(0, 0.2, 0), function () { m.lathe([[0, -0.2], [0.13, -0.2], [0.18, 0.2], [0.165, 0.2], [0.16, 0.14], [0, 0.14]], 32); }); for (var i = 0; i < 26; i++) { var a = i * 2.4, r = 0.14 + i % 5 * 0.07, h = 1.15 - r * 0.9 + i % 3 * 0.12; m.use(LEAF); var c = Math.cos(a), s = Math.sin(a), P = function (k, y, w) { return [c * k - s * w, y, s * k + c * w]; }; m.quad(P(0.02, 0.36, -0.012), P(0.02, 0.36, 0.012), P(r * 0.7, h, 0.05), P(r * 0.7, h, -0.05)); m.quad(P(r * 0.7, h, -0.05), P(r * 0.7, h, 0.05), P(r * 1.7, h - 0.06 - r * 0.3, 0.008), P(r * 1.7, h - 0.06 - r * 0.3, -0.008)); } }
    function sofa(m, mat) { m.use(mat).boxAt(0, 0.24, 0, 2, 0.24, 0.85, 0.05).boxAt(0, 0.58, -0.34, 2, 0.5, 0.2, 0.08); m.both(function (s) { m.boxAt(s * 0.94, 0.42, 0, 0.18, 0.4, 0.85, 0.07); m.boxAt(s * 0.42, 0.42, 0.06, 0.82, 0.16, 0.66, 0.06); m.use(PROFILE).cylAt(s * 0.85, 0.06, 0.32, 0.02, 0.12, 'y', 10).cylAt(s * 0.85, 0.06, -0.32, 0.02, 0.12, 'y', 10); m.use(mat); }); }
    function softbox(m, h) { around(3, function (a) { m.use(BLACK).rod([0, 0.5, 0], [Math.cos(a) * 0.42, 0.01, Math.sin(a) * 0.42], 0.011, 8); }); m.use(BLACK).cylAt(0, h / 2 + 0.15, 0, 0.013, h - 0.3, 'y', 10); m.at(all(move(0, h, 0.05), turnX(0.35)), function () { m.use(BLACK).hull([[-0.1, -0.1, -0.2], [0.1, -0.1, -0.2], [0.1, 0.1, -0.2], [-0.1, 0.1, -0.2]], [[-0.45, -0.32, 0.16], [0.45, -0.32, 0.16], [0.45, 0.32, 0.16], [-0.45, 0.32, 0.16]]); m.use(paint('#fff3e2', 0, 0.5, 3.2)).boxAt(0, 0, 0.165, 0.86, 0.6, 0.01, 0); }); }
    function camera(m) { around(3, function (a) { m.use(CARBON).rod([0, 1.25, 0], [Math.cos(a) * 0.45, 0.01, Math.sin(a) * 0.45], 0.014, 10); }); m.use(BLACK).cylAt(0, 1.3, 0, 0.04, 0.12, 'y', 20).boxAt(0, 1.45, 0.03, 0.15, 0.16, 0.3, 0.02).cylAt(0, 1.45, -0.24, 0.06, 0.26, 'z', 32); m.use(STEEL).cylAt(0, 1.45, -0.375, 0.058, 0.012, 'z', 32); m.use(WINDOW).cylAt(0, 1.45, -0.38, 0.05, 0.01, 'z', 32); screen(m, 0.15, 1.52, 0.12, 0.16, POSTER, 1.2); }
    function cup(m, x, y, z, k, mat) { m.at(all(move(x, y, z), size(k, k, k)), function () { m.use(BLACK).boxAt(0, 0.05, 0, 0.16, 0.1, 0.16, 0.01); m.use(mat).at(move(0, 0.1, 0), function () { m.lathe([[0, 0], [0.06, 0], [0.055, 0.02], [0.018, 0.05], [0.016, 0.12], [0.05, 0.16], [0.1, 0.24], [0.115, 0.36], [0.12, 0.37], [0.108, 0.36], [0.05, 0.2], [0, 0.18]], 40, true); m.both(function (s) { m.tube([[s * 0.1, 0.33, 0], [s * 0.17, 0.32, 0], [s * 0.16, 0.24, 0], [s * 0.08, 0.21, 0]], 0.009, 10); }); }); }); }
    function trophies(m) { m.use(BLACK).boxAt(0, 1.05, -0.17, 1.8, 2.1, 0.03, 0.005).boxAt(0, 0.06, 0, 1.8, 0.12, 0.38, 0.01).boxAt(0, 2.08, 0, 1.8, 0.05, 0.38, 0.01); m.both(function (s) { m.boxAt(s * 0.885, 1.05, 0, 0.03, 2.1, 0.38, 0.005); }); for (var f = 0; f < 4; f++) { var y = 0.13 + f * 0.48; m.use(LED).boxAt(0, y + 0.462, -0.13, 1.7, 0.008, 0.012, 0); m.use(BLACK).boxAt(0, y, 0, 1.74, 0.02, 0.36, 0.003); for (var i = 0; i < 5; i++) cup(m, -0.66 + i * 0.33, y + 0.01, 0.02, 0.62 + (i * 3 + f) % 4 * 0.1, (i + f) % 3 ? (i + f) % 3 === 1 ? STEEL : BURNT : GOLD); } }
    function seat(m, o, mat) { m.at(all(move(0, 0.42, 0.12), turnX(0.22)), function () { m.use(mat).boxAt(0, 0, -0.1, 0.42, 0.12, 0.5, 0.05); m.both(function (s) { m.boxAt(s * 0.23, 0.07, -0.08, 0.07, 0.2, 0.46, 0.03); }); m.at(all(move(0, 0.05, 0.2), turnX(0.2)), function () { m.use(mat).boxAt(0, 0.4, 0, 0.42, 0.82, 0.1, 0.05).boxAt(0, 0.78, 0, 0.3, 0.2, 0.12, 0.05); m.both(function (s) { m.boxAt(s * 0.23, 0.36, -0.06, 0.07, 0.52, 0.2, 0.03).boxAt(s * 0.19, 0.76, -0.07, 0.05, 0.2, 0.17, 0.02); }); m.use(coat(o.base)).boxAt(-0.08, 0.36, -0.054, 0.05, 0.72, 0.012, 0.004).boxAt(0.08, 0.36, -0.054, 0.05, 0.72, 0.012, 0.004); }); }); }
    function wheel(m, y, z) { m.at(all(move(0, y, z), turnX(-0.25)), function () { m.use(CARBON).boxAt(0, 0, 0, 0.19, 0.12, 0.03, 0.02); m.use(CLOTHS); m.both(function (s) { m.tube([[s * 0.09, 0.055, 0], [s * 0.14, 0.05, 0], [s * 0.15, 0, 0], [s * 0.14, -0.06, 0], [s * 0.09, -0.055, 0]], 0.017, 12); }); m.use(GLASS).boxAt(0, 0.015, 0.016, 0.1, 0.056, 0.003, 0); m.use(IRON).cylAt(0, 0, -0.16, 0.035, 0.3, 'z', 24).boxAt(0, -0.01, -0.36, 0.17, 0.17, 0.2, 0.02); }); }
    // A racing simulator, seen from behind: screens to the front end (-z).
    function rig(m, o, kind) {
        m.use(ALLOY); m.both(function (s) { m.boxAt(s * 0.27, 0.12, -0.25, 0.05, 0.09, 1.6, 0.005).boxAt(s * 0.27, 0.42, -0.62, 0.05, 0.56, 0.09, 0.005).boxAt(s * 0.27, 0.045, 0.45, 0.07, 0.07, 0.07, 0.01).boxAt(s * 0.27, 0.045, -0.95, 0.07, 0.07, 0.07, 0.01); }); m.boxAt(0, 0.12, 0.5, 0.5, 0.09, 0.05, 0.005).boxAt(0, 0.12, -1.02, 0.5, 0.09, 0.05, 0.005).boxAt(0, 0.69, -0.62, 0.6, 0.05, 0.09, 0.005);
        m.at(move(0, 0, 0.1), function () { seat(m, o, kind ? CARBON : CLOTHS); }); wheel(m, 0.79, -0.42);
        m.at(all(move(0, 0.2, -0.92), turnX(0.5)), function () { m.use(IRON).boxAt(0, 0, 0, 0.46, 0.03, 0.3, 0.005); [-0.13, 0, 0.13].forEach(function (x) { m.use(STEEL).boxAt(x, 0.17, 0.05, 0.055, 0.12, 0.012, 0.005).boxAt(x, 0.08, 0.02, 0.015, 0.18, 0.012, 0.002); }); });
        if (!kind) { m.use(BLACK).boxAt(0, 0.55, -1.12, 0.06, 1.1, 0.06, 0.005).boxAt(0, 0.02, -1.12, 0.7, 0.04, 0.4, 0.01); screen(m, 0, 1.14, -1.06, 0.92, OFF); return; }
        m.use(BLACK).boxAt(0, 0.98, -1.28, 2.2, 0.06, 0.05, 0.005); m.both(function (s) { m.boxAt(s * 0.7, 0.5, -1.28, 0.06, 1, 0.06, 0.005).boxAt(s * 0.7, 0.02, -1.2, 0.08, 0.04, 0.6, 0.01); });
        screen(m, 0, 1.13, -1.2, 0.98, OFF); m.both(function (s) { m.at(all(move(s * 0.93, 1.13, -0.98), turnY(-s * 0.95)), function () { screen(m, 0, 0, 0, 0.98, OFF); }); });
    }
    function motion(m, o) {
        m.use(BLACK).cylAt(0, 0.04, 0, 1.15, 0.08, 'y', 64); m.use(coat(o.base)).at(move(0, 0.082, 0), function () { m.lathe([[1.03, 0], [1.08, 0.002], [1.1, 0]], 64); });
        around(6, function (a, i) { var b = a + (i % 2 ? -0.34 : 0.34), p = [Math.cos(a) * 0.95, 0.12, Math.sin(a) * 0.95], q = [Math.cos(b) * 0.62, 0.72, Math.sin(b) * 0.62], h = p.map(function (v, k) { return mix(v, q[k], 0.55); }); m.use(PROFILE).rod(p, h, 0.05, 20); m.use(STEEL).rod(h, q, 0.026, 16); m.use(IRON).ball(p[0], p[1], p[2], 0.07).ball(q[0], q[1], q[2], 0.05); });
        m.use(PROFILE).cylAt(0, 0.77, 0, 0.72, 0.07, 'y', 48);
        // The monocoque: an open tub with the driver's place.
        m.at(move(0, 0.8, 0.1), function () {
            var P = function (w, y0, y1, z) { return [[-w, y0, z], [w, y0, z], [w, y1, z], [-w, y1, z]]; }, c = coat(o.base, 0.2);
            m.use(c).hull(P(0.36, 0.02, 0.44, -0.5), P(0.17, 0.12, 0.3, -1.35)); m.both(function (s) { m.boxAt(s * 0.35, 0.25, 0.1, 0.05, 0.46, 1.2, 0.02); }); m.boxAt(0, 0.04, 0.1, 0.7, 0.05, 1.2, 0.01); m.use(CARBON).hull(P(0.36, 0.02, 0.9, 0.7), P(0.2, 0.08, 0.5, 1.15)); m.use(coat(o.accent, 0.2)).boxAt(0, 0.445, -0.52, 0.72, 0.02, 0.06, 0.005);
            m.use(CARBON).tube([[-0.34, 0.5, 0.5], [-0.32, 0.72, 0.1], [0, 0.76, -0.35], [0.32, 0.72, 0.1], [0.34, 0.5, 0.5]], 0.028, 14).rod([0, 0.76, -0.35], [0, 0.42, -0.52], 0.02, 12);
            m.at(move(0, -0.26, 0.16), function () { seat(m, o, CLOTHS); }); m.at(move(0, -0.33, 0.05), function () { wheel(m, 0.79, -0.36); });
        });
    }
    // The curved screen in front of the simulator, switched off.
    function panorama(m, r, y, h) { for (var i = 0; i < 48; i++) { var a = -1.3 + i * 2.6 / 48, b = a + 2.6 / 48, P = function (g, w) { return m.put([Math.sin(g) * r, w, -Math.cos(g) * r], [-Math.sin(g), 0, Math.cos(g)]); }; m.use(paint('#101216', 0.1, 0.13)); var q = P(a, y); P(b, y); P(b, y + h); P(a, y + h); m.i.push(q, q + 1, q + 2, q, q + 2, q + 3); } m.use(BLACK).at(mul(move(0, y - 0.03, 0), turnY(PI / 2)), function () { m.at(turnX(-PI / 2), function () { m.arc(r - 0.02, r + 0.06, -1.32, 1.32, 0.06); }); m.at(all(move(0, h + 0.06, 0), turnX(-PI / 2)), function () { m.arc(r - 0.02, r + 0.06, -1.32, 1.32, 0.06); }); }); }
    function treadmill(m) { m.use(BLACK).boxAt(0, 0.11, 0, 0.8, 0.14, 1.75, 0.03); m.use(RUBBER).boxAt(0, 0.184, 0.08, 0.52, 0.012, 1.5, 0.003); m.both(function (s) { m.use(ALLOY).boxAt(s * 0.34, 0.19, 0.08, 0.09, 0.02, 1.5, 0.005); m.use(PROFILE).rod([s * 0.36, 0.15, -0.6], [s * 0.36, 1.25, -0.78], 0.03, 16).tube([[s * 0.36, 1.05, -0.75], [s * 0.36, 1.02, -0.4], [s * 0.36, 0.95, -0.25]], 0.02, 12); }); m.at(all(move(0, 1.32, -0.78), turnX(-0.35)), function () { m.use(BLACK).box(0.8, 0.4, 0.06, 0.03); m.sheet(0, 0.02, 0.031, 0.5, 0.28, TRACK, 1.4); }); }
    function weights(m) { m.use(PROFILE); m.both(function (s) { m.boxAt(s * 0.72, 0.45, 0, 0.06, 0.9, 0.5, 0.01); }); for (var f = 0; f < 3; f++) { m.use(PROFILE).at(all(move(0, 0.2 + f * 0.31, 0.06 - f * 0.08), turnX(0.35)), function () { m.box(1.44, 0.03, 0.24, 0.005); }); for (var i = 0; i < 7; i++) { var r = 0.085 - f * 0.016, x = -0.6 + i * 0.2; m.use(RUBBER).cylAt(x, 0.27 + f * 0.31, 0.14 - f * 0.08, r, 0.07, 'z', 6).cylAt(x, 0.27 + f * 0.31, -0.04 - f * 0.08, r, 0.07, 'z', 6); m.use(STEEL).cylAt(x, 0.27 + f * 0.31, 0.05 - f * 0.08, 0.014, 0.16, 'z', 10); } } }
    function conveyor(m, w) { m.use(ALLOY).boxAt(0, 0.74, 0.33, w, 0.12, 0.04, 0.005).boxAt(0, 0.74, -0.33, w, 0.12, 0.04, 0.005); for (var x = -w / 2 + 0.05; x < w / 2; x += 0.085) m.use(STEEL).cylAt(x, 0.76, 0, 0.03, 0.62, 'z', 14); for (x = -w / 2 + 0.2; x < w / 2; x += 1.1) m.both(function (s) { m.use(PROFILE).boxAt(x, 0.35, s * 0.33, 0.05, 0.7, 0.05, 0.005); }); for (var i = 0; i < w / 0.8 - 1; i++) carton(m, -w / 2 + 0.5 + i * 0.8, 0.79, 0, 0.44, 0.26 + i % 3 * 0.07, 0.42, i % 4 === 2 ? '#23272e' : 0); }
    function ladder(m) { [-1, 1].forEach(function (s) { m.both(function (e) { m.use(ALLOY).rod([e * 0.24, 0, s * 0.42], [e * 0.18, 1.7, 0], 0.02, 10); }); if (s > 0) for (var i = 1; i < 6; i++) m.use(ALLOY).boxAt(0, i * 0.28, 0.42 - i * 0.069, 0.44, 0.02, 0.08, 0.004); }); m.use(coat('#c8322b')).boxAt(0, 1.7, 0, 0.44, 0.04, 0.2, 0.01); }

    // ---------- Rooms ----------

    // The bare room: floor, walls with the team's stripes, ceiling with tubes. Lights: from, to.
    function shell(o, r) {
        var m = new Mesh(), x = r.w / 2, z = r.d / 2, h = r.h, wall = r.wall || WALL, lights = [], i;
        m.use(r.floor || FLOOR).quad([-x, 0, -z], [x, 0, -z], [x, 0, z], [-x, 0, z], [0, 1, 0]); m.use(r.ceiling || CEILING).quad([-x, h, -z], [x, h, -z], [x, h, z], [-x, h, z], [0, -1, 0]);
        m.use(wall).quad([-x, 0, -z], [x, 0, -z], [x, h, -z], [-x, h, -z], [0, 0, 1]).quad([-x, 0, z], [x, 0, z], [x, h, z], [-x, h, z], [0, 0, -1]).quad([-x, 0, -z], [-x, 0, z], [-x, h, z], [-x, h, -z], [1, 0, 0]).quad([x, 0, -z], [x, 0, z], [x, h, z], [x, h, -z], [-1, 0, 0]);
        m.use(BLACK).boxAt(0, 0.06, -z + 0.01, r.w, 0.12, 0.02, 0.003).boxAt(-x + 0.01, 0.06, 0, 0.02, 0.12, r.d, 0.003).boxAt(x - 0.01, 0.06, 0, 0.02, 0.12, r.d, 0.003);
        if (r.stripes) [[r.stripes, 0.3, o.base], [r.stripes + 0.225, 0.07, o.accent], [r.stripes - 0.2, 0.03, '#17191d']].forEach(function (s) { m.use(paint(coat(s[2]).c, 0, 0.5, 0, r.wall === SMOOTH ? PLASTER : BRICK)).quad([-x, s[0] - s[1] / 2, -z + 0.003], [x, s[0] - s[1] / 2, -z + 0.003], [x, s[0] + s[1] / 2, -z + 0.003], [-x, s[0] + s[1] / 2, -z + 0.003], [0, 0, 1]); m.both(function (e) { m.quad([e * (x - 0.003), s[0] - s[1] / 2, -z], [e * (x - 0.003), s[0] - s[1] / 2, z], [e * (x - 0.003), s[0] + s[1] / 2, z], [e * (x - 0.003), s[0] + s[1] / 2, -z], [-e, 0, 0]); }); });
        (r.tubes || []).forEach(function (t) { var y = h - (t[3] || 0.35), l = t[2] / 2; m.use(WHITE).boxAt(t[0], y + 0.045, t[1], t[2] + 0.06, 0.05, 0.16, 0.01); [-0.035, 0.035].forEach(function (d) { m.use(paint('#f3f8ff', 0, 0.4, 9)).cylAt(t[0], y, t[1] + d, 0.014, t[2], 'x', 12); }); m.use(BLACK); m.both(function (s) { m.rod([t[0] + s * l * 0.8, y + 0.06, t[1]], [t[0] + s * l * 0.8, h, t[1]], 0.004, 6); }); lights.push([t[0] - l, y - 0.05, t[1], t[0] + l, y - 0.05, t[1]]); });
        if (r.pipes) { m.use(ALLOY).cylAt(0, h - 0.24, -z + 0.35, 0.16, r.w, 'x', 32); for (i = -x + 0.5; i < x; i += 1.1) m.use(CAST).cylAt(i, h - 0.24, -z + 0.35, 0.175, 0.04, 'x', 32); m.use(coat('#b3261e')).cylAt(0, h - 0.5, -z + 0.12, 0.03, r.w, 'x', 14); m.use(PROFILE); [-1, 1].forEach(function (k) { m.boxAt(k * x / 2, h - 0.1, 0, 0.14, 0.2, r.d, 0.01); }); }
        return { groups: [{ mesh: m, shell: true }], lights: lights, lo: [-x, 0, -z], hi: [x, h, z] };
    }
    function door(m) { m.use(PROFILE).boxAt(0, 1.07, 0.02, 1.06, 2.14, 0.05, 0.006); m.use(paint('#3a3e45', 0.2, 0.4)).boxAt(0, 1.03, 0.05, 0.94, 2.04, 0.04, 0.006); m.use(WINDOW).boxAt(0.2, 1.45, 0.074, 0.22, 0.7, 0.006, 0.003); m.use(STEEL).boxAt(-0.36, 1.02, 0.1, 0.13, 0.02, 0.02, 0.006); m.sheet(0, 2.36, 0.03, 0.4, 0.2, EXIT, 1.6); }
    function shutter(m, w, h) { m.use(paint('#999da2', 0.5, 0.45, 0, SHUTTER)).boxAt(0, h / 2, 0.03, w, h, 0.05, 0.002); m.use(PROFILE); m.both(function (s) { m.boxAt(s * (w / 2 + 0.06), h / 2, 0.06, 0.12, h, 0.12, 0.01); }); for (var i = 0; i < Math.round(w / 0.75); i++) m.sheet(-w / 2 + 0.375 + i * 0.75, h + 0.1, 0.13, 0.75, 0.2, HAZARD); m.use(PROFILE).boxAt(0, h + 0.13, 0.06, w + 0.24, 0.3, 0.12, 0.01); }
    function extinguisher(m) { m.use(coat('#c8140d', 0.25)).cylAt(0, 0.95, 0.09, 0.075, 0.42, 'y', 28).ball(0, 1.16, 0.09, 0.074); m.use(BLACK).cylAt(0, 1.25, 0.09, 0.02, 0.08, 'y', 12).boxAt(0, 1.29, 0.12, 0.03, 0.02, 0.12, 0.005).tube([[0, 1.25, 0.1], [0.09, 1.2, 0.12], [0.1, 0.95, 0.12]], 0.011, 8); }
    // The part on an engine stand or a table, as in the garage.
    function shown(m, part, o, x, y, z, k, yaw) { PARTS[part](o).groups.forEach(function (g, i) { var t = all(move(x, y, z), turnY(yaw || 0), size(k, k, k), part === 'Gearbox' && i ? move(0, i === 1 ? 0.2 : -0.2, 0) : ONE), n = m.n, v = g.mesh.v; for (var j = 0; j < v.length; j += STRIDE) { m.p = { c: [v[j + 6], v[j + 7], v[j + 8]], m: [v[j + 9], v[j + 10], v[j + 11], v[j + 12]] }; m.t = t; m.put([v[j], v[j + 1], v[j + 2]], [v[j + 3], v[j + 4], v[j + 5]]); } m.t = ONE; g.mesh.i.forEach(function (q) { m.i.push(q + n); }); }); }
    function stand(m, x, z) { m.at(move(x, 0, z), function () { m.use(coat('#b3261e', 0.35)); m.both(function (s) { m.boxAt(0, 0.1, s * 0.3, 1.3, 0.07, 0.07, 0.01); [-0.58, 0.58].forEach(function (a) { m.boxAt(a, 0.36, s * 0.24, 0.06, 0.5, 0.06, 0.01); m.use(RUBBER).cylAt(a * 1.05, 0.045, s * 0.3, 0.045, 0.04, 'z', 18); m.use(coat('#b3261e', 0.35)); }); }); m.boxAt(-0.58, 0.6, 0, 0.07, 0.06, 0.55, 0.01).boxAt(0.58, 0.6, 0, 0.07, 0.06, 0.55, 0.01); }); }
    function moving(m) { put(m, -0.6, -0.4, 0.2, pallet); carton(m, -0.8, 0.15, -0.4, 0.55, 0.45, 0.5); carton(m, -0.25, 0.15, -0.45, 0.45, 0.34, 0.45); carton(m, -0.75, 0.6, -0.42, 0.4, 0.28, 0.36); }

    var ROOMS = {
        Workshop: function (o, L) {
            var r = shell(o, { w: 10, d: 9, h: 3.7, stripes: 1.62, pipes: true, tubes: [[-2.4, -2.2, 1.8], [1.4, -2.2, 1.8], [-0.4, 0.4, 1.8], [3.2, 0.4, 1.8], [-1.6, 3, 1.8]] }), b = new Mesh();
            put(b, 2.9, -4.5, 0, shutter, 3.6, 2.7); put(b, 0.1, -4.5, 0, door); put(b, 0.85, -4.5, 0, extinguisher); b.sheet(-1.05, 2.45, -4.49, 0.9, 0.5, MARK); r.groups.push({ mesh: b });
            put(L[0], -3, -3.4, 0.1, moving); put(L[0], 1.6, -2.9, -0.4, ladder);
            var m = L[1]; put(m, -2.9, -4.05, 0, bench, 2.6); m.at(move(-2.9, 1.95, -4.49), function () { pegs(m, 2.4, 0.9); }); put(m, 4.6, -2, -PI / 2, chest, 1.2, coat(o.base, 0.25), 6); stand(m, 0.75, -1.1); shown(m, 'Engine', { level: o.level, spec: 'Standard' }, 0.75, 0.95, -1.1, 0.68, -0.5);
            m = L[2]; put(m, 3.2, -3.4, -0.1, cnc, o, 2.3); m.at(all(move(-4.99, 1.6, -1.8), turnY(PI / 2)), function () { board(m, 1.8, BOARD); }); put(m, -4.55, -1.9, PI / 2, chest, 0.9, coat(o.accent, 0.25), 7);
            m = L[3]; put(m, -2.75, -1.7, 0.45, desk, 1.7, [CAD, RACE], BLACK); put(m, 1.45, -4.05, 0, printer); shown(m, 'Gearbox', { level: o.level }, -2.9, 1.18, -4.05, 0.42, 0.4);
            m = L[4]; put(m, 2.35, -1.3, 0.3, function () { m.at(move(0.5, 0, 0), function () { robot(m, o, 0.55, 1.35); }); }); m.at(move(-2.9, 2.75, -4.45), function () { m.both(function (s) { screen(m, s * 0.66, 0.1, 0.03, 1.2, s < 0 ? HEAT : BARS); }); });
            m = L[5]; put(m, -0.55, -3.15, 0.12, autoclave, o); m.use(coat(o.base)).boxAt(0, 3.1, -3.2, 9.9, 0.2, 0.16, 0.01); m.use(YELLOW).boxAt(0.75, 2.92, -3.2, 0.34, 0.2, 0.3, 0.03); m.use(STEEL).cylAt(0.75, 2.45, -3.2, 0.008, 0.8, 'y', 6); m.use(IRON).tube([[0.75, 2.05, -3.2], [0.8, 1.97, -3.2], [0.75, 1.9, -3.2], [0.69, 1.95, -3.2]], 0.016, 10); put(m, 4.6, -0.6, -PI / 2, chest, 1.2, coat(o.base, 0.25), 6);
            return r;
        },
        Logistics: function (o, L) {
            var r = shell(o, { w: 12, d: 10, h: 4.6, stripes: 3.5, pipes: true, floor: paint('#6f7276', 0, 0.3, 0, EPOXY), tubes: [[-3, -2.6, 2, 0.5], [1, -2.6, 2, 0.5], [4.4, -1.4, 2, 0.5], [-1.4, 0.6, 2, 0.5], [2.4, 1.6, 2, 0.5]] }), b = new Mesh();
            put(b, 2.6, -5, 0, shutter, 3.4, 3); put(b, 5.3, -5, 0, door); b.sheet(0.2, 2.7, -4.99, 0.9, 0.506, MARK); b.use(YELLOW).boxAt(0.4, 0.002, -1, 0.08, 0.003, 7, 0).boxAt(4.6, 0.002, -1, 0.08, 0.003, 7, 0); r.groups.push({ mesh: b });
            put(L[0], -2.6, -3, 0.1, moving); put(L[0], 1.9, -3, -0.4, ladder);
            var m = L[1]; put(m, -3.9, -4.35, 0, rack, 2.7, 3.2, 4, 1); put(m, 1.4, -2.2, 0.15, pallet); carton(m, 1.2, 0.15, -2.25, 0.55, 0.5, 0.6); carton(m, 1.78, 0.15, -2.2, 0.5, 0.36, 0.6); carton(m, 1.3, 0.65, -2.2, 0.45, 0.3, 0.45, '#23272e');
            m = L[2]; put(m, 2.45, -1.35, -0.12, pallet); carton(m, 2.2, 0.15, -1.4, 0.5, 0.42, 0.62); carton(m, 2.74, 0.15, -1.36, 0.5, 0.42, 0.62); carton(m, 2.3, 0.57, -1.4, 0.56, 0.36, 0.5); put(m, 3.5, -0.75, 0.3, pallet); carton(m, 3.5, 0.15, -0.75, 0.95, 0.62, 0.7, '#23272e'); carton(m, 0.55, 0, -0.95, 0.42, 0.34, 0.4); carton(m, 0.62, 0.34, -0.97, 0.32, 0.22, 0.3); put(m, -5.35, -1.7, PI / 2, rack, 2.7, 3.2, 4, 2); put(m, 4.3, -3.9, 0, pallet); carton(m, 4.3, 0.15, -3.9, 1.0, 0.8, 0.75);
            m = L[3]; put(m, -2.5, -1.75, 0.3, desk, 1.7, [WORLD, TABLE], BLACK); m.at(move(-1.55, 2.2, -4.96), function () { screen(m, 0, 0, 0.03, 1.5, WORLD); });
            m = L[4]; put(m, -1.7, -4.2, 0, conveyor, 2.1); put(m, 5.4, -1.4, -PI / 2, rack, 2.7, 3.2, 4, 4);
            m = L[5]; put(m, 3.3, -3.2, 0.2, function () { robot(m, o, 0.5, 1.5); }); put(m, 0.2, -4.4, 0, server, 2); m.use(YELLOW).boxAt(0, 3.75, -1.8, 11.6, 0.3, 0.2, 0.01); m.use(IRON).boxAt(-0.5, 3.45, -1.8, 0.6, 0.3, 0.4, 0.03).cylAt(-0.5, 2.9, -1.8, 0.01, 0.9, 'y', 6);
            return r;
        },
        Marketing: function (o, L) {
            var r = shell(o, { w: 10, d: 9, h: 3.4, wall: SMOOTH, floor: paint('#7b5f42', 0, 0.28, 0, GRAIN), stripes: 0.9, tubes: [[-2.6, -2.2, 2], [1.2, -2.2, 2], [-0.8, 0.6, 2], [3, 0.6, 2]] }), b = new Mesh();
            put(b, -4.1, -4.5, 0, door); b.sheet(-2.85, 2.35, -4.49, 1.2, 0.675, POSTER); r.groups.push({ mesh: b });
            put(L[0], -1.6, -3.2, 0.1, moving); put(L[0], 1.6, -3, -0.4, ladder);
            var m = L[1]; put(m, -1.7, -1.9, 0.3, desk, 1.6, [SOCIAL, BARS]); put(m, -3.1, -4, 0, plant);
            m = L[2]; put(m, 0.75, -2.7, 0.05, desk, 1.6, [TABLE, SOCIAL]); m.at(move(0, 2.2, -4.48), function () { screen(m, 0, 0, 0.03, 2, SOCIAL); }); put(m, 4.3, -0.7, -PI / 2, sofa, coat(o.base, 0.8));
            m = L[3]; put(m, 3.2, -4.25, 0, trophies); put(m, -4.45, -1.9, PI / 2, plant); m.at(all(move(-4.99, 1.75, -1.6), turnY(PI / 2)), function () { board(m, 1.7, BOARD); });
            m = L[4]; put(m, 1.6, -0.55, 2.5, camera); put(m, 2.75, -2.3, -0.5, softbox, 2.1); put(m, 1.95, -4, 0.3, softbox, 2.35); m.use(WHITE).cylAt(0.1, 0.1, -0.8, 0.5, 0.2, 'y', 64); m.use(LED).at(move(0.1, 0.02, -0.8), function () { m.lathe([[0.505, 0], [0.505, 0.012]], 64); }); cup(m, 0.1, 0.2, -0.8, 1.7, GOLD);
            m = L[5]; m.at(move(0, 0, -4.44), function () { [-1, 1].forEach(function (s) { screen(m, s * 1.55, 2.2, 0.03, 1, s < 0 ? TRACK : RACE); }); screen(m, 0, 1.22, 0.03, 1.2, POSTER2); }); put(m, -2.6, -3.6, 0.1, desk, 1.6, [BARS, RACE]); m.use(LED).boxAt(0, 3.32, -4.3, 9.6, 0.02, 0.03, 0);
            return r;
        },
        Training: function (o, L) {
            var r = shell(o, { w: 10, d: 9, h: 3.6, wall: paint('#8b9097', 0, 0.6, 0, PLASTER), stripes: 1.7, tubes: [[-2.8, -1.8, 1.8], [2.8, -1.8, 1.8], [0, 0.8, 1.8], [-2.8, 3, 1.8], [2.8, 3, 1.8]] }), b = new Mesh();
            put(b, -4.2, -4.5, 0, door); b.sheet(-2.72, 2.6, -4.49, 1.1, 0.62, POSTER); r.groups.push({ mesh: b });
            put(L[0], -1.8, -3.2, 0.1, moving); put(L[0], 1.6, -3, -0.4, ladder);
            var m = L[1]; put(m, -2.6, -1.5, -0.35, rig, o, 0);
            m = L[2]; put(m, -4.05, -2.9, 0.35, treadmill); put(m, -2.35, -4.1, 0, weights); m.use(RUBBER).boxAt(-3.4, 0.01, -3.3, 3.1, 0.02, 2.2, 0.005);
            m = L[3]; put(m, -0.1, -1.9, 0.08, rig, o, 1);
            m = L[4]; put(m, 4.25, -0.35, -PI / 2 + 0.55, desk, 1.6, [RACE, TABLE], BLACK); m.at(move(-0.6, 2.6, -4.47), function () { m.both(function (s) { screen(m, s * 0.7, 0, 0.03, 1.3, s < 0 ? TRACK : RACE); }); });
            m = L[5]; put(m, 2.75, -2.3, -0.3, function () { panorama(m, 1.85, 0.9, 1.45); motion(m, o); }); put(m, 0.35, -4.05, 0, server, 2);
            return r;
        }
    };

    function facility(o) {
        var L = [0, 1, 2, 3, 4, 5].map(function () { return new Mesh(); }), r = ROOMS[o.facility](o, L), next = o.level + 1;
        if (!o.level) r.groups.push({ mesh: L[0] });
        for (var k = 1; k <= Math.min(o.level, 5); k++) r.groups.push({ mesh: L[k] });
        if (o.building && next <= 5) { var top = 0; for (k = 1; k < L[next].v.length; k += STRIDE) top = Math.max(top, L[next].v[k]); r.groups.push({ mesh: L[next], grown: mix(0.02, Math.min(top, 2.6), o.progress) }); }
        var far = o.facility === 'Logistics'; r.eye = far ? [0.3, 1.75, 4.7] : [0.2, 1.6, 4.2]; r.aim = far ? [0.1, 1.35, -2.6] : [0, 1.12, -2.4]; r.tan = 0.44; r.focus = 5.6; r.lens = 0.012; r.expose = { Logistics: 1.3, Training: 1.35, Workshop: 1.2 }[o.facility] || 1.05; r.swing = 0.24;
        return r;
    }

    // The part on black under a spotlight. Of the studio only the pool of light on the floor and the beam are drawn; the
    // lamps around it exist only in the picture that metal reflects.
    function showroom(o) {
        var r = shell(o, { w: 9, d: 8, h: 3.5, wall: paint('#33363c', 0, 0.9), ceiling: paint('#1c1d21', 0, 0.9), floor: paint('#5a5d63', 0, 0.9) }), m = r.groups[0].mesh, b = new Mesh(), s = PARTS[o.part](o), k = 0.66 / s.radius, top = 0.62, high = -1e9;
        r.groups[0].around = true;
        s.groups.forEach(function (g) { for (var i = 1; i < g.mesh.v.length; i += STRIDE) high = Math.max(high, g.mesh.v[i]); });
        r.lights.push([-0.35, 3.1, 0.5, 0.35, 3.1, 0.5], [-0.5, 3.1, -0.3, 0.5, 3.1, -0.3], [-0.9, 2.7, -2.2, 0.9, 2.7, -2.2]);
        m.use(paint('#ffffff', 0, 0.4, 5)).boxAt(0, 3.2, -0.4, 1.9, 0.03, 1.4, 0);
        m.both(function (e) { m.use(paint('#f4f7ff', 0, 0.4, 3)).boxAt(e * 2.9, 1.7, 3.9, 1.0, 2.6, 0.03, 0).boxAt(e * 4.45, 1.9, 1.2, 0.03, 2, 1.5, 0).boxAt(e * 3.2, 1.8, -3.95, 0.5, 2.6, 0.03, 0); });
        b.use(paint([0.2, 0.205, 0.22], 0, 1, 0, BACKDROP)).quad([-6, top, -4], [6, top, -4], [6, top, 4], [-6, top, 4], [0, 1, 0]).quad([-9, top - 4, -4], [9, top - 4, -4], [9, 7, -4], [-9, 7, -4], [0, 0, 1]);
        r.groups.push({ mesh: b, floor: true });
        var at = all(move(0, top - s.low * k, -0.6)), fit = size(k, k, k), middle = top + (high - s.low) * k * 0.46;
        s.groups.forEach(function (g, n) { r.groups.push({ mesh: g.mesh, subject: true, hero: true, pose: function (yaw) { return all(at, turnY(yaw), fit, o.part === 'Gearbox' && n ? move(0, n === 1 ? 0.2 : -0.2, 0) : ONE); } }); });
        r.start = s.yaw === undefined ? 0.55 : s.yaw; r.eye = [0, middle + 1.05, 4.4]; r.aim = [0, middle, -0.6]; r.tan = 0.31; r.focus = 5; r.lens = 0; r.expose = 1.3; r.power = 22; r.turns = true;
        r.plain = STUDIO; r.enough = 128;
        return r;
    }

    // Engineers build the part on the bench of the workshop; what is missing is a blueprint.
    function making(o) {
        var L = [0, 1, 2, 3, 4, 5].map(function () { return new Mesh(); }), r = ROOMS.Workshop({ base: o.base, accent: o.accent, level: 0, facility: 'Workshop' }, L), s = PARTS[o.part](o), k = 0.62 / s.radius, b = new Mesh(), top = -1e9, low = s.low;
        var m = new Mesh(); put(m, -2.9, -4.05, 0, bench, 2.6); m.at(move(-2.9, 1.95, -4.49), function () { pegs(m, 2.4, 0.9); }); put(m, 3.2, -3.4, -0.1, cnc, o, 2.3); put(m, 1.45, -4.05, 0, printer); put(m, -2.7, -1.6, 0.5, desk, 1.7, [CAD, RACE], BLACK); r.groups.push({ mesh: m });
        b.use(PROFILE); put(b, 0, 0, 0, function () { frame(b, 1.7, 0.72, 1.1, 0.07, PROFILE); b.use(ALLOY).boxAt(0, 0.745, 0, 1.9, 0.05, 1.25, 0.008); for (var i = -4; i < 5; i++) b.use(HOLE).boxAt(0, 0.7705, i * 0.13, 1.88, 0.002, 0.014, 0); }); put(b, 1.35, 0, 0.3, robot, o, 0.05, 1.35); r.groups.push({ mesh: b });
        s.groups.forEach(function (g) { for (var i = 1; i < g.mesh.v.length; i += STRIDE) top = Math.max(top, g.mesh.v[i]); });
        s.groups.forEach(function (g, n) { r.groups.push({ mesh: g.mesh, subject: true, grown: 0.772 + (mix(low, top, o.progress) - low) * k, pose: function (yaw) { return all(move(-0.05, 0.772 - low * k, 0), turnY(yaw), size(k, k, k), o.part === 'Gearbox' && n ? move(0, n === 1 ? 0.2 : -0.2, 0) : ONE); } }); });
        r.start = s.yaw === undefined ? 0.55 : s.yaw; r.eye = [-0.5, 1.75, 3.5]; r.aim = [0.05, 1.08, 0]; r.tan = 0.34; r.focus = 3.5; r.lens = 0.018; r.expose = 1; r.turns = true;
        return r;
    }

    function build(o) { return o.scene === 'facility' ? facility(o) : o.scene === 'shipping' ? shipping(o) : o.scene === 'building' ? making(o) : showroom(o); }

    // ---------- Shaders ----------

    var VERTEX = `#version 300 es
        layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNormal; layout(location=2) in vec3 aColor; layout(location=3) in vec4 aMat; layout(location=4) in vec2 aUv;
        uniform mat4 uView, uModel, uFlip;
        out vec3 vPos, vObj, vNormal, vColor; out vec4 vMat; out vec2 vUv; invariant gl_Position;
        void main() {
            vec4 p = uModel * vec4(aPos, 1.);
            vPos = p.xyz; vObj = aPos; vNormal = mat3(uModel) * aNormal; vColor = aColor; vMat = aMat; vUv = aUv;
            gl_Position = uView * uFlip * p;
        }`;

    var NOISE = `
        float hash(vec3 p) { p = fract(p * .3183099 + .1); p *= 17.; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
        float noise(vec3 x) { vec3 i = floor(x), f = fract(x); return textureLod(uNoise, (i + f * f * (3. - 2. * f) + .5) / 32., 0.).r; }
        float fbm(vec3 p) { return noise(p) * .53 + noise(p * 2.03 + 7.) * .27 + noise(p * 4.1 + 3.) * .13 + noise(p * 8.3) * .07; }`;

    // One light sample per picture: a point on one of the lamps, and one direction for the light that comes back from
    // the room. Many pictures together give soft light.
    // Written twice, because a graphics driver needs seconds for all of it: the parts alone (ROOMS 0) are ready much sooner.
    function fragment(rooms) { return `#version 300 es
        #define ROOMS ${rooms}
        precision highp float; precision highp sampler2DShadow; precision highp sampler3D;
        in vec3 vPos, vObj, vNormal, vColor; in vec4 vMat; in vec2 vUv;
        uniform mat4 uLampAt, uSkyAt;
        uniform vec3 uEye, uLamp, uSky, uLo, uHi, uMid, uWear, uBack; uniform vec2 uSize;
        uniform float uPower, uGrown, uRim, uSeed, uRoute; uniform int uMode, uCount; uniform vec4 uLamps[12];
        uniform sampler2DShadow uLampMap, uSkyMap; uniform samplerCube uRoom; uniform sampler2D uSheet, uMirror; uniform sampler3D uNoise;
        out vec4 color;
        ${NOISE}
        // Where a ray from p leaves the room, as seen from the middle of the picture of the room.
        vec3 inside(vec3 p, vec3 d) { vec3 k = max((uHi - p) / d, (uLo - p) / d); return p + d * min(k.x, min(k.y, k.z)) - uMid; }
        float seen(sampler2DShadow map, mat4 at, vec3 p) { vec4 q = at * vec4(p, 1.); vec3 s = q.xyz / q.w * .5 + .5; if (q.w <= 0. || any(lessThan(s, vec3(0.))) || any(greaterThan(s, vec3(1.)))) return 1.; return textureLod(map, s, 0.); }
        vec3 bump(vec3 n, vec3 p, float h) { vec3 a = dFdx(p), b = dFdy(p), r1 = cross(b, n), r2 = cross(n, a); float d = dot(a, r1); vec3 g = sign(d) * (dFdx(h) * r1 + dFdy(h) * r2); return normalize(abs(d) * n - g); }
        void main() {
            vec2 ux = dFdx(vUv), uy = dFdy(vUv);
            #if ROOMS
            if (uMode == 2 && vPos.y < .004) discard;
            #endif
            vec3 toEye = uEye - vPos, v = normalize(toEye), n = normalize(vNormal), base = vColor;
            float away = length(toEye);
            if (dot(n, v) < 0.) n = -n;
            float metal = vMat.x, rough = vMat.y, glow = vMat.z; int kind = int(vMat.w + .5);
            #if ROOMS
            if (vPos.y > uGrown) {
                // Not built yet: a blueprint one can look through.
                if (fract(hash(vec3(gl_FragCoord.xy, 1.)) + uSeed * .618034) > .3) discard;
                vec3 g = abs(fract(vObj * 8.) - .5); float line = smoothstep(.45, .5, max(g.x, max(g.y, g.z)));
                color = vec4(vec3(.1, .45, 1.) * (.35 + 1.6 * pow(1. - abs(dot(n, v)), 2.) + .7 * line) + vec3(.6, 1.6, 2.4) * smoothstep(.02, 0., vPos.y - uGrown), 1.); return;
            }
            if (kind == 15) {
                // The way of a part: light as far as it has come, dashes for the rest.
                if (vUv.x > uRoute) { if (fract(vUv.x * 36.) > .5) discard; base = vec3(.42, .47, .56); } else { color = vec4(base * 5. + .25 * smoothstep(uRoute - .12, uRoute, vUv.x), 1.); return; }
            }
            #endif
            if (kind == 10) { color = vec4(pow(textureGrad(uSheet, vUv, ux, uy).rgb, vec3(2.2)) * glow + .004, 1.); return; }
            if (glow > .3) { color = vec4(base * glow, 1.); return; }
            #if !ROOMS
            if (kind == 17) {
                // Black studio: a pool of light on the floor under the part with its shadow, and the beam of the spotlight behind it.
                if (abs(n.y) > .5) {
                    vec3 p = vPos + vec3(0., .004, 0.);
                    float pool = 1. - smoothstep(.25, 1.75, length(vPos.xz - vec2(0., -.6)));
                    float dim = .55 * (1. - seen(uLampMap, uLampAt, p)) + 2.6 * max(uSky.y, 0.) * (1. - seen(uSkyMap, uSkyAt, p));
                    color = vec4(uBack + base * pool * pool * (1. - .8 * dim), 1.);
                } else {
                    float w = .1 + max(4.3 - vPos.y, 0.) * .36, beam = 1. - smoothstep(0., 1., abs(vPos.x) / w);
                    color = vec4(uBack + vec3(.045, .05, .06) * beam * beam * smoothstep(-.6, 3.6, vPos.y), 1.);
                }
                return;
            }
            #endif

            vec3 face = abs(normalize(vNormal)); vec2 q = face.y > .7 ? vObj.xz : face.x > .7 ? vObj.zy : vObj.xy;
            float fine = clamp(1.5 - away * .4, 0., 1.), h = 0.;
            if (kind == 1) { h = (noise(vObj * 300.) * .00016 + noise(vObj * 120.) * .0003) * fine; rough = clamp(rough + (fbm(vObj * 14.) - .5) * .25, .08, 1.); base *= .86 + .28 * fbm(vObj * 9.); }
            else if (kind == 2) { float s = noise(vec3(vObj.x * 14., vObj.y * 700., vObj.z * 700.)); rough += (s - .5) * .16; base *= .93 + .1 * s; }
            else if (kind == 3) { vec2 w = q * 150.; float t = mod(floor(w.x) + floor(w.y), 4.) < 2. ? 1. : 0.; h = t * .00012 * fine; base *= mix(1., .55 + t * .9, fine); rough += t * .1; }
            #if ROOMS
            else if (kind == 4) {
                vec2 w = q / vec2(.4, .2); w.x += mod(floor(w.y), 2.) * .5; vec2 e = min(fract(w), 1. - fract(w)) * vec2(.4, .2); float edge = min(e.x, e.y);
                h = smoothstep(0., .009, edge) * .0045 + fbm(vObj * 60.) * .0022; base *= (.8 + .2 * smoothstep(.002, .009, edge)) * (.94 + .08 * hash(vec3(floor(w), 3.))) * (.9 + .16 * fbm(vObj * 1.7));
                base *= .82 + .18 * smoothstep(0., .5, vPos.y + fbm(vObj * 5.) * .2);
            }
            else if (kind == 5) { float a = fbm(vec3(q * 1.1, 1.)), s = noise(vec3(q * 260., 2.)); base *= .8 + .4 * a + step(.86, s) * .22; rough = clamp(rough + (fbm(vec3(q * 3.3, 4.)) - .45) * .22, .04, 1.); h = noise(vec3(q * 9., 6.)) * .0004; }
            else if (kind == 6) { vec2 w = face.y > .7 ? q.yx : q; float plank = floor(w.y / .14); vec3 g = vec3(w.x * 2.2 + plank * 7.3, w.y * 34., plank); float s = fbm(g * vec3(1., 1., 3.)), ring = .5 + .5 * sin((s * 9. + w.y * 60.)); base *= (.72 + .3 * s + .13 * ring) * (.86 + .28 * hash(vec3(plank, floor(w.x / 1.3 + plank * .37), 1.))); if (away > 0. && abs(fract(w.y / .14) - .5) > .492) base *= .5; rough += (s - .5) * .2; }
            else if (kind == 8) { h = fbm(vObj * 24.) * .0009 * clamp(1.4 - away * .18, .15, 1.); base *= .93 + .12 * fbm(vObj * 2.1); }
            #endif
            else if (kind == 9) { h = (sin(q.x * 1500.) + sin(q.y * 1500.)) * .00008 * fine; base *= .8 + .4 * noise(vObj * 300.); }
            else if (kind == 11) base = pow(textureGrad(uSheet, vUv, ux, uy).rgb, vec3(2.2)) * .85;
            #if ROOMS
            else if (kind == 12) { float s = vObj.y / .1; h = abs(fract(s) - .5) * .03; base *= .75 + .35 * smoothstep(0., .12, abs(fract(s) - .5)) ; base *= .9 + .15 * fbm(vObj * 3.); }
            else if (kind == 14) { vec2 e = abs(fract(q / .6) - .5) * .6; float l = smoothstep(.29, .286, max(e.x, e.y)); base *= mix(.45, .95 + .1 * noise(vObj * 90.), l); }
            else if (kind == 16) { vec2 e = abs(fract(q / .54 + .5) - .5) * .54; float l = smoothstep(.0045, .002, min(e.x, e.y)); base = base * (.85 + .3 * fbm(vec3(q * .8, 3.))) + l * vec3(.05, .075, .11); rough = clamp(rough + (fbm(vec3(q * 3., 2.)) - .5) * .06, .05, 1.); }
            #endif
            else if (rough > .15) base *= .95 + .1 * fbm(vObj * 5.);
            if (h != 0.) n = bump(n, vPos, h);
            rough = clamp(rough, .04, 1.);

            vec3 light;
            if (uMode == 1) {
                // The picture of the room itself is taken in one go, without shadows.
                light = vec3(.32, .33, .35);
                for (int i = 0; i < uCount; i++) { vec3 l = uLamps[i].xyz - vPos; float d = dot(l, l) + .2; l = normalize(l); light += vec3(1., .985, .95) * uLamps[i].w * max(dot(n, l), 0.) * clamp(l.y + .15, 0., 1.) / d; }
                color = vec4(min(mix(base, base * .7, metal) * light, vec3(6.)), 1.); return;
            }
            vec3 l = uLamp - vPos; float d = dot(l, l); l /= sqrt(d);
            vec3 off = vPos + n * (.004 + .0012 * away);
            float nl = max(dot(n, l), 0.), down = clamp(l.y + .12, 0., 1.);
            float direct = nl > 0. ? uPower * nl * down / (d + .12) * seen(uLampMap, uLampAt, off) : 0.;
            float ns = max(dot(n, uSky), 0.), open = 0.; vec3 s1 = normalize(cross(uSky, vec3(.31, .7, .64))) * .03, s2 = cross(uSky, s1); vec3 from = off + uSky * .01;
            open = .25 * (seen(uSkyMap, uSkyAt, from + s1) + seen(uSkyMap, uSkyAt, from - s1) + seen(uSkyMap, uSkyAt, from + s2) + seen(uSkyMap, uSkyAt, from - s2));
            vec3 back = min(textureLod(uRoom, inside(vPos, uSky), 4.).rgb, vec3(1.4)) * ns * 4. * open;
            light = vec3(1., .985, .95) * direct + back;
            vec3 c = base * (1. - metal) * light;

            // The mirror image: the room, or for the floor a second picture from below.
            vec3 f0 = mix(vec3(.04), base, metal); float nv = clamp(dot(n, v), 0., 1.);
            vec3 f = f0 + (max(vec3(1. - rough), f0) - f0) * pow(1. - nv, 5.);
            vec3 r = reflect(-v, n), image = textureLod(uRoom, inside(vPos, r), sqrt(rough) * 6.2).rgb;
            #if ROOMS
            if ((kind == 5 || kind == 16) && uMode == 0 && face.y > .9) { vec4 m = textureLod(uMirror, (gl_FragCoord.xy + (n.xz * 90.)) / uSize, 0.); image = mix(image, m.rgb, m.a * smoothstep(.75, .3, rough)); }
            else
            #endif
            image *= mix(.35, 1., ns > 0. ? open : .85);
            c += min(image, vec3(9.)) * f;
            // The lamp of this sample in shiny things.
            vec3 hv = normalize(v + l); float a = rough * rough + .012, nh = max(dot(n, hv), 0.), k = nh * nh * (a * a - 1.) + 1.;
            c += f * direct * min(a * a / (3.1416 * k * k), 9.) * .35;
            c = mix(c, uWear * .9, uRim * (pow(1. - nv, 2.2) * .75 + .1));
            color = vec4(min(c, vec3(12.)), 1.);
        }`; }

    var SHADOW = `#version 300 es
        precision highp float; in vec3 vPos; uniform float uGrown; out vec4 color;
        void main() { if (vPos.y > uGrown) discard; color = vec4(1.); }`;

    var FULL = `#version 300 es
        out vec2 vAt; void main() { vAt = vec2(gl_VertexID << 1 & 2, gl_VertexID & 2); gl_Position = vec4(vAt * 2. - 1., 1., 1.); }`;

    var BLEND = `#version 300 es
        precision highp float; in vec2 vAt; uniform sampler2D uOld, uNew; uniform float uPart; out vec4 color;
        void main() { vec4 a = texture(uOld, vAt), b = texture(uNew, vAt); color = uPart >= 1. ? b : mix(a, b, uPart); }`;

    var GLOW = `#version 300 es
        precision highp float; in vec2 vAt; uniform sampler2D uNew; out vec4 color;
        void main() { vec3 c = textureLod(uNew, vAt, 0.).rgb; color = vec4(min(c * smoothstep(1., 3., max(c.r, max(c.g, c.b))), vec3(6.)), 1.); }`;

    var SHOW = `#version 300 es
        precision highp float; in vec2 vAt; uniform sampler2D uNew, uBloom; uniform float uExpose; uniform vec2 uSize; out vec4 color;
        vec3 soft(float l) { vec2 e = exp2(l) / vec2(textureSize(uBloom, 0)) * .5; return (textureLod(uBloom, vAt + e, l).rgb + textureLod(uBloom, vAt - e, l).rgb + textureLod(uBloom, vAt + vec2(e.x, -e.y), l).rgb + textureLod(uBloom, vAt + vec2(-e.x, e.y), l).rgb) * .25; }
        void main() {
            vec3 c = texture(uNew, vAt).rgb + (soft(1.) * .3 + soft(2.) * .25 + soft(3.) * .2 + soft(4.) * .16 + soft(5.) * .12) * .32;
            vec2 e = vAt - .5; c *= uExpose * (1. - dot(e, e) * .85);
            c = c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14);
            c = mix(vec3(dot(c, vec3(.3, .59, .11))), c, 1.08);
            float g = fract(sin(dot(gl_FragCoord.xy, vec2(12.9898, 78.233))) * 43758.5453) - .5;
            color = vec4(pow(clamp(c, 0., 1.), vec3(1. / 2.2)) + g * .012, 1.);
        }`;

    var KEYSET = ['uView', 'uModel', 'uFlip', 'uLampAt', 'uSkyAt', 'uEye', 'uLamp', 'uSky', 'uLo', 'uHi', 'uMid', 'uWear', 'uSize', 'uPower', 'uGrown', 'uRim', 'uSeed', 'uRoute', 'uMode', 'uCount', 'uLamps', 'uLampMap', 'uSkyMap', 'uRoom', 'uSheet', 'uMirror', 'uNoise', 'uBack'];
    // Compiles without waiting: asking for the result too early would stop the whole page until the driver is done.
    function program(gl, vertex, fragment, names) {
        var u = { program: gl.createProgram() }, soon = gl.getExtension('KHR_parallel_shader_compile'), used = u.program;
        [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]].forEach(function (s) { var shader = gl.createShader(s[0]); gl.shaderSource(shader, s[1]); gl.compileShader(shader); gl.attachShader(used, shader); });
        gl.linkProgram(used);
        u.ready = function () {
            if (u.done) return true;
            if (soon && !gl.getProgramParameter(used, soon.COMPLETION_STATUS_KHR)) return false;
            if (!gl.getProgramParameter(used, gl.LINK_STATUS)) throw new Error((gl.getProgramInfoLog(used) || '') + gl.getAttachedShaders(used).map(function (s) { return gl.getShaderInfoLog(s) || ''; }).join(' '));
            names.forEach(function (n) { u[n] = gl.getUniformLocation(used, n); });
            return u.done = true;
        };
        return u;
    }

    function upload(gl, mesh) {
        var array = gl.createVertexArray(), vertices = gl.createBuffer(), indices = gl.createBuffer(), at = 0;
        gl.bindVertexArray(array);
        gl.bindBuffer(gl.ARRAY_BUFFER, vertices); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(mesh.v), gl.STATIC_DRAW);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint32Array(mesh.i), gl.STATIC_DRAW);
        [3, 3, 3, 4, 2].forEach(function (n, i) { gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, n, gl.FLOAT, false, STRIDE * 4, at * 4); at += n; });
        gl.bindVertexArray(null);
        return { array: array, count: mesh.i.length, free: function () { gl.deleteVertexArray(array); gl.deleteBuffer(vertices); gl.deleteBuffer(indices); } };
    }

    function look(eye, target, over) {
        var z = unit(minus(eye, target)), x = unit(cross(over || (Math.abs(z[1]) > 0.99 ? [0, 0, 1] : [0, 1, 0]), z)), y = cross(z, x);
        return [x[0], y[0], z[0], 0, x[1], y[1], z[1], 0, x[2], y[2], z[2], 0, -dot(x, eye), -dot(y, eye), -dot(z, eye), 1];
    }
    // sx and sy move the picture without turning the camera.
    function lens(tan, aspect, near, far, sx, sy) { return [1 / tan / aspect, 0, 0, 0, 0, 1 / tan, 0, 0, -(sx || 0), -(sy || 0), (far + near) / (near - far), -1, 0, 0, 2 * far * near / (near - far), 0]; }
    function flatLens(r, far) { return [1 / r, 0, 0, 0, 0, 1 / r, 0, 0, 0, 0, -2 / far, 0, 0, 0, -1, 1]; }
    // Numbers between 0 and 1 that fill the space evenly.
    function halton(i, b) { var f = 1, r = 0; while (i > 0) { f /= b; r += f * (i % b); i = Math.floor(i / b); } return r; }

    // ---------- Component ----------

    // options: scene (part, shipping, building, facility), part, spec, facility, level, wear, wearColor, progress,
    // building, base, accent, team. Each [data-garage-panel] over the picture moves its middle to the free side.
    // There is one canvas for all visits, so only the first one pays for starting up the graphics card.
    var engine = null;
    function open() {
        if (engine) return engine;
        var canvas = document.createElement('canvas'), state = { canvas: canvas };
        try { if (!start(canvas, state)) return null; } catch (e) { console.warn('Garage model: ' + e); return null; }
        canvas.addEventListener('webglcontextlost', function () { var host = state.host, options = state.options; state.stop(); if (engine === state) engine = null; canvas.remove(); if (host && !state.again) { attach(host, options); if (engine) engine.again = true; } else if (host) host.dataset.model = 'off'; });
        return engine = state;
    }
    // Called when a career opens: gets everything ready while the player looks at something else.
    // One step at a time, so that the page never waits long. look: base, accent, team.
    function prepare(look) {
        var steps = [open, land, function () { if (engine && look) engine.draw(look); }], idle = window.requestIdleCallback || setTimeout;
        (function next() { var step = steps.shift(); if (step) idle(function () { step(); next(); }, { timeout: 1500 }); })();
    }

    function attach(host, options) {
        if (!host) return;
        var state = open();
        if (!state) { host.dataset.model = 'off'; return; }
        state.host = host; state.options = options; host.prepend(state.canvas); fitPage(); state.dress();
    }

    // Tells the page how much of the window lies above and below the garage, so that it fits without scrolling.
    function fitPage() {
        var area = engine && engine.host && engine.host.closest('[data-garage]');
        if (!area) return;
        var around = area.getBoundingClientRect().top;
        for (var e = area.parentElement; e; e = e.parentElement) { var s = getComputedStyle(e); around += e.scrollTop + (parseFloat(s.paddingBottom) || 0) + (parseFloat(s.marginBottom) || 0); }
        area.style.setProperty('--gx-around', Math.ceil(around) + 'px');
    }
    window.addEventListener('resize', fitPage);

    var FAR = 1e6, LAMPMAP = 1024, SKYMAP = 1024, ROOMSIZE = 256, ENOUGH = 160;

    function start(canvas, state) {
        var gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, powerPreference: 'high-performance' });
        if (!gl || !gl.getExtension('EXT_color_buffer_float')) return false;
        gl.getExtension('OES_texture_float_linear');

        var looks = { part: program(gl, VERTEX, fragment(0), KEYSET) }, main = looks.part, dark = program(gl, VERTEX, SHADOW, ['uView', 'uModel', 'uFlip', 'uGrown']);
        var blend = program(gl, FULL, BLEND, ['uOld', 'uNew', 'uPart']), glow = program(gl, FULL, GLOW, ['uNew']), show = program(gl, FULL, SHOW, ['uNew', 'uBloom', 'uExpose', 'uSize']);
        var empty = gl.createVertexArray();
        // The rooms are asked for once the parts are done and shown, so that those do not have to wait for the driver.
        function ready() {
            if (!looks.part.ready() || !dark.ready() || !blend.ready() || !glow.ready() || !show.ready()) return false;
            var part = state.options && state.options.scene === 'part';
            if (!looks.room && (!part || n > 60)) looks.room = program(gl, VERTEX, fragment(1), KEYSET);
            main = part ? looks.part : looks.room;
            return main.ready();
        }

        function texture(format, w, h, levels, filter, target) {
            var t = gl.createTexture(), kind = target || gl.TEXTURE_2D; gl.activeTexture(gl.TEXTURE7); gl.bindTexture(kind, t); gl.texStorage2D(kind, levels || 1, format, w, h);
            gl.texParameteri(kind, gl.TEXTURE_MIN_FILTER, levels > 1 ? gl.LINEAR_MIPMAP_LINEAR : filter || gl.LINEAR); gl.texParameteri(kind, gl.TEXTURE_MAG_FILTER, filter || gl.LINEAR); gl.texParameteri(kind, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(kind, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
            return t;
        }
        function target(color, depth) {
            var f = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f);
            if (color) gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, color, 0); else { gl.drawBuffers([gl.NONE]); gl.readBuffer(gl.NONE); }
            if (depth) { if (color) gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, depth); else gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, depth, 0); }
            return f;
        }
        function depths(w, h) { var b = gl.createRenderbuffer(); gl.bindRenderbuffer(gl.RENDERBUFFER, b); gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, w, h); return b; }
        function shadow(n) { var t = texture(gl.DEPTH_COMPONENT24, n, n, 1); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE); return { t: t, f: target(null, t), n: n }; }

        var lampMap = shadow(LAMPMAP), skyMap = shadow(SKYMAP), room = texture(gl.RGBA16F, ROOMSIZE, ROOMSIZE, 9, 0, gl.TEXTURE_CUBE_MAP), roomDepth = depths(ROOMSIZE, ROOMSIZE), roomFrame = gl.createFramebuffer(), drawings = null, drawn = '', grain = noise();
        var still = matchMedia('(prefers-reduced-motion: reduce)').matches, view = null;
        var scene = null, key = '', yaw = 0, pitch = 0, speed = 0, grabbed = null, visible = true, frame = 0, last = 0, n = 0, pace = 3, late = 0;

        // Even random numbers in a cube, for the shader's patterns.
        function noise() {
            var t = gl.createTexture(), n = 32, a = new Float32Array(n * n * n), seed = 11; for (var i = 0; i < a.length; i++) { seed = (seed * 16807) % 2147483647; a[i] = seed / 2147483647; }
            gl.activeTexture(gl.TEXTURE8); gl.bindTexture(gl.TEXTURE_3D, t); gl.texImage3D(gl.TEXTURE_3D, 0, gl.R16F, n, n, n, 0, gl.RED, gl.FLOAT, a);
            gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
            return t;
        }
        function bind(unitNo, t, kind) { gl.activeTexture(gl.TEXTURE0 + unitNo); gl.bindTexture(kind || gl.TEXTURE_2D, t); }
        function release() {
            if (view) { view.textures.forEach(function (t) { gl.deleteTexture(t); }); view.frames.forEach(function (f) { gl.deleteFramebuffer(f); }); view.depths.forEach(function (d) { gl.deleteRenderbuffer(d); }); }
            view = null;
        }
        function resize(w, h) {
            release();
            canvas.width = w; canvas.height = h;
            var a = texture(gl.RGBA32F, w, h, 1, gl.NEAREST), b = texture(gl.RGBA32F, w, h, 1, gl.NEAREST), now = texture(gl.RGBA16F, w, h, 1, gl.NEAREST), mw = w >> 1, mh = h >> 1, mirror = texture(gl.RGBA16F, mw, mh), bw = w >> 2, bh = h >> 2, bloom = texture(gl.RGBA16F, bw, bh, 6), back = texture(gl.RGBA16F, w >> 1, h >> 1), d1 = depths(w, h), d2 = depths(mw, mh);
            view = { w: w, h: h, mw: mw, mh: mh, sum: [a, b], now: now, mirror: mirror, bloom: bloom, back: back, textures: [a, b, now, mirror, bloom, back], depths: [d1, d2] };
            view.frames = [target(a), target(b), target(now, d1), target(mirror, d2), target(bloom), target(back)]; n = 0;
        }
        function full(p, f, w, h) { gl.bindFramebuffer(gl.FRAMEBUFFER, f); gl.viewport(0, 0, w, h); gl.disable(gl.DEPTH_TEST); gl.useProgram(p.program); gl.bindVertexArray(empty); }
        function triangle() { gl.drawArrays(gl.TRIANGLES, 0, 3); }
        function groups(u, poses, skip) {
            scene.groups.forEach(function (g, i) { if (skip && skip(g)) return; gl.uniformMatrix4fv(u.uModel, false, poses[i]); gl.uniform1f(u.uGrown, g.grown === undefined ? FAR : g.grown); if (u.uRim) gl.uniform1f(u.uRim, g.hero ? state.rim : 0); gl.bindVertexArray(g.drawn.array); gl.drawElements(gl.TRIANGLES, g.drawn.count, gl.UNSIGNED_INT, 0); });
        }

        // What the room looks like from its middle, blurred more and more: for mirrors and for light that comes back.
        function picture(poses) {
            var mid = [0, 1.35, -0.6], ahead = [[1, 0, 0], [-1, 0, 0], [0, 1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1]], up = [[0, -1, 0], [0, -1, 0], [0, 0, 1], [0, 0, -1], [0, -1, 0], [0, -1, 0]];
            scene.mid = mid;
            // A picture cannot be drawn while the shader still has it at hand.
            bind(2, null, gl.TEXTURE_CUBE_MAP);
            for (var i = 0; i < 6; i++) {
                gl.bindFramebuffer(gl.FRAMEBUFFER, roomFrame); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_CUBE_MAP_POSITIVE_X + i, room, 0); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, roomDepth);
                gl.viewport(0, 0, ROOMSIZE, ROOMSIZE); gl.enable(gl.DEPTH_TEST); gl.clearColor(0.05, 0.05, 0.055, 1); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT); gl.useProgram(main.program);
                samplers(); gl.uniform1i(main.uMode, 1); gl.uniform1f(main.uSeed, 0); gl.uniform3fv(main.uEye, mid);
                gl.uniformMatrix4fv(main.uView, false, mul(lens(1, 1, 0.05, 40), look(mid, plus(mid, ahead[i], 1), up[i]))); gl.uniformMatrix4fv(main.uFlip, false, ONE);
                var lamps = []; scene.lights.slice(0, 12).forEach(function (l) { lamps.push((l[0] + l[3]) / 2, l[1], (l[2] + l[5]) / 2, power() / Math.min(scene.lights.length, 12)); });
                gl.uniform1i(main.uCount, lamps.length / 4); gl.uniform4fv(main.uLamps, lamps);
                groups(main, poses, function (g) { return g.subject || g.floor; });
            }
            bind(7, room, gl.TEXTURE_CUBE_MAP); gl.generateMipmap(gl.TEXTURE_CUBE_MAP);
        }
        function power() { return scene.power || 15; }
        function samplers() {
            gl.uniform1i(main.uLampMap, 0); gl.uniform1i(main.uSkyMap, 1); gl.uniform1i(main.uRoom, 2); gl.uniform1i(main.uSheet, 3); gl.uniform1i(main.uMirror, 4);
            gl.uniform1i(main.uNoise, 8); gl.uniform3fv(main.uBack, scene.plain || [0, 0, 0]); bind(8, grain, gl.TEXTURE_3D); bind(0, lampMap.t); bind(1, skyMap.t); bind(3, drawings);
        }

        // The model is made in the next picture, so that the page can answer the click first.
        state.dress = function () { state.undressed = true; n = 0; wake(); };
        // The sheet of drawings for screens, posters and signs, in the colours of the team.
        state.draw = function (o) {
            var ink = [o.base, o.accent, o.team].join(), sharp = gl.getExtension('EXT_texture_filter_anisotropic');
            if (ink === drawn) return;
            drawn = ink; if (drawings) gl.deleteTexture(drawings);
            drawings = texture(gl.RGBA8, 2048, 2048, 12); gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, sheet(o)); gl.generateMipmap(gl.TEXTURE_2D);
            if (sharp) gl.texParameterf(gl.TEXTURE_2D, sharp.TEXTURE_MAX_ANISOTROPY_EXT, 8);
        };
        state.make = function () {
            var o = state.options, now = [o.scene, o.part, o.spec, o.facility, o.level, o.building, o.scene === 'shipping' ? '' : o.progress, o.base, o.accent, o.team].join(), name = [o.scene, o.part, o.facility].join(), same = scene && scene.name === name;
            state.rim = o.scene !== 'part' || (o.wear || 0) < 40 ? 0 : mix(0.25, 1, clamp((o.wear - 40) / 60, 0, 1)); n = 0;
            if (now === key) return;
            key = now;
            // Of the parts only the electronics have a screen.
            if (o.scene !== 'part' || o.part === 'Electronics') state.draw(o);
            var next = build(o);
            next.name = name; next.groups = next.groups.filter(function (g) { return g.mesh.n; });
            next.groups.forEach(function (g) { g.drawn = upload(gl, g.mesh); g.mesh = null; });
            if (scene) scene.groups.forEach(function (g) { g.drawn.free(); });
            scene = next; scene.fresh = true;
            // The same thing one day later keeps the angle it is seen from.
            if (!same) { state.route = 0; yaw = scene.start || 0; pitch = 0; speed = 0; }
        };

        // One sample: shadows of one point of a lamp and of one direction, the mirror image, the picture.
        function sample(k, eye, aim, aspect, poses, fresh) {
            var o = state.options, u1 = halton(k + 1, 2), u2 = halton(k + 1, 3), u3 = halton(k + 1, 5), u4 = halton(k + 1, 7), sunAt, lamp;
            var l = scene.lights[k % scene.lights.length], w = ((Math.floor(k / scene.lights.length) * 0.618034) + u1 * 0.13) % 1; lamp = [mix(l[0], l[3], w), l[1], mix(l[2], l[5], w) + (u2 - 0.5) * 0.1]; sunAt = mul(lens(2.7, 1, 0.12, 14), look(lamp, plus(lamp, [0, -1, 0], 1), [0, 0, 1]));
            var up = u3 * 2 - 1, ring = Math.sqrt(1 - up * up), dir = [Math.cos(u4 * TAU) * ring, up, Math.sin(u4 * TAU) * ring], mid = [0, 1.2, -1], reach = scene.route ? 7.5 : scene.turns ? 4.6 : 6.2, skyAt = mul(flatLens(reach, 30), look(plus(mid, dir, 15), mid));
            gl.enable(gl.DEPTH_TEST);
            gl.useProgram(dark.program); gl.uniformMatrix4fv(dark.uFlip, false, ONE);
            [[lampMap, sunAt], [skyMap, skyAt]].forEach(function (s) { gl.bindFramebuffer(gl.FRAMEBUFFER, s[0].f); gl.viewport(0, 0, s[0].n, s[0].n); gl.clear(gl.DEPTH_BUFFER_BIT); gl.uniformMatrix4fv(dark.uView, false, s[1]); groups(dark, poses, function (g) { return g.shell || g.floor || g.tiles; }); });

            var q = halton(k + 1, 11) * TAU, rad = Math.sqrt(halton(k + 1, 13)) * scene.lens, back = unit(minus(eye, aim)), side = unit(cross([0, 1, 0], back)), over = cross(back, side);
            var shift = state.shift + (halton(k + 1, 2) - 0.5) * 2 / view.w, lift = (halton(k + 1, 3) - 0.5) * 2 / view.h, dx = Math.cos(q) * rad, dy = Math.sin(q) * rad, tan = scene.tan * Math.max(1, scene.plain ? 1.3 / aspect / state.free : 1.45 / aspect / (0.5 + state.free * 0.5));
            // The camera moves on the glass of its lens; what is in focus stays where it is.
            var at = plus(plus(eye, side, dx), over, dy), base = look(eye, aim); base[12] -= dx; base[13] -= dy;
            var lensAt = lens(tan, aspect, 0.1, 30, shift + dx / scene.focus / tan / aspect, lift + dy / scene.focus / tan), all4 = mul(lensAt, base);
            gl.useProgram(main.program); samplers(); bind(2, room, gl.TEXTURE_CUBE_MAP); bind(4, null);
            gl.uniformMatrix4fv(main.uView, false, all4); gl.uniformMatrix4fv(main.uLampAt, false, sunAt); gl.uniformMatrix4fv(main.uSkyAt, false, skyAt);
            gl.uniform3fv(main.uLamp, lamp); gl.uniform3fv(main.uSky, dir); gl.uniform3fv(main.uLo, scene.lo); gl.uniform3fv(main.uHi, scene.hi); gl.uniform3fv(main.uMid, scene.mid); gl.uniform2f(main.uSize, view.w, view.h);
            gl.uniform1f(main.uPower, power()); gl.uniform1f(main.uSeed, k); gl.uniform1f(main.uRoute, state.route); gl.uniform3fv(main.uWear, hex(o.wearColor || '#000000'));
            if (!scene.plain) {
                // The floor is never perfectly flat, so its mirror image softens with the distance.
                var tilt = unit([(halton(k + 1, 17) - 0.5) * 0.03, 1, (halton(k + 1, 19) - 0.5) * 0.03]), a = tilt[0], b = tilt[1], c = tilt[2];
                gl.uniformMatrix4fv(main.uFlip, false, [1 - 2 * a * a, -2 * a * b, -2 * a * c, 0, -2 * a * b, 1 - 2 * b * b, -2 * b * c, 0, -2 * a * c, -2 * b * c, 1 - 2 * c * c, 0, 0, 0, 0, 1]);
                gl.uniform3f(main.uEye, at[0], -at[1], at[2]); gl.uniform1i(main.uMode, 2);
                gl.bindFramebuffer(gl.FRAMEBUFFER, view.frames[3]); gl.viewport(0, 0, view.mw, view.mh); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
                groups(main, poses, function (g) { return g.tiles; }); bind(4, view.mirror);
            }
            gl.uniformMatrix4fv(main.uFlip, false, ONE); gl.uniform3fv(main.uEye, at); gl.uniform1i(main.uMode, 0);
            gl.bindFramebuffer(gl.FRAMEBUFFER, view.frames[2]); gl.viewport(0, 0, view.w, view.h); var ground = scene.plain || [0, 0, 0]; gl.clearColor(ground[0], ground[1], ground[2], 1); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
            // Depth first, so that the costly shader runs only for what can be seen. Blueprints and the dashed line have holes.
            function holes(g) { return g.grown !== undefined || g.dashed; }
            gl.useProgram(dark.program); gl.uniformMatrix4fv(dark.uView, false, all4); gl.colorMask(false, false, false, false);
            groups(dark, poses, function (g) { return g.around || holes(g); });
            gl.colorMask(true, true, true, true); gl.useProgram(main.program); gl.depthFunc(gl.LEQUAL); gl.depthMask(false);
            groups(main, poses, function (g) { return g.around || holes(g); });
            gl.depthMask(true); groups(main, poses, function (g) { return !holes(g); }); gl.depthFunc(gl.LESS);

            // Into the mean of all samples so far.
            full(blend, view.frames[1], view.w, view.h); bind(5, view.sum[0]); bind(6, view.now); gl.uniform1i(blend.uOld, 5); gl.uniform1i(blend.uNew, 6); gl.uniform1f(blend.uPart, fresh ? 1 : 1 / (n + 1)); triangle(); n++;
            view.sum.reverse(); var f = view.frames[0]; view.frames[0] = view.frames[1]; view.frames[1] = f;
        }

        function draw(time) {
            frame = 0;
            try { if (!ready()) { setTimeout(wake, 30); return; } if (state.host && state.undressed) { state.undressed = false; state.make(); } } catch (e) { console.warn('Garage model: ' + e); state.host && (state.host.dataset.model = 'off'); return; }
            if (!state.host) return;
            var ratio = Math.min(devicePixelRatio || 1, 1.5) * (canvas.clientWidth > 1700 ? 0.8 : 1), width = Math.round(canvas.clientWidth * ratio), height = Math.round(canvas.clientHeight * ratio);
            var gap = time - last, passed = Math.min(gap / 1000, 0.05); last = time;
            var area = canvas.closest('[data-garage]'), own = canvas.getBoundingClientRect(), left = 0, right = 0;
            if (area) area.querySelectorAll('[data-garage-panel]').forEach(function (p) {
                var box = p.getBoundingClientRect(); if (box.top > own.bottom - 40 || box.width > own.width * 0.7) return;
                if (box.left + box.width / 2 < own.left + own.width / 2) left = Math.max(left, box.right - own.left); else right = Math.max(right, own.right - box.left);
            });
            var shift = (left - right) / (own.width || 1); state.free = 1 - (left + right) / (own.width || 1);
            if (shift !== state.shift) { state.shift = shift; n = 0; }
            if (width < 8 || height < 8 || !scene || gl.isContextLost()) return;
            if (!view || view.w !== width || view.h !== height) resize(width, height);
            // A slow graphics card takes fewer samples per picture; it only waits a little longer for the finished one.
            if (gap > 45 && gap < 400) { if (++late > 3) { pace = Math.max(1, pace - 1); late = 0; } } else if (gap < 20 && pace < 5 && n > 20) pace++; else late = 0;
            if (!grabbed && Math.abs(speed) > 0.01) { yaw += speed * passed; speed *= Math.exp(-3.5 * passed); } else if (!grabbed) speed = 0;
            if (!scene.turns) yaw = clamp(yaw, -scene.swing, scene.swing);
            // The line runs from the factory to where the part is now.
            var goal = scene.route ? state.options.progress || 0 : 0, drawing = scene.route && state.route !== goal;
            if (drawing) state.route = still ? goal : state.route < goal ? Math.min(goal, state.route + passed * 0.9) : goal;
            var moving = !!grabbed || speed !== 0 || drawing, arm = minus(scene.eye, scene.aim), turn = scene.turns ? 0 : yaw, cs = Math.cos(turn), sn = Math.sin(turn);
            var dist = Math.hypot(arm[0], arm[2]), level = Math.atan2(arm[1], dist) + pitch, long = Math.hypot(dist, arm[1]), flat = Math.cos(level) * long / dist;
            var eye = plus(scene.aim, [(arm[0] * cs + arm[2] * sn) * flat, Math.sin(level) * long, (arm[2] * cs - arm[0] * sn) * flat], 1);
            var poses = scene.groups.map(function (g) { return g.pose ? g.pose(scene.turns ? yaw : 0, state.route) : ONE; }), aspect = width / height;
            if (scene.fresh) { picture(poses); scene.fresh = false; n = 0; }
            var count = drawing ? Math.min(3, pace) : moving ? Math.min(6, pace * 2) : n ? pace : 10;
            if (moving) n = 0;
            for (var i = 0; i < count; i++) sample(moving ? i : n, eye, scene.aim, aspect, poses, n === 0);

            full(glow, view.frames[4], width >> 2, height >> 2); bind(5, view.sum[0]); gl.uniform1i(glow.uNew, 5); triangle();
            bind(6, view.bloom); gl.generateMipmap(gl.TEXTURE_2D);
            full(show, null, width, height); bind(5, view.sum[0]); gl.uniform1i(show.uNew, 5); gl.uniform1i(show.uBloom, 6); gl.uniform1f(show.uExpose, scene.expose); triangle();
            state.host.dataset.model = 'on';
            // A finished picture costs nothing until something changes.
            if (moving) { n = 0; wake(); } else if (n < (scene.enough || ENOUGH)) wake();
        }

        function wake() { if (!frame && (visible || !state.host) && !state.gone) frame = requestAnimationFrame(draw); }

        state.watch = new IntersectionObserver(function (entries) { visible = entries[entries.length - 1].isIntersecting; wake(); });
        state.watch.observe(canvas);
        state.size = new ResizeObserver(wake);
        state.size.observe(canvas);
        state.stop = function () {
            state.gone = true; cancelAnimationFrame(frame);
            state.watch.disconnect(); state.size.disconnect();
        };

        canvas.addEventListener('pointerdown', function (e) { grabbed = { x: e.clientX, y: e.clientY, at: e.timeStamp }; speed = 0; canvas.setPointerCapture(e.pointerId); wake(); });
        canvas.addEventListener('pointermove', function (e) {
            if (!grabbed || !scene) return;
            var by = (e.clientX - grabbed.x) * (scene.turns ? 0.009 : -0.0022), time = Math.max(e.timeStamp - grabbed.at, 1) / 1000;
            yaw += by; speed = clamp(by / time, -7, 7) * 0.6;
            pitch = clamp(pitch + (e.clientY - grabbed.y) * 0.0025, -0.12, 0.3);
            grabbed = { x: e.clientX, y: e.clientY, at: e.timeStamp };
        });
        ['pointerup', 'pointercancel'].forEach(function (name) { canvas.addEventListener(name, function (e) { if (grabbed && e.timeStamp - grabbed.at > 90) speed = 0; grabbed = null; n = 0; wake(); }); });

        // Between visits the big pictures are given back; the programs and the last model stay.
        state.rest = function () { cancelAnimationFrame(frame); frame = 0; release(); canvas.width = canvas.height = 1; grabbed = null; };
        wake();
        return true;
    }

    function update(host, options) {
        if (!engine || engine.host !== host) return;
        engine.options = options; engine.dress();
    }

    function detach(host) {
        if (!engine || engine.host !== host) return;
        engine.host = null; engine.options = null; engine.canvas.remove(); engine.rest();
    }

    return { attach: attach, update: update, detach: detach, prepare: prepare };
})();

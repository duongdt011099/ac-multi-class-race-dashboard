// Plays the signing of a contract (Components/Features/Career/CareerContract.razor). The folder opens with CSS;
// this moves the pen along the strokes of the signature, so that the ink always ends at its tip.
window.wecContract = (function () {
    var START = 1700, WRITE = 2700, LIFT = 170;

    function play(dialog) {
        if (!dialog || dialog.open) return;
        dialog.addEventListener('cancel', function (e) { e.preventDefault(); dialog.querySelector('button').click(); });
        dialog.showModal();

        var photo = dialog.querySelector('canvas');
        if (window.wecDriver3d && wecDriver3d.photo(photo)) photo.parentElement.dataset.photo = 'on';

        var svg = dialog.querySelector('.wec-contract__ink'), pen = dialog.querySelector('.wec-contract__pen');
        var strokes = Array.from(svg.querySelectorAll('path')).map(function (path) { return { path: path, length: path.getTotalLength() }; });

        if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;

        var total = strokes.reduce(function (sum, s) { return sum + s.length; }, 0), at = 0;
        strokes.forEach(function (s) {
            s.from = START + at;
            s.time = s.length / total * (WRITE - LIFT * strokes.length);
            at += s.time + LIFT;
            s.path.style.strokeDasharray = s.length + ' ' + (s.length + 20);
            s.path.style.strokeDashoffset = s.length;
        });

        var began = performance.now(), end = START + at;
        function ease(t) { t = Math.max(0, Math.min(1, t)); return t * t * (3 - 2 * t); }
        function mix(a, b, t) { return a + (b - a) * t; }

        function frame(now) {
            if (!dialog.isConnected) return;
            var t = now - began, scale = svg.clientWidth / svg.viewBox.baseVal.width;
            var first = strokes[0].path.getPointAtLength(0), place = { x: first.x + 150, y: first.y - 130, z: 260 }, i;

            if (t < START) {
                var come = ease((t - START + 700) / 700);
                place = { x: mix(place.x, first.x, come), y: mix(place.y, first.y, come), z: mix(place.z, 0, come) };
            }

            for (i = 0; i < strokes.length; i++) {
                var s = strokes[i], done = ease((t - s.from) / s.time) * 0.35 + Math.max(0, Math.min(1, (t - s.from) / s.time)) * 0.65;
                s.path.style.strokeDashoffset = t < s.from ? s.length : s.length * (1 - done);
                if (t < s.from) continue;
                var p = s.path.getPointAtLength(s.length * done);
                place = { x: p.x, y: p.y, z: 0 };
                var next = strokes[i + 1], over = (t - s.from - s.time) / LIFT;
                if (over > 0 && next) {
                    var to = next.path.getPointAtLength(0), move = ease(over);
                    place = { x: mix(p.x, to.x, move), y: mix(p.y, to.y, move), z: Math.sin(Math.min(over, 1) * Math.PI) * 14 };
                }
            }

            if (t > end) {
                var leave = ease((t - end) / 700);
                place = { x: place.x + 170 * leave, y: place.y - 150 * leave, z: 280 * leave };
            }

            pen.style.opacity = t < START - 700 ? 0 : t > end ? 1 - ease((t - end - 300) / 400) : ease((t - START + 700) / 300);
            pen.style.setProperty('--x', place.x * scale + 'px');
            pen.style.setProperty('--y', place.y * scale + 'px');
            pen.style.setProperty('--z', place.z * scale + 'px');
            if (t < end + 800) requestAnimationFrame(frame);
        }

        requestAnimationFrame(frame);
    }

    return { play: play };
})();

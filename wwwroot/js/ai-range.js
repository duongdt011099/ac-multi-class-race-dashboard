// Pointer dragging for the AI range slider (Components/Shared/AiRangeSlider.razor). The slider has
// three handles (minus, middle, plus); this only turns the pointer into a value on the slider's scale
// and hands it to .NET, which works out the range. A press on the bare rail moves the middle handle.
window.wecAiRange = (function () {
    function valueAt(track, clientX) {
        var rect = track.getBoundingClientRect();
        var lower = Number(track.dataset.lower), upper = Number(track.dataset.upper);
        var ratio = rect.width > 0 ? (clientX - rect.left) / rect.width : 0;
        ratio = Math.min(1, Math.max(0, ratio));
        return lower + ratio * (upper - lower);
    }

    function attach(track, dotnet) {
        if (!track || track.__wecAiRange) return;

        var active = null, pending = null, frame = 0, offset = 0;

        // The brackets sit 6px outside the point they stand for; remember how far from that point the
        // pointer grabbed a handle, so the handle does not jump on the first move.
        function anchorOf(handle) {
            var rect = handle.getBoundingClientRect();
            switch (handle.dataset.handle) {
                case 'minus': return rect.right + 6;
                case 'plus': return rect.left - 6;
                default: return rect.left + rect.width / 2;
            }
        }

        function flush() {
            frame = 0;
            if (active && pending !== null) {
                dotnet.invokeMethodAsync('OnDrag', active, pending);
                pending = null;
            }
        }

        function onDown(e) {
            if (e.button !== 0 || track.classList.contains('ai-range__track--disabled')) return;
            var handle = e.target.closest('[data-handle]');
            active = handle ? handle.dataset.handle : 'mid';
            offset = handle ? e.clientX - anchorOf(handle) : 0;
            track.setPointerCapture(e.pointerId);
            track.classList.add('ai-range__track--dragging');
            (handle || track.querySelector('[data-handle="mid"]')).focus({ preventScroll: true });
            dotnet.invokeMethodAsync('OnDragStart', active);
            if (!handle) {
                pending = valueAt(track, e.clientX);
                flush();
            }
            e.preventDefault();
        }

        function onMove(e) {
            if (!active) return;
            pending = valueAt(track, e.clientX - offset);
            if (!frame) frame = requestAnimationFrame(flush);
        }

        function onUp(e) {
            if (!active) return;
            if (frame) { cancelAnimationFrame(frame); frame = 0; }
            var value = valueAt(track, e.clientX - offset);
            var handle = active;
            active = null;
            pending = null;
            track.classList.remove('ai-range__track--dragging');
            if (track.hasPointerCapture(e.pointerId)) track.releasePointerCapture(e.pointerId);
            dotnet.invokeMethodAsync('OnDragEnd', handle, value);
        }

        track.addEventListener('pointerdown', onDown);
        track.addEventListener('pointermove', onMove);
        track.addEventListener('pointerup', onUp);
        track.addEventListener('pointercancel', onUp);
        track.__wecAiRange = function () {
            track.removeEventListener('pointerdown', onDown);
            track.removeEventListener('pointermove', onMove);
            track.removeEventListener('pointerup', onUp);
            track.removeEventListener('pointercancel', onUp);
            delete track.__wecAiRange;
        };
    }

    function detach(track) {
        if (track && track.__wecAiRange) track.__wecAiRange();
    }

    return { attach: attach, detach: detach };
})();

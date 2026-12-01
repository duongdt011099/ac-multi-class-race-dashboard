// The picture dropdown's menu is position:fixed so a scrolling popup cannot clip it. Fixed elements
// have no anchor, so it is placed under (or, when short on room, above) its trigger, and placed
// again while it is open if the page scrolls or the window is resized.
(function () {
    var margin = 8;
    var gap = 6;

    function place(wrapper) {
        var menu = wrapper.querySelector('.wec-imgselect__menu');
        var trigger = wrapper.querySelector('.wec-imgselect__trigger');
        if (!menu || !trigger) return false;

        // The stylesheet's max-height is the cap; read it once, before the inline value replaces it.
        if (!menu.dataset.cap) {
            menu.style.maxHeight = '';
            menu.dataset.cap = parseFloat(getComputedStyle(menu).maxHeight) || 352;
        }

        var cap = parseFloat(menu.dataset.cap);
        var rect = trigger.getBoundingClientRect();
        var below = window.innerHeight - rect.bottom - gap - margin;
        var above = rect.top - gap - margin;
        var natural = Math.min(menu.scrollHeight + 2, cap);
        var openUp = natural > below && above > below;
        var room = Math.max(120, openUp ? above : below);
        var shown = Math.min(natural, room);

        menu.style.left = rect.left + 'px';
        menu.style.width = rect.width + 'px';
        menu.style.maxHeight = Math.min(room, cap) + 'px';
        menu.style.top = (openUp ? rect.top - gap - shown : rect.bottom + gap) + 'px';
        menu.style.transformOrigin = openUp ? 'bottom center' : 'top center';
        return true;
    }

    window.wecPlaceSelectMenu = function (wrapper) {
        if (!wrapper || !place(wrapper)) return;
        if (wrapper._wecFollow) return;

        var follow = function () {
            if (!place(wrapper)) {
                window.removeEventListener('scroll', follow, true);
                window.removeEventListener('resize', follow);
                wrapper._wecFollow = null;
            }
        };
        wrapper._wecFollow = follow;
        window.addEventListener('scroll', follow, true);
        window.addEventListener('resize', follow);
    };
})();

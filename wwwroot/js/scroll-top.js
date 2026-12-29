// Scrolls whatever holds the element back to the top: the page itself, or the pane it scrolls in.
window.wecScrollTop = function (element) {
    for (var node = element; node; node = node.parentElement) {
        node.scrollTo({ top: 0, behavior: 'instant' });
    }
};

// Brings the first field with a problem into view and puts the cursor in it.
window.wecShowProblem = function (root) {
    var problem = root && root.querySelector('.wec-problem');
    if (!problem) return;
    var field = problem.closest('.wec-form-field') || problem;
    field.scrollIntoView({ block: 'center', behavior: 'instant' });
    var input = field.querySelector('input, button');
    if (input) input.focus({ preventScroll: true });
};

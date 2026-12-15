// Follows the system color scheme. It writes no storage and has no toggle.
(function () {
    var media = window.matchMedia('(prefers-color-scheme: dark)');

    function apply() {
        document.documentElement.setAttribute('data-bs-theme', media.matches ? 'dark' : 'light');
    }

    apply();

    if (media.addEventListener) {
        media.addEventListener('change', apply);
    } else {
        media.addListener(apply);
    }
})();

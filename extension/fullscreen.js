// Prefer the desktop entry, which also covers newly installed browsers.
// Use exact class names only when Shell has not resolved the app yet.
const browserClasses = new Set([
    'google-chrome', 'google-chrome-beta', 'google-chrome-unstable',
    'chromium', 'chromium-browser', 'org.chromium.chromium',
    'firefox', 'firefox-esr', 'firefox_firefox', 'org.mozilla.firefox',
    'brave-browser', 'com.brave.browser', 'microsoft-edge', 'microsoft-edge-stable',
    'vivaldi-stable', 'vivaldi', 'opera', 'org.gnome.epiphany', 'epiphany',
    'librewolf', 'io.gitlab.librewolf-community', 'zen', 'app.zen_browser.zen',
]);

export function isBrowser(categories, windowClass) {
    if (categories)
        return categories.split(';').includes('WebBrowser');
    return browserClasses.has(windowClass?.toLowerCase());
}

// Mutter reports fullscreen per physical monitor. Only a constrained browser
// above any whole-display fullscreen windows can leave a usable second bar.
export function coveredSides(topFirst, monitorFullscreen) {
    const covered = [false, false];
    for (const state of topFirst) {
        if (!state.browser || state.fullWidth)
            break;
        covered[state.side] = true;
    }
    return covered.some(Boolean) ? covered : [monitorFullscreen, monitorFullscreen];
}

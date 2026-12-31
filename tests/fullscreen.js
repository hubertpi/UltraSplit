import {coveredSides, isBrowser} from '../extension/fullscreen.js';

function check(value, description) {
    if (!value)
        throw new Error(description);
}
check(isBrowser('Network;WebBrowser;', 'my-future-browser'), 'Registered browser');
check(isBrowser(null, 'Google-chrome'), 'Chrome fallback');
check(isBrowser('', 'firefox_firefox'), 'Firefox snap fallback');
check(!isBrowser('Game;ActionGame;', 'chrome'), 'Native game');
check(!isBrowser('Game;', 'google-chrome'), 'Game desktop entry takes priority');
check(!isBrowser(null, 'chrome-game'), 'No substring matches');
check(!isBrowser(null, null), 'Unknown window');

const left = {browser: true, side: 0};
const right = {browser: true, side: 1};
const wide = {...right, fullWidth: true};
const game = {browser: false};
for (const [stack, full, expected] of [
    [[], false, '00'], [[], true, '11'], [[game], true, '11'],
    [[left], true, '10'], [[right], false, '01'], [[wide], true, '11'],
    [[right, left], true, '11'], [[game, left], true, '11'],
    [[left, game], true, '10'], [[left, left], true, '10'],
]) {
    check(coveredSides(stack, full).map(Number).join('') === expected,
        'Taskbar coverage ' + JSON.stringify(stack));
}
print('Fullscreen checks passed');

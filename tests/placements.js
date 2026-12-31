import {Placements, restoreFrame} from '../extension/placements.js';

function check(ok, message) {
    if (!ok)
        throw new Error(message);
}

// Use an in-memory store so the test never touches the desktop's state.
let stored;
globalThis.global = {
    get_persistent_state: () => stored,
    set_persistent_state: (_, value) => { stored = value; },
};
const app = {
    is_window_backed: () => false,
    get_id: () => 'org.example.Demo.desktop',
};
const area = {x: 100, y: 20, width: 5120, height: 1400};
const fakeWindow = {
    get_monitor: () => 0,
    get_frame_rect: () => ({x: 300, y: 220, width: 800, height: 500}),
    get_work_area_for_monitor: () => area,
    is_fullscreen: () => false,
    is_maximized: () => false,
};
const state = {monitor: 0, side: 0, shown: true};
const first = new Placements();
check(!first.attach(state, app), 'First launch');
first.save(fakeWindow, state);
const second = {...state, side: 1};
check(!first.attach(second, app), 'Allocate separate slots for two windows');
first.save({...fakeWindow, is_maximized: () => true}, second);
first.save({...fakeWindow, is_fullscreen: () => true}, {...second, side: 0});
first.destroy();

const next = new Placements();
const saved = next.attach(state, app);
const frame = restoreFrame(saved, area, saved.side);
check(frame.x === 300 && frame.y === 220 && frame.width === 800 &&
    frame.height === 500, 'Original coordinates including monitor offset');
check(restoreFrame(saved, area, 1).x === 2860, 'Launch on opposite side');
const resized = restoreFrame(saved, {x: 0, y: 0, width: 2560, height: 700}, 0);
check(resized.width === 400 && resized.y === 100, 'Changed screen dimensions');
const other = next.attach(second, app);
check(other.side === 1 && other.maximized, 'Keep maximized side across fullscreen');
next.release(state);
check(next.attach({}, app).side === 0, 'Reuse a vacated slot');
next.destroy();
const sparse = new Placements();
const surviving = {};
const survivor = sparse.attach(surviving, app, 1);
check(surviving.slot === 1 && survivor.maximized && survivor.side === 1,
    'Keep the second window layout after the first window closes');
sparse.destroy();
print('Placement checks passed');

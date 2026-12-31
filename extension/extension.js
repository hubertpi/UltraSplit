import Clutter from 'gi://Clutter';
import GLib from 'gi://GLib';
import GObject from 'gi://GObject';
import Meta from 'gi://Meta';
import Shell from 'gi://Shell';
import St from 'gi://St';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {centeredX, half, sideOf} from './geometry.js';
import {coveredSides, isBrowser} from './fullscreen.js';
import {Placements, restoreFrame} from './placements.js';
import {SessionRestore} from './session.js';
import {SharedPanel} from './systemTray.js';
import {SnapPicker} from './snap.js';
import {Taskbar} from './taskbar.js';

function shiftDown() {
    return Boolean(global.get_pointer()[2] & Clutter.ModifierType.SHIFT_MASK);
}

// Keep Mutter's maximized state and saved restore rectangle. Only change
// the proposed frame, never call move_resize_frame inside the constraint.
const SplitConstraint = GObject.registerClass({Implements: [Meta.ExternalConstraint]},
class UltraSplitConstraint extends GObject.Object {
    vfunc_constrain(window, info) {
        const monitor = Main.layoutManager.primaryMonitor;
        if (!monitor || window.get_monitor() !== monitor.index)
            return true;

        let area;
        if (window.is_fullscreen()) {
            if (!this.browser)
                return true;
            this.fullWidth ??= shiftDown();
            if (this.fullWidth)
                return true;
            // Unlike maximize, true fullscreen covers the taskbar too.
            area = monitor;
        } else {
            if (!window.is_maximized())
                return true;
            this.wide ??= shiftDown();
            if (this.wide)
                return true;
            area = window.get_work_area_for_monitor(monitor.index);
        }
        const zone = half(area, this.side);
        const frame = info.new_rect;
        frame.x = zone.x;
        frame.width = zone.width;
        if (window.is_fullscreen()) {
            frame.y = zone.y;
            frame.height = zone.height;
        }
        info.set_rect(frame);
        return true;
    }
});

export default class UltraSplit extends Extension {
    enable() {
        this._windows = new Map();
        this._placements = new Placements();
        this._launches = new Map();
        this._tracker = Shell.WindowTracker.get_default();
        this._strip = new St.Widget({layout_manager: new Clutter.FixedLayout()});
        this._session = new SessionRestore(this._windows, this._strip, this._placements);
        this._snap = new SnapPicker(this._windows);
        this._bars = [0, 1].map(side => {
            const bar = new Taskbar(() => {
                this._overviewSide = side;
                Main.overview.toggle();
            }, (app, fresh) => this._launch(app, side, fresh), this._snap);
            this._session.bindSwitch(bar.tray.reopen);
            this._strip.add_child(bar.actor);
            return bar;
        });
        this._panel = new SharedPanel(this._bars.map(bar => bar.tray.slot));
        Main.layoutManager.addChrome(this._strip, {
            affectsStruts: true, trackFullscreen: false,
        });
        this._layout();
        Main.layoutManager.connectObject('monitors-changed', () => this._layout(), this._strip);
        Main.overview.connectObject(
            'showing', () => {
                this._bars.forEach(bar => bar.tray.menu.close());
                this._bars.forEach(bar => bar.actor.hide());
            },
            'hidden', () => {
                this._overviewSide = undefined;
                this._refresh();
            }, this._strip);
        // Observe actual GNOME launches, without replacing the overview's
        // activation logic or moving windows selected in the overview.
        Shell.AppSystem.get_default().connectObject('app-state-changed', (_, app) => {
            if (this._overviewSide !== undefined && app.state === Shell.AppState.STARTING) {
                this._launches.set(app.get_id(), {
                    side: this._overviewSide,
                    until: GLib.get_monotonic_time() + 10 * GLib.USEC_PER_SEC,
                });
            }
        }, this._strip);
        global.display.connectObject(
            'grab-op-begin', (_, w) => this._windows.get(w)?.cancelRestore(),
            'window-created', (_, w) => this._watch(w),
            'notify::focus-window', () => this._refresh(),
            'window-entered-monitor', () => this._refresh(),
            'window-left-monitor', () => this._refresh(),
            'in-fullscreen-changed', () => this._refresh(),
            'restacked', () => this._refresh(),
            'workareas-changed', () => this._refresh(), this._strip);
        global.workspace_manager.connectObject('active-workspace-changed',
            () => this._refresh(), this._strip);
        this._tracker.connectObject('tracked-windows-changed', () => {
            for (const state of this._windows.values())
                state.tryPlace();
            this._refresh();
        }, this._strip);
        for (const actor of global.get_window_actors())
            this._watch(actor.meta_window, true);
        this._session.changed();
    }

    _layout() {
        const monitor = Main.layoutManager.primaryMonitor;
        if (!monitor)
            return;
        const height = Math.round(46 * St.ThemeContext.get_for_stage(global.stage).scale_factor);
        this._strip.set_position(monitor.x, monitor.y + monitor.height - height);
        this._strip.set_size(monitor.width, height);
        this._bars.forEach((bar, side) => {
            const zone = half(monitor, side);
            bar.actor.set_position(zone.x - monitor.x, 0);
            bar.actor.set_size(zone.width, height);
        });
        // Keep the strip allocated during the startup overview for accurate restore geometry.
        this._refresh();
    }

    _launch(app, side, fresh) {
        const workspace = global.workspace_manager.get_active_workspace();
        const local = app.get_windows().find(w => this._windows.get(w)?.side === side &&
            w.get_monitor() === Main.layoutManager.primaryIndex && w.located_on_workspace(workspace));
        if (local && !fresh) {
            Main.activateWindow(local);
            return;
        }
        const id = app.get_id();
        if (app.can_open_new_window() || app.get_windows().length === 0) {
            this._launches.set(id, {
                side, until: GLib.get_monotonic_time() + 10 * GLib.USEC_PER_SEC,
            });
        }
        try {
            if (app.can_open_new_window())
                app.open_new_window(-1);
            else
                app.activate();
        } catch (error) {
            this._launches.delete(id);
            Main.notifyError('UltraSplit', error.message);
        }
    }

    _watch(w, existing = false) {
        if (this._windows.has(w) || w.is_override_redirect() ||
            w.get_window_type() !== Meta.WindowType.NORMAL)
            return;
        const monitor = Main.layoutManager.primaryMonitor;
        const frame = w.get_frame_rect();
        const pointer = {x: global.get_pointer()[0], width: 0};
        const state = new SplitConstraint();
        state.side = monitor ? sideOf(monitor, frame.width ? frame : pointer,
            sideOf(monitor, pointer)) : 0;
        this._windows.set(w, state);
        state.shown = existing;
        // Some Electron launchers have no StartupWMClass and Shell can
        // associate them with a browser or a temporary window-backed app.
        let chatGPT = false;
        try {
            chatGPT = GLib.file_read_link('/proc/' + w.get_pid() + '/exe') === '/usr/lib/chatgpt/ChatGPT';
        } catch {
            // Remote windows and restricted processes may have no readable link.
        }
        const identify = () => {
            const tracked = this._tracker.get_window_app(w);
            const known = [w.get_wm_class(), w.get_wm_class_instance(), w.get_gtk_application_id()]
                .some(name => ['chatgpt', 'com.openai.chat', 'com.openai.chatgpt'].includes(name?.toLowerCase()));
            const app = (chatGPT || known)
                ? Shell.AppSystem.get_default().lookup_app('chatgpt.desktop') ?? tracked
                : tracked;
            state.browser = isBrowser(app?.get_app_info()?.get_categories(), w.get_wm_class());
            return app;
        };
        identify();
        state.cancelRestore = () => {
            state.manual = true;
        };
        state.tryPlace = () => {
            if (state.claimed || !state.shown || w.skip_taskbar ||
                w.get_monitor() !== Main.layoutManager.primaryIndex || w.get_monitor() < 0)
                return;
            const app = identify();
            if (!app?.get_id()?.endsWith('.desktop') || app.is_window_backed())
                return;
            state.claimed = true;
            state.monitor = w.get_monitor();
            state.appId = app.get_id();
            this._session.claim(app, w, (restore, extra) => {
                const saved = this._placements.attach(state, app, restore?.slot);
                if (!extra && !state.manual && state.monitor === w.get_monitor()) {
                    if (!(existing && !restore) && !w.is_fullscreen())
                        place(app, saved);
                    if (restore)
                        this._session.position(w, restore);
                }
                remember();
                sessionChanged();
            });
        };
        const place = (app, saved) => {
            const id = app?.get_id();
            const request = this._launches.get(id);
            this._launches.delete(id);
            const explicit = request && request.until >= GLib.get_monotonic_time();
            if (!explicit && !saved)
                return;
            state.side = explicit ? request.side : saved.side;
            const area = w.get_work_area_for_monitor(state.monitor);
            if (saved?.maximized && w.can_maximize()) {
                state.wide = saved.wide;
                if (w.is_maximized())
                    this._refit(w);
                else
                    w.maximize();
            } else if (saved && !saved.maximized && w.allows_resize()) {
                if (w.is_maximized())
                    w.unmaximize();
                const r = restoreFrame(saved, area, state.side);
                w.move_resize_frame(true, r.x, r.y, r.width, r.height);
            } else if (w.is_maximized()) {
                this._refit(w);
            } else if (w.allows_move()) {
                const r = w.get_frame_rect();
                w.move_frame(false, centeredX(area, state.side, r.width), r.y);
            }
        };
        const remember = () => {
            if (!this._session.frozen && state.shown && w.get_monitor() === Main.layoutManager.primaryIndex)
                this._placements.save(w, state);
        };
        const updateSide = () => {
            const current = Main.layoutManager.primaryMonitor;
            if (!current || w.get_monitor() !== current.index || w.is_fullscreen() ||
                w.is_maximized() || !w.get_frame_rect().width)
                return;
            const side = sideOf(current, w.get_frame_rect(), state.side);
            if (side !== state.side) {
                state.side = side;
                this._refresh();
            }
        };
        const sessionChanged = () => {
            this._session.changed();
            this._refresh();
        };
        w.connectObject(
            'position-changed', () => { updateSide(); remember(); },
            'size-changed', () => { updateSide(); remember(); },
            'notify::maximized-horizontally', () => {
                if (!w.is_maximized())
                    state.wide = undefined;
            },
            'notify::wm-class', () => { identify(); state.tryPlace(); },
            'notify::gtk-application-id', () => { identify(); state.tryPlace(); },
            'notify::title', () => this._session.titleChanged(state.appId),
            'notify::fullscreen', () => {
                if (w.is_fullscreen()) {
                    identify();
                    if (state.browser)
                        state.fullWidth ??= shiftDown();
                } else {
                    state.fullWidth = undefined;
                }
                this._refresh();
            },
            'notify::minimized', sessionChanged,
            'notify::skip-taskbar', () => { state.tryPlace(); sessionChanged(); },
            'workspace-changed', sessionChanged,
            'shown', () => {
                if (!state.shown) {
                    state.shown = true;
                    identify();
                    state.tryPlace();
                    remember();
                    sessionChanged();
                }
            },
            'unmanaged', () => {
                this._placements.release(state);
                this._windows.delete(w);
                w.disconnectObject(this._strip);
                sessionChanged();
            }, this._strip);
        w.add_external_constraint(state);
        if (existing)
            state.tryPlace();
        this._refit(w);
        if (existing)
            remember();
        this._refresh();
    }

    _refit(w) {
        if (w.is_maximized() && !w.is_fullscreen() &&
            w.get_monitor() === Main.layoutManager.primaryIndex) {
            const a = w.get_work_area_for_monitor(w.get_monitor());
            w.move_resize_frame(false, a.x, a.y, a.width, a.height);
        }
    }

    _refresh() {
        if (this._idle)
            return;
        this._idle = GLib.idle_add(GLib.PRIORITY_DEFAULT_IDLE, () => {
            this._idle = 0;
            const workspace = global.workspace_manager.get_active_workspace();
            const lists = [[], []];
            for (const [w, state] of this._windows) {
                if (!w.skip_taskbar && w.located_on_workspace(workspace) &&
                    w.get_monitor() === Main.layoutManager.primaryIndex)
                    lists[state.side].push(w);
            }
            const monitor = Main.layoutManager.primaryMonitor;
            const fullscreen = [...this._windows.keys()].filter(w =>
                w.is_fullscreen() && w.get_monitor() === monitor?.index &&
                w.located_on_workspace(workspace) && w.showing_on_its_workspace());
            const topFirst = fullscreen.length > 1
                ? global.display.sort_windows_by_stacking(fullscreen).reverse()
                : fullscreen;
            const covered = coveredSides(topFirst.map(w => this._windows.get(w)),
                Boolean(monitor?.inFullscreen));
            this._panel.keepVisible(covered);
            this._bars.forEach((bar, side) => {
                bar.actor.visible = !Main.overview.visible && !covered[side];
                bar.sync(lists[side], this._tracker);
            });
            return GLib.SOURCE_REMOVE;
        });
    }

    disable() {
        this._snap.destroy();
        this._snap = null;
        this._session.destroy();
        for (const [w, state] of this._windows) {
            w.disconnectObject(this._strip);
            w.remove_external_constraint(state);
            this._refit(w);
        }
        this._placements.destroy();
        this._session = null;
        this._panel.destroy();
        this._panel = null;
        this._overviewSide = undefined;
        this._bars.forEach(bar => bar.destroy());
        this._strip.destroy();
        if (this._idle)
            GLib.Source.remove(this._idle);
        this._idle = 0;
        this._windows.clear();
        this._launches.clear();
        this._bars = this._strip = this._tracker = null;
    }
}

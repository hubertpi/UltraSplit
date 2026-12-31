import Meta from 'gi://Meta';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Shell from 'gi://Shell';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {RestoreQueue, matchWindows} from './restoreQueue.js';

// Each row refers to a Placements slot. Only currently open windows belong
// here, even though Placements retains geometry for closed applications too.
const HASHES = 'ultrasplit-browser-v1';
const HASH_TYPE = '(sa{ss})';
const nativeSessions = new Set(['google-chrome.desktop', 'chromium.desktop',
    'chromium-browser.desktop', 'org.chromium.Chromium.desktop', 'chromium_chromium.desktop']);

function fingerprint(w, salt) {
    const title = w.get_title();
    return title ? GLib.compute_checksum_for_string(GLib.ChecksumType.SHA256, salt + title, -1) : '';
}

function relative(x, y, width, height, areaWidth, areaHeight) {
    return [x / areaWidth, y / areaHeight, width / areaWidth, height / areaHeight];
}

const LIST = 'ultrasplit-session-v1';
const ENABLED = 'ultrasplit-reopen';
const TYPE = 'a(suib)';

export class SessionRestore {
    constructor(windows, owner, placements) {
        this._windows = windows;
        this._placements = placements;
        this._batches = new Map();
        this._subscriptions = [];
        this.enabled = global.get_persistent_state('b', ENABLED)?.deepUnpack() ?? true;
        this._queue = new RestoreQueue();
        this._saveId = 0;
        this._restoreId = 0;
        this.frozen = false;
        this._switches = [];
        // GNOME also enables extensions when the screen unlocks. Only the
        // initial Shell startup may consume a previous session.
        if (this.enabled && Main.layoutManager._startingUp) {
            [this._salt, this._hashes] =
                global.get_persistent_state(HASH_TYPE, HASHES)?.deepUnpack() ?? ['', {}];
            const rows = global.get_persistent_state(TYPE, LIST)?.deepUnpack() ?? [];
            this._queue = new RestoreQueue(rows);
            if (this._queue.size) {
                Main.layoutManager.connectObject('startup-complete', () => {
                    if (this._queue.size)
                        this._scheduleRestore(3500);
                }, owner);
            }
        }

        // Freeze before applications start closing, not when the logout
        // dialog opens. A canceled dialog must leave normal tracking intact.
        this._listen(Gio.DBus.session, Gio.DBus.session.get_unique_name(),
            'org.gnome.SessionManager.EndSessionDialog', null,
            '/org/gnome/SessionManager/EndSessionDialog', (signal) => {
                if (['ConfirmedLogout', 'ConfirmedReboot', 'ConfirmedShutdown'].includes(signal))
                    this._freeze();
            });
        this._listen(Gio.DBus.system, 'org.freedesktop.login1',
            'org.freedesktop.login1.Manager', 'PrepareForShutdown',
            '/org/freedesktop/login1', (_, params) => {
                if (params.deepUnpack()[0])
                    this._freeze();
                else {
                    this.frozen = false;
                    this.changed();
                }
            });
    }

    _listen(bus, sender, iface, signal, path, callback) {
        const id = bus.signal_subscribe(sender, iface, signal, path, null,
            Gio.DBusSignalFlags.NONE, (_bus, _sender, _path, _iface, member, params) =>
                callback(member, params));
        this._subscriptions.push([bus, id]);
    }

    bindSwitch(item) {
        this._switches.push(item);
        item.setToggleState(this.enabled);
        item.connect('toggled', (_, enabled) => {
            if (enabled === this.enabled)
                return;
            this.enabled = enabled;
            global.set_persistent_state(ENABLED, new GLib.Variant('b', enabled));
            this._stopRestore();
            for (const other of this._switches)
                other.setToggleState(enabled);
            this._save();
        });
    }

    claim(app, w, apply) {
        const id = app.get_id();
        if (nativeSessions.has(id)) {
            let batch = this._batches.get(id);
            const rows = this._queue.take(id);
            if (rows) {
                for (const row of rows) {
                    const r = this._placements.lookup(id, row.slot);
                    row.hash = this._hashes[id + ':' + row.slot];
                    if (r)
                        row.frame = relative(r.x, r.y, r.width, r.height, r.oldWidth, r.oldHeight);
                }
                batch = {rows, windows: [], start: GLib.get_monotonic_time()};
                this._batches.set(id, batch);
            }
            if (batch) {
                batch.windows.push({w, apply});
                this._settle(id, batch);
                return;
            }
        }
        apply(this._queue.claim(id, GLib.get_monotonic_time()));
    }

    titleChanged(id) {
        if (!nativeSessions.has(id))
            return;
        const batch = this._batches.get(id);
        if (batch)
            this._settle(id, batch);
        else
            this.changed();
    }

    _settle(id, batch) {
        if (batch.timer)
            GLib.Source.remove(batch.timer);
        const elapsed = (GLib.get_monotonic_time() - batch.start) / 1000;
        const delay = batch.windows.length >= batch.rows.length ? 1500 : 4500;
        batch.timer = GLib.timeout_add(GLib.PRIORITY_DEFAULT,
            Math.max(1, Math.round(Math.min(delay, 10000 - elapsed))), () => {
                this._batches.delete(id);
                const live = batch.windows.filter(({w}) => this._windows.has(w));
                for (const win of live) {
                    const r = win.w.get_frame_rect();
                    const a = win.w.get_work_area_current_monitor();
                    win.frame = relative(r.x - a.x, r.y - a.y, r.width, r.height, a.width, a.height);
                    win.hash = fingerprint(win.w, this._salt);
                }
                const matches = matchWindows(live, batch.rows);
                for (const [win, row] of matches)
                    win.apply(row);
                for (const win of live) {
                    if (!matches.has(win))
                        win.apply(null, true);
                }
                this.changed();
                return GLib.SOURCE_REMOVE;
            });
    }

    position(w, row) {
        const manager = global.workspace_manager;
        const index = row.workspace;
        if (index >= 0 && !w.is_on_all_workspaces()) {
            if (Meta.prefs_get_dynamic_workspaces() && index < 36) {
                for (let i = manager.n_workspaces; i <= index; i++)
                    manager.append_new_workspace(false, global.get_current_time());
                for (let i = 0; i <= index; i++)
                    Main.wm.keepWorkspaceAlive(manager.get_workspace_by_index(i), 15000);
            }
            if (index < manager.n_workspaces && w.get_workspace()?.index() !== index)
                w.change_workspace_by_index(index, false);
        }
        if (row.minimized && w.can_minimize())
            w.minimize();
        else if (!row.minimized && w.minimized)
            w.unminimize();
    }

    _scheduleRestore(delay) {
        this._restoreId = GLib.timeout_add(GLib.PRIORITY_DEFAULT, delay, () => {
            this._restoreId = 0;
            this._restoreNext();
            return GLib.SOURCE_REMOVE;
        });
    }

    _restoreNext() {
        const system = Shell.AppSystem.get_default();
        const request = this._queue.next(GLib.get_monotonic_time(), id => {
            const app = system.lookup_app(id);
            if (!app || app.is_window_backed() || !app.get_app_info()?.should_show())
                return null;
            return {
                app,
                starting: app.state === Shell.AppState.STARTING,
                open: app.get_windows().some(w => !w.skip_taskbar),
                multi: app.can_open_new_window(),
            };
        });
        if (request) {
            const {id, app, extra} = request;
            try {
                // Respect custom launchers. Only the stock Chrome entry gets
                // an explicit request to restore its own tabs and windows.
                if (id === 'google-chrome.desktop' &&
                    app.get_app_info().get_commandline() === '/usr/bin/google-chrome-stable %U') {
                    Gio.AppInfo.create_from_commandline('/usr/bin/google-chrome-stable --restore-last-session',
                        'Google Chrome', Gio.AppInfoCreateFlags.NONE)
                        .launch([], global.create_app_launch_context(0, -1));
                } else if (extra)
                    app.open_new_window(-1);
                else
                    app.activate();
            } catch (error) {
                this._queue.drop(id);
                console.warn('UltraSplit could not reopen ' + id + ': ' + error.message);
            }
        }
        if (this._queue.size)
            this._scheduleRestore(600);
        else
            this.changed();
    }

    changed() {
        if (!this.enabled || this.frozen || this._queue.size || this._batches.size || this._saveId)
            return;
        // Coalesce window lifecycle events. During session teardown GNOME
        // can destroy several windows before shutting down Shell.
        this._saveId = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 750, () => {
            this._saveId = 0;
            this._save();
            return GLib.SOURCE_REMOVE;
        });
    }

    _save() {
        if (this._saveId)
            GLib.Source.remove(this._saveId);
        this._saveId = 0;
        const rows = [];
        const hashes = {};
        const salt = GLib.uuid_string_random();
        if (this.enabled) {
            for (const [w, state] of this._windows) {
                if (!state.key || w.skip_taskbar || !state.shown ||
                    w.get_monitor() !== Main.layoutManager.primaryIndex)
                    continue;
                if (nativeSessions.has(state.desktopId))
                    hashes[state.key] = fingerprint(w, salt);
                rows.push([state.desktopId, state.slot, w.get_workspace()?.index() ?? -1,
                    w.minimized]);
            }
        }
        global.set_persistent_state(HASHES, new GLib.Variant(HASH_TYPE, [salt, hashes]));
        global.set_persistent_state(LIST, new GLib.Variant(TYPE, rows));
    }

    _freeze() {
        if (this.frozen || !this.enabled)
            return;
        this.frozen = true;
        const pending = this._batches.size;
        this._stopRestore();
        if (!pending)
            this._save();
    }

    _stopRestore() {
        for (const batch of this._batches.values()) {
            GLib.Source.remove(batch.timer);
            for (const {w, apply} of batch.windows) {
                if (this._windows.has(w))
                    apply(null, true);
            }
        }
        this._batches.clear();
        if (this._restoreId)
            GLib.Source.remove(this._restoreId);
        this._restoreId = 0;
        this._queue = new RestoreQueue();
    }

    destroy() {
        this._stopRestore();
        if (this._saveId)
            GLib.Source.remove(this._saveId);
        for (const [bus, id] of this._subscriptions)
            bus.signal_unsubscribe(id);
        this._switches = [];
    }
}

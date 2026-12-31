import Meta from 'gi://Meta';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Shell from 'gi://Shell';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {RestoreQueue} from './restoreQueue.js';

// Each row refers to a Placements slot. Only currently open windows belong
// here, even though Placements retains geometry for closed applications too.
const LIST = 'ultrasplit-session-v1';
const ENABLED = 'ultrasplit-reopen';
const TYPE = 'a(suib)';

export class SessionRestore {
    constructor(windows, owner) {
        this._windows = windows;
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

    claim(app) {
        return this._queue.claim(app?.get_id(), GLib.get_monotonic_time());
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
                if (extra)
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
        if (!this.enabled || this.frozen || this._queue.size || this._saveId)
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
        if (this.enabled) {
            for (const [w, state] of this._windows) {
                if (!state.key || w.skip_taskbar || !state.shown ||
                    w.get_monitor() !== Main.layoutManager.primaryIndex)
                    continue;
                rows.push([state.desktopId, state.slot, w.get_workspace()?.index() ?? -1,
                    w.minimized]);
            }
        }
        global.set_persistent_state(LIST, new GLib.Variant(TYPE, rows));
    }

    _freeze() {
        if (this.frozen || !this.enabled)
            return;
        this.frozen = true;
        this._stopRestore();
        this._save();
    }

    _stopRestore() {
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

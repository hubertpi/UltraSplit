import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import GObject from 'gi://GObject';
import St from 'gi://St';
import * as GnomeSession from 'resource:///org/gnome/shell/misc/gnomeSession.js';
import * as SystemActions from 'resource:///org/gnome/shell/misc/systemActions.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as PopupMenu from 'resource:///org/gnome/shell/ui/popupMenu.js';

function control(name, child) {
    return new St.Button({
        style_class: 'us-control', can_focus: true, accessible_name: name, child,
    });
}

// Keep GNOME's three live containers intact. Extensions can continue adding,
// removing and changing their own buttons using the normal panel API.
// A Clutter clone displays the same contents in the other slot. On pointer
// entry the real controls move there, retaining their native event handlers.
export class SharedPanel {
    constructor(slots) {
        this._slots = slots;
        this._panel = Main.panel;
        this._wasVisible = this._panel.visible;
        this._groups = [this._panel._leftBox, this._panel._centerBox, this._panel._rightBox];
        this._host = new St.BoxLayout({
            name: 'panel', style: 'background-color: transparent; padding: 0;',
        });
        this._panel.hide();
        for (const group of this._groups) {
            this._panel.remove_child(group);
            this._host.add_child(group);
        }

        this._copy = new Clutter.Clone({source: this._host});
        this._side = 1;
        slots[1].set_child(this._host);
        slots[0].set_child(this._copy);
        this._host.connect('notify::allocation', () => {
            // Resizing the other bar during allocation invalidates the layout.
            if (!this._resize) {
                this._resize = GLib.idle_add(GLib.PRIORITY_DEFAULT_IDLE, () => {
                    this._resize = 0;
                    this._copy.set_size(this._host.width, this._host.height);
                    return GLib.SOURCE_REMOVE;
                });
            }
        });
        slots.forEach((slot, side) => {
            slot.connect('notify::hover', () => {
                if (slot.hover && side !== this._side && !Main.panel.menuManager.activeMenu)
                    this._move(side);
            });
        });
    }

    keepVisible(covered) {
        // Keep the actual GNOME controls mapped when one taskbar disappears.
        if (covered[this._side] && !covered[1 - this._side])
            this._move(1 - this._side);
    }

    _move(side) {
        const old = this._side;
        this._side = side;
        this._slots[side].set_child(null);
        this._slots[old].set_child(null);
        this._slots[side].set_child(this._host);
        this._slots[old].set_child(this._copy);
    }

    destroy() {
        if (this._resize)
            GLib.Source.remove(this._resize);
        this._copy.destroy();
        for (const group of this._groups) {
            this._host.remove_child(group);
            this._panel.add_child(group);
        }
        this._host.destroy();
        this._panel.visible = this._wasVisible;
    }
}

export class SystemTray {
    constructor(bar) {
        const tray = new St.BoxLayout({style_class: 'us-tray'});
        bar.add_child(tray);
        this.slot = new St.Bin({reactive: true, track_hover: true});
        tray.add_child(this.slot);
        this.power = control('Settings and power', new St.Icon({
            icon_name: 'system-shutdown-symbolic', icon_size: 17,
        }));
        tray.add_child(this.power);
        this.menu = new PopupMenu.PopupMenu(this.power, 1, St.Side.BOTTOM);
        Main.uiGroup.add_child(this.menu.actor);
        this.menu.actor.hide();
        this._manager = new PopupMenu.PopupMenuManager(this.power);
        this._manager.addMenu(this.menu);
        this.power.connect('clicked', () => this.menu.toggle());

        this.menu.addSettingsAction('Settings', 'org.gnome.Settings.desktop');
        this.reopen = new PopupMenu.PopupSwitchMenuItem('Reopen apps at login', true);
        this.menu.addMenuItem(this.reopen);
        this.menu.addMenuItem(new PopupMenu.PopupSeparatorMenuItem());
        const actions = SystemActions.getDefault();
        const action = (name, icon, property, callback) => {
            const item = this.menu.addAction(name, callback, icon);
            actions.bind_property(property, item, 'visible', GObject.BindingFlags.SYNC_CREATE);
        };
        action('Lock', 'system-lock-screen-symbolic', 'can-lock-screen',
            () => actions.activateLockScreen());
        action('Switch User…', 'system-switch-user-symbolic', 'can-switch-user',
            () => actions.activateSwitchUser());
        // The default panel can hide logout on single-user systems. Respect
        // lockdown and request GNOME's normal confirmation dialog (mode 0).
        const lockdown = new Gio.Settings({schema_id: 'org.gnome.desktop.lockdown'});
        const logout = this.menu.addAction('Log Out…', () => {
            if (!lockdown.get_boolean('disable-log-out'))
                GnomeSession.SessionManager().LogoutAsync(0).catch(logError);
        }, 'system-log-out-symbolic');
        lockdown.bind('disable-log-out', logout, 'visible',
            Gio.SettingsBindFlags.GET | Gio.SettingsBindFlags.INVERT_BOOLEAN);
        action('Suspend', 'weather-clear-night-symbolic', 'can-suspend',
            () => actions.activateSuspend());
        action('Restart…', 'system-reboot-symbolic', 'can-restart',
            () => actions.activateRestart());
        action('Power Off…', 'system-shutdown-symbolic', 'can-power-off',
            () => actions.activatePowerOff());
    }

    destroy() {
        this.menu.destroy();
    }
}

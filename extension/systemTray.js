import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import GObject from 'gi://GObject';
import GnomeDesktop from 'gi://GnomeDesktop';
import St from 'gi://St';
import {formatTime} from 'resource:///org/gnome/shell/misc/dateUtils.js';
import * as GnomeSession from 'resource:///org/gnome/shell/misc/gnomeSession.js';
import * as SystemActions from 'resource:///org/gnome/shell/misc/systemActions.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as PopupMenu from 'resource:///org/gnome/shell/ui/popupMenu.js';

function control(name, child) {
    return new St.Button({
        style_class: 'us-control', can_focus: true, accessible_name: name, child,
    });
}

// Mirror the Shell's indicators without moving its actors or creating additional
// network, audio or power services. GNOME adds some indicators asynchronously.
function mirror(source) {
    const copy = source instanceof St.Icon
        ? new St.Icon({icon_size: 17})
        : new St.BoxLayout({style_class: 'us-indicators'});
    source.bind_property('visible', copy, 'visible', GObject.BindingFlags.SYNC_CREATE);
    if (source instanceof St.Icon) {
        source.bind_property('gicon', copy, 'gicon', GObject.BindingFlags.SYNC_CREATE);
    } else {
        const rebuild = () => {
            copy.destroy_all_children();
            for (const child of source.get_children()) {
                if (child instanceof St.Icon || child instanceof St.BoxLayout)
                    copy.add_child(mirror(child));
            }
        };
        source.connectObject('child-added', rebuild, 'child-removed', rebuild, copy);
        rebuild();
    }
    return copy;
}

export class SystemTray {
    constructor(bar) {
        const tray = new St.BoxLayout({style_class: 'us-tray'});
        bar.add_child(tray);
        const quick = Main.panel.statusArea.quickSettings;
        const icons = quick?._indicators ? mirror(quick._indicators)
            : new St.Icon({icon_name: 'emblem-system-symbolic', icon_size: 18});
        this.settings = control('Quick Settings', icons);
        this.settings.connect('clicked', () => this._popup('quickSettings', this.settings));
        tray.add_child(this.settings);

        const stack = new St.BoxLayout({orientation: Clutter.Orientation.VERTICAL});
        const time = new St.Label({style_class: 'us-clock', x_align: Clutter.ActorAlign.CENTER});
        const date = new St.Label({style_class: 'us-date', x_align: Clutter.ActorAlign.CENTER});
        stack.add_child(time);
        stack.add_child(date);
        this.clock = control('Calendar and notifications', stack);
        this.clock.connect('clicked', () => this._popup('dateMenu', this.clock));
        tray.add_child(this.clock);
        this._wallClock = new GnomeDesktop.WallClock();
        const update = () => {
            time.text = formatTime(new Date(), {timeOnly: true});
            date.text = GLib.DateTime.new_now_local().format('%a, %b %e');
            this.clock.accessible_name = time.text + ', ' + date.text;
        };
        this._wallClock.connectObject('notify::clock', update, this.clock);
        update();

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

    _popup(role, button) {
        const menu = Main.panel.statusArea[role]?.menu;
        if (!menu)
            return;
        // Reuse GNOME's actual menu. Each subsequent open resets the anchor
        // to the original panel button, including opens from the top panel.
        if (menu.open()) {
            menu._boxPointer.setPosition(button, 1);
            this._active = menu;
        }
    }

    destroy() {
        if (this._active?.isOpen)
            this._active.close({animate: false});
        this.menu.destroy();
        this._wallClock = null;
    }
}

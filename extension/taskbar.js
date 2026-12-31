import Clutter from 'gi://Clutter';
import GLib from 'gi://GLib';
import St from 'gi://St';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';

import * as AppFavorites from 'resource:///org/gnome/shell/ui/appFavorites.js';
import {AppMenu} from 'resource:///org/gnome/shell/ui/appMenu.js';
import * as PopupMenu from 'resource:///org/gnome/shell/ui/popupMenu.js';
import {SystemTray} from './systemTray.js';

const center = Clutter.ActorAlign.CENTER;

export class Taskbar {
    constructor(openOverview, launch, snap) {
        this.actor = new St.BoxLayout({style_class: 'us-bar'});
        this._tasks = new Map();
        const start = new St.Button({
            style_class: 'us-start', can_focus: true,
            accessible_name: 'Activities Overview',
            child: new St.Icon({icon_name: 'view-app-grid-symbolic', icon_size: 22}),
        });
        this.actor.add_child(start);
        this._launch = launch;
        this._snap = snap;
        this._manager = new PopupMenu.PopupMenuManager(this.actor);
        this._pins = new St.BoxLayout({style_class: 'us-pins'});
        this._favorites = AppFavorites.getAppFavorites();
        this._favorites.connectObject('changed', () => this._updatePins(), this.actor);
        this._updatePins();
        this._row = new St.BoxLayout({style_class: 'us-row', x_expand: true});
        this._row.add_child(this._pins);
        const tasks = new St.ScrollView({
            x_expand: true, overlay_scrollbars: true,
            hscrollbar_policy: St.PolicyType.EXTERNAL,
            vscrollbar_policy: St.PolicyType.NEVER,
        });
        tasks.set_child(this._row);
        const adjust = tasks.hadjustment;
        const arrow = (direction, name) => {
            const button = new St.Button({
                style_class: 'us-control', can_focus: true, visible: false,
                accessible_name: name,
                child: new St.Icon({
                    icon_name: direction < 0 ? 'go-previous-symbolic' : 'go-next-symbolic',
                    icon_size: 16,
                }),
            });
            button.connect('clicked', () => {
                adjust.value += direction * Math.max(100, adjust.page_size * 0.8);
            });
            return button;
        };
        const prev = arrow(-1, 'Previous windows');
        const next = arrow(1, 'More windows');
        const overflow = () => {
            const show = adjust.upper > adjust.page_size + 1;
            prev.visible = next.visible = show;
            prev.reactive = adjust.value > 0;
            next.reactive = adjust.value + adjust.page_size < adjust.upper;
        };
        // Changing child visibility during allocation invalidates the bar's layout.
        let pending = 0;
        const schedule = () => {
            if (pending)
                return;
            pending = GLib.idle_add(GLib.PRIORITY_DEFAULT_IDLE, () => {
                pending = 0;
                overflow();
                return GLib.SOURCE_REMOVE;
            });
        };
        adjust.connectObject('notify::upper', schedule, 'notify::page-size', schedule,
            'notify::value', schedule, tasks);
        this._stopOverflow = () => {
            adjust.disconnectObject(tasks);
            if (pending)
                GLib.Source.remove(pending);
        };
        this.actor.add_child(prev);
        this.actor.add_child(tasks);
        this.actor.add_child(next);
        this.tray = new SystemTray(this.actor);

        start.connect('clicked', openOverview);
    }

    _contextMenu(button, app, w = null) {
        const native = app && !app.is_window_backed();
        if (!native && !w)
            return;
        if (!button._appMenu) {
            const menu = native
                ? new AppMenu(button, St.Side.BOTTOM, {favoritesSection: true})
                : new PopupMenu.PopupMenu(button, 0.5, St.Side.BOTTOM);
            Main.uiGroup.add_child(menu.actor);
            menu.actor.hide();
            if (native)
                menu.setApp(app);
            if (w) {
                const snap = new PopupMenu.PopupMenuItem('Snap Layouts…');
                snap.add_child(new St.Label({text: 'Super+Z', x_expand: true,
                    x_align: Clutter.ActorAlign.END, opacity: 155}));
                menu.addMenuItem(snap, 0);
                snap.connect('activate', () => {
                    menu.close({animate: false});
                    this._snap.open(w);
                });
                button._snapItem = snap;
            }
            this._manager.addMenu(menu);
            button.connect('destroy', () => menu.destroy());
            button._appMenu = menu;
        }
        if (w)
            button._snapItem.setSensitive(!w.is_fullscreen() && (w.allows_resize() || w.is_maximized()));
        button._appMenu.toggle();
    }

    _updatePins() {
        this._pins.destroy_all_children();
        for (const app of this._favorites.getFavorites()) {
            const button = new St.Button({
                style_class: 'us-pin', can_focus: true,
                button_mask: St.ButtonMask.PRIMARY | St.ButtonMask.SECONDARY | St.ButtonMask.MIDDLE,
                accessible_name: app.get_name(), child: app.create_icon_texture(24),
            });
            button.connect('clicked', (_, mouse) => {
                if (mouse === Clutter.BUTTON_SECONDARY)
                    this._contextMenu(button, app);
                else
                    this._launch(app, mouse === Clutter.BUTTON_MIDDLE);
            });
            this._pins.add_child(button);
        }
    }

    sync(windows, tracker) {
        const visible = new Set(windows);
        for (const [w, button] of this._tasks) {
            if (!visible.has(w)) {
                button.destroy();
                this._tasks.delete(w);
            }
        }
        for (const w of windows) {
            const app = tracker.get_window_app(w);
            let button = this._tasks.get(w);
            if (!button || button._app !== app) {
                button?.destroy();
                const row = new St.BoxLayout({style_class: 'us-row'});
                row.add_child(app?.create_icon_texture(23) ??
                    new St.Icon({icon_name: 'application-x-executable-symbolic', icon_size: 23}));
                const title = new St.Label({y_align: center, style_class: 'us-title'});
                row.add_child(title);
                button = new St.Button({
                    style_class: 'us-task', child: row, can_focus: true,
                    button_mask: St.ButtonMask.PRIMARY | St.ButtonMask.SECONDARY,
                });
                button._app = app;
                const rename = () => {
                    title.text = w.title || app?.get_name() || 'Window';
                    button.accessible_name = title.text;
                };
                w.connectObject('notify::title', rename, button);
                rename();
                button.connect('clicked', (_, mouse) => {
                    if (mouse === Clutter.BUTTON_SECONDARY)
                        this._contextMenu(button, app, w);
                    else if (w.has_focus() && !w.minimized)
                        w.minimize();
                    else
                        Main.activateWindow(w);
                });
                this._row.add_child(button);
                this._tasks.set(w, button);
            }
            button.checked = w.has_focus();
            button.opacity = w.minimized ? 155 : 255;
        }
    }

    destroy() {
        this._stopOverflow();
        this.tray.destroy();
        this.actor.destroy();
        this._tasks.clear();
    }
}

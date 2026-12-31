import Clutter from 'gi://Clutter';
import GLib from 'gi://GLib';
import Shell from 'gi://Shell';
import St from 'gi://St';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import * as PopupMenu from 'resource:///org/gnome/shell/ui/popupMenu.js';

import {SystemTray} from './systemTray.js';

const center = Clutter.ActorAlign.CENTER;

export class Taskbar {
    constructor(launch) {
        this.actor = new St.BoxLayout({style_class: 'us-bar'});
        this._tasks = new Map();
        this._launch = launch;
        const start = new St.Button({
            style_class: 'us-start', can_focus: true,
            accessible_name: 'Applications',
            child: new St.Icon({icon_name: 'view-app-grid-symbolic', icon_size: 22}),
        });
        this.actor.add_child(start);
        this._row = new St.BoxLayout({style_class: 'us-row', x_expand: true});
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

        this.menu = new PopupMenu.PopupMenu(start, 0.1, St.Side.BOTTOM);
        Main.uiGroup.add_child(this.menu.actor);
        this.menu.actor.hide();
        this._manager = new PopupMenu.PopupMenuManager(start);
        this._manager.addMenu(this.menu);
        start.connect('clicked', () => this.menu.toggle());
        const content = new St.BoxLayout({
            style_class: 'us-content', orientation: Clutter.Orientation.VERTICAL,
        });
        this.menu.box.add_child(content);
        this._search = new St.Entry({
            hint_text: 'Search applications', can_focus: true,
            primary_icon: new St.Icon({icon_name: 'system-search-symbolic'}),
        });
        content.add_child(this._search);
        this._scroll = new St.ScrollView({style_class: 'us-scroll'});
        this._list = new St.BoxLayout({orientation: Clutter.Orientation.VERTICAL});
        this._scroll.set_child(this._list);
        content.add_child(this._scroll);
        this._search.clutter_text.connect('text-changed', () => this._filter());
        this._search.clutter_text.connect('activate', () => {
            if (this._first)
                this._open(this._first);
        });
        this.menu.connect('open-state-changed', (_, open) => {
            if (!open)
                return;
            const system = Shell.AppSystem.get_default();
            this._apps = system.get_installed().filter(info => info.should_show())
                .map(info => system.lookup_app(info.get_id())).filter(Boolean)
                .sort((a, b) => a.get_name().localeCompare(b.get_name()));
            this._search.set_text('');
            this._filter();
            this._search.grab_key_focus();
        });
    }

    _open(app) {
        this.menu.close();
        this._launch(app);
    }

    _filter() {
        const query = this._search.get_text().trim().toLocaleLowerCase();
        this._list.destroy_all_children();
        this._scroll.vadjustment.value = 0;
        this._first = null;
        for (const app of this._apps) {
            if (!app.get_name().toLocaleLowerCase().includes(query))
                continue;
            this._first ??= app;
            const row = new St.BoxLayout({style_class: 'us-row'});
            row.add_child(app.create_icon_texture(26));
            row.add_child(new St.Label({text: app.get_name(), y_align: center}));
            const item = new St.Button({
                style_class: 'us-item', child: row, can_focus: true,
                x_align: Clutter.ActorAlign.FILL, accessible_name: app.get_name(),
            });
            item.connect('clicked', () => this._open(app));
            this._list.add_child(item);
        }
        if (!this._first)
            this._list.add_child(new St.Label({text: 'No matching applications'}));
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
                button = new St.Button({style_class: 'us-task', child: row, can_focus: true});
                button._app = app;
                const rename = () => {
                    title.text = w.title || app?.get_name() || 'Window';
                    button.accessible_name = title.text;
                };
                w.connectObject('notify::title', rename, button);
                rename();
                button.connect('clicked', () => {
                    if (w.has_focus() && !w.minimized)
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
        this.menu.destroy();
        this.actor.destroy();
        this._tasks.clear();
    }
}

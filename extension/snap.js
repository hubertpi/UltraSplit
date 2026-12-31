import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Meta from 'gi://Meta';
import Shell from 'gi://Shell';
import St from 'gi://St';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';
import {layouts, maximizePoint, zones} from './layouts.js';

const vertical = Clutter.Orientation.VERTICAL;
const clamp = (n, low, high) => Math.max(low, Math.min(n, high));

export class SnapPicker {
    constructor(windows) {
        this._windows = windows;
        this._prefs = new Gio.Settings({schema_id: 'org.gnome.desktop.wm.preferences'});
        this._preview = new St.Widget({style_class: 'us-preview', visible: false});
        this._popup = new St.BoxLayout({
            orientation: vertical, style_class: 'us-picker', visible: false,
            reactive: true, can_focus: true,
        });
        Main.layoutManager.addTopChrome(this._preview);
        Main.layoutManager.addTopChrome(this._popup);
        const keys = new Clutter.KeyController();
        keys.connect('key-press', () => this._key(keys.get_key()[1]));
        this._popup.add_action(keys);
        const outside = new Clutter.ClickGesture({recognize_on_press: true});
        outside.connect('may-recognize', () => {
            const [x, y] = global.get_pointer();
            return !this._inside(x, y);
        });
        outside.connect('recognize', () => this.close());
        this._popup.add_action(outside);
        this._popup.add_child(new St.Label({text: 'Snap Layouts', style_class: 'us-snap-title'}));
        this._grid = new St.BoxLayout({orientation: vertical, style_class: 'us-snap-grid'});
        this._popup.add_child(this._grid);
        this._status = new St.Label({style_class: 'us-snap-status'});
        this._popup.add_child(this._status);

        this._binding = global.display.grab_accelerator('<Super>z', Meta.KeyBindingFlags.NONE);
        if (this._binding) {
            this._name = Meta.external_binding_name_for_action(this._binding);
            Main.wm.allowKeybinding(this._name, Shell.ActionMode.NORMAL);
            global.display.connectObject('accelerator-activated', (_, action) => {
                if (action === this._binding)
                    this.open(global.display.focus_window);
            }, this._popup);
        } else {
            console.warn('UltraSplit: Super+Z is already in use');
        }
        global.display.connectObject(
            'workareas-changed', () => this.close(),
            'grab-op-begin', () => this.close(), this._popup);
        Main.overview.connectObject('showing', () => this.close(), this._popup);
        Main.layoutManager.connectObject('monitors-changed', () => this.close(), this._popup);
        global.workspace_manager.connectObject('active-workspace-changed',
            () => this.close(), this._popup);
        // Wait for a pause instead of polling the pointer throughout the day.
        this._idle = global.backend.get_core_idle_monitor();
        this._watch = this._idle.add_idle_watch(400, () => this._hover());
    }

    _eligible(w) {
        return this._windows.has(w) && !w.is_fullscreen() && !w.skip_taskbar &&
            w.get_monitor() === Main.layoutManager.primaryIndex &&
            (w.allows_resize() || w.is_maximized());
    }

    _inside(x, y, margin = 0) {
        const box = this._popup;
        return x >= box.x - margin && x < box.x + box.width + margin &&
            y >= box.y - margin && y < box.y + box.height + margin;
    }

    _hover() {
        if (this._grab)
            return;
        const w = global.display.focus_window;
        const [x, y, mask] = global.get_pointer();
        if (Main.actionMode !== Shell.ActionMode.NORMAL || global.display.is_grabbed() ||
            !this._eligible(w) || w.minimized || Main.overview.visible) {
            this.close();
            return;
        }
        if (this._target) {
            if (this._target !== w || (!this._inside(x, y, 9) &&
                (Math.abs(x - this._origin.x) > 22 * this._scale ||
                 Math.abs(y - this._origin.y) > 28 * this._scale)))
                this.close();
            return;
        }
        const state = this._windows.get(w);
        if (!w.can_maximize() || (!w.decorated && !state.browser && !w.get_gtk_application_id()))
            return;
        const scale = St.ThemeContext.get_for_stage(global.stage).scale_factor;
        const frame = w.get_frame_rect();
        if (y < frame.y || y > frame.y + 37 * scale ||
            mask & (Clutter.ModifierType.BUTTON1_MASK | Clutter.ModifierType.BUTTON3_MASK)) {
            return;
        }
        const point = maximizePoint(frame, this._prefs.get_string('button-layout'), scale, state.browser);
        if (!point || Math.abs(x - point.x) > 14 * scale || Math.abs(y - point.y) > 13 * scale ||
            !w.has_focus()) {
            return;
        }
        this.open(w, point);
    }

    open(w, origin = null) {
        this.close();
        if (!this._eligible(w) || Main.overview.visible)
            return;
        this._target = w;
        this._origin = origin;
        this._scale = St.ThemeContext.get_for_stage(global.stage).scale_factor;
        this._area = w.get_work_area_for_monitor(w.get_monitor());
        this._popup.show();
        this._status.text = 'Choose a zone';
        this._build(w);
        const frame = w.get_frame_rect();
        const area = this._area;
        const [, , width, height] = this._popup.get_preferred_size();
        const cx = origin?.x ?? (w.minimized ? global.get_pointer()[0] : frame.x + frame.width / 2);
        const top = origin ? origin.y + 24 * this._scale : Math.max(frame.y, area.y) + 60 * this._scale;
        this._popup.set_position(
            clamp(Math.round(cx - width / 2), area.x, area.x + area.width - width),
            clamp(Math.round(top), area.y, area.y + area.height - height));
        w.connectObject('unmanaged', () => this.close(),
            'notify::fullscreen', () => this.close(),
            'position-changed', () => this.close(),
            'size-changed', () => this.close(), this._popup);
        if (origin) {
            this._poll = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 100, () => {
                this._hover();
                return this._target ? GLib.SOURCE_CONTINUE : GLib.SOURCE_REMOVE;
            });
        } else {
            this._grab = Main.pushModal(this._popup);
            this._select(this._cells.findIndex(cell => cell.enabled));
        }
    }

    _build(w) {
        this._grid.destroy_all_children();
        this._cells = [];
        this._selected = -1;
        const [known, minWidth, minHeight] = w.get_min_size();
        const scale = this._scale;
        const mini = {x: 0, y: 0, width: 108 * scale, height: 58 * scale};
        let row;
        layouts.forEach((layout, i) => {
            if (i % 3 === 0) {
                row = new St.BoxLayout({style_class: 'us-snap-row'});
                this._grid.add_child(row);
            }
            const card = new St.BoxLayout({orientation: vertical, style_class: 'us-snap-card'});
            row.add_child(card);
            const diagram = new St.Widget({layout_manager: new Clutter.FixedLayout(),
                width: mini.width, height: mini.height});
            card.add_child(diagram);
            card.add_child(new St.Label({text: layout.name, style_class: 'us-snap-label',
                x_align: Clutter.ActorAlign.CENTER}));
            const targets = zones(layout, this._area);
            zones(layout, mini).forEach((rect, j) => {
                const target = targets[j];
                const enabled = !known || (target.width >= minWidth && target.height >= minHeight);
                const index = this._cells.length;
                const button = new St.Button({
                    style_class: 'us-zone', reactive: enabled, track_hover: enabled,
                    accessible_name: layout.name + ' ' + (j + 1),
                    opacity: enabled ? 255 : 65,
                });
                button.set_position(rect.x + scale, rect.y + scale);
                button.set_size(rect.width - 2 * scale, rect.height - 2 * scale);
                diagram.add_child(button);
                this._cells.push({button, target, enabled, layout: i});
                button.connect('notify::hover', () => {
                    if (button.hover)
                        this._select(index);
                    else if (this._selected === index && !this._grab)
                        this._select(-1);
                });
                button.connect('clicked', () => this._apply(index));
            });
        });
    }

    _select(index) {
        this._cells[this._selected]?.button.remove_style_pseudo_class('selected');
        this._selected = index;
        const cell = this._cells[index];
        if (!cell?.enabled) {
            this._preview.hide();
            this._status.text = 'Choose a zone';
            return;
        }
        const r = cell.target;
        cell.button.add_style_pseudo_class('selected');
        this._status.text = layouts[cell.layout].name + '   ·   ' + r.width + ' × ' + r.height;
        this._preview.set_position(r.x, r.y);
        this._preview.set_size(r.width, r.height);
        this._preview.show();
    }

    _key(symbol) {
        if (symbol === Clutter.KEY_Escape) {
            this.close();
        } else if (symbol === Clutter.KEY_Return || symbol === Clutter.KEY_KP_Enter ||
            symbol === Clutter.KEY_space) {
            this._apply(this._selected);
        } else {
            const back = symbol === Clutter.KEY_Left || symbol === Clutter.KEY_Up ||
                symbol === Clutter.KEY_ISO_Left_Tab;
            if (!back && ![Clutter.KEY_Right, Clutter.KEY_Down, Clutter.KEY_Tab].includes(symbol))
                return Clutter.EVENT_PROPAGATE;
            const n = this._cells.length;
            let next = this._selected;
            for (let i = 0; i < n; i++) {
                next = (next + (back ? -1 : 1) + n) % n;
                if (this._cells[next].enabled) {
                    this._select(next);
                    break;
                }
            }
        }
        return Clutter.EVENT_STOP;
    }

    _apply(index) {
        const cell = this._cells[index];
        const w = this._target;
        if (!cell?.enabled || !this._eligible(w))
            return;
        const r = cell.target;
        this._windows.get(w).cancelRestore();
        this.close();
        Main.activateWindow(w);
        if (w.maximized_horizontally || w.maximized_vertically)
            w.unmaximize();
        w.move_resize_frame(true, r.x, r.y, r.width, r.height);
    }

    close() {
        if (this._poll) {
            GLib.Source.remove(this._poll);
            this._poll = 0;
        }
        if (!this._target)
            return;
        this._target.disconnectObject(this._popup);
        this._target = null;
        if (this._grab) {
            Main.popModal(this._grab);
            this._grab = null;
        }
        this._preview.hide();
        this._popup.hide();
    }

    destroy() {
        this._idle.remove_watch(this._watch);
        this.close();
        if (this._binding) {
            Main.wm.allowKeybinding(this._name, Shell.ActionMode.NONE);
            global.display.ungrab_accelerator(this._binding);
        }
        this._popup.destroy();
        this._preview.destroy();
    }
}

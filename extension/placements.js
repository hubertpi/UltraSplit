import GLib from 'gi://GLib';
import {half} from './geometry.js';

// GNOME persists this typed dictionary across sessions. Keys are desktop
// IDs plus a slot, never window titles, documents or command lines.
const KEY = 'ultrasplit-placements-v1';
const TYPE = 'a{s(ibbiiiiii)}';

export class Placements {
    constructor() {
        this._records = global.get_persistent_state(TYPE, KEY)?.deepUnpack() ?? {};
        this._used = new Set();
        this._pending = 0;
    }

    attach(state, app, preferred = 0) {
        const id = app?.get_id();
        if (!id?.endsWith('.desktop') || app.is_window_backed())
            return null;
        let slot = preferred;
        while (this._used.has(id + ':' + slot))
            slot++;
        state.desktopId = id;
        state.slot = slot;
        state.key = id + ':' + slot;
        this._used.add(state.key);
        return this.lookup(id, slot);
    }

    lookup(id, slot) {
        const entry = this._records[id + ':' + slot];
        if (!entry)
            return null;
        const [side, maximized, wide, x, y, width, height, oldWidth, oldHeight] = entry;
        return {side, maximized, wide, x, y, width, height, oldWidth, oldHeight};
    }

    release(state) {
        this._used.delete(state.key);
    }

    save(w, state) {
        if (!state.key || w.is_fullscreen() || !state.shown || w.skip_taskbar ||
            w.get_monitor() !== state.monitor || state.monitor < 0)
            return;
        const r = w.get_frame_rect();
        const area = w.get_work_area_for_monitor(state.monitor);
        if (!r.width || !r.height || !area.width || !area.height)
            return;
        const entry = [state.side, w.is_maximized(), Boolean(state.wide),
            r.x - area.x, r.y - area.y, r.width, r.height, area.width, area.height];
        if (entry.every((v, i) => v === this._records[state.key]?.[i]))
            return;
        this._records[state.key] = entry;
        if (!this._pending) {
            this._pending = GLib.timeout_add(GLib.PRIORITY_DEFAULT, 500, () => {
                this._pending = 0;
                this._write();
                return GLib.SOURCE_REMOVE;
            });
        }
    }

    _write() {
        global.set_persistent_state(KEY, new GLib.Variant(TYPE, this._records));
    }

    destroy() {
        if (this._pending) {
            GLib.Source.remove(this._pending);
            this._write();
        }
    }
}

export function restoreFrame(saved, area, side) {
    const width = Math.min(area.width, Math.round(saved.width * area.width / saved.oldWidth));
    const height = Math.min(area.height, Math.round(saved.height * area.height / saved.oldHeight));
    const dx = half(area, side).x - half(area, saved.side).x;
    const x = Math.round(saved.x * area.width / saved.oldWidth) + dx;
    const y = Math.round(saved.y * area.height / saved.oldHeight);
    return {
        x: area.x + Math.max(0, Math.min(x, area.width - width)),
        y: area.y + Math.max(0, Math.min(y, area.height - height)),
        width, height,
    };
}

// Time is monotonic microseconds. Give autostart and apps that restore their
// own windows a chance to claim slots before asking for additional windows.
const SETTLE = 2_000_000;
const TIMEOUT = 15_000_000;

export class RestoreQueue {
    constructor(rows = []) {
        this._groups = new Map();
        for (const [id, slot, workspace, minimized] of rows) {
            if (!id.endsWith('.desktop') || id.includes('/'))
                continue;
            if (!this._groups.has(id))
                this._groups.set(id, {rows: [], ready: 0, deadline: 0, seen: false});
            this._groups.get(id).rows.push({slot, workspace, minimized});
        }
    }

    get size() {
        return this._groups.size;
    }

    drop(id) {
        this._groups.delete(id);
    }

    take(id) {
        const rows = this._groups.get(id)?.rows;
        this.drop(id);
        return rows;
    }

    claim(id, now) {
        const group = this._groups.get(id);
        if (!group)
            return null;
        const row = group.rows.shift();
        group.seen = true;
        group.deadline = 0;
        group.ready = now + SETTLE;
        if (!group.rows.length)
            this.drop(id);
        return row;
    }

    next(now, lookup) {
        for (const [id, group] of this._groups) {
            if (now < group.ready)
                continue;
            if (group.deadline) {
                if (now >= group.deadline)
                    this.drop(id);
                continue;
            }
            const entry = lookup(id);
            if (!entry || (group.seen && (!entry.multi || !entry.open))) {
                this.drop(id);
                continue;
            }
            group.deadline = now + TIMEOUT;
            // An existing window may be waiting for its first 'shown' signal.
            if (entry.starting || (entry.open && !group.seen))
                continue;
            return {id, app: entry.app, extra: group.seen};
        }
        return null;
    }
}

// Match the whole batch before assigning any slots. An early, untitled
// window must not take a later window's exact match.
export function matchWindows(windows, rows) {
    const pairs = [];
    for (const win of windows) {
        for (const row of rows) {
            const exact = Boolean(win.hash && win.hash === row.hash);
            const distance = row.frame
                ? win.frame.reduce((sum, n, i) => sum + Math.abs(n - row.frame[i]), 0)
                : Infinity;
            pairs.push({win, row, exact, distance});
        }
    }
    pairs.sort((a, b) => b.exact - a.exact || a.distance - b.distance);
    const matches = new Map();
    const used = new Set();
    for (const {win, row} of pairs) {
        if (!matches.has(win) && !used.has(row)) {
            matches.set(win, row);
            used.add(row);
        }
    }
    return matches;
}

// Round shared boundaries once so a row covers the entire work area even
// when the monitor's logical width is not divisible by three or four.
export const layouts = [
    {name: 'Thirds', columns: [1, 1, 1]},
    {name: 'Quarters', columns: [1, 1, 1, 1]},
    {name: 'Grid', columns: [1, 1], rows: 2},
    {name: 'Center focus', columns: [1, 2, 1]},
    {name: 'Wide left', columns: [2, 1]},
    {name: 'Wide right', columns: [1, 2]},
];

export function zones({columns, rows = 1}, area) {
    const total = columns.reduce((sum, n) => sum + n, 0);
    const result = [];
    for (let row = 0; row < rows; row++) {
        const top = Math.floor(row * area.height / rows);
        const bottom = Math.floor((row + 1) * area.height / rows);
        let offset = 0;
        for (const units of columns) {
            const left = Math.floor(offset * area.width / total);
            offset += units;
            const right = Math.floor(offset * area.width / total);
            result.push({
                x: area.x + left, y: area.y + top,
                width: right - left, height: bottom - top,
            });
        }
    }
    return result;
}

// Client-drawn controls are not individual Mutter actors. Restrict the
// estimate to a narrow area around the expected center of the button.
export function maximizePoint(frame, layout, scale, browser) {
    const [left, right = ''] = layout.split(':');
    const pitch = (browser ? 44 : 36) * scale;
    for (const [fromRight, group] of [[false, left], [true, right]]) {
        const names = group.split(',').filter(Boolean);
        if (fromRight)
            names.reverse();
        const index = names.indexOf('maximize');
        if (index < 0)
            continue;
        const inset = (index + 0.5) * pitch + (browser ? 0 : 5 * scale);
        return {
            x: frame.x + (fromRight ? frame.width - inset : inset),
            y: frame.y + (browser ? 19 : 22) * scale,
        };
    }
    return null;
}

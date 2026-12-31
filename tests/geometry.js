import {centeredX, half, sideOf} from '../extension/geometry.js';

function check(value, description) {
    if (!value)
        throw new Error(description);
}

for (const width of [5120, 2560, 3413, 1919]) {
    for (const x of [-5120, 0, 1440]) {
        const area = {x, y: 32, width, height: 1362};
        const l = half(area, 0);
        const r = half(area, 1);
        check(l.x === x && l.x + l.width === r.x, 'No gap');
        check(r.x + r.width === x + width, 'Full coverage');
        check(r.width - l.width === width % 2, 'Odd width');
        for (const side of [0, 1]) {
            const zone = half(area, side);
            check(zone.y === area.y && zone.height === area.height, 'Keep panel space');
            check(sideOf(area, zone) === side, 'Correct half');
            check(sideOf(area, area, side) === side, 'Preserve side at center');
            const rect = {x: centeredX(area, side, 670), width: 670};
            check(sideOf(area, rect) === side, 'Launch on requested side');
        }
    }
}
print('Geometry checks passed');

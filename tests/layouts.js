import {layouts, maximizePoint, zones} from '../extension/layouts.js';

function check(ok, detail) {
    if (!ok)
        throw new Error(detail);
}

check(layouts.length === 6, 'Six layouts');
check(layouts.map(l => zones(l, {width: 5120, height: 1394}).length).join() === '3,4,4,3,2,2',
    '18 zones without a two-half layout');
for (const [x, y, width, height] of [[0, 0, 5120, 1394], [-1711, 32, 1711, 901],
    [120, -845, 1921, 845], [0, 0, 108, 58]]) {
    for (const layout of layouts) {
        const rectangles = zones(layout, {x, y, width, height});
        let pixels = 0;
        for (const [i, r] of rectangles.entries()) {
            check(r.x >= x && r.y >= y && r.x + r.width <= x + width &&
                r.y + r.height <= y + height, 'Inside work area');
            pixels += r.width * r.height;
            for (const q of rectangles.slice(i + 1)) {
                check(q.x >= r.x + r.width || q.y >= r.y + r.height ||
                    r.x >= q.x + q.width || r.y >= q.y + q.height, 'No overlap');
            }
        }
        check(pixels === width * height, 'No missing pixels');
    }
}
const area = {x: 0, y: 0, width: 5120, height: 1394};
check(zones(layouts[3], area).map(r => r.width).join() === '1280,2560,1280', 'Center focus');
check(zones(layouts[4], area)[0].width === 3413, 'Wide left');
check(zones(layouts[5], area)[1].width === 3414, 'Wide right');
check(maximizePoint(area, ':minimize,maximize,close', 1, false).x === 5061, 'GTK right');
check(maximizePoint(area, 'close,maximize,minimize:', 2, true).x === 132, 'Browser left');
check(maximizePoint(area, ':close', 1, false) === null, 'No maximize button');
print('Layout checks passed');

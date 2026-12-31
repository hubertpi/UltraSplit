// Shell coordinates are logical pixels. Give the extra pixel to the right.
export function half(area, side) {
    const middle = Math.floor(area.width / 2);
    return {
        x: area.x + (side ? middle : 0),
        y: area.y,
        width: side ? area.width - middle : middle,
        height: area.height,
    };
}

export function sideOf(area, rect, fallback = 0) {
    const offset = 2 * (rect.x - area.x) + rect.width - area.width;
    return offset === 0 ? fallback : Number(offset > 0);
}

export function centeredX(area, side, width) {
    const zone = half(area, side);
    return zone.x + Math.floor((zone.width - width) / 2);
}

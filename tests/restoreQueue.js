import {RestoreQueue} from '../extension/restoreQueue.js';

function check(ok, message) {
    if (!ok)
        throw new Error(message);
}

const a = 'test.a.desktop';
const b = 'test.b.desktop';
const available = () => ({open: false, multi: true, starting: false});
const multi = () => ({...available(), open: true});
const rows = [[a, 2, 1, true], [a, 4, 0, false], [b, 0, 0, false]];
const queue = new RestoreQueue(rows);
check(queue.next(0, available).id === a, 'First launch');
check(queue.next(1, available).id === b, 'Pending launch does not block another app');
check(!queue.next(2, available), 'No launch loop');
const first = queue.claim(a, 3);
check(first.slot === 2 && first.workspace === 1 && first.minimized, 'Restore sparse slots');
check(!queue.next(100, multi), 'Wait for app-managed windows');
check(queue.next(3_000_000, multi).extra, 'Request another supported window');
check(queue.claim(a, 3_000_100).slot === 4, 'Use next saved slot');
check(!queue.next(20_000_000, available) && !queue.size, 'Give up without retrying');

const autostart = new RestoreQueue(rows);
autostart.claim(a, 1);
autostart.claim(a, 2);
check(!autostart.next(3, () => null) && !autostart.size, 'Autostart and removed app');
for (const entry of [{...multi(), multi: false}, available()]) {
    const q = new RestoreQueue(rows.slice(0, 2));
    q.claim(a, 0);
    check(!q.next(5_000_000, () => entry) && !q.size,
        'Do not relaunch a single-instance app or a window the user closed');
}
for (const entry of [multi(), {...available(), starting: true}]) {
    const q = new RestoreQueue(rows.slice(0, 1));
    check(!q.next(0, () => entry), 'Wait for a window already opening');
    q.claim(a, 10_000);
    check(!q.size, 'Already opening app satisfies request');
}
print('Session restore checks passed');

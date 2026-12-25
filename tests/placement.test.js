import assert from 'node:assert/strict';
import { after, afterEach, test } from 'node:test';
import { closeBrowser, local, open } from './harness.js';

let ht;
afterEach(async () => {
    const errors = ht?.errors ?? [];
    await ht?.close();
    assert.deepEqual(errors, []);
});
after(closeBrowser);

const near = (actual, expected, tolerance = 2) => assert.ok(Math.abs(actual - expected) <= tolerance, `${actual} is not close to ${expected}`);

test('over the card: opens on screen and scrolls along', async () => {
    ht = await open();
    await ht.openPreview('m0');
    const before = await ht.box();
    assert.ok(before.x >= 8 && before.y >= 8);
    await ht.tab.evaluate(() => window.scrollTo(0, 120));
    await ht.sleep(500);
    near((await ht.box()).y, before.y - 120);
});

test('over the card, stops at the edge', async () => {
    ht = await open({ pinToViewport: true });
    await ht.openPreview('m0');
    await ht.tab.evaluate(() => window.scrollTo(0, 1500));
    await ht.sleep(500);
    near((await ht.box()).y, 8);
});

test('over the card, stays where it opened', async () => {
    ht = await open({ positioningMode: 'Custom' });
    await ht.openPreview('m0');
    const before = await ht.box();
    await ht.tab.evaluate(() => window.scrollTo(0, 120));
    await ht.sleep(500);
    near((await ht.box()).y, before.y);
});

for (const [place, check] of Object.entries({
    TopLeft: box => { near(box.x, 38.4); near(box.y, 24); },
    TopRight: box => { near(box.x + box.width, 1241.6); near(box.y, 24); },
    BottomLeft: box => { near(box.x, 38.4); near(box.y + box.height, 776); },
    BottomRight: box => { near(box.x + box.width, 1241.6); near(box.y + box.height, 776); },
    Center: box => { near(box.x + box.width / 2, 640); near(box.y + box.height / 2, 400); },
})) {
    test(`fixed place: ${place}`, async () => {
        ht = await open({ positioningMode: 'Center', fixedPosition: place });
        await ht.openPreview('m2');
        check(await ht.box());
    });
}

test('a fixed size is used as it is, but never larger than the window', async () => {
    ht = await open({ sizingMode: 'Manual', width: 500, height: 200 });
    await ht.openPreview();
    let box = await ht.box();
    near(box.width, 500);
    near(box.height, 200);
    await ht.close();
    ht = await open({ sizingMode: 'Manual', width: 1920, height: 1080 });
    await ht.openPreview();
    box = await ht.box();
    assert.ok(box.width <= 1280 * 0.95 + 1 && box.height <= 800 * 0.95 + 1);
    near(box.width / box.height, 16 / 9, 0.02);
});

test('keeps its size when Jellyfin redraws the card (#27)', async () => {
    ht = await open({}, { trailers: { m2: [local('a'), local('b')] } });
    await ht.openPreview('m2');
    const before = await ht.box();
    await ht.redrawCard('m2');
    await ht.tab.locator('.ht-next').click();
    await ht.sleep(400);
    assert.deepEqual(await ht.box(), before);
});

test('drag to move and resize; blur follows, browser remembers, double-click resets', async () => {
    ht = await open({ positioningMode: 'Center', fixedPosition: 'Center' });
    await ht.openPreview();
    const drag = async (selector, dx, dy) => {
        const grip = await ht.tab.locator(selector).boundingBox();
        const x = grip.x + grip.width / 2;
        const y = grip.y + grip.height / 2;
        await ht.tab.mouse.move(x, y);
        await ht.tab.mouse.down();
        await ht.tab.mouse.move(x + dx, y + dy, { steps: 6 });
    };
    const start = await ht.box();
    await drag('.ht-move', -150, 90);
    const transform = await ht.tab.locator('.ht-blur').evaluate(node => new DOMMatrix(getComputedStyle(node).transform).e);
    near(transform, -150);
    await ht.tab.mouse.up();
    const moved = await ht.box();
    near(moved.x, start.x - 150);
    near(moved.y, start.y + 90);

    await drag('.ht-resize', 80, 0);
    await ht.tab.mouse.up();
    const resized = await ht.box();
    near(resized.width, moved.width + 80);
    near(resized.x, moved.x);
    near(resized.y + resized.height, moved.y + moved.height);
    near(resized.width / resized.height, 16 / 9, 0.03);
    await ht.sleep(100);
    assert.equal(await ht.isOpen(), true);

    await ht.tab.keyboard.press('Escape');
    await ht.leave();
    await ht.sleep(450);
    await ht.openPreview('m4');
    const again = await ht.box();
    near(again.x, resized.x);
    near(again.width, resized.width);

    await ht.tab.locator('.ht-move').dblclick();
    await ht.sleep(100);
    const reset = await ht.box();
    near(reset.x, start.x);
    near(reset.width, start.width);
});

test('uses volume, size and position saved by earlier versions', async () => {
    const prefs = { volume: 20, muted: false, posXPct: 0.1, posYPct: 0.2, wPct: 0.4, aspect: 1.7 };
    ht = await open({ positioningMode: 'Center' }, { prefs });
    await ht.openPreview();
    const box = await ht.box();
    near(box.x, 128);
    near(box.y, 160);
    near(box.width, 512);
    assert.equal((await ht.media()).volume, 20);
});

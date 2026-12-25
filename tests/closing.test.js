import assert from 'node:assert/strict';
import { after, afterEach, test } from 'node:test';
import { closeBrowser, open } from './harness.js';

let ht;
afterEach(async () => {
    const errors = ht?.errors ?? [];
    await ht?.close();
    assert.deepEqual(errors, []);
});
after(closeBrowser);

// ── Closing ─────────────────────────────────────────────────────────────
for (const [name, act] of [
    ['X', tab => tab.locator('.ht-close').click()],
    ['Escape', tab => tab.keyboard.press('Escape')],
    ['click next to it', tab => tab.mouse.click(1200, 780)],
    ['navigation', tab => tab.evaluate(() => { location.hash = '#/home'; })],
    ['window resize', tab => tab.setViewportSize({ width: 1000, height: 700 })],
]) {
    test(`closes with: ${name}`, async () => {
        ht = await open();
        await ht.openPreview();
        await act(ht.tab);
        await ht.sleep(450);
        assert.equal(await ht.tab.locator('.ht-preview, .ht-blur').count(), 0);
        await ht.sleep(400);
        assert.equal(await ht.isOpen(), false, 'must not open again by itself');
    });
}

test('clicking a card cancels the preview that was about to start (#27)', async () => {
    ht = await open({ hoverDelay: 400 });
    await ht.point('m2');
    await ht.tab.mouse.down();
    await ht.tab.mouse.up();
    await ht.sleep(800);
    assert.equal(await ht.tab.locator('.ht-preview, .ht-blur').count(), 0);
});

test('closes when Jellyfin navigates with pushState', async () => {
    ht = await open();
    await ht.openPreview();
    await ht.tab.evaluate(() => history.pushState(null, '', '#/details?id=other'));
    await ht.sleep(700);
    assert.equal(await ht.tab.locator('.ht-preview, .ht-blur').count(), 0);
});

test('after a click on a card its neighbours stay quiet for a moment', async () => {
    ht = await open();
    await ht.point('m1');
    await ht.tab.mouse.down();
    await ht.tab.mouse.up();
    await ht.point('m3');
    await ht.sleep(900);
    assert.equal(await ht.isOpen(), false);
    await ht.preview.waitFor({ timeout: 3000 });
});

test('leaving the card while its trailer is looked up cancels the preview', async () => {
    ht = await open({}, { lookupDelay: 700 });
    await ht.point('m2');
    await ht.sleep(300);
    await ht.leave();
    await ht.sleep(1000);
    assert.equal(await ht.tab.locator('.ht-preview').count(), 0);
});

test('closing during a drag does not block later clicks', async () => {
    ht = await open({ positioningMode: 'Center' });
    await ht.openPreview('m0');
    await ht.tab.locator('.ht-move').hover();
    await ht.tab.mouse.down();
    await ht.tab.mouse.move(300, 300, { steps: 3 });
    await ht.tab.keyboard.press('Escape');
    await ht.sleep(500);
    await ht.tab.mouse.up();
    await ht.leave();
    await ht.openPreview('m0');
    await ht.tab.mouse.click(1200, 780);
    await ht.sleep(450);
    assert.equal(await ht.isOpen(), false);
});

test('without persistence it closes when the pointer leaves, and has no controls', async () => {
    ht = await open({ persistent: false });
    await ht.openPreview();
    assert.equal(await ht.tab.locator('.ht-bar').count(), 0);
    await ht.leave();
    await ht.sleep(450);
    assert.equal(await ht.tab.locator('.ht-preview').count(), 0);
});

test('without persistence it closes when its card disappears (#27)', async () => {
    ht = await open({ persistent: false });
    await ht.openPreview();
    await ht.tab.evaluate(() => { document.querySelector('#cards').style.display = 'none'; });
    await ht.sleep(1000);
    assert.equal(await ht.isOpen(), false);
});

test('another video starting closes it', async () => {
    ht = await open();
    await ht.openPreview();
    await ht.tab.evaluate(() => {
        const video = document.body.appendChild(document.createElement('video'));
        video.muted = true;
        video.src = '/Videos/other/stream';
        return video.play();
    });
    await ht.sleep(400);
    assert.equal(await ht.isOpen(), false);
});

test('at the end it closes, or repeats', async () => {
    const toEnd = () => ht.tab.evaluate(() => { document.querySelector('.ht-preview video').currentTime = 11.7; });
    ht = await open({ loop: false });
    await ht.openPreview();
    await toEnd();
    await ht.sleep(1500);
    assert.equal(await ht.isOpen(), false);
    await ht.close();

    ht = await open({ loop: true, startSeconds: 3 });
    await ht.openPreview();
    assert.ok((await ht.media()).time >= 3);
    await toEnd();
    await ht.sleep(1500);
    const { time, paused } = await ht.media();
    assert.ok(time >= 3 && time < 6 && !paused, `at ${time}`);
});

// ── Other cards ─────────────────────────────────────────────────────────
test('a playing trailer is locked, or replaced if allowed', async () => {
    ht = await open({ positioningMode: 'Center', fixedPosition: 'BottomRight' });
    await ht.openPreview('m0');
    await ht.point('m1');
    await ht.sleep(400);
    assert.equal(await ht.tab.locator('.ht-title').textContent(), 'Title of m0');
    assert.equal(await ht.tab.locator('.ht-progress').count(), 0);
    await ht.close();

    ht = await open({ positioningMode: 'Center', fixedPosition: 'BottomRight', lockWhilePlaying: false });
    await ht.openPreview('m0');
    await ht.point('m1');
    await ht.sleep(900);
    assert.equal(await ht.tab.locator('.ht-preview').count(), 1);
    assert.equal(await ht.tab.locator('.ht-title').textContent(), 'Title of m1');
});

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

const near = (actual, expected, tolerance = 2) => assert.ok(Math.abs(actual - expected) <= tolerance, `${actual} is not close to ${expected}`);

test('starts after the delay with picture, title and blur', async () => {
    ht = await open();
    await ht.openPreview('m2');
    assert.equal(await ht.tab.locator('.ht-title').textContent(), 'Title of m2');
    assert.match(await ht.tab.locator('.ht-title').getAttribute('href'), /details\?id=m2/);
    assert.equal(await ht.tab.locator('.ht-blur.ht-shown').count(), 1);
    assert.equal((await ht.media()).paused, false);
    const box = await ht.box();
    near(box.width / box.height, 16 / 9, 0.02);
});

test('passing over a card does nothing', async () => {
    ht = await open({ hoverDelay: 500 });
    await ht.point('m1');
    await ht.sleep(200);
    assert.equal(await ht.tab.locator('.ht-progress').count(), 1);
    await ht.leave();
    await ht.sleep(700);
    assert.equal(await ht.isOpen(), false);
    assert.equal(await ht.tab.locator('.ht-progress').count(), 0);
});

test('only the chosen kinds of cards react', async () => {
    ht = await open({ itemTypes: ['Season'] });
    for (const id of ['m0', 's0', 'e0']) {
        await ht.point(id);
        await ht.sleep(350);
        assert.equal(await ht.isOpen(), false, id);
    }
    await ht.openPreview('n0');
});

test('cards added later work too', async () => {
    ht = await open();
    await ht.tab.evaluate(() => {
        const copy = document.querySelector('[data-id="m0"]').cloneNode(true);
        copy.dataset.id = 'new';
        document.querySelector('#cards').prepend(copy);
    });
    await ht.openPreview('new');
});

test('looks a trailer up once', async () => {
    ht = await open({ persistent: false }, { trailers: { m1: [] } });
    for (let i = 0; i < 2; i++) {
        await ht.point('m1');
        await ht.sleep(300);
        await ht.leave();
        await ht.sleep(100);
    }
    assert.equal(ht.requests.filter(path => path.endsWith('/TrailerInfo/m1')).length, 1);
    assert.equal(await ht.tab.locator('.ht-toast').first().textContent(), 'No trailer found');
});

test('trailer button: the card alone does nothing, the button plays and closes', async () => {
    ht = await open({ triggerMode: 'Button' });
    await ht.point('m2');
    await ht.sleep(400);
    assert.equal(await ht.isOpen(), false);
    const url = ht.tab.url();
    await ht.tab.locator('.ht-trigger').click();
    await ht.preview.waitFor();
    assert.equal(ht.tab.url(), url, 'the click must not open the card');
    await ht.tab.locator('.ht-close').click();
    await ht.sleep(400);
    assert.equal(await ht.isOpen(), false);
});

test('trailer button: pointing at it starts after the delay', async () => {
    ht = await open({ triggerMode: 'Button' });
    await ht.point('m2');
    await ht.tab.locator('.ht-trigger').hover();
    await ht.preview.waitFor();
});

test('keyboard focus starts a preview when enabled', async () => {
    ht = await open({ focusTrigger: true });
    await ht.tab.keyboard.press('Tab');
    await ht.preview.waitFor();
    assert.equal(await ht.tab.locator('.ht-title').textContent(), 'Title of m0');
});

test('after a navigation it waits until the pointer moves', async () => {
    ht = await open();
    await ht.point('m1');
    await ht.tab.evaluate(() => { location.hash = '#/movies'; });
    await ht.sleep(400);
    assert.equal(await ht.isOpen(), false);
    await ht.openPreview('m2'); // a single jump to another card is enough
});

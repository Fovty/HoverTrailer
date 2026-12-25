import assert from 'node:assert/strict';
import { after, afterEach, test } from 'node:test';
import { closeBrowser, local, open, subtitle, youTube } from './harness.js';

let ht;
afterEach(async () => {
    const errors = ht?.errors ?? [];
    await ht?.close();
    assert.deepEqual(errors, []);
});
after(closeBrowser);

const near = (actual, expected, tolerance = 2) => assert.ok(Math.abs(actual - expected) <= tolerance, `${actual} is not close to ${expected}`);

// ── Several trailers ────────────────────────────────────────────────────
test('skips YouTube videos that are not available and remembers it (#22)', async () => {
    ht = await open({}, { trailers: { m2: [youTube('broken-one'), youTube('working-one'), local()] } });
    await ht.openPreview('m2');
    assert.match(await ht.tab.locator('iframe').getAttribute('src'), /working-one/);
    await ht.tab.keyboard.press('Escape');
    await ht.leave();
    await ht.sleep(400);
    const before = ht.requests.length;
    await ht.openPreview('m2');
    assert.ok(!ht.requests.slice(before).some(path => path.includes('broken-one')));
    assert.equal(await ht.tab.locator('.ht-count').textContent(), '1/2');
});

test('says so when no trailer is available', async () => {
    ht = await open({}, { trailers: { m2: [youTube('broken-one'), youTube('broken-two')] } });
    await ht.point('m2');
    await ht.tab.getByText('Trailer unavailable').waitFor();
    assert.equal(await ht.tab.locator('.ht-preview.ht-shown').count(), 0);
});

test('switches between trailers', async () => {
    ht = await open({}, { trailers: { m2: [local('a'), youTube('second-one')] } });
    await ht.openPreview('m2');
    assert.equal(await ht.tab.locator('.ht-count').textContent(), '1/2');
    await ht.tab.locator('.ht-next').click();
    assert.equal(await ht.tab.locator('.ht-count').textContent(), '2/2');
    assert.equal(await ht.tab.locator('.ht-preview iframe').count(), 1);
    assert.equal(await ht.tab.locator('.ht-preview video').count(), 0);
    await ht.tab.locator('.ht-next').click();
    await ht.sleep(300);
    assert.equal((await ht.media()).paused, false);
});

test('Shorts come last', async () => {
    ht = await open({}, { trailers: { m2: [{ ...youTube('x'), Path: 'https://www.youtube.com/shorts/short-one' }, youTube('normal-one')] } });
    await ht.openPreview('m2');
    assert.match(await ht.tab.locator('iframe').getAttribute('src'), /normal-one/);
});

// ── Subtitles ───────────────────────────────────────────────────────────
const subtitleText = () => ht.tab.locator('.ht-subtitles').innerText();

test('subtitles follow the playback, and the button is remembered (#29)', async () => {
    ht = await open({}, { trailers: { m2: [{ ...local(), Subtitle: subtitle() }] } });
    await ht.openPreview('m2');
    await ht.sleep(300);
    assert.equal(await subtitleText(), 'Hello\nworld');
    await ht.tab.evaluate(() => { document.querySelector('.ht-preview video').currentTime = 10.6; });
    await ht.sleep(500);
    assert.equal(await subtitleText(), 'Bye');
    await ht.tab.evaluate(() => { document.querySelector('.ht-preview video').currentTime = 1; });
    await ht.tab.locator('.ht-cc').click();
    await ht.sleep(400);
    assert.equal(await subtitleText(), '');
    assert.equal((await ht.prefs()).subtitles, false);
    await ht.tab.keyboard.press('Escape');
    await ht.leave();
    await ht.sleep(450);
    await ht.openPreview('m2');
    await ht.sleep(300);
    assert.equal(await subtitleText(), '');
    await ht.tab.keyboard.press('c');
    await ht.sleep(400);
    assert.equal(await subtitleText(), 'Hello\nworld');
});

test('subtitles are off if the profile says so, and leave with their trailer', async () => {
    ht = await open({}, { trailers: { m2: [{ ...local('a'), Subtitle: subtitle(false) }, local('b')] } });
    await ht.openPreview('m2');
    await ht.sleep(300);
    assert.equal(await subtitleText(), '');
    await ht.tab.locator('.ht-cc').click();
    await ht.sleep(400);
    assert.equal(await subtitleText(), 'Hello\nworld');
    await ht.tab.locator('.ht-next').click();
    await ht.sleep(300);
    assert.equal(await ht.tab.locator('.ht-subtitles').count(), 0);
    assert.equal(await ht.tab.locator('.ht-cc').isVisible(), false);
});

test('subtitles also work without controls', async () => {
    ht = await open({ persistent: false }, { trailers: { m2: [{ ...local(), Subtitle: subtitle() }] } });
    await ht.openPreview('m2');
    await ht.sleep(300);
    assert.equal(await subtitleText(), 'Hello\nworld');
});

// ── Controls ────────────────────────────────────────────────────────────
for (const [kind, trailer] of [['local', local()], ['YouTube', youTube('some-video')]]) {
    test(`controls: ${kind}`, async () => {
        ht = await open({}, { trailers: { m2: [trailer] } });
        await ht.openPreview('m2');
        await ht.tab.waitForFunction(() => document.querySelector('.ht-play').dataset.icon === 'pause');
        const iconOf = name => ht.tab.locator(`.ht-${name}`).getAttribute('data-icon');
        const url = ht.tab.url();
        const box = await ht.box();
        // Near the lower edge: the gradient of the control bar must not swallow the click.
        await ht.tab.mouse.click(box.x + box.width / 2, box.y + box.height - 50);
        await ht.sleep(150);
        assert.equal(await iconOf('play'), 'play', 'a click on the picture pauses');
        assert.equal(ht.tab.url(), url);
        await ht.tab.keyboard.press('Space');
        await ht.sleep(150);
        assert.equal(await iconOf('play'), 'pause');

        await ht.tab.locator('.ht-mute').click();
        await ht.sleep(150);
        assert.equal(await iconOf('mute'), 'muted');
        assert.equal((await ht.prefs()).muted, true);
        await ht.tab.keyboard.press('m');
        await ht.sleep(150);
        assert.equal(await iconOf('mute'), 'sound');
        await ht.tab.keyboard.press('ArrowUp');
        await ht.sleep(150);
        assert.equal((await ht.prefs()).volume, 55);
        assert.equal(await ht.tab.locator('.ht-volume').inputValue(), '55');

        const seek = await ht.tab.locator('.ht-seek').boundingBox();
        await ht.tab.mouse.click(seek.x + seek.width / 2, seek.y + seek.height / 2);
        await ht.sleep(300);
        const { value, max } = await ht.tab.locator('.ht-seek').evaluate(node => ({ value: Number(node.value), max: Number(node.max) }));
        near(value / max, 0.5, 0.1);
        await ht.sleep(300);
        assert.equal(await ht.isOpen(), true);
    });
}

test('fullscreen: button, double-click, Escape keeps the preview', async () => {
    ht = await open();
    await ht.openPreview();
    const isFullscreen = () => ht.tab.evaluate(() => !!document.fullscreenElement);
    await ht.tab.locator('.ht-fullscreen').click();
    await ht.sleep(300);
    assert.equal(await isFullscreen(), true);
    await ht.tab.keyboard.press('f');
    await ht.sleep(300);
    assert.equal(await isFullscreen(), false);
    assert.equal(await ht.isOpen(), true);
    const box = await ht.box();
    await ht.tab.mouse.dblclick(box.x + box.width / 2, box.y + box.height / 2);
    await ht.sleep(300);
    assert.equal(await isFullscreen(), true);
    assert.equal((await ht.media()).paused, false, 'the two clicks cancel each other out');
});

// A headless window keeps its size, so the resize is simulated: real browsers report
// it right before or some time after 'fullscreenchange'.
for (const [when, delay] of [['before', null], ['after', 500]]) {
    test(`fullscreen: the window resizing ${when} the change keeps the preview`, async () => {
        ht = await open();
        await ht.openPreview();
        await ht.tab.evaluate(wait => {
            const resize = () => window.dispatchEvent(new Event('resize'));
            // On window it runs before the script's own listener.
            window.addEventListener('fullscreenchange', () => {
                if (document.fullscreenElement) return;
                if (wait === null) resize();
                else setTimeout(resize, wait);
            }, true);
        }, delay);
        await ht.tab.locator('.ht-fullscreen').click();
        await ht.sleep(300);
        await ht.tab.locator('.ht-fullscreen').click();
        await ht.sleep(800);
        assert.equal(await ht.tab.evaluate(() => !!document.fullscreenElement), false);
        assert.equal(await ht.isOpen(), true);
        assert.equal((await ht.media()).paused, false);
        // Later the window is resized for real.
        await ht.sleep(500);
        await ht.tab.setViewportSize({ width: 1000, height: 700 });
        await ht.sleep(400);
        assert.equal(await ht.isOpen(), false);
    });
}

test('fullscreen: YouTube fills the screen', async () => {
    ht = await open({ borderRadius: 40 }, { trailers: { m2: [youTube('some-video')] } });
    await ht.openPreview('m2');
    await ht.tab.locator('.ht-fullscreen').click();
    await ht.sleep(300);
    const box = await ht.tab.locator('iframe').boundingBox();
    const screen = await ht.tab.evaluate(() => ({ x: 0, y: 0, width: window.innerWidth, height: window.innerHeight }));
    assert.deepEqual(box, screen);
    assert.equal(await ht.tab.locator('iframe').evaluate(node => getComputedStyle(node).clipPath), 'none');
    await ht.tab.locator('.ht-fullscreen').click();
    await ht.sleep(300);
    const small = await ht.box();
    assert.ok(small.width < 640 && await ht.isOpen());
});

test('keys belong to the page unless the pointer is on the preview', async () => {
    ht = await open({ positioningMode: 'Center', fixedPosition: 'BottomRight' });
    await ht.openPreview('m0');
    await ht.tab.keyboard.press('m');
    assert.equal(await ht.prefs(), null);
    const box = await ht.box();
    await ht.tab.mouse.move(box.x + 50, box.y + 60);
    await ht.tab.locator('#search').focus();
    await ht.tab.keyboard.type('mfk');
    assert.equal(await ht.tab.locator('#search').inputValue(), 'mfk');
    assert.equal(await ht.isOpen(), true);
});

test('blocked sound: starts muted, a click on the preview turns it on', async () => {
    ht = await open({}, { autoplay: false });
    await ht.openPreview();
    assert.equal((await ht.media()).muted, true);
    await ht.tab.locator('.ht-sound-hint').click();
    await ht.sleep(150);
    const { muted, paused, volume } = await ht.media();
    assert.deepEqual({ muted, paused, volume }, { muted: false, paused: false, volume: 50 });
    assert.equal(await ht.tab.locator('.ht-sound-hint').isVisible(), false);
});

test('blocked sound: a double-click unmutes and keeps playing', async () => {
    ht = await open({}, { autoplay: false });
    await ht.openPreview();
    const box = await ht.box();
    await ht.tab.mouse.dblclick(box.x + box.width / 2, box.y + 60);
    await ht.sleep(400);
    const { muted, paused } = await ht.media();
    assert.deepEqual({ muted, paused }, { muted: false, paused: false });
});

test('the choice for sound also applies to the next trailer', async () => {
    ht = await open({ audio: false }, { trailers: { m2: [local('a'), local('b')] } });
    await ht.openPreview();
    await ht.tab.locator('.ht-mute').click();
    await ht.tab.locator('.ht-next').click();
    await ht.sleep(400);
    assert.equal((await ht.media()).muted, false);
});

test('a trailer that loads in a hidden tab waits', async () => {
    ht = await open({ hoverDelay: 400 });
    await ht.point('m2');
    const setHidden = hidden => ht.tab.evaluate(value => {
        Object.defineProperty(document, 'hidden', { configurable: true, value });
        document.dispatchEvent(new Event('visibilitychange'));
    }, hidden);
    await setHidden(true);
    await ht.preview.waitFor();
    await ht.sleep(300);
    assert.equal((await ht.media()).paused, true);
    await setHidden(false);
    await ht.sleep(200);
    assert.equal((await ht.media()).paused, false);
});

test('"start with sound" off starts muted without the hint', async () => {
    ht = await open({ audio: false });
    await ht.openPreview();
    assert.equal((await ht.media()).muted, true);
    assert.equal(await ht.tab.locator('.ht-sound-hint').isVisible(), false);
});

test('pauses while the tab is hidden', async () => {
    ht = await open();
    await ht.openPreview();
    const setHidden = hidden => ht.tab.evaluate(value => {
        Object.defineProperty(document, 'hidden', { configurable: true, value });
        document.dispatchEvent(new Event('visibilitychange'));
    }, hidden);
    await setHidden(true);
    assert.equal((await ht.media()).paused, true);
    await setHidden(false);
    assert.equal((await ht.media()).paused, false);
});

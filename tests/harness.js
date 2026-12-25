// Runs the client script in a real browser against a page with a few Jellyfin-like
// cards. Everything the script requests is answered here, nothing goes to the network.
import { readFile } from 'node:fs/promises';
import { setTimeout as sleep } from 'node:timers/promises';
import playwright from 'playwright';

const read = path => readFile(new URL(path, import.meta.url));
const [script, styles, video] = await Promise.all([
    read('../Fovty.Plugin.HoverTrailer/Web/hovertrailer.js'),
    read('../Fovty.Plugin.HoverTrailer/Web/hovertrailer.css'),
    read('trailer.webm'),
]);

// The defaults of PluginConfiguration.cs, with a shorter delay.
const DEFAULTS = {
    basePath: '', debug: true, itemTypes: ['Movie', 'Series', 'Season'], triggerMode: 'Card', hoverDelay: 150,
    focusTrigger: false, progressIndicator: true, toasts: true, persistent: true, lockWhilePlaying: true, controls: true,
    showTitle: true, loop: true, startSeconds: 0, positioningMode: 'AnchorToCard', fixedPosition: 'Center',
    fixedMarginPercent: 3, offsetX: 0, offsetY: -25, pinToViewport: false, sizingMode: 'FitContent', sizePercentage: 200,
    width: 300, height: 200, opacity: 1, borderRadius: 10, blurMode: 'Halo', blurFalloffRadius: 200, audio: true,
    volume: 50, remoteVideoQuality: 'adaptive',
};

export const local = (id = 'local') => ({ Id: id, Name: id, IsRemote: false, Container: 'webm', VideoCodec: 'vp8', AudioCodec: 'opus' });
export const subtitle = (Enabled = true) => ({ Index: 2, Language: 'eng', Name: 'English', Enabled });
export const youTube = id => ({ Id: 'item', Name: id, IsRemote: true, Path: `https://www.youtube.com/watch?v=${id}` });

// Stands in for the YouTube player: same messages, no video. Ids starting with "broken" report an error.
const FAKE_YOUTUBE = `<!doctype html><body style="margin:0;background:#264"><script>
    const id = location.pathname.split('/').pop();
    const state = { playerState: 1, currentTime: 0, duration: 100, muted: true, volume: 100 };
    const send = message => parent.postMessage(JSON.stringify(message), '*');
    const report = () => send({ event: 'infoDelivery', info: state });
    const commands = {
        playVideo() { state.playerState = 1; }, pauseVideo() { state.playerState = 2; },
        mute() { state.muted = true; }, unMute() { state.muted = false; },
        setVolume([volume]) { state.volume = volume; }, seekTo([seconds]) { state.currentTime = seconds; },
    };
    addEventListener('message', event => {
        const message = JSON.parse(event.data);
        if (message.event === 'command') { commands[message.func](message.args); report(); }
        if (message.event === 'listening') id.startsWith('broken') ? send({ event: 'onError', info: 150 }) : report();
    });
</script>`;

const card = (type, id) => `
    <div class="card" data-type="${type}" data-id="${id}"><div class="cardBox">
        <div class="cardScalable" style="position:relative;height:225px;background:#567"><a class="cardImageContainer" aria-label="Title of ${id}" href="#/details?id=${id}" style="display:block;height:100%"></a></div>
        <div class="cardText cardText-first">Title of ${id}</div>
    </div></div>`;

const page = `<!doctype html><html lang="en"><body style="margin:0;height:3000px;background:#123;color:#fff">
    <style>.card{display:inline-block;width:150px;margin:20px}</style>
    <div id="cards">${['m0', 'm1', 'm2', 'm3', 'm4', 'm5'].map(id => card('Movie', id)).join('')}${card('Series', 's0')}${card('Season', 'n0')}${card('Episode', 'e0')}</div>
    <input id="search"><script src="/ClientScript" defer></script></body></html>`;

let browser;
export const closeBrowser = () => browser?.close();

/**
 * Opens the page with the given settings.
 * trailers: item id → list of trailers. Everything else has one local trailer.
 */
export async function open(settings = {}, { trailers = {}, prefs = null, viewport = { width: 1280, height: 800 }, autoplay = true, lookupDelay = 0 } = {}) {
    // BROWSER=firefox or BROWSER=webkit tests the others.
    const name = process.env.BROWSER ?? 'chromium';
    browser ??= await playwright[name].launch({
        args: name === 'chromium' ? ['--autoplay-policy=no-user-gesture-required'] : [],
        firefoxUserPrefs: { 'media.autoplay.default': 0 },
    });
    const context = await browser.newContext({ viewport });
    const tab = await context.newPage();
    const errors = [];
    const requests = [];
    tab.on('pageerror', error => errors.push(error.message));
    const client = script.toString()
        .replace('__HOVERTRAILER_CONFIG__', () => JSON.stringify({ ...DEFAULTS, ...settings }))
        .replace('__HOVERTRAILER_STYLES__', () => JSON.stringify(styles.toString()));

    await tab.route('**/*', async route => {
        const url = new URL(route.request().url());
        requests.push(url.pathname);
        if (url.pathname === '/ClientScript') return route.fulfill({ contentType: 'text/javascript', body: client });
        if (url.hostname.includes('youtube')) return route.fulfill({ contentType: 'text/html', body: FAKE_YOUTUBE });
        if (url.pathname.includes('/TrailerInfo/')) {
            await sleep(lookupDelay);
            if (route.request().headers().authorization !== 'MediaBrowser Token="token"') return route.fulfill({ status: 401 });
            const id = url.pathname.split('/').pop();
            const list = trailers[id] ?? [local()];
            return list.length ? route.fulfill({ json: { ...list[0], Title: `Title of ${id}`, Alternatives: list.slice(1) } }) : route.fulfill({ status: 404 });
        }
        if (url.pathname.endsWith('/Subtitles/2/Stream.vtt')) {
            return route.fulfill({ contentType: 'text/vtt', body: 'WEBVTT\n\n00:00.000 --> 00:10.000\n<i>Hello</i>\nworld\n\n00:10.500 --> 00:12.000\nBye\n' });
        }
        if (url.pathname.endsWith('/stream')) {
            const range = /bytes=(\d+)-(\d*)/.exec(route.request().headers().range ?? '');
            const start = Number(range?.[1] ?? 0);
            const end = Number(range?.[2] || video.length - 1);
            return route.fulfill({
                status: range ? 206 : 200,
                headers: {
                    'content-type': 'video/webm', 'accept-ranges': 'bytes',
                    ...(range && { 'content-range': `bytes ${start}-${end}/${video.length}` }),
                },
                body: video.subarray(start, end + 1),
            });
        }
        return route.fulfill({ contentType: 'text/html', body: page });
    });
    await tab.addInitScript(() => { window.ApiClient = { accessToken: () => 'token', getCurrentUserId: () => 'user' }; });
    if (prefs) await tab.addInitScript(value => localStorage.setItem('hovertrailer.prefs.v1', value), JSON.stringify(prefs));
    if (!autoplay) {
        // Behaves like a browser that blocks sound until the first click.
        await tab.addInitScript(() => {
            // Playwright's own calls count as user activation, so it is simulated as well.
            const activation = { hasBeenActive: false };
            Object.defineProperty(navigator, 'userActivation', { value: activation });
            addEventListener('pointerdown', () => { activation.hasBeenActive = true; }, true);
            const play = HTMLMediaElement.prototype.play;
            HTMLMediaElement.prototype.play = function () {
                return !this.muted && !navigator.userActivation.hasBeenActive ? Promise.reject(new DOMException('blocked', 'NotAllowedError')) : play.call(this);
            };
        });
    }
    await tab.goto('http://jellyfin.test/web/');

    const ht = {
        tab, errors, requests, sleep,
        preview: tab.locator('.ht-preview.ht-shown'),
        async point(id, position = { x: 75, y: 100 }) {
            await tab.locator(`[data-id="${id}"]`).hover({ position, force: true });
        },
        async leave() { await tab.mouse.move(640, 790); },
        async openPreview(id = 'm2') {
            await ht.point(id);
            await ht.preview.waitFor();
            await sleep(350); // fade-in
        },
        async isOpen() { return await tab.locator('.ht-preview.ht-shown').count() > 0; },
        box: () => tab.locator('.ht-preview').boundingBox(),
        media: () => tab.evaluate(() => {
            const media = document.querySelector('.ht-preview video');
            return media && { paused: media.paused, muted: media.muted, volume: Math.round(media.volume * 100), time: media.currentTime };
        }),
        prefs: () => tab.evaluate(() => JSON.parse(localStorage.getItem('hovertrailer.prefs.v1'))),
        // What Jellyfin does when it refreshes a list: same card, new element.
        redrawCard: id => tab.evaluate(value => {
            const old = document.querySelector(`[data-id="${value}"]`);
            old.replaceWith(old.cloneNode(true));
        }, id),
        close: () => context.close(),
    };
    return ht;
}

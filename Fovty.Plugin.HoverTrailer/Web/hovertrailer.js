/*
 * HoverTrailer client script.
 *
 * Served by GET /HoverTrailer/ClientScript. The server replaces the two
 * placeholders below with the plugin settings and the contents of
 * hovertrailer.css; everything else is delivered as written here.
 *
 * Vocabulary: a "session" is one open preview (one card, one container), a
 * "player" is the media inside it (local <video> or YouTube iframe). A session
 * can go through several players when an item has more than one trailer.
 */
(() => {
    'use strict';

    const CONFIG = __HOVERTRAILER_CONFIG__;
    const STYLES = __HOVERTRAILER_STYLES__;

    if (window.__hoverTrailerLoaded) return;
    window.__hoverTrailerLoaded = true;

    // Hover does not exist on touch devices, and mobile WebViews freeze around
    // iframe cleanup (#15).
    if (/android|iphone|ipad|ipod/i.test(navigator.userAgent)
        || navigator.maxTouchPoints > 1
        || window.matchMedia('(hover: none)').matches) {
        console.log('[HoverTrailer] Touch device detected, plugin disabled');
        return;
    }

    const API_URL = window.location.origin + CONFIG.basePath;
    const FIXED = CONFIG.positioningMode === 'Center'; // shown as "Fixed position" in the settings
    const ANCHORED = CONFIG.positioningMode === 'AnchorToCard';
    const BUTTON_TRIGGER = CONFIG.triggerMode === 'Button';
    const HAS_CONTROLS = CONFIG.persistent && CONFIG.controls;
    const FADE_MS = 300;

    // Both attribute names exist across Jellyfin versions. .card skips the
    // title links, .chapterCard the scene buttons on details pages.
    const CARD_SELECTOR = CONFIG.itemTypes
        .flatMap(type => ['data-type', 'data-itemtype'].map(attr => `.card[${attr}="${type}"]:not(.chapterCard)`))
        .join(', ');
    if (!CARD_SELECTOR) return;

    const clamp = (value, min, max) => Math.min(max, Math.max(min, value));

    function log(...args) {
        if (CONFIG.debug) console.log('[HoverTrailer]', ...args);
    }

    // ── Texts ───────────────────────────────────────────────────────────
    const TEXTS = {
        en: {
            loading: 'Loading trailer…', none: 'No trailer found', unavailable: 'Trailer unavailable', failed: 'Could not load the trailer',
            sound: 'Click for sound', trigger: 'Play trailer', details: 'Open details', next: 'Next trailer', close: 'Close',
            move: 'Drag to move, double-click to reset', resize: 'Drag to resize', play: 'Play/pause', mute: 'Mute/unmute',
            volume: 'Volume', seek: 'Seek', subtitles: 'Subtitles', fullscreen: 'Fullscreen',
        },
        de: {
            loading: 'Trailer wird geladen…', none: 'Kein Trailer gefunden', unavailable: 'Trailer nicht verfügbar', failed: 'Trailer konnte nicht geladen werden',
            sound: 'Klicken für Ton', trigger: 'Trailer abspielen', details: 'Details öffnen', next: 'Nächster Trailer', close: 'Schließen',
            move: 'Ziehen zum Verschieben, Doppelklick setzt zurück', resize: 'Ziehen zum Ändern der Größe', play: 'Wiedergabe/Pause', mute: 'Ton an/aus',
            volume: 'Lautstärke', seek: 'Position', subtitles: 'Untertitel', fullscreen: 'Vollbild',
        },
        fr: {
            loading: 'Chargement de la bande-annonce…', none: 'Aucune bande-annonce', unavailable: 'Bande-annonce indisponible', failed: 'Impossible de charger la bande-annonce',
            sound: 'Cliquer pour activer le son', trigger: 'Lire la bande-annonce', details: 'Ouvrir les détails', next: 'Bande-annonce suivante', close: 'Fermer',
            move: 'Glisser pour déplacer, double-clic pour réinitialiser', resize: 'Glisser pour redimensionner', play: 'Lecture/pause', mute: 'Activer/couper le son',
            volume: 'Volume', seek: 'Position', subtitles: 'Sous-titres', fullscreen: 'Plein écran',
        },
        es: {
            loading: 'Cargando tráiler…', none: 'No se encontró ningún tráiler', unavailable: 'Tráiler no disponible', failed: 'No se pudo cargar el tráiler',
            sound: 'Haz clic para activar el sonido', trigger: 'Reproducir tráiler', details: 'Abrir detalles', next: 'Siguiente tráiler', close: 'Cerrar',
            move: 'Arrastra para mover, doble clic para restablecer', resize: 'Arrastra para cambiar el tamaño', play: 'Reproducir/pausar', mute: 'Activar/desactivar sonido',
            volume: 'Volumen', seek: 'Posición', subtitles: 'Subtítulos', fullscreen: 'Pantalla completa',
        },
    };
    // Read on every use: Jellyfin sets the language after this script loads.
    function t(key) {
        const lang = (document.documentElement.lang || 'en').slice(0, 2).toLowerCase();
        return (TEXTS[lang] || TEXTS.en)[key];
    }

    // ── Icons (Material Symbols) ────────────────────────────────────────
    const icon = path => `<svg viewBox="0 0 24 24" aria-hidden="true"><path d="${path}" fill="currentColor"/></svg>`;
    const ICONS = {
        play: icon('M8 5v14l11-7z'),
        pause: icon('M6 19h4V5H6v14zm8-14v14h4V5h-4z'),
        sound: icon('M3 9v6h4l5 5V4L7 9H3zm13.5 3c0-1.77-1.02-3.29-2.5-4.03v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z'),
        muted: icon('M16.5 12c0-1.77-1.02-3.29-2.5-4.03v2.21l2.45 2.45c.03-.2.05-.41.05-.63zm2.5 0c0 .94-.2 1.82-.54 2.64l1.51 1.51C20.63 14.91 21 13.5 21 12c0-4.28-2.99-7.86-7-8.77v2.06c2.89.86 5 3.54 5 6.71zM4.27 3L3 4.27 7.73 9H3v6h4l5 5v-6.73l4.25 4.25c-.67.52-1.42.93-2.25 1.18v2.06c1.38-.31 2.63-.95 3.69-1.81L19.73 21 21 19.73l-9-9L4.27 3zM12 4L9.91 6.09 12 8.18V4z'),
        enterFullscreen: icon('M7 14H5v5h5v-2H7v-3zm-2-4h2V7h3V5H5v5zm12 7h-3v2h5v-5h-2v3zM14 5v2h3v3h2V5h-5z'),
        exitFullscreen: icon('M5 16h3v3h2v-5H5v2zm3-8H5v2h5V5H8v3zm6 11h2v-3h3v-2h-5v5zm2-11V5h-2v5h5V8h-3z'),
        move: icon('M13 6v5h5V7.5L22.5 12 18 16.5V13h-5v5h3.5L12 22.5 7.5 18H11v-5H6v3.5L1.5 12 6 7.5V11h5V6H7.5L12 1.5 16.5 6H13z'),
        resize: icon('M22 9V2h-7l2.79 2.79-4.88 4.88 1.42 1.42 4.88-4.88L22 9zM4.79 22H11l-2.79-2.79 4.88-4.88-1.42-1.42-4.88 4.88L2 17v5z'),
        next: icon('M6 18l8.5-6L6 6v12zM16 6v12h2V6h-2z'),
        subtitles: icon('M19 4H5c-1.11 0-2 .9-2 2v12c0 1.1.89 2 2 2h14c1.1 0 2-.9 2-2V6c0-1.1-.9-2-2-2zm-8 7H9.5v-.5h-2v3h2V13H11v1c0 .55-.45 1-1 1H7c-.55 0-1-.45-1-1v-4c0-.55.45-1 1-1h3c.55 0 1 .45 1 1v1zm7 0h-1.5v-.5h-2v3h2V13H18v1c0 .55-.45 1-1 1h-3c-.55 0-1-.45-1-1v-4c0-.55.45-1 1-1h3c.55 0 1 .45 1 1v1z'),
        close: icon('M19 6.41L17.59 5 12 10.59 6.41 5 5 6.41 10.59 12 5 17.59 6.41 19 12 13.41 17.59 19 19 17.59 13.41 12z'),
        trailer: icon('M18 4l2 4h-3l-2-4h-2l2 4h-3l-2-4H8l2 4H7L5 4H4c-1.1 0-1.99.9-1.99 2L2 18c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V4h-4z'),
    };

    // ── Preferences of this browser ─────────────────────────────────────
    // Volume, mute, subtitles, size and position chosen on the preview itself. They live
    // in localStorage because the plugin settings are shared by all users and
    // writable by admins only (#20). The settings are the starting values.
    const PREFS_KEY = 'hovertrailer.prefs.v1';
    const prefs = {
        read() {
            try {
                const value = JSON.parse(localStorage.getItem(PREFS_KEY));
                return value && typeof value === 'object' ? value : {};
            } catch {
                return {};
            }
        },
        write(patch) {
            try {
                localStorage.setItem(PREFS_KEY, JSON.stringify({ ...prefs.read(), ...patch }));
            } catch {
                // Storage unavailable: the change lasts for this preview only.
            }
        },
        get volume() {
            const { volume } = prefs.read();
            return Number.isFinite(volume) && volume >= 0 && volume <= 100 ? volume : CONFIG.volume;
        },
        // "Preview audio" off always starts muted; the user can still unmute.
        get muted() {
            const { muted } = prefs.read();
            return !CONFIG.audio || (typeof muted === 'boolean' ? muted : false);
        },
        /** True or false once chosen here, else undefined: then the Jellyfin profile decides. */
        get subtitles() {
            const { subtitles } = prefs.read();
            return typeof subtitles === 'boolean' ? subtitles : undefined;
        },
        get width() {
            const { wPct } = prefs.read();
            return FIXED && Number.isFinite(wPct) ? wPct * window.innerWidth : null;
        },
        get position() {
            const { posXPct, posYPct } = prefs.read();
            return FIXED && Number.isFinite(posXPct) && Number.isFinite(posYPct)
                ? { x: posXPct * window.innerWidth, y: posYPct * window.innerHeight }
                : null;
        },
        clearPlacement() {
            prefs.write({ posXPct: undefined, posYPct: undefined, wPct: undefined, aspect: undefined });
        },
    };

    // ── DOM helpers ─────────────────────────────────────────────────────
    function el(tag, className, props = {}) {
        const node = document.createElement(tag);
        node.className = className;
        return Object.assign(node, props);
    }

    function iconButton(className, iconName, label) {
        const button = el('button', `ht-button ${className}`, { type: 'button', innerHTML: ICONS[iconName], title: label });
        button.setAttribute('aria-label', label);
        return button;
    }

    // Jellyfin keeps earlier pages in the DOM but hidden, so a card can be
    // connected and still have no box. Anchoring to one produced an invisible
    // preview with sound (#27).
    const isCardVisible = card => card.isConnected && card.getClientRects().length > 0;
    // Unlike mouse events this is also right when the preview opens under a resting pointer.
    const isPointerOn = container => container.matches(':hover');
    const cardId = card => card.getAttribute('data-id') || card.getAttribute('data-itemid');

    document.head.appendChild(el('style', '', { textContent: STYLES }));

    // ── Toast ───────────────────────────────────────────────────────────
    const toast = {
        node: null,
        timer: 0,
        show(text, type, duration) {
            if (!CONFIG.toasts) return;
            toast.hide();
            const node = toast.node = el('div', `ht-toast ht-toast-${type}`);
            node.setAttribute('role', 'status');
            if (type === 'loading') node.appendChild(el('span', 'ht-spinner'));
            node.appendChild(el('span', '', { textContent: text }));
            document.body.appendChild(node);
            void node.offsetHeight; // start the transition from the hidden state
            node.classList.add('ht-shown');
            if (duration) toast.timer = setTimeout(toast.hide, duration);
        },
        // Most trailers start quickly; only mention loading when it takes a while.
        loading() {
            toast.hide();
            toast.timer = setTimeout(() => toast.show(t('loading'), 'loading'), 400);
        },
        error(text) {
            toast.show(text, 'error', 3000);
        },
        hide() {
            clearTimeout(toast.timer);
            const { node } = toast;
            if (!node) return;
            toast.node = null;
            node.classList.remove('ht-shown');
            setTimeout(() => node.remove(), FADE_MS);
        },
    };

    // ── Trailer lookup ──────────────────────────────────────────────────
    const CACHE_MS = 5 * 60 * 1000;
    const trailerCache = new Map(); // user and item id → { expires, trailers: Promise }

    function youTubeId(url) {
        const match = /(?:youtube(?:-nocookie)?\.com\/(?:watch\?(?:.*&)?v=|embed\/|v\/|shorts\/)|youtu\.be\/)([\w-]{6,})/.exec(url || '');
        return match && match[1];
    }

    const isShort = trailer => /youtube\.com\/shorts\//.test(trailer.Path || '');

    async function fetchTrailers(itemId) {
        const token = window.ApiClient?.accessToken?.();
        const response = await fetch(`${API_URL}/HoverTrailer/TrailerInfo/${itemId}`, {
            headers: token ? { Authorization: `MediaBrowser Token="${token}"` } : {},
        });
        if (response.status === 404) return [];
        if (!response.ok) throw new Error(`TrailerInfo answered ${response.status}`);
        const best = await response.json();
        const all = [best, ...(best.Alternatives || [])];
        // Shorts are rarely the real trailer, so they only come last (#22).
        return [...all.filter(trailer => !isShort(trailer)), ...all.filter(isShort)];
    }

    // Users can switch without a page load, and see different libraries.
    const cacheKey = itemId => `${window.ApiClient?.getCurrentUserId?.()}/${itemId}`;

    function getTrailers(itemId) {
        const key = cacheKey(itemId);
        const cached = trailerCache.get(key);
        if (cached && cached.expires > Date.now()) return cached.trailers;
        const trailers = fetchTrailers(itemId);
        trailerCache.set(key, { expires: Date.now() + CACHE_MS, trailers });
        if (trailerCache.size > 300) trailerCache.delete(trailerCache.keys().next().value);
        trailers.catch(() => trailerCache.delete(key));
        return trailers;
    }

    // ── Geometry ────────────────────────────────────────────────────────
    const VIEWPORT_MARGIN = 8;
    const MIN_WIDTH = 160;

    function clampToViewport(x, y, width, height) {
        return {
            x: Math.max(VIEWPORT_MARGIN, Math.min(x, window.innerWidth - width - VIEWPORT_MARGIN)),
            y: Math.max(VIEWPORT_MARGIN, Math.min(y, window.innerHeight - height - VIEWPORT_MARGIN)),
        };
    }

    function fitInto(width, height, share) {
        const scale = Math.min(1, window.innerWidth * share / width, window.innerHeight * share / height);
        return { width: Math.round(width * scale), height: Math.round(height * scale) };
    }

    // Jellyfin may redraw the card while its preview is open. The old element has
    // no box then, and a preview without a size would only be heard (#27).
    function cardRect(session) {
        if (isCardVisible(session.card)) session.cardRect = session.card.getBoundingClientRect();
        return session.cardRect;
    }

    function previewSize(session) {
        const manual = CONFIG.sizingMode === 'Manual';
        const savedWidth = prefs.width;
        if (savedWidth) {
            const width = Math.max(MIN_WIDTH, savedWidth);
            const aspect = manual ? CONFIG.width / CONFIG.height : session.aspect;
            return fitInto(width, width / aspect, 0.95);
        }
        if (manual) return fitInto(CONFIG.width, CONFIG.height, 0.95);
        const card = cardRect(session);
        const width = Math.min(card.width, card.height * session.aspect) * CONFIG.sizePercentage / 100;
        return fitInto(width, width / session.aspect, 0.9);
    }

    function cardPosition(session, width, height) {
        const card = cardRect(session);
        return {
            x: card.left + (card.width - width) / 2 + CONFIG.offsetX,
            y: card.top + (card.height - height) / 2 + CONFIG.offsetY,
        };
    }

    function presetPosition(width, height) {
        const marginX = window.innerWidth * CONFIG.fixedMarginPercent / 100;
        const marginY = window.innerHeight * CONFIG.fixedMarginPercent / 100;
        const right = window.innerWidth - width - marginX;
        const bottom = window.innerHeight - height - marginY;
        switch (CONFIG.fixedPosition) {
            case 'TopLeft': return { x: marginX, y: marginY };
            case 'TopRight': return { x: right, y: marginY };
            case 'BottomLeft': return { x: marginX, y: bottom };
            case 'BottomRight': return { x: right, y: bottom };
            default: return { x: (window.innerWidth - width) / 2, y: (window.innerHeight - height) / 2 };
        }
    }

    // Any CSS transform on the container breaks the rounded bottom-left corner
    // in Chromium, so everything is positioned with left/top.
    function placeContainer(session, { x, y }, size) {
        const { style } = session.container;
        style.left = `${Math.round(x)}px`;
        style.top = `${Math.round(y)}px`;
        if (size) {
            style.width = `${size.width}px`;
            style.height = `${size.height}px`;
            session.size = size;
            session.player?.resize(size.width, size.height);
        }
        blur.sync();
    }

    /** Computes size and position from scratch: on open, when the video's shape becomes known, after a reset. */
    function layout(session) {
        // The window has another size in fullscreen; done when it ends.
        session.needsLayout = !!document.fullscreenElement;
        if (session.needsLayout) return;
        const size = previewSize(session);
        const { width, height } = size;
        if (FIXED) {
            const saved = prefs.position;
            placeContainer(session, saved ? clampToViewport(saved.x, saved.y, width, height) : presetPosition(width, height), size);
            return;
        }
        const raw = cardPosition(session, width, height);
        const visible = clampToViewport(raw.x, raw.y, width, height);
        // Previews open fully on screen. When following the card they keep the
        // distance this needed, so they scroll with it instead of jumping.
        session.shift = { x: visible.x - raw.x, y: visible.y - raw.y };
        placeContainer(session, visible, size);
    }

    /** Anchor to card: follow the card through scrolling and layout shifts. */
    function followCard(session) {
        if (!ANCHORED || document.fullscreenElement || !isCardVisible(session.card)) return;
        const { width, height } = session.size;
        const raw = cardPosition(session, width, height);
        placeContainer(session, CONFIG.pinToViewport
            ? clampToViewport(raw.x, raw.y, width, height)
            : { x: raw.x + session.shift.x, y: raw.y + session.shift.y });
    }

    // ── Background blur ─────────────────────────────────────────────────
    // "Halo" masks a blurred layer to a soft rectangle around the preview. The
    // mask is rendered once and the oversized layer is then only translated,
    // which is far cheaper than a new mask per frame. It is rebuilt when the
    // preview changes size or moves too far for the oversize to cover.
    const HALO_INFLATE = 1500;
    const blur = {
        node: null,
        origin: null, // preview rect the current mask was rendered for
        show() {
            if (CONFIG.blurMode === 'Off') return;
            if (!blur.node) {
                blur.node = el('div', 'ht-blur');
                if (CONFIG.blurMode === 'Halo') blur.node.style.inset = `-${HALO_INFLATE}px`;
                document.body.appendChild(blur.node);
                void blur.node.offsetHeight;
            }
            blur.origin = null;
            blur.sync();
            blur.node.classList.add('ht-shown');
        },
        sync() {
            if (!blur.node || CONFIG.blurMode !== 'Halo' || !session || document.fullscreenElement) return;
            const rect = session.container.getBoundingClientRect();
            const { origin } = blur;
            const dx = origin ? rect.left - origin.left : 0;
            const dy = origin ? rect.top - origin.top : 0;
            const reach = HALO_INFLATE * 0.6;
            if (origin && Math.abs(rect.width - origin.width) <= 1 && Math.abs(rect.height - origin.height) <= 1
                && Math.abs(dx) < reach && Math.abs(dy) < reach) {
                blur.node.style.transform = `translate3d(${Math.round(dx)}px, ${Math.round(dy)}px, 0)`;
                return;
            }
            blur.origin = rect;
            blur.node.style.transform = 'translate3d(0, 0, 0)';
            blur.node.style.maskImage = blur.node.style.webkitMaskImage = haloMask(rect);
        },
        hide() {
            const { node } = blur;
            if (!node) return;
            blur.node = null; // a preview opening during the fade gets its own layer
            node.classList.remove('ht-shown');
            setTimeout(() => node.remove(), FADE_MS);
        },
    };

    function haloMask(rect) {
        const falloff = CONFIG.blurFalloffRadius;
        const radius = CONFIG.borderRadius + falloff;
        const canvasWidth = window.innerWidth + HALO_INFLATE * 2;
        const canvasHeight = window.innerHeight + HALO_INFLATE * 2;
        const svg = `<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 ${canvasWidth} ${canvasHeight}' preserveAspectRatio='none'>`
            + `<defs><filter id='b' x='-50%' y='-50%' width='200%' height='200%'><feGaussianBlur stdDeviation='${Math.max(1, Math.round(falloff / 3))}'/></filter></defs>`
            + `<rect x='${Math.round(rect.left + HALO_INFLATE - falloff)}' y='${Math.round(rect.top + HALO_INFLATE - falloff)}'`
            + ` width='${Math.round(rect.width + 2 * falloff)}' height='${Math.round(rect.height + 2 * falloff)}' rx='${radius}' ry='${radius}' fill='white' filter='url(#b)'/></svg>`;
        return `url("data:image/svg+xml;utf8,${encodeURIComponent(svg)}")`;
    }

    // ── Players ─────────────────────────────────────────────────────────
    // Both players share one interface, so the rest of the script does not care
    // where a trailer comes from:
    //   node, state { paused, muted, volume, time, duration, seekable },
    //   start(), play(), pause(), seek(seconds), setVolume(0-100),
    //   setMuted(bool), resize(width, height), destroy()
    // and report through hooks:
    //   aspect(ratio), ready(), update(), ended(), error(reason), soundBlocked()

    // Browsers refuse sound until the user has interacted with the page (#16).
    const mayPlaySound = () => !navigator.userActivation || navigator.userActivation.hasBeenActive;

    /**
     * Returns the MIME type if the browser can play the file as it is, else
     * null. Unmodified files are seekable and cost the server nothing;
     * everything else goes through Jellyfin's remux, which cannot seek (#25).
     */
    function directPlayType(trailer) {
        const containers = { mp4: 'video/mp4', m4v: 'video/mp4', webm: 'video/webm', mkv: 'video/x-matroska' };
        // Chromium only answers for the full VP9 string; plain 'vp9' yields ''.
        const videoCodecs = {
            h264: 'avc1.640028', avc: 'avc1.640028', hevc: 'hvc1.1.6.L120.90', h265: 'hvc1.1.6.L120.90',
            vp8: 'vp8', vp9: 'vp09.00.10.08', av1: 'av01.0.08M.08',
        };
        const audioCodecs = { aac: 'mp4a.40.2', mp3: 'mp4a.6B', opus: 'opus', vorbis: 'vorbis', flac: 'flac', ac3: 'ac-3', eac3: 'ec-3' };
        const mime = containers[trailer.Container];
        const video = videoCodecs[trailer.VideoCodec];
        const audio = audioCodecs[trailer.AudioCodec];
        if (!mime || !video || (trailer.AudioCodec && !audio)) return null;
        // No browser decodes 10-bit H.264, and canPlayType cannot tell.
        if (video.startsWith('avc1') && trailer.VideoBitDepth > 8) return null;
        const type = `${mime}; codecs="${[video, audio].filter(Boolean).join(', ')}"`;
        return document.createElement('video').canPlayType(type) ? type : null;
    }

    function createVideoPlayer(trailer, muted, hooks) {
        const video = el('video', 'ht-media', { preload: 'auto', playsInline: true });
        const remuxUrl = trailer.IsRemote ? null : `${API_URL}/Videos/${trailer.Id}/stream`;
        let destroyed = false;
        let fallbackUrl = null;
        let source = trailer.Path;
        if (!trailer.IsRemote) {
            const type = directPlayType(trailer);
            source = type ? `${remuxUrl}?static=true` : remuxUrl;
            fallbackUrl = type ? remuxUrl : null;
            log(type ? `Direct play (${type})` : `Server remux (${trailer.Container}, ${trailer.VideoCodec}, ${trailer.AudioCodec})`);
        }

        const isSeekable = () => video.seekable.length > 0 && video.seekable.end(video.seekable.length - 1) > 0;
        const startTime = () => (isSeekable() && video.duration > CONFIG.startSeconds + 5 ? CONFIG.startSeconds : 0);
        const on = (event, handler) => video.addEventListener(event, () => { if (!destroyed) handler(); });

        const player = {
            node: video,
            get state() {
                const known = Number.isFinite(video.duration) && video.duration > 0 && isSeekable();
                return {
                    paused: video.paused,
                    muted: video.muted || video.volume === 0,
                    volume: Math.round(video.volume * 100),
                    time: video.currentTime,
                    duration: known ? video.duration : 0,
                    seekable: known,
                };
            },
            start() {
                video.volume = prefs.volume / 100;
                video.muted = muted;
                video.src = source;
            },
            async play() {
                try {
                    await video.play();
                } catch (error) {
                    if (destroyed || error.name !== 'NotAllowedError' || video.muted) return;
                    video.muted = true;
                    hooks.soundBlocked();
                    video.play().catch(e => log('Muted playback failed:', e.message));
                }
            },
            pause: () => video.pause(),
            seek(seconds) { video.currentTime = seconds; },
            setVolume(volume) { video.volume = volume / 100; },
            setMuted(muted) { video.muted = muted; },
            resize() {},
            destroy() {
                destroyed = true;
                video.pause();
                video.removeAttribute('src');
                video.load();
                video.remove();
            },
        };

        on('loadedmetadata', () => {
            if (startTime()) player.seek(startTime());
            if (video.videoWidth && video.videoHeight) hooks.aspect(video.videoWidth / video.videoHeight);
        });
        on('loadeddata', () => {
            hooks.ready();
            if (!document.hidden) player.play();
        });
        on('ended', () => {
            if (!CONFIG.loop) return hooks.ended();
            if (startTime() || isSeekable()) player.seek(startTime());
            else video.load(); // a remuxed stream can only start over
            player.play();
        });
        on('error', () => {
            const code = video.error?.code;
            if (!fallbackUrl) return hooks.error(`media error ${code}`);
            log(`Direct play failed (${code}), trying the server remux`);
            video.src = fallbackUrl;
            fallbackUrl = null;
        });
        ['play', 'pause', 'timeupdate', 'volumechange', 'durationchange', 'canplay'].forEach(event => on(event, hooks.update));
        return player;
    }

    // YouTube picks the stream quality from the size of the iframe. It is
    // rendered at the size of the wanted quality and scaled down, otherwise a
    // small preview would get 240p.
    const YOUTUBE_SIZE = { hd480: [854, 480], hd720: [1280, 720], hd2160: [3840, 2160] }[CONFIG.remoteVideoQuality] || [1920, 1080];

    function createYouTubePlayer(trailer, muted, hooks) {
        const [nativeWidth, nativeHeight] = YOUTUBE_SIZE;
        const params = new URLSearchParams({
            autoplay: 1, mute: 1, controls: 0, playsinline: 1, rel: 0, enablejsapi: 1, disablekb: 1, iv_load_policy: 3, fs: 0,
            origin: window.location.origin,
        });
        if (CONFIG.remoteVideoQuality !== 'adaptive') params.set('vq', CONFIG.remoteVideoQuality);
        if (CONFIG.startSeconds) params.set('start', CONFIG.startSeconds);

        const iframe = el('iframe', 'ht-media ht-youtube');
        // Set before src, or the first navigation is committed without the
        // autoplay permission (#16).
        iframe.allow = 'autoplay; encrypted-media; fullscreen; picture-in-picture';
        iframe.referrerPolicy = 'strict-origin-when-cross-origin';
        iframe.style.width = `${nativeWidth}px`;
        iframe.style.height = `${nativeHeight}px`;

        const state = { paused: true, muted: true, volume: prefs.volume, time: 0, duration: 0, seekable: true };
        const timers = [];
        let destroyed = false;
        let volumeChangedAt = 0;
        const post = message => iframe.contentWindow?.postMessage(JSON.stringify(message), '*');
        const command = (func, args = []) => post({ event: 'command', func, args });
        const later = (handler, delay) => timers.push(setTimeout(handler, delay));

        function onMessage(event) {
            if (event.source !== iframe.contentWindow || !/^https:\/\/www\.youtube(-nocookie)?\.com$/.test(event.origin)) return;
            let data;
            try {
                data = JSON.parse(event.data);
            } catch {
                return;
            }
            // Private, removed or not embeddable: 2, 5, 100, 101, 150, 153.
            if (data.event === 'onError') return hooks.error(`YouTube error ${data.info}`);
            const info = data.event === 'infoDelivery' && data.info;
            if (!info) return;
            if (info.duration > 0) state.duration = info.duration;
            if (info.currentTime !== undefined) state.time = info.currentTime;
            if (info.muted !== undefined) state.muted = info.muted;
            if (info.volume !== undefined && Date.now() - volumeChangedAt > 500) state.volume = info.volume;
            if (info.playerState !== undefined) {
                state.paused = info.playerState !== 1 && info.playerState !== 3;
                if (info.playerState === 1) hooks.ready();
                if (info.playerState === 0) {
                    if (!CONFIG.loop) return hooks.ended();
                    // Not YouTube's own loop parameter: it brings up playlist buttons.
                    player.seek(state.duration > CONFIG.startSeconds + 5 ? CONFIG.startSeconds : 0);
                    player.play();
                }
            }
            hooks.update();
        }

        iframe.addEventListener('load', () => {
            if (destroyed || !iframe.src) return;
            // YouTube sometimes ignores the first subscription.
            [0, 500, 1500, 3500].forEach(delay => later(() => post({ event: 'listening', id: 1, channel: 'widget' }), delay));
            later(() => {
                command('setVolume', [prefs.volume]);
                if (muted) return;
                if (mayPlaySound()) command('unMute');
                else hooks.soundBlocked();
            }, 100);
            // Show the player even if it never reports "playing", so a
            // consent or sign-in page is visible instead of nothing.
            later(hooks.ready, 3000);
        });
        window.addEventListener('message', onMessage);

        const player = {
            node: iframe,
            state,
            start() { iframe.src = `https://www.youtube-nocookie.com/embed/${youTubeId(trailer.Path)}?${params}`; },
            // The state is set right away: YouTube's answer takes a moment.
            play() {
                state.paused = false;
                command('playVideo');
            },
            pause() {
                state.paused = true;
                command('pauseVideo');
            },
            seek(seconds) {
                state.time = seconds;
                command('seekTo', [seconds, true]);
            },
            setVolume(volume) {
                volumeChangedAt = Date.now();
                state.volume = volume;
                command('setVolume', [volume]);
            },
            setMuted(muted) {
                state.muted = muted;
                command(muted ? 'mute' : 'unMute');
            },
            // Cover the container like object-fit does for <video>. The rounded
            // corners are repeated here because Chromium's compositor lets a
            // strongly scaled iframe escape the clip of its parent.
            resize(width, height) {
                const scale = Math.max(width / nativeWidth, height / nativeHeight);
                const cropX = (nativeWidth - width / scale) / 2;
                const cropY = (nativeHeight - height / scale) / 2;
                iframe.style.transform = `scale(${scale}) translate(${-cropX}px, ${-cropY}px)`;
                iframe.style.clipPath = `inset(${cropY}px ${cropX}px round ${CONFIG.borderRadius / scale}px)`;
            },
            destroy() {
                destroyed = true;
                timers.forEach(clearTimeout);
                window.removeEventListener('message', onMessage);
                // Removing it, not navigating to about:blank: that would add an
                // entry to the browser history (#15).
                iframe.remove();
            },
        };
        return player;
    }

    const createPlayer = trailer => (trailer.IsRemote && youTubeId(trailer.Path) ? createYouTubePlayer : createVideoPlayer);

    // ── Subtitles ───────────────────────────────────────────────────────
    /**
     * Jellyfin delivers text subtitles as WebVTT. The browser does the timing,
     * but the text is drawn here: its own rendering is tiny in a small preview
     * and disappears behind the control bar.
     */
    function createSubtitles(trailer, video, container) {
        const info = trailer.Subtitle;
        const node = el('div', 'ht-subtitles');
        const track = el('track', '', {
            kind: 'subtitles',
            src: `${API_URL}/Videos/${trailer.Id}/${trailer.Id}/Subtitles/${info.Index}/Stream.vtt`,
        });
        video.append(track);
        container.append(node);
        const draw = () => {
            const cues = subtitles.enabled ? [...track.track.activeCues || []] : [];
            node.replaceChildren(...cues.map(cue => {
                const line = el('div', '');
                line.append(cue.getCueAsHTML());
                return line;
            }));
        };
        const subtitles = {
            enabled: false,
            name: info.Name,
            set(enabled) {
                subtitles.enabled = enabled;
                track.track.mode = enabled ? 'hidden' : 'disabled'; // hidden: timed, but not drawn by the browser
                draw();
            },
            destroy: () => node.remove(),
        };
        track.track.addEventListener('cuechange', draw);
        subtitles.set(prefs.subtitles ?? info.Enabled);
        return subtitles;
    }

    // ── Preview session ─────────────────────────────────────────────────
    let session = null; // the open preview
    let pending = null; // { card } while its trailer is being looked up

    const isLocked = () => CONFIG.persistent && CONFIG.lockWhilePlaying && !!(session || pending);

    async function openPreview(card, itemId, clicked = false) {
        clearProgress();
        if (!isCardVisible(card)) return;
        if (session || pending) {
            const current = (session || pending).card;
            if (current === card || isLocked()) return;
            closePreview();
        }

        const request = pending = { card, clicked };
        toast.loading();
        let trailers;
        try {
            trailers = await getTrailers(itemId);
        } catch (error) {
            log('Trailer lookup failed:', error);
        }
        if (pending !== request) return; // closed or replaced meanwhile
        pending = null;
        if (!isCardVisible(card)) return toast.hide();
        if (!trailers) return toast.error(t('failed'));
        if (!trailers.length) return toast.error(t('none'));

        const container = el('div', `ht-preview${CONFIG.persistent ? ' ht-interactive' : ''}`);
        container.style.setProperty('--ht-opacity', CONFIG.opacity);
        container.style.setProperty('--ht-radius', `${CONFIG.borderRadius}px`);
        session = { card, cardRect: card.getBoundingClientRect(), itemId, container, trailers, index: 0, failed: new Set(), aspect: 16 / 9, shift: { x: 0, y: 0 }, visible: false };
        document.body.appendChild(container);
        session.ui = createUi(session);
        playTrailer(session, 0);
        if (ANCHORED) requestAnimationFrame(function tick() {
            if (session?.container !== container) return;
            followCard(session);
            requestAnimationFrame(tick);
        });
    }

    function playTrailer(target, index) {
        const trailer = target.trailers[index];
        log(`Playing trailer ${index + 1}/${target.trailers.length}:`, trailer);
        target.player?.destroy();
        target.subtitles?.destroy();
        target.index = index;
        target.soundBlocked = false;
        if (trailer.IsRemote) target.aspect = 16 / 9;

        // Reports of a player that has been replaced are ignored.
        const guard = handler => (...args) => { if (session === target && target.player === player) handler(...args); };
        const player = createPlayer(trailer)(trailer, target.muted ?? prefs.muted, {
            aspect: guard(ratio => {
                target.aspect = ratio;
                layout(target);
            }),
            ready: guard(() => {
                if (target.failed.size) preferWorkingTrailer(target);
                if (document.hidden) {
                    target.resume = true;
                    player.pause();
                }
                if (target.visible) return;
                target.visible = true;
                toast.hide();
                target.container.classList.add('ht-shown');
                blur.show();
                target.ui.reveal();
            }),
            update: guard(() => target.ui.update()),
            ended: guard(closePreview),
            error: guard(reason => {
                log('Trailer failed:', reason);
                target.failed.add(index);
                const next = nextTrailer(target);
                if (next !== null) return playTrailer(target, next);
                closePreview();
                toast.error(t('unavailable'));
            }),
            soundBlocked: guard(() => {
                target.soundBlocked = true;
                target.ui.update();
            }),
        });
        target.player = player;
        target.container.prepend(player.node);
        target.subtitles = trailer.Subtitle ? createSubtitles(trailer, player.node, target.container) : null;
        layout(target);
        target.ui.update();
        player.start();
    }

    /** Index of the next trailer that has not failed, or null if there is no other. */
    function nextTrailer(target) {
        const count = target.trailers.length;
        for (let step = 1; step < count; step++) {
            const index = (target.index + step) % count;
            if (!target.failed.has(index)) return index;
        }
        return null;
    }

    /** Lets the next hover start with the trailer that worked instead of failing again first. */
    function preferWorkingTrailer(target) {
        const working = target.trailers.filter((_, index) => !target.failed.has(index));
        const cached = trailerCache.get(cacheKey(target.itemId));
        if (cached) cached.trailers = Promise.resolve(working);
    }

    function closePreview() {
        pending = null;
        toast.hide();
        blur.hide();
        if (!session) return;
        const { card, container, player, ui } = session;
        session = null;
        dragging = false; // a grip that is gone never reports the end of its drag
        // Closed with the pointer on it: whatever card is underneath was not pointed at.
        if (isPointerOn(container)) {
            ignoredCard = card;
            waitForMovement();
        }
        if (document.fullscreenElement === container) document.exitFullscreen().catch(() => {});
        ui.destroy();
        player.destroy();
        container.classList.remove('ht-shown');
        setTimeout(() => container.remove(), FADE_MS);
    }

    function toggleSound(target) {
        const { player } = target;
        const muted = !target.soundBlocked && !player.state.muted;
        target.soundBlocked = false;
        // Unmuting at volume 0 would change nothing audible.
        if (!muted && player.state.volume === 0) changeVolume(target, CONFIG.volume || 50);
        player.setMuted(muted);
        target.muted = muted;
        prefs.write({ muted });
        target.ui.update();
    }

    function changeVolume(target, value) {
        const volume = clamp(Math.round(value), 0, 100);
        target.soundBlocked = false;
        target.player.setVolume(volume);
        target.muted = volume === 0;
        target.player.setMuted(target.muted);
        prefs.write({ volume, muted: volume === 0 });
        target.ui.update();
    }

    function toggleSubtitles(target) {
        if (!target.subtitles) return;
        target.subtitles.set(!target.subtitles.enabled);
        prefs.write({ subtitles: target.subtitles.enabled });
        target.ui.update();
    }

    function togglePlay({ player }) {
        if (player.state.paused) player.play();
        else player.pause();
    }

    function toggleFullscreen({ container }) {
        if (document.fullscreenElement) document.exitFullscreen();
        else container.requestFullscreen?.().catch(error => log('Fullscreen refused:', error.message));
    }

    function playNext(target) {
        const next = nextTrailer(target);
        if (next !== null) playTrailer(target, next);
    }

    // ── Preview UI ──────────────────────────────────────────────────────
    function formatTime(seconds) {
        const total = Math.max(0, Math.floor(seconds) || 0);
        return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`;
    }

    function cardLink(card) {
        return card.querySelector('a[href*="details?id="]')?.getAttribute('href') || `#/details?id=${cardId(card)}`;
    }

    const NO_UI = { update() {}, reveal() {}, destroy() {} };

    /** Builds title bar, control bar and grips. Without persistence the pointer never reaches them, so there are none. */
    function createUi(target) {
        const { container, card } = target;
        if (!CONFIG.persistent || (!HAS_CONTROLS && !FIXED)) return NO_UI;

        const parts = {};
        const ui = {
            update,
            reveal() {
                show();
                hideLater(2500);
            },
            destroy() {
                clearTimeout(hideTimer);
            },
        };

        const top = el('div', 'ht-bar ht-top');
        if (FIXED) {
            parts.move = iconButton('ht-move', 'move', t('move'));
            top.append(parts.move);
        }
        if (HAS_CONTROLS) {
            const surface = el('div', 'ht-surface');
            let wasPaused = false;
            surface.addEventListener('click', event => {
                if (event.detail > 1) return; // second half of a double-click
                wasPaused = target.player.state.paused;
                if (target.soundBlocked) toggleSound(target);
                else togglePlay(target);
            });
            surface.addEventListener('dblclick', () => {
                if (target.player.state.paused !== wasPaused) togglePlay(target);
                toggleFullscreen(target);
            });
            container.append(surface);

            parts.sound = el('button', 'ht-sound-hint', { type: 'button', innerHTML: ICONS.muted });
            parts.sound.append(el('span', '', { textContent: t('sound') }));
            parts.sound.addEventListener('click', () => toggleSound(target));
            container.append(parts.sound);

            if (CONFIG.showTitle) {
                const title = el('a', 'ht-title', { textContent: target.trailers[0].Title, title: t('details') });
                title.href = cardLink(card);
                title.addEventListener('click', () => setTimeout(closePreview));
                top.append(title);
            }
            top.append(el('span', 'ht-spacer'));
            if (target.trailers.length > 1) {
                parts.count = el('span', 'ht-count');
                parts.next = iconButton('ht-next', 'next', t('next'));
                parts.next.addEventListener('click', () => playNext(target));
                top.append(parts.count, parts.next);
            }
            const close = iconButton('ht-close', 'close', t('close'));
            close.addEventListener('click', closePreview);
            top.append(close);
            container.append(createControlBar());
        } else {
            top.append(el('span', 'ht-spacer'));
        }
        if (FIXED) {
            parts.resize = iconButton('ht-resize', 'resize', t('resize'));
            top.append(parts.resize);
            attachMove(target, parts.move);
            attachResize(target, parts.resize);
        }
        container.append(top);

        // The bars follow the pointer. In fullscreen it is always inside, so
        // there they (and the cursor) go away when it rests.
        let hideTimer = 0;
        const show = () => {
            clearTimeout(hideTimer);
            container.classList.add('ht-bars');
        };
        const hideLater = delay => {
            clearTimeout(hideTimer);
            hideTimer = setTimeout(() => {
                if (!isPointerOn(container) || document.fullscreenElement) container.classList.remove('ht-bars');
            }, delay);
        };
        container.addEventListener('pointermove', () => {
            show();
            if (document.fullscreenElement) hideLater(2500);
        });
        container.addEventListener('pointerleave', () => hideLater(350));
        // Keep keyboard focus on the page; only the sliders need the default action.
        container.addEventListener('mousedown', event => {
            if (!event.target.closest('input')) event.preventDefault();
        });

        function createControlBar() {
            const bar = el('div', 'ht-bar ht-controls');
            parts.play = iconButton('ht-play', 'play', t('play'));
            parts.time = el('span', 'ht-time', { textContent: '0:00' });
            parts.seek = el('input', 'ht-slider ht-seek', { type: 'range', min: 0, max: 100, step: 0.1, value: 0 });
            parts.seek.setAttribute('aria-label', t('seek'));
            parts.duration = el('span', 'ht-time', { textContent: '0:00' });
            parts.mute = iconButton('ht-mute', 'muted', t('mute'));
            parts.volume = el('input', 'ht-slider ht-volume', { type: 'range', min: 0, max: 100, value: prefs.volume });
            parts.volume.setAttribute('aria-label', t('volume'));
            parts.subtitles = iconButton('ht-cc', 'subtitles', t('subtitles'));
            parts.fullscreen = iconButton('ht-fullscreen', 'enterFullscreen', t('fullscreen'));
            bar.append(parts.play, parts.time, parts.seek, parts.duration, parts.mute, parts.volume, parts.subtitles, parts.fullscreen);

            parts.play.addEventListener('click', () => togglePlay(target));
            parts.mute.addEventListener('click', () => toggleSound(target));
            parts.subtitles.addEventListener('click', () => toggleSubtitles(target));
            parts.fullscreen.addEventListener('click', () => toggleFullscreen(target));
            parts.volume.addEventListener('input', () => changeVolume(target, Number(parts.volume.value)));

            // While the handle is held, playback must not move it. 'change' does
            // not fire when it is released where it was grabbed, hence pointerup.
            parts.seek.addEventListener('pointerdown', () => { target.seeking = true; });
            parts.seek.addEventListener('input', () => { parts.time.textContent = formatTime(parts.seek.value); });
            parts.seek.addEventListener('change', () => target.player.seek(Number(parts.seek.value)));
            ['pointerup', 'pointercancel'].forEach(type => parts.seek.addEventListener(type, () => {
                setTimeout(() => { target.seeking = false; }, 100);
            }));
            return bar;
        }

        function setIcon(button, name) {
            if (button.dataset.icon === name) return;
            button.dataset.icon = name;
            button.innerHTML = ICONS[name];
        }

        function update() {
            if (!HAS_CONTROLS || !target.player) return;
            const { paused, muted, volume, time, duration, seekable } = target.player.state;
            setIcon(parts.play, paused ? 'play' : 'pause');
            setIcon(parts.mute, muted ? 'muted' : 'sound');
            setIcon(parts.fullscreen, document.fullscreenElement === container ? 'exitFullscreen' : 'enterFullscreen');
            parts.subtitles.hidden = !target.subtitles;
            parts.subtitles.setAttribute('aria-pressed', !!target.subtitles?.enabled);
            parts.subtitles.title = [t('subtitles'), target.subtitles?.name].filter(Boolean).join(': ');
            container.classList.toggle('ht-sound-blocked', !!target.soundBlocked);
            // Without a length or a seekable range the bar would only snap back (#25).
            container.classList.toggle('ht-no-seek', !seekable || !duration);
            if (duration && Number(parts.seek.max) !== duration) parts.seek.max = duration;
            parts.duration.textContent = formatTime(duration);
            if (!target.seeking) {
                parts.seek.value = time;
                parts.time.textContent = formatTime(time);
            }
            if (Number(parts.volume.value) !== volume) parts.volume.value = volume;
            if (parts.count) {
                parts.count.textContent = `${target.index + 1}/${target.trailers.length}`;
                parts.next.disabled = nextTrailer(target) === null;
            }
        }

        return ui;
    }

    // ── Move and resize (Fixed position) ────────────────────────────────
    let dragging = false;

    /** Pointer capture keeps the drag alive while the pointer is over the YouTube iframe. */
    function attachDrag(handle, { start, move, end }) {
        handle.addEventListener('pointerdown', down => {
            if (down.button !== 0) return;
            down.preventDefault();
            handle.setPointerCapture(down.pointerId);
            dragging = true;
            let moved = false;
            const context = start();
            const onMove = event => {
                const dx = event.clientX - down.clientX;
                const dy = event.clientY - down.clientY;
                if (!dx && !dy && !moved) return;
                moved = true;
                move(context, dx, dy);
            };
            // pointercancel: the browser took over (context menu, focus loss).
            const onEnd = () => {
                handle.removeEventListener('pointermove', onMove);
                handle.removeEventListener('pointerup', onEnd);
                handle.removeEventListener('pointercancel', onEnd);
                if (moved) end();
                // The click that follows the release must not close the preview.
                setTimeout(() => { dragging = false; }, 50);
            };
            handle.addEventListener('pointermove', onMove);
            handle.addEventListener('pointerup', onEnd);
            handle.addEventListener('pointercancel', onEnd);
        });
    }

    function savePosition(rect) {
        prefs.write({ posXPct: rect.left / window.innerWidth, posYPct: rect.top / window.innerHeight });
    }

    function attachMove(target, handle) {
        attachDrag(handle, {
            start: () => target.container.getBoundingClientRect(),
            move: (rect, dx, dy) => placeContainer(target, clampToViewport(rect.left + dx, rect.top + dy, rect.width, rect.height)),
            end: () => { if (session === target) savePosition(target.container.getBoundingClientRect()); },
        });
        handle.addEventListener('dblclick', () => {
            prefs.clearPlacement();
            layout(target);
        });
    }

    /** The grip is the top right corner, so the bottom left one stays where it is. */
    function attachResize(target, handle) {
        attachDrag(handle, {
            start: () => target.container.getBoundingClientRect(),
            move(rect, dx) {
                const width = Math.max(MIN_WIDTH, rect.width + dx);
                const size = fitInto(width, width * rect.height / rect.width, 0.95);
                placeContainer(target, clampToViewport(rect.left, rect.bottom - size.height, size.width, size.height), size);
            },
            end() {
                if (session !== target) return;
                const rect = target.container.getBoundingClientRect();
                prefs.write({ wPct: rect.width / window.innerWidth });
                // Resizing moves the top edge, so a remembered position follows.
                // Without one the configured position stays in charge.
                if (prefs.position) savePosition(rect);
            },
        });
    }

    // ── Hover handling ──────────────────────────────────────────────────
    let hoveredCard = null;
    let hoverTimer = 0;
    let prefetchTimer = 0;
    let progressBar = null;
    let triggerButton = null;
    let overTrigger = false;
    let ignoredCard = null; // clicked card: stays quiet until the pointer has left it
    let pointer = null; // last known position of the pointer
    let quietUntil = 0; // no hover previews before this time
    let restPoint = null; // set after a click or navigation, see waitForMovement

    function clearProgress() {
        progressBar?.remove();
        progressBar = null;
    }

    function cancelHover() {
        clearTimeout(hoverTimer);
        clearTimeout(prefetchTimer);
        clearProgress();
    }

    function scheduleHover(card) {
        const itemId = cardId(card);
        if (!itemId) return;
        cancelHover();
        const delay = Math.max(CONFIG.hoverDelay, quietUntil - performance.now());
        // Look the trailer up while the delay runs, so it starts sooner after it.
        prefetchTimer = setTimeout(() => getTrailers(itemId).then(preconnect, () => {}), Math.min(100, CONFIG.hoverDelay));
        hoverTimer = setTimeout(() => openPreview(card, itemId), delay);
        // Nothing will start while another trailer holds the lock (#23).
        if (!CONFIG.progressIndicator || isLocked()) return;
        progressBar = el('div', 'ht-progress');
        progressBar.style.animationDuration = `${delay}ms`;
        (card.querySelector('.cardScalable') || card).append(progressBar);
    }

    let preconnected = false;
    function preconnect(trailers) {
        if (preconnected || !trailers[0]?.IsRemote) return;
        preconnected = true;
        document.head.append(el('link', '', { rel: 'preconnect', href: 'https://www.youtube-nocookie.com' }));
    }

    function enterCard(card) {
        if (BUTTON_TRIGGER) {
            triggerButton = iconButton('ht-trigger', 'trailer', t('trigger'));
            (card.querySelector('.cardScalable') || card).append(triggerButton);
        } else if (card !== ignoredCard && !restPoint) {
            scheduleHover(card);
        }
    }

    /** A persistent preview stays, but one that is still being looked up was not wanted. */
    function closeAfterLeaving() {
        if (!CONFIG.persistent || (pending && !pending.clicked)) closePreview();
    }

    function leaveCard() {
        cancelHover();
        triggerButton?.remove();
        triggerButton = null;
        overTrigger = false;
        closeAfterLeaving();
    }

    function setHoveredCard(card) {
        if (card !== ignoredCard) ignoredCard = null;
        if (card === hoveredCard) return;
        const previous = hoveredCard;
        hoveredCard = card;
        if (previous) leaveCard();
        if (card) enterCard(card);
    }

    // After a click or navigation a card can appear under a resting pointer.
    // The user did not point at it, so wait until the pointer really moves.
    function waitForMovement() {
        restPoint = pointer;
    }

    // Delegated, so cards added later need no setup and leave nothing behind.
    document.addEventListener('mouseover', event => {
        if (!(event.target instanceof Element)) return;
        setHoveredCard(event.target.closest(CARD_SELECTOR));
        if (!BUTTON_TRIGGER) return;
        const nowOver = !!event.target.closest('.ht-trigger');
        if (nowOver === overTrigger) return;
        overTrigger = nowOver;
        if (!nowOver) cancelHover();
        else if (!restPoint) scheduleHover(hoveredCard);
    }, { capture: true, passive: true });
    document.documentElement.addEventListener('mouseleave', () => setHoveredCard(null));
    document.addEventListener('mousemove', event => {
        pointer = { x: event.clientX, y: event.clientY };
        if (!restPoint || Math.hypot(pointer.x - restPoint.x, pointer.y - restPoint.y) < 5) return;
        restPoint = null;
        if (hoveredCard && hoveredCard !== ignoredCard && (overTrigger || !BUTTON_TRIGGER)) scheduleHover(hoveredCard);
    }, { capture: true, passive: true });

    // Keyboard and TV remotes. Focus lands on a link inside the card, and
    // :focus-visible keeps mouse clicks from counting as focus.
    if (CONFIG.focusTrigger) {
        document.addEventListener('focusin', event => {
            const card = event.target.closest?.(CARD_SELECTOR);
            if (!card || !event.target.matches(':focus-visible') || card.contains(event.relatedTarget)) return;
            scheduleHover(card);
        });
        document.addEventListener('focusout', event => {
            const card = event.target.closest?.(CARD_SELECTOR);
            if (!card || card.contains(event.relatedTarget)) return;
            cancelHover();
            closeAfterLeaving();
        });
    }

    // ── Page events ─────────────────────────────────────────────────────
    function closeEverything(reason) {
        cancelHover();
        if (session || pending) log('Closing preview:', reason);
        closePreview();
    }

    let pressedInside = false;
    document.addEventListener('pointerdown', event => {
        pressedInside = !!session?.container.contains(event.target);
    }, true);

    document.addEventListener('click', event => {
        if (dragging || !(event.target instanceof Element)) return;
        // Safari reports a slider released outside the preview as a click there.
        if (pressedInside && event.detail) return;
        if (session?.container.contains(event.target)) return;
        const card = event.target.closest(CARD_SELECTOR);
        if (event.target.closest('.ht-trigger')) {
            // Jellyfin would open the card.
            event.preventDefault();
            event.stopPropagation();
            const wasOpen = session?.card === card;
            closeEverything('trigger button');
            if (!wasOpen) openPreview(card, cardId(card), true);
            return;
        }
        if (card) {
            ignoredCard = card;
            // The next page takes a moment. Neighbours passed until then are not meant.
            quietUntil = performance.now() + 2000;
        }
        waitForMovement();
        closeEverything('click');
    }, true);

    // Leaving fullscreen resizes the window. Browsers report that before or after
    // 'fullscreenchange', but always once document.fullscreenElement is empty.
    let inFullscreen = false;
    let fullscreenLeftAt = -Infinity;
    const isLeavingFullscreen = () => inFullscreen || performance.now() - fullscreenLeftAt < 1000;
    document.addEventListener('fullscreenchange', () => {
        inFullscreen = !!document.fullscreenElement;
        if (!inFullscreen) fullscreenLeftAt = performance.now();
        if (session?.needsLayout) layout(session);
        session?.ui.update();
        session?.ui.reveal();
        blur.sync();
    });

    // On window, so it runs before Jellyfin's own keyboard navigation.
    window.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            // Leaving fullscreen with Escape should not close the preview too.
            if (!document.fullscreenElement && !isLeavingFullscreen()) closeEverything('Escape');
            return;
        }
        if (!session || !HAS_CONTROLS || event.ctrlKey || event.altKey || event.metaKey) return;
        if (!isPointerOn(session.container) && document.fullscreenElement !== session.container) return;
        if (event.target.matches?.('input:not(.ht-slider), textarea, select, [contenteditable]')) return;
        const { player } = session;
        const { time, duration, volume, seekable } = player.state;
        const seekBy = seconds => { if (seekable && duration) player.seek(clamp(time + seconds, 0, duration - 1)); };
        const actions = {
            ' ': () => togglePlay(session),
            k: () => togglePlay(session),
            m: () => toggleSound(session),
            f: () => toggleFullscreen(session),
            n: () => playNext(session),
            c: () => toggleSubtitles(session),
            ArrowLeft: () => seekBy(-5),
            ArrowRight: () => seekBy(5),
            ArrowUp: () => changeVolume(session, volume + 5),
            ArrowDown: () => changeVolume(session, volume - 5),
        };
        const action = actions[event.key.length === 1 ? event.key.toLowerCase() : event.key];
        if (!action) return;
        event.preventDefault();
        event.stopPropagation();
        action();
    }, true);

    // The first interaction with the page lifts the browser's sound block. A
    // click on the preview itself is handled there.
    ['pointerup', 'keyup'].forEach(type => window.addEventListener(type, event => {
        if (!session?.soundBlocked || session.container.contains(event.target)) return;
        const target = session;
        setTimeout(() => {
            if (session === target && target.soundBlocked && mayPlaySound()) toggleSound(target);
        });
    }, true));

    window.addEventListener('scroll', () => {
        if (!session) return;
        followCard(session);
        blur.sync();
    }, { capture: true, passive: true });

    window.addEventListener('resize', () => {
        // Entering and leaving fullscreen also resizes the window (#18).
        if (session && !document.fullscreenElement && !isLeavingFullscreen()) closeEverything('window resized');
    });

    // Jellyfin mostly navigates with history.pushState, which has no event of its
    // own, so the address is compared as well (#27).
    let currentUrl = window.location.href;
    function checkNavigation() {
        if (window.location.href === currentUrl) return;
        currentUrl = window.location.href;
        waitForMovement();
        closeEverything('navigation');
    }
    ['hashchange', 'popstate'].forEach(type => window.addEventListener(type, checkNavigation));

    // Another video starting (the player, a theme video) wins over the trailer.
    // Media events do not bubble but can be captured. Audio is left alone.
    document.addEventListener('play', event => {
        if (event.target instanceof HTMLVideoElement && !session?.container.contains(event.target)) closeEverything('another video started');
    }, true);

    document.addEventListener('visibilitychange', () => {
        if (!session) return;
        const { player } = session;
        if (document.hidden) {
            session.resume = !player.state.paused;
            if (session.resume) player.pause();
        } else if (session.resume) {
            session.resume = false;
            player.play();
        }
    });

    setInterval(() => {
        checkNavigation();
        // Without persistence the preview belongs to its card. If Jellyfin redraws
        // or hides the card, no mouse event tells us (#27).
        if (!CONFIG.persistent && session && !isCardVisible(session.card)) closeEverything('card disappeared');
    }, 250);

    log('Ready', CONFIG);
})();

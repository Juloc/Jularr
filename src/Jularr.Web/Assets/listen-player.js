// The player in the frame's bar (Components/ListenPlayer.cs): one audio, a queue of items with a kind, the small bar, the big player and its sheets. The calls are those of the old player:
// a playback session per part, its stream, the place every 15 s, on pause, when the page hides and on the way out. What differs between audiobooks and music stands in listen-logic.js.
import { onPage } from './c/dom.js';
import { chapterAt, chapterEnd, chapterTarget, clampPlace, clock, current, fade, hoursMinutes, kindOf, nextPart, partAt, queueOf, resumePlace, sleepLeft, sleepOf, wholeAt } from './listen-logic.js';

const root = document.querySelector('[data-listen-root]');
if (root) start(root);

function start(root) {
    const bar = root.closest('.frame-bar');
    const big = root.querySelector('.listen-big');
    const template = root.querySelector('#listen-track');
    const audio = new Audio();
    audio.preload = 'auto';
    root.append(audio);

    const state = { queue: queueOf([]), place: 0, session: null, loading: false, wanted: false, generation: 0, rate: 1, volume: 1, sleep: null, sleepTimer: 0, token: '', prefs: false, chapter: -2, retried: false };
    const item = () => current(state.queue);
    const word = (name, values = {}) => Object.entries(values).reduce((text, [key, value]) => text.replace(`{${key}}`, value), root.getAttribute(`data-t-${name}`) || '');
    const all = selector => root.querySelectorAll(selector);
    const set = (field, text) => { for (const el of all(`[data-f="${field}"]`)) if (el.textContent !== text) el.textContent = text; };

    // ---- the server ----

    async function api(path, { method = 'GET', body, keepalive = false, again = false } = {}) {
        const headers = { Accept: 'application/json' };
        if (body !== undefined) headers['Content-Type'] = 'application/json';
        if (method !== 'GET') headers.RequestVerificationToken = state.token;
        const response = await fetch(path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body), credentials: 'same-origin', keepalive, redirect: 'manual' });
        if (response.type === 'opaqueredirect' || response.status === 401) throw new Failure('signed_out');
        state.token = response.headers.get('RequestVerificationToken') || state.token;
        if (!response.ok) {
            const problem = await response.json().catch(() => null);
            // a write from a tab that is signed out meanwhile is refused for its token first: a read tells which it is, and brings a new token
            if (problem?.code === 'invalid_antiforgery_token' && !again && item()) {
                await api(`/api/v1/audiobooks/${item().assetId}`);
                return api(path, { method, body, keepalive, again: true });
            }
            throw new Failure(problem?.code === 'storage_waking' ? 'waking' : response.status === 404 || problem?.code === 'unknown_reference' ? 'gone' : 'failed');
        }
        return (response.headers.get('Content-Type') || '').includes('json') ? response.json() : null;
    }

    class Failure extends Error {
        constructor(key) { super(key); this.key = key; }
    }

    function capabilities() {
        const can = type => audio.canPlayType(type) !== '';
        const supported = types => Object.keys(types).filter(name => can(types[name]));
        const containers = supported({ mp4: 'audio/mp4', mp3: 'audio/mpeg', ogg: 'audio/ogg', flac: 'audio/flac', wav: 'audio/wav', aac: 'audio/aac' });
        return {
            containers: [...(can('application/vnd.apple.mpegurl') ? ['hls'] : []), ...containers],
            videoCodecs: [],
            audioCodecs: supported({ aac: 'audio/mp4; codecs="mp4a.40.2"', mp3: 'audio/mpeg', opus: 'audio/webm; codecs="opus"', vorbis: 'audio/webm; codecs="vorbis"', flac: 'audio/flac' })
        };
    }

    // ---- the place: one save in flight, the latest waiting; a place belongs to the part of its session ----

    let saving = Promise.resolve(), pending = null;

    function report(ended = false, completed = false, keepalive = false) {
        const session = state.session;
        if (!session || state.loading || audio.readyState === 0 || session.done) return;
        if (ended) session.done = true;
        const duration = Number.isFinite(audio.duration) ? Math.round(audio.duration * 1000) : null;
        const position = completed && duration ? duration : Math.max(0, Math.round(audio.currentTime * 1000));
        const save = { id: session.id, body: { positionMs: position, durationMs: duration, isEnded: ended, isCompleted: completed } };
        if (keepalive) { api(`/api/v1/playback/sessions/${save.id}`, { method: 'PUT', body: save.body, keepalive: true }).catch(() => {}); return; }
        if (pending && pending.id === save.id) { Object.assign(pending, save); return; }
        pending = save;
        saving = saving.then(async () => {
            const next = pending;
            pending = null;
            if (!next) return;
            for (let attempt = 0; attempt < 3; attempt++) {
                try { await api(`/api/v1/playback/sessions/${next.id}`, { method: 'PUT', body: next.body }); return; }
                catch (error) {
                    if (error.key === 'signed_out' || error.key === 'gone') { fail(error.key); return; }
                    await new Promise(done => setTimeout(done, 2000 * (attempt + 1)));
                }
            }
        });
    }

    // ---- playing ----

    /** Goes to a place of the whole audiobook: within the part that is open by seeking, else with a new session for the part that holds it. */
    async function goTo(wholeMs, play) {
        const now = item();
        if (!now) return;
        const target = clampPlace(wholeMs, now.totalMs);
        const part = partAt(now.parts, target);
        state.wanted = play;
        hideError();
        if (state.sleep?.choice === 'chapter') state.sleep = sleepOf('chapter', Date.now(), now.chapters, target, now.totalMs);
        if (state.session && !state.session.done && !state.loading && state.session.part === part.number && !audio.error) {
            state.place = target;
            audio.currentTime = part.positionMs / 1000;
            if (play) resume(); else report();
            render();
            return;
        }
        report(true);
        const generation = ++state.generation;
        state.session = null;
        state.loading = true;
        state.place = target;
        audio.pause();       // the old part is silent while the next one is asked for
        render();
        try {
            if (!state.prefs) await preferences();
            const plan = await api(`/api/v1/playback/assets/${now.assetId}/sessions`, { method: 'POST', body: { ...capabilities(), partNumber: part.number } });
            if (generation !== state.generation) return;
            state.session = { id: plan.playbackSessionId, part: plan.partNumber ?? part.number, offset: plan.partOffsetMs ?? wholeAt(now.parts, part.number, 0), done: false };
            audio.src = plan.streamUrl;
            audio.addEventListener('loadedmetadata', () => {
                if (generation !== state.generation) return;
                audio.currentTime = part.positionMs / 1000;
                audio.playbackRate = state.rate;
                state.loading = false;
                state.retried = false;
                if (state.wanted) resume();
                render();
            }, { once: true });
            audio.load();
            // inside the tap that asked for it, so a browser that blocks a later start lets this one through
            if (state.wanted) audio.play().catch(() => {});
        } catch (error) {
            if (generation !== state.generation) return;
            state.loading = false;
            fail(error.key || 'failed');
        }
    }

    function resume() {
        state.wanted = true;
        audio.playbackRate = state.rate;
        audio.play().catch(error => { if (error.name === 'NotAllowedError') { state.wanted = false; render(); } });
    }

    function toggle() {
        if (!item()) return;
        if (!state.session || state.session.done || audio.error) { goTo(state.place >= item().totalMs - 1000 ? 0 : state.place, true); return; }
        if (state.loading) { state.wanted = !state.wanted; if (!state.wanted) audio.pause(); render(); return; }
        if (audio.paused) resume(); else { state.wanted = false; audio.pause(); }
    }

    const jump = seconds => goTo(state.place + seconds * 1000, state.wanted);
    const chapterStep = step => { const now = item(); const to = now && chapterTarget(now.chapters, state.place, step); if (to !== null && to !== undefined) goTo(to, state.wanted); };

    // ---- errors ----

    function fail(key) {
        state.wanted = false;
        audio.pause();
        const text = word(key.replace('_', '-'));
        set('error', text);
        for (const line of all('.listen-error')) line.hidden = false;
        show();
        render();
        // sleeping storage wakes by itself: one quiet try after ten seconds
        if (key === 'waking' && !state.retried) { state.retried = true; const generation = state.generation; setTimeout(() => { if (generation === state.generation) goTo(state.place, true); }, 10000); }
    }

    function hideError() { for (const line of all('.listen-error')) line.hidden = true; }

    async function probe() {
        if (!state.session || state.loading && !audio.src) return;
        let key = 'failed';
        try {
            const response = await fetch(audio.currentSrc || audio.src, { headers: { Range: 'bytes=0-0' }, credentials: 'same-origin', redirect: 'manual' });
            key = response.type === 'opaqueredirect' || response.status === 401 ? 'signed_out' : response.status === 404 ? 'gone' : response.status === 503 ? 'waking' : 'failed';
        } catch { /* no line: the general words */ }
        state.loading = false;
        state.session = null;
        fail(key);
    }

    // ---- the item ----

    async function load(assetId, play, at) {
        show();
        let detail;
        try { detail = await api(`/api/v1/audiobooks/${assetId}`); }
        catch (error) {
            if (error.key === 'signed_out' || error.key === 'gone') sessionStorage.removeItem('jularr.listen');
            if (item()) { fail(error.key || 'failed'); return; }
            if (play) fail(error.key || 'failed'); else bar.hidden = true;
            return;
        }
        const book = detail.audiobook;
        const next = {
            kind: 'audiobook', assetId: String(book.mediaAssetId), title: book.title, authors: (detail.book.authors || []).join(', '),
            cover: `${book.coverUrl}${book.coverUrl.includes('?') ? '&' : '?'}w=500`, href: `/audiobooks/${book.mediaAssetId}`,
            parts: detail.parts, totalMs: book.totalDurationMs || detail.parts.reduce((sum, part) => sum + (part.durationMs || 0), 0),
            chapters: detail.chapters.map(chapter => ({ ...chapter, title: chapter.title || word('chapter', { n: chapter.number }) }))
        };
        const resumed = wholeAt(detail.parts, detail.resume.partNumber, detail.resume.positionMs);
        report(true);
        state.generation++;
        state.session = null;
        audio.pause();
        audio.removeAttribute('src');
        state.queue = queueOf([next]);
        state.place = at ?? resumePlace(note(), next.assetId, book.isCompleted ? 0 : resumed, Date.now(), next.totalMs);
        state.chapter = -2;
        sessionStorage.setItem('jularr.listen', next.assetId);
        buildLists();
        show();
        media();
        render();
        if (play) await goTo(state.place, true);
        else if (!state.prefs) await preferences().catch(() => {});
    }

    const NOTE = 'jularr.listen.left';
    function note() { try { return JSON.parse(sessionStorage.getItem(NOTE)); } catch { return null; } }

    function show() {
        bar.hidden = false;
        bar.toggleAttribute('data-keep-on', !!item());
    }

    async function preferences() {
        const settings = await api('/api/v1/playback/preferences');
        const speed = Number(settings?.speed);
        if (speed > 0) state.rate = speed;
        state.prefs = true;
        audio.playbackRate = state.rate;
        render();
    }

    function speed(value) {
        state.rate = value;
        audio.playbackRate = value;
        render();
        api('/api/v1/playback/preferences/speed', { method: 'PUT', body: { speed: value } }).catch(() => {});
    }

    // ---- the sleep timer ----

    function sleep(choice) {
        const now = item();
        state.sleep = now ? sleepOf(choice, Date.now(), now.chapters, state.place, now.totalMs) : null;
        clearInterval(state.sleepTimer);
        audio.volume = state.volume;
        if (state.sleep) state.sleepTimer = setInterval(tick, 500);
        render();
    }

    function tick() {
        if (!state.sleep) return;
        const left = sleepLeft(state.sleep, Date.now(), state.place, state.rate);
        if (left <= 0) { state.wanted = false; audio.pause(); sleep('off'); return; }
        audio.volume = state.volume * fade(left);
        render();
    }

    // ---- what is shown ----

    function buildLists() {
        const now = item();
        for (const list of all('#listen-chapter-list, #listen-side-list')) {
            list.replaceChildren(...now.chapters.map(chapter => {
                const line = template.content.firstElementChild.cloneNode(true);
                const button = line.querySelector('button');
                button.disabled = false;
                button.dataset.chapter = chapter.startMs;
                line.querySelector('.track-index').textContent = chapter.number;
                line.querySelector('.track-title').textContent = chapter.title;
                return line;
            }));
        }
        set('chapters-sum', word('chapters-of', { n: now.chapters.length, time: length(now.totalMs) }));
    }

    function length(ms) {
        const { h, m } = hoursMinutes(ms);
        return word(h ? 'hours' : 'minutes', { h, m });
    }

    function markLists(now, at) {
        const changed = at !== state.chapter;
        state.chapter = at;
        for (const list of all('#listen-chapter-list, #listen-side-list')) {
            [...list.children].forEach((line, index) => {
                const button = line.firstElementChild;
                if (changed) {
                    button.classList.toggle('current', index === at);
                    button.classList.toggle('heard', index < at);
                    if (index === at) button.setAttribute('aria-current', 'true'); else button.removeAttribute('aria-current');
                }
                if (!changed && index !== at) return;
                const chapter = now.chapters[index], end = chapterEnd(now.chapters, index, now.totalMs);
                line.querySelector('.track-time').textContent = index === at ? word('left', { time: clock(end - state.place) }) : clock(end - chapter.startMs);
            });
        }
    }

    function render() {
        const now = item();
        const playing = !!now && state.wanted && (state.loading || !audio.paused);
        root.toggleAttribute('data-playing', playing);
        root.toggleAttribute('data-loading', state.loading);
        for (const key of all('[data-act="toggle"]')) { const name = word(playing ? 'pause' : 'play'); key.setAttribute('aria-label', name); key.title = name; }
        const rate = `${String(state.rate).replace('.', root.getAttribute('data-t-decimal') || '.')}×`;
        set('speed', rate);
        for (const key of all('[data-speed]')) key.setAttribute('aria-pressed', String(Number(key.dataset.speed) === state.rate));
        for (const key of all('[data-sleep]')) key.setAttribute('aria-pressed', String((state.sleep?.choice || 'off') === key.dataset.sleep));
        const sleeping = state.sleep ? sleepLeft(state.sleep, Date.now(), state.place, state.rate) : 0;
        set('sleep', state.sleep ? state.sleep.choice === 'chapter' ? word('chapter-end') : word('sleep-left', { time: clock(sleeping * 1000) }) : word('sleep-end'));
        for (const key of all('[data-act="sleep"]')) key.classList.toggle('on', !!state.sleep);
        if (!now) return;

        const at = chapterAt(now.chapters, state.place);
        const chapter = now.chapters[at];
        const from = chapter ? chapter.startMs : 0, to = chapter ? chapterEnd(now.chapters, at, now.totalMs) : now.totalMs;
        const span = Math.max(1, to - from), into = Math.min(span, Math.max(0, state.place - from));
        set('title', now.title);
        set('sub', chapter ? now.title : now.authors);
        set('chapter', chapter ? chapter.title : now.title);
        set('elapsed', clock(into));
        set('length', clock(span));
        set('remaining', `−${clock(span - into)}`);
        set('to-go', word('to-go', { time: length(Math.max(0, now.totalMs - state.place)) }));
        for (const img of all('img[data-f="cover"], #listen-backdrop > img')) {
            if (img.getAttribute('src') !== now.cover) { img.src = now.cover; img.hidden = false; img.addEventListener('error', () => { img.hidden = true; }, { once: true }); }
        }
        root.querySelector('.listen-ring').style.setProperty('--p', `${now.totalMs ? Math.min(100, state.place / now.totalMs * 100) : 0}%`);
        const value = Math.round(into / span * 1000);
        for (const range of all('input[data-act="seek"]')) {
            if (range === document.activeElement && range.dataset.held) continue;
            range.value = value;
            range.style.setProperty('--p', `${value / 10}%`);
            range.setAttribute('aria-valuetext', `${clock(into)} / ${clock(span)}`);
        }
        for (const link of all('[data-act="book"]')) link.setAttribute('href', now.href);
        const offers = kindOf(now);
        for (const key of all('[data-act="speed"]')) key.hidden = !offers.speed;
        for (const key of all('[data-act="sleep"]')) key.hidden = !offers.sleep;
        for (const key of all('[data-act="chapters"], .listen-side')) key.hidden = !offers.chapters || !now.chapters.length;
        markLists(now, at);
        if (navigator.mediaSession && !state.loading && Number.isFinite(audio.duration) && chapter !== undefined) {
            try { navigator.mediaSession.setPositionState({ duration: span / 1000, position: into / 1000, playbackRate: state.rate }); } catch { /* a browser that refuses it keeps the keys */ }
        }
        if (navigator.mediaSession) navigator.mediaSession.playbackState = playing ? 'playing' : 'paused';
        if (navigator.mediaSession && root.dataset.said !== `${now.assetId}:${at}`) { root.dataset.said = `${now.assetId}:${at}`; media(); }
    }

    function media() {
        const now = item();
        if (!now || !navigator.mediaSession) return;
        const chapter = now.chapters[chapterAt(now.chapters, state.place)];
        navigator.mediaSession.metadata = new MediaMetadata({ title: chapter?.title || now.title, artist: now.authors, album: now.title, artwork: [{ src: new URL(now.cover, location.href).href, sizes: '500x500' }] });
        const offers = kindOf(now);
        const handlers = {
            play: () => { if (audio.paused) toggle(); },
            pause: () => { state.wanted = false; audio.pause(); render(); },
            seekbackward: () => jump(-offers.back),
            seekforward: () => jump(offers.forward),
            previoustrack: () => chapterStep(-1),
            nexttrack: () => chapterStep(1),
            seekto: details => { const at = now.chapters[chapterAt(now.chapters, state.place)]; goTo((at?.startMs || 0) + details.seekTime * 1000, state.wanted); }
        };
        for (const [name, handler] of Object.entries(handlers)) {
            try { navigator.mediaSession.setActionHandler(name, handler); } catch { /* not offered here */ }
        }
    }

    // ---- the big player and the sheets: dialogs, so the focus stays inside and Escape closes; Back closes the big one ----

    let afterBack = null;

    function open() {
        if (!item() || big.open) return;
        history.pushState({ listen: true }, '');
        big.showModal();
    }

    function closeBig() {
        if (!big.open) return;
        if (history.state?.listen) history.back(); else big.close();
    }

    function sheet(id) {
        const dialog = root.querySelector(`#${id}`);
        dialog.showModal();
        dialog.querySelector('.current')?.scrollIntoView({ block: 'center' });
    }

    addEventListener('popstate', () => {
        for (const dialog of all('dialog[open]')) dialog.close();
        if (afterBack) { const to = afterBack; afterBack = null; location.assign(to); }
    });
    big.addEventListener('cancel', event => { event.preventDefault(); closeBig(); });

    root.addEventListener('click', event => {
        const target = event.target instanceof Element ? event.target : null;
        const dialog = target?.closest('dialog');
        if (dialog && target === dialog && dialog !== big) { dialog.close(); return; }
        const chapter = target?.closest('[data-chapter]');
        if (chapter) { if (dialog !== big) dialog.close(); goTo(Number(chapter.dataset.chapter), true); return; }
        const choice = target?.closest('[data-speed], [data-sleep]');
        if (choice) { if (choice.dataset.speed) speed(Number(choice.dataset.speed)); else sleep(choice.dataset.sleep); dialog.close(); return; }
        const control = target?.closest('[data-act]');
        if (!control || control.tagName === 'INPUT') return;
        const offers = kindOf(item());
        switch (control.dataset.act) {
            case 'toggle': toggle(); break;
            case 'back': jump(-offers.back); break;
            case 'forward': jump(offers.forward); break;
            case 'prev': chapterStep(-1); break;
            case 'next': chapterStep(1); break;
            case 'open': open(); break;
            case 'close': closeBig(); break;
            case 'close-sheet': dialog.close(); break;
            case 'chapters': sheet('listen-chapters'); break;
            case 'sleep': sheet('listen-sleep'); break;
            case 'speed': sheet('listen-speed'); break;
            case 'retry': state.retried = false; goTo(state.place, true); break;
            case 'book':
                // the big player's own history entry goes first, then the page of the book is opened like any link
                if (history.state?.listen) { event.preventDefault(); afterBack = control.getAttribute('href'); history.back(); }
                break;
        }
    });

    root.addEventListener('pointerdown', event => { if (event.target.matches?.('input[data-act="seek"]')) event.target.dataset.held = '1'; });
    root.addEventListener('input', event => {
        const input = event.target;
        if (input.dataset.act === 'volume') { state.volume = input.value / 100; audio.volume = state.volume; }
    });
    root.addEventListener('change', event => {
        const input = event.target, now = item();
        if (input.dataset.act !== 'seek' || !now) return;
        delete input.dataset.held;
        const at = chapterAt(now.chapters, state.place), from = now.chapters[at]?.startMs || 0;
        goTo(from + (chapterEnd(now.chapters, at, now.totalMs) - from) * input.value / 1000, state.wanted);
    });

    // ---- the sound ----

    let saved = 0;
    audio.addEventListener('timeupdate', () => {
        if (state.loading || !state.session) return;
        state.place = state.session.offset + audio.currentTime * 1000;
        if (!audio.paused && Date.now() - saved >= 15000) { saved = Date.now(); report(); }
        if (state.sleep?.choice === 'chapter') tick();
        render();
    });
    audio.addEventListener('play', () => { saved = Date.now(); state.wanted = true; render(); });
    audio.addEventListener('pause', () => { if (!state.loading && !audio.ended && !audio.error) { state.wanted = false; report(); } render(); });
    audio.addEventListener('ended', () => {
        const now = item(), session = state.session;
        if (!now || !session) return;
        report(true, true);
        const next = nextPart(now.parts, session.part);
        if (next) goTo(next.offsetMs, state.wanted);
        else { state.wanted = false; state.place = now.totalMs; render(); }
    });
    audio.addEventListener('error', () => { if (audio.getAttribute('src')) probe(); });

    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') report(); });
    addEventListener('pagehide', () => {
        // the report below may arrive after the next page has asked for the place: the tab keeps its own note for that moment
        const now = item();
        if (now) sessionStorage.setItem(NOTE, JSON.stringify({ id: now.assetId, place: Math.round(state.place), time: Date.now() }));
        report(false, false, true);
    });

    // ---- the pages: the play keys and the chapter lines of a page turn on; data-listen names the recording, data-at the place ----

    document.addEventListener('click', event => {
        const key = event.target instanceof Element ? event.target.closest('[data-listen]') : null;
        if (!key || root.contains(key)) return;
        event.preventDefault();
        const id = key.dataset.listen, at = key.dataset.at === undefined ? undefined : Number(key.dataset.at);
        if (item()?.assetId !== id) load(id, true, at);
        else if (at !== undefined) goTo(at, true);
        else if (audio.paused) toggle();
    }, true);

    onPage(() => {
        document.documentElement.setAttribute('data-listening', '');
        for (const line of document.querySelectorAll('.track[data-listen]')) line.disabled = false;
        show();
        if (!item()) bar.hidden = true;
    });

    const last = sessionStorage.getItem('jularr.listen');
    if (last && /^\d+$/.test(last)) load(last, false);
}

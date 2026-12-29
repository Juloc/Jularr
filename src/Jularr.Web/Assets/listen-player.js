// The player in the frame's bar (Components/ListenPlayer.cs): one audio, a queue of items with a kind, the small bar, the big player (the page /listen, filled while it is shown) and the panels. The calls are those of the old player:
// a playback session per part, its stream, the place every 15 s, on pause, when the page hides and on the way out. What differs between audiobooks and music stands in listen-logic.js.
import { onPage } from './c/dom.js';
import { PREPARE_MS, REPEAT, SKIPS_IN_A_ROW, chapterAt, chapterEnd, chapterTarget, clampPlace, clock, current, fade, hoursMinutes, kindOf, nextIndex, nextPart, nextRepeat, partAt, pictureOf, previousIndex, queueOf, resumePlace, sleepLeft, sleepOf, songItem, wholeAt } from './listen-logic.js';

const root = document.querySelector('[data-listen-root]');
if (root) start(root);

function start(root) {
    const bar = root.closest('.frame-bar');
    const template = root.querySelector('#listen-line');
    const audio = new Audio();
    audio.preload = 'auto';
    root.append(audio);

    const state = { queue: queueOf([]), place: 0, session: null, loading: false, wanted: false, generation: 0, rate: 1, volume: 1, sleep: null, sleepTimer: 0, token: '', prefs: false, chapter: -2, retried: false, music: { version: 0, shuffled: false, repeat: REPEAT.none }, failed: new Set(), skips: 0, prepared: null, turn: 0, starting: false, claim: false, looked: false };
    const isMusic = () => item()?.kind === 'music';
    const queueLine = root.querySelector('#listen-song');
    const item = () => current(state.queue);
    const word = (name, values = {}) => Object.entries(values).reduce((text, [key, value]) => text.replace(`{${key}}`, value), root.getAttribute(`data-t-${name}`) || '');
    // the big player is the page's, new with every page change; the bar with its panels stays
    const stage = () => document.querySelector('[data-listen-page]');
    const all = selector => [...root.querySelectorAll(selector), ...stage()?.querySelectorAll(selector) ?? []];
    const inside = target => root.contains(target) || !!stage()?.contains(target);
    const press = (key, on) => { key.setAttribute('aria-pressed', String(on)); key.toggleAttribute('data-on', on); };
    const lists = name => all(`[data-list="${name}"]`);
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
            const text = await response.text().catch(() => '');
            if (text.includes('outdated_version')) throw new Failure('outdated');
            let problem = null;
            try { problem = JSON.parse(text); } catch { /* no problem body */ }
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
        if (!session || state.loading || audio.readyState === 0 || session.done) { if (isMusic()) saveQueue(keepalive); return; }
        if (ended) session.done = true;
        const duration = Number.isFinite(audio.duration) ? Math.round(audio.duration * 1000) : null;
        const position = completed && duration ? duration : Math.max(0, Math.round(audio.currentTime * 1000));
        if (isMusic()) saveQueue(keepalive);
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
                    // a save that belongs to a session already left behind is not worth a word
                    if (error.key === 'signed_out' || (error.key === 'gone' && next.id === state.session?.id)) { fail(error.key); return; }
                    if (error.key === 'gone') return;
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
        const ready = state.prepared?.item === now && target === 0 ? state.prepared.plan : null;
        state.prepared = null;
        const generation = ++state.generation;
        state.session = null;
        state.loading = true;
        state.place = target;
        audio.pause();       // the old part is silent while the next one is asked for
        render();
        try {
            if (!state.prefs) await preferences();
            if (!now.assetId) throw new Failure('gone');
            const plan = ready ?? await api(`/api/v1/playback/assets/${now.assetId}/sessions`, { method: 'POST', body: { ...capabilities(), ...(now.kind === 'music' ? { positionMs: Math.round(target) } : { partNumber: part.number }) } });
            if (generation !== state.generation) return;
            state.session = { id: plan.playbackSessionId, part: plan.partNumber ?? part.number, offset: plan.partOffsetMs ?? wholeAt(now.parts, part.number, 0), done: false };
            audio.src = plan.streamUrl;
            audio.addEventListener('loadedmetadata', () => {
                if (generation !== state.generation) return;
                audio.currentTime = part.positionMs / 1000;
                audio.playbackRate = rate();
                state.loading = false;
                state.skips = 0;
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
        audio.playbackRate = rate();
        audio.play().catch(error => { if (error.name === 'NotAllowedError') { state.wanted = false; render(); } });
    }

    function toggle() {
        if (!item()) return;
        if (!state.session || state.session.done || audio.error) { goTo(state.place >= item().totalMs - 1000 ? 0 : state.place, true); return; }
        if (state.loading) { state.wanted = !state.wanted; if (!state.wanted) audio.pause(); render(); return; }
        if (audio.paused) resume(); else { state.wanted = false; audio.pause(); }
    }

    const rate = () => kindOf(item()).speed ? state.rate : 1;

    const jump = seconds => goTo(state.place + seconds * 1000, state.wanted);

    // ---- errors ----

    function fail(key) {
        const now = item();
        // a song that cannot play is passed over once, with its name said; never round in a circle
        if (now?.kind === 'music' && (key === 'failed' || key === 'gone')) {
            state.failed.add(now.itemId);
            const next = ++state.skips <= SKIPS_IN_A_ROW && state.wanted ? nextIndex(state.queue.items, state.queue.index, state.music.repeat, true, state.failed) : null;
            if (next !== null) { playSong(next, true); say(word('skipped', { title: now.title })); setTimeout(hideError, 6000); return; }
        }
        state.wanted = false;
        audio.pause();
        say(word(key.replace('_', '-')));
        render();
        // sleeping storage wakes by itself: one quiet try after ten seconds
        if (key === 'waking' && !state.retried) { state.retried = true; const generation = state.generation; setTimeout(() => { if (generation === state.generation) goTo(state.place, true); }, 10000); }
    }

    function say(text) {
        set('error', text);
        for (const line of all('.listen-error')) line.hidden = false;
        show();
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

    // page: the address of the link that asked. A link to a film or an episode looks the same as one to a recording; what is none opens its page
    async function load(assetId, play, at, page) {
        const turn = ++state.turn;
        if (play) asked();
        if (!page) show();       // from a link the bar waits for the answer: for a film it would only flash
        let detail;
        try { detail = await api(`/api/v1/audiobooks/${assetId}`); }
        catch (error) {
            if (page && error.key === 'gone') {
                if (turn === state.turn) location.assign(page);
                return;
            }
            if (page) show();
            if (error.key === 'signed_out' || error.key === 'gone') sessionStorage.removeItem('jularr.listen');
            if (item()) { fail(error.key || 'failed'); return; }
            if (play) fail(error.key || 'failed'); else bar.hidden = true;
            return;
        }
        if (turn !== state.turn) return;
        show();
        const book = detail.audiobook;
        const next = {
            kind: 'audiobook', assetId: String(book.mediaAssetId), title: book.title, authors: (detail.book.authors || []).join(', '),
            cover: pictureOf(book.coverUrl, 500), href: `/title/${detail.book.workId}`,
            parts: detail.parts, totalMs: book.totalDurationMs || detail.parts.reduce((sum, part) => sum + (part.durationMs || 0), 0),
            chapters: detail.chapters.map(chapter => ({ ...chapter, title: chapter.title || word('chapter', { n: chapter.number }) }))
        };
        const resumed = wholeAt(detail.parts, detail.resume.partNumber, detail.resume.positionMs);
        take(queueOf([next]), at ?? resumePlace(note(), noteId(next), book.isCompleted ? 0 : resumed, Date.now(), next.totalMs));
        sessionStorage.setItem('jularr.listen', next.assetId);
        buildLists();
        render();
        if (play) await goTo(state.place, true);
        else if (!state.prefs) await preferences().catch(() => {});
    }

    const NOTE = 'jularr.listen.left';
    const noteId = entry => entry.kind === 'music' ? `m${entry.itemId}` : entry.assetId;
    function note() { try { return JSON.parse(sessionStorage.getItem(NOTE)); } catch { return null; } }

    /** The big player with nothing to play says so; only once the server has answered, so it never flashes. */
    function markEmpty() { stage()?.toggleAttribute('data-empty', state.looked && !item()); }

    // a small film beside the body (Modules/Player/MiniDock.ts): no song is brought back under it, and pages change softly for it too
    const film = () => document.querySelector(':root > .player-main');
    // one sound at a time: music that is asked for ends the small film, so the two never lie on each other
    const asked = () => window.dispatchEvent(new Event('jularr:music'));
    function show() {
        bar.hidden = false;
        bar.toggleAttribute('data-keep-on', !!item() || !!film());
    }

    async function preferences() {
        const settings = await api('/api/v1/playback/preferences');
        const speed = Number(settings?.speed);
        if (speed > 0) state.rate = speed;
        state.prefs = true;
        audio.playbackRate = rate();
        render();
    }

    function speed(value) {
        state.rate = value;
        audio.playbackRate = value;
        render();
        api('/api/v1/playback/preferences/speed', { method: 'PUT', body: { speed: value } }).catch(() => {});
    }

    // ---- music: the queue is the profile's, on the server ----

    let savingQueue = Promise.resolve(), pendingQueue = null;

    /** Saves the place of the queue: one save in flight, the latest waiting. A queue started elsewhere meanwhile wins and is taken over, without a word. */
    function saveQueue(keepalive = false, extra = null) {
        const now = item();
        if (now?.kind !== 'music') return savingQueue;
        const body = { version: state.music.version, currentItemId: now.itemId, positionMs: Math.max(0, Math.round(state.place)), ...extra };
        if (keepalive) { api('/api/v1/music/queue/state', { method: 'PUT', body, keepalive: true }).catch(() => {}); return savingQueue; }
        const waiting = pendingQueue;
        pendingQueue = { ...waiting, ...body };
        if (waiting) return savingQueue;
        savingQueue = savingQueue.then(async () => {
            const next = pendingQueue;
            pendingQueue = null;
            try { state.music.version = (await api('/api/v1/music/queue/state', { method: 'PUT', body: next })).version; }
            catch (error) {
                // a save of the queue this tab has itself just replaced is nothing to act on
                if (error.key === 'outdated') { if (!state.starting && next.version === state.music.version && item()?.kind === 'music') await loadQueue({ lost: true }); }
                else if (error.key === 'signed_out') fail(error.key);
            }
        });
        return savingQueue;
    }

    async function readQueue() {
        const queue = await api('/api/v1/music/queue');
        return { ...queue, items: queue.items.map(entry => songItem(entry, word('song'))) };
    }

    /** Takes over the queue of the server, paused at its place unless it is to play. False when there is none. */
    async function loadQueue({ play = false, lost = false }) {
        // what is asked for later wins: a slow answer never replaces what the person has started meanwhile
        const turn = ++state.turn;
        let queue;
        try { queue = await readQueue(); }
        catch (error) {
            if (play) fail(error.key || 'failed');
            return false;
        }
        if (turn !== state.turn) return false;
        if (!queue.items.length) { if (sessionStorage.getItem('jularr.listen') === 'music') sessionStorage.removeItem('jularr.listen'); if (isMusic()) clearPlayer(); return false; }
        const found = queue.items.findIndex(entry => entry.itemId === queue.currentItemId);
        const index = Math.max(0, found);
        const next = queue.items[index];
        const place = found < 0 ? 0 : queue.positionMs;
        take(queueOf(queue.items, index), play || lost ? place : resumePlace(note(), noteId(next), place, Date.now(), next.totalMs));
        // the next time this device starts to play the queue, it takes it over from any other
        state.claim = true;
        state.music = { version: queue.version, shuffled: queue.isShuffled, repeat: queue.repeat };
        sessionStorage.setItem('jularr.listen', 'music');
        render();
        if (play) await goTo(state.place, true);
        else if (!state.prefs) await preferences().catch(() => {});
        return true;
    }

    /** Leaves what plays (its place is saved first) and puts another queue into the player. */
    function take(queue, place) {
        report(true);
        state.generation++;
        state.session = null;
        state.loading = false;
        state.prepared = null;
        state.failed.clear();
        state.skips = 0;
        state.wanted = false;
        audio.pause();
        audio.removeAttribute('src');
        sleep('off');
        state.queue = queue;
        state.place = place;
        state.chapter = -2;
        // the chapter lines of a book never stay under a song
        for (const list of lists('chapters')) list.replaceChildren();
        hideError();
        show();
        media();
    }

    function clearPlayer() {
        state.generation++;
        state.session = null;
        state.wanted = false;
        audio.pause();
        audio.removeAttribute('src');
        state.queue = queueOf([]);
        for (const panel of all('[popover]:popover-open')) panel.hidePopover();
        bar.hidden = true;
        bar.removeAttribute('data-keep-on');
        markEmpty();
    }

    /** A new queue from a page: an album, a playlist or the liked songs (all of it, from one song or shuffled). */
    async function startMusic(body) {
        const turn = ++state.turn;
        asked();
        report(true);
        state.starting = true;
        // the press is answered at once: the bar is there and its key turns until the sound does
        show();
        if (!item()) set('chapter', word('loading'));
        render();
        try {
            await savingQueue;
            await api('/api/v1/music/queue', { method: 'PUT', body });
            if (turn === state.turn) await loadQueue({ play: true });
        }
        catch (error) { show(); fail(error.key || 'failed'); }
        finally { state.starting = false; render(); }
    }

    /** The song at a place of the queue, from its start. */
    function playSong(index, play) {
        report(true);
        state.session = null;
        state.queue = queueOf(state.queue.items, index);
        state.place = 0;
        state.chapter = -2;
        media();
        return goTo(0, play);
    }

    function step(by) {
        const now = item();
        if (!now) return;
        if (now.kind !== 'music') {
            const to = chapterTarget(now.chapters, state.place, by);
            if (to !== null && to !== undefined) goTo(to, state.wanted);
            return;
        }
        state.failed.clear();
        state.skips = 0;
        const at = by > 0 ? nextIndex(state.queue.items, state.queue.index, state.music.repeat, true) : previousIndex(state.queue.items, state.queue.index, state.music.repeat, state.place);
        if (at === null) return;
        if (at === state.queue.index) goTo(0, state.wanted); else playSong(at, state.wanted);
    }

    function songEnded() {
        const at = nextIndex(state.queue.items, state.queue.index, state.music.repeat, false, state.failed);
        if (at !== null) {
            if (at === state.queue.index) { state.session = null; goTo(0, state.wanted); } else playSong(at, state.wanted);
            return;
        }
        // the end of the queue: back to its start, silent
        state.session = null;
        state.wanted = false;
        state.prepared = null;
        state.queue = queueOf(state.queue.items, 0);
        state.place = 0;
        audio.removeAttribute('src');
        media();
        saveQueue();
        render();
    }

    function prepare(now) {
        if (state.prepared || state.loading || state.music.repeat === REPEAT.one || now.totalMs - state.place > PREPARE_MS) return;
        const at = nextIndex(state.queue.items, state.queue.index, state.music.repeat, false, state.failed);
        const next = at === null ? null : state.queue.items[at];
        if (!next?.assetId || next === now) return;
        const prepared = state.prepared = { item: next, plan: null };
        api(`/api/v1/playback/assets/${next.assetId}/sessions`, { method: 'POST', body: { ...capabilities(), positionMs: 0 } }).then(plan => { prepared.plan = plan; }).catch(() => {});
    }

    /** The order or the set of the queue was changed here: the server is told, and the list is what the server keeps. */
    async function changeQueue(path, options) {
        try { state.music.version = (await api(path, options)).version; }
        catch (error) { if (error.key === 'signed_out') fail(error.key); }
        await refreshQueue();
    }

    /** Reads the queue again while the song keeps playing (after shuffle, a move or a removal). */
    async function refreshQueue() {
        const now = item();
        if (now?.kind !== 'music') return;
        let queue;
        try { queue = await readQueue(); } catch { return; }
        if (item() !== now) return;
        const index = queue.items.findIndex(entry => entry.itemId === now.itemId);
        state.music = { version: queue.version, shuffled: queue.isShuffled, repeat: queue.repeat };
        state.prepared = null;
        if (index < 0) { if (queue.items.length) await loadQueue({ play: state.wanted }); else clearPlayer(); return; }
        queue.items[index] = now;
        state.queue = queueOf(queue.items, index);
        render();
    }

    function removeSong(id) {
        const index = state.queue.items.findIndex(entry => entry.itemId === id);
        if (index < 0) return;
        const items = state.queue.items.filter(entry => entry.itemId !== id);
        const wasCurrent = index === state.queue.index;
        const play = state.wanted;
        undoable(state.queue.items[index], state.queue.items[index + 1]?.itemId ?? null);
        if (wasCurrent) {
            report(true);
            state.session = null;
            audio.pause();
            audio.removeAttribute('src');
        }
        if (!items.length) { api(`/api/v1/music/queue/items/${id}`, { method: 'DELETE' }).catch(() => {}); clearPlayer(); return; }
        state.queue = queueOf(items, wasCurrent ? index : items.indexOf(item()));
        if (wasCurrent) { state.place = 0; media(); if (play) goTo(0, true); }
        render();
        changeQueue(`/api/v1/music/queue/items/${id}`, { method: 'DELETE' });
    }

    /** A message with one key that takes the step back, at the top of the window. */
    function showToast(toast, undo) {
        document.querySelector('.listen-toast')?.remove();
        const toasts = document.createElement('div');
        toasts.className = 'toasts listen-toast';
        toasts.append(toast);
        toasts.querySelector('form')?.addEventListener('submit', event => { event.preventDefault(); event.stopPropagation(); toasts.remove(); undo(event.target); });
        document.body.append(toasts);
        setTimeout(() => toasts.remove(), 8000);
    }

    /** A removed song can be put back: the toast names it, its key adds it again and moves it where it stood. */
    function undoable(entry, before) {
        const toast = root.querySelector('#listen-removed').content.firstElementChild.cloneNode(true);
        toast.querySelector('[data-f="removed"]').textContent = word('removed', { title: entry.title });
        showToast(toast, () => putBack(entry, before));
    }

    async function putBack(entry, before) {
        if (!isMusic()) { await startMusic({ workUnitIds: [entry.workUnitId] }); return; }
        const had = new Set(state.queue.items.map(other => other.itemId));
        await changeQueue('/api/v1/music/queue/items', { method: 'POST', body: { workUnitIds: [entry.workUnitId], next: false } });
        const added = state.queue.items.find(other => !had.has(other.itemId) && other.workUnitId === entry.workUnitId);
        if (added && before !== null && state.queue.items.some(other => other.itemId === before)) moveSong(added.itemId, before);
    }

    function moveSong(id, before) {
        const now = item();
        const moved = state.queue.items.find(entry => entry.itemId === id);
        if (!moved) return;
        const items = state.queue.items.filter(entry => entry !== moved);
        const at = before === null ? -1 : items.findIndex(entry => entry.itemId === before);
        items.splice(at < 0 ? items.length : at, 0, moved);
        state.queue = queueOf(items, items.indexOf(now));
        render();
        changeQueue(`/api/v1/music/queue/items/${id}`, { method: 'PUT', body: { beforeItemId: before } });
    }

    /** "Up next": the song that plays and those after it. Built again only when the order or the set changed. */
    function queueLists() {
        const coming = isMusic() ? state.queue.items.slice(state.queue.index) : [];
        const key = coming.map(entry => entry.itemId).join();
        for (const list of lists('queue')) {
            if (list.dataset.queue === key) continue;
            list.dataset.queue = key;
            // moved by hand: the rows stand as they should already
            if ([...list.children].map(row => row.dataset.key).join() === key) { markCurrent(list); continue; }
            const held = list.contains(document.activeElement) ? document.activeElement.closest('.sort-row')?.dataset.key : null;
            list.replaceChildren(...coming.map(entry => {
                const line = queueLine.content.firstElementChild.cloneNode(true);
                line.dataset.key = entry.itemId;
                const [title, by] = line.querySelector('.listen-song').children;
                title.textContent = entry.title;
                by.textContent = entry.authors;
                const img = line.querySelector('img');
                // without a picture, or when it cannot be loaded, the tile shows its sign
                if (entry.cover) img.src = entry.cover; else img.removeAttribute('src');
                line.querySelector('.row > .muted').textContent = entry.totalMs ? clock(entry.totalMs) : '';
                rowMenu(line.querySelector('b-menu'), entry);
                return line;
            }));
            markCurrent(list);
            if (held) list.querySelector(`[data-key="${held}"] .sort-grip`)?.focus();
        }
    }

    /** The lines of a row's "⋯", also its right click: the artists, the album, out of the queue. */
    function rowMenu(menu, entry) {
        const album = menu.querySelector('a.menu-item');
        album.href = entry.href;
        menu.querySelector('a[data-dialog]').href = `/playlist-add?song=${entry.workUnitId}&back=%2Flisten`;
        for (const artist of entry.artistRefs) {
            const line = album.cloneNode(true);
            line.href = `/person/${artist.id}`;
            line.lastElementChild.textContent = word('go-to', { name: artist.name });
            album.before(line);
        }
        menu.querySelector('button[name="queue-act"]').value = entry.itemId;
    }

    /** The names under a title: the artists of a song each a link to their page, else the words. */
    function credits(field, now, text) {
        const refs = now.kind === 'music' ? now.artistRefs : [];
        const key = refs.length ? refs.map(artist => artist.id).join() : `\n${text}`;
        for (const el of all(`[data-f="${field}"]`)) {
            if (el.dataset.key === key) continue;
            el.dataset.key = key;
            if (!refs.length) { el.textContent = text; continue; }
            el.replaceChildren(...refs.flatMap((artist, index) => {
                const link = document.createElement('a');
                link.href = `/person/${artist.id}`;
                link.textContent = artist.name;
                return index ? [', ', link] : [link];
            }));
        }
    }

    /** The first row is the song that plays. */
    function markCurrent(list) {
        for (const row of list.children) { const song = row.querySelector('.listen-song'); if (row === list.firstElementChild) song.setAttribute('aria-current', 'true'); else song.removeAttribute('aria-current'); }
    }

    /** A cover, or none where there is none or it cannot be loaded: then the sign under it shows. */
    function picture(img, address) {
        if (!address) { img.removeAttribute('src'); img.hidden = true; return; }
        if (img.getAttribute('src') === address) return;
        img.src = address;
        img.hidden = false;
        img.addEventListener('error', () => { img.hidden = true; }, { once: true });
    }

    // ---- hearts and playlists ----

    async function like(unit, button) {
        const liked = button.getAttribute('aria-pressed') !== 'true';
        const mark = on => {
            for (const key of document.querySelectorAll(`[data-like="${unit}"]`)) press(key, on);
            for (const entry of state.queue.items) if (entry.kind === 'music' && entry.workUnitId === unit) entry.liked = on;
            const now = item();
            if (now?.kind === 'music' && now.workUnitId === unit) for (const key of all('[data-act="like"]')) press(key, on);
        };
        mark(liked);
        try { await api(`/api/v1/music/songs/${unit}/like`, { method: liked ? 'PUT' : 'DELETE' }); }
        catch (error) { mark(!liked); if (error.key === 'signed_out') fail(error.key); }
    }

    // ---- playlists: the window is a page of the server (/playlist-add); while something plays its form is sent from here, so the page under it does not load again ----

    async function sendPlaylist(form) {
        const body = new URLSearchParams(new FormData(form));
        form.closest('dialog')?.close();
        try {
            const answer = await fetch(form.action, { method: 'POST', body, credentials: 'same-origin' });
            const toast = new DOMParser().parseFromString(await answer.text(), 'text/html').querySelector('.toast.hint');
            if (!answer.ok || !toast) throw new Failure('failed');
            showToast(document.importNode(toast, true), undo => sendPlaylist(undo));
        }
        catch { say(word('not-added')); }
    }

    document.addEventListener('submit', event => {
        const form = event.target.closest?.('[data-playlist-add] form');
        if (!form || !item()) return;
        event.preventDefault();
        event.stopPropagation();
        sendPlaylist(form);
    }, true);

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
        for (const list of lists('chapters')) {
            list.dataset.of = now.assetId ?? '';
            list.replaceChildren(...now.chapters.map(chapter => {
                const line = template.content.firstElementChild.cloneNode(true);
                line.dataset.chapter = chapter.startMs;
                line.firstElementChild.textContent = chapter.title;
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
        for (const list of lists('chapters')) {
            [...list.children].forEach((line, index) => {
                if (changed) { if (index === at) line.setAttribute('aria-current', 'true'); else line.removeAttribute('aria-current'); }
                else if (index !== at) return;
                const end = chapterEnd(now.chapters, index, now.totalMs);
                line.lastElementChild.textContent = index === at ? word('left', { time: clock(end - state.place) }) : clock(end - now.chapters[index].startMs);
            });
        }
    }

    function render() {
        const now = item();
        const playing = !!now && state.wanted && (state.loading || !audio.paused);
        const busy = state.starting || state.loading && state.wanted;
        for (const key of all('[data-act="toggle"]')) { const name = word(playing ? 'pause' : 'play'); key.setAttribute('aria-label', name); key.title = name; key.toggleAttribute('data-on', playing); key.classList.toggle('busy', busy); }
        markEmpty();
        const rate = `${String(state.rate).replace('.', root.getAttribute('data-t-decimal') || '.')}×`;
        set('speed', rate);
        for (const pick of all('input[name="listen-speed"]')) pick.checked = Number(pick.value) === state.rate;
        for (const pick of all('input[name="listen-sleep"]')) pick.checked = (state.sleep?.choice || 'off') === pick.value;
        const sleeping = state.sleep ? sleepLeft(state.sleep, Date.now(), state.place, state.rate) : 0;
        set('sleep', state.sleep ? state.sleep.choice === 'chapter' ? word('chapter-end') : word('sleep-left', { time: clock(sleeping * 1000) }) : word('sleep-end'));
        for (const key of all('[data-act="sleep"]')) key.setAttribute('aria-pressed', String(!!state.sleep));
        if (!now) return;

        const music = now.kind === 'music';
        root.setAttribute('data-kind', now.kind);
        stage()?.setAttribute('data-kind', now.kind);
        if (lists('chapters').some(list => list.dataset.of !== (now.assetId ?? ''))) { buildLists(); state.chapter = -2; }
        const at = chapterAt(now.chapters, state.place);
        const chapter = now.chapters[at];
        const from = chapter ? chapter.startMs : 0, to = chapter ? chapterEnd(now.chapters, at, now.totalMs) : now.totalMs;
        const span = Math.max(1, to - from), into = Math.min(span, Math.max(0, state.place - from));
        credits('title', now, music ? now.authors : now.title);
        credits('sub', now, chapter ? now.title : now.authors);
        set('label', music ? now.album : word('book'));
        set('chapter', chapter ? chapter.title : now.title);
        set('elapsed', clock(into));
        set('length', clock(span));
        set('remaining', `−${clock(span - into)}`);
        set('to-go', music ? '' : word('to-go', { time: length(Math.max(0, now.totalMs - state.place)) }));
        for (const img of all('img[data-f="cover"]')) picture(img, now.cover);
        root.querySelector('.listen-ring').style.setProperty('--p', `${now.totalMs ? Math.min(100, state.place / now.totalMs * 100) : 0}%`);
        const value = Math.round(into / span * 1000);
        for (const range of all('input[data-act="seek"]')) {
            if (range === document.activeElement && range.dataset.held) continue;
            range.value = value;
            range.style.setProperty('--p', `${value / 10}%`);
            range.setAttribute('aria-valuetext', `${clock(into)} / ${clock(span)}`);
        }
        for (const link of all('[data-act="album"]')) link.setAttribute('href', now.href);
        const back = encodeURIComponent(location.pathname);
        for (const link of all('a[href^="/playlist-add?queue"]')) link.setAttribute('href', `/playlist-add?queue=1&back=${back}`);
        for (const link of all('[data-act="book"]')) {
            link.setAttribute('href', now.href);
            const name = word(music ? 'to-album' : 'to-book');
            link.setAttribute('aria-label', name);
            const text = link.querySelector('span');
            if (text.textContent !== name) text.textContent = name;
        }
        for (const key of all('[data-act="chapters"]')) key.hidden = !now.chapters.length;
        for (const side of all('.listen-side')) side.hidden = !music && !now.chapters.length;
        for (const [act, audiobookWord, musicWord] of [['prev', 'chapter-back', 'previous'], ['next', 'chapter-next', 'next']]) {
            for (const key of all(`[data-act="${act}"]`)) { const name = word(music ? musicWord : audiobookWord); key.setAttribute('aria-label', name); key.title = name; }
        }
        if (music) {
            for (const key of all('[data-act="shuffle"]')) press(key, state.music.shuffled);
            const repeat = ['repeat-off', 'repeat-all', 'repeat-one'][state.music.repeat - 1];
            for (const key of all('[data-act="repeat"]')) {
                const name = word(repeat);
                key.setAttribute('aria-pressed', String(state.music.repeat !== REPEAT.none));
                key.setAttribute('aria-label', name);
                key.title = name;
                key.toggleAttribute('data-on', state.music.repeat === REPEAT.one);
            }
        }
        queueLists();
        for (const key of all('[data-act="like"]')) press(key, !!now.liked);
        markSongs(now, playing);
        markLists(now, at);
        if (navigator.mediaSession && !state.loading && Number.isFinite(audio.duration)) {
            try { navigator.mediaSession.setPositionState({ duration: span / 1000, position: into / 1000, playbackRate: state.rate }); } catch { /* a browser that refuses it keeps the keys */ }
        }
        if (navigator.mediaSession) navigator.mediaSession.playbackState = playing ? 'playing' : 'paused';
        if (navigator.mediaSession && root.dataset.said !== `${noteId(now)}:${at}`) { root.dataset.said = `${noteId(now)}:${at}`; media(); }
    }

    /**
     * The rows of songs and chapters of the title page. While something plays one row is marked, the playing one; while it is paused the row of the loaded song or chapter is "where you are";
     * with nothing loaded the page stays as the server drew it.
     */
    function markRows(now, playing) {
        const rows = [...document.querySelectorAll('.track-list .episode-row, .episode-row[id^="a"]')];
        if (!now || !rows.length) return;
        const link = row => row.querySelector('a.episode-link');
        let mine = null;
        if (now.kind === 'music') mine = rows.find(row => row.id === `u${now.workUnitId}`);
        else {
            const chapter = now.chapters[chapterAt(now.chapters, state.place)];
            if (chapter) mine = rows.find(row => row.id === `a${chapter.number}` && link(row)?.getAttribute('href')?.startsWith(`/Player/${now.assetId}?`));
        }
        const here = document.querySelector('.episode-row .episode-here')?.textContent || document.documentElement.dataset.here;
        if (here) document.documentElement.dataset.here = here;
        // nothing of this page is in play or paused: the server's marks stand (and are hidden while something plays)
        // the song one came to see (?song=) stays marked whatever plays
        const asked = `u${new URLSearchParams(location.search).get('song')}`;
        for (const row of rows) {
            row.dataset.was ??= row.classList.contains('current') ? '1' : '0';
            const on = row === mine, current = on || row.id === asked || (!mine && !playing && row.dataset.was === '1');
            row.classList.toggle('current', current);
            row.classList.toggle('playing', on && playing);
            if (on) row.setAttribute('aria-current', 'true'); else row.removeAttribute('aria-current');
            if (mine && now.kind !== 'music') {
                let words = row.querySelector('.episode-here');
                if (on && !words && here) { words = document.createElement('b'); words.className = 'episode-here'; words.textContent = here; row.querySelector('.episode-text').append(words); }
                else if (!on) words?.remove();
            }
            // the page's own marks of where one stands are not true while something plays
            for (const mark of row.querySelectorAll('.episode-here')) mark.hidden = playing;
            const line = row.querySelector(':scope > .episode-bar');
            if (line) line.hidden = playing && !on;
        }
    }

    /** The songs of the page that shows the one in play are marked. */
    function markSongs(now, playing) {
        markRows(now, playing ?? !audio.paused);
        for (const line of document.querySelectorAll('[data-song]')) {
            const on = now?.kind === 'music' && Number(line.dataset.song) === now.workUnitId;
            line.classList.toggle('current', on);
            if (on) line.setAttribute('aria-current', 'true'); else line.removeAttribute('aria-current');
        }
    }

    function media() {
        const now = item();
        if (!now || !navigator.mediaSession) return;
        const chapter = now.chapters[chapterAt(now.chapters, state.place)];
        const offers = kindOf(now);
        const music = now.kind === 'music';
        navigator.mediaSession.metadata = new MediaMetadata({ title: chapter?.title || now.title, artist: now.authors, album: music ? now.album : now.title, artwork: now.cover ? [{ src: new URL(now.cover, location.href).href, sizes: '500x500' }] : [] });
        const handlers = {
            play: () => { if (audio.paused) toggle(); },
            pause: () => { state.wanted = false; audio.pause(); render(); },
            seekbackward: offers.back ? () => jump(-offers.back) : null,
            seekforward: offers.forward ? () => jump(offers.forward) : null,
            previoustrack: () => step(-1),
            nexttrack: () => step(1),
            seekto: details => { const at = now.chapters[chapterAt(now.chapters, state.place)]; goTo((at?.startMs || 0) + details.seekTime * 1000, state.wanted); }
        };
        for (const [name, handler] of Object.entries(handlers)) {
            try { navigator.mediaSession.setActionHandler(name, handler); } catch { /* not offered here */ }
        }
    }

    const wide = matchMedia('(min-width: 900px) and (min-height: 521px)');

    /** The panel beside the big cover, open or closed as the person left it. */
    function side(open) {
        localStorage.setItem('jularr.listen.side', open ? '1' : '');
        const page = stage();
        page?.toggleAttribute('data-side', open);
        for (const key of page?.querySelectorAll('[data-act="queue"], [data-act="chapters"]') ?? []) if (wide.matches) key.setAttribute('aria-pressed', String(open)); else key.removeAttribute('aria-pressed');
    }
    wide.addEventListener('change', () => { if (stage()) side(!!localStorage.getItem('jularr.listen.side')); });

    /** The window of the playlists at the song that plays, over this page. */
    function addToPlaylist() {
        const link = document.createElement('a');
        link.href = `/playlist-add?song=${item().workUnitId}&back=${encodeURIComponent(location.pathname)}`;
        link.dataset.dialog = '';
        link.hidden = true;
        stage().append(link);
        link.click();
        link.remove();
    }

    // ---- the big player is a page of its own (/listen), the panels are popovers ----

    // "Small" goes back to the page before (base's data-back); without one it follows its address. Escape presses it
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && !event.defaultPrevented && stage() && !document.querySelector(':popover-open, dialog[open]')) stage().querySelector('[data-act="small"]').click();
    });
    // a list opens at what plays
    root.addEventListener('toggle', event => { if (event.newState === 'open') event.target.querySelector('[aria-current="true"]')?.scrollIntoView({ block: 'center' }); }, true);

    document.addEventListener('click', event => {
        const target = event.target instanceof Element ? event.target : null;
        // a row's menu, also where the right click has put a copy of it
        // the cross of the panel beside the cover
        if (target?.closest('.listen-side .over-head button')) { side(false); return; }
        const act = target?.closest('button[name="queue-act"]');
        if (act) { act.closest('details').open = false; removeSong(Number(act.value)); return; }
        if (!target || !inside(target)) return;
        const more = target.closest('[data-act="more"]');
        if (more) { const box = more.getBoundingClientRect(); more.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: box.left, clientY: box.bottom })); return; }
        const line = target?.closest('.sort-row');
        if (line) {
            const id = Number(line.dataset.key);
            if (target.closest('.listen-song')) {
                const index = state.queue.items.findIndex(entry => entry.itemId === id);
                state.failed.clear();
                if (index === state.queue.index) { if (audio.paused) toggle(); } else if (index >= 0) playSong(index, true);
            }
            return;
        }
        const chapter = target?.closest('[data-chapter]');
        if (chapter) { goTo(Number(chapter.dataset.chapter), true); return; }
        const control = target?.closest('[data-act]');
        if (!control || control.tagName === 'INPUT') return;
        const offers = kindOf(item());
        // beside the cover a wide window has a panel that the key opens and closes; narrower it is the sheet over the page
        if (['queue', 'chapters'].includes(control.dataset.act) && stage()?.contains(control) && wide.matches) { event.preventDefault(); side(!stage().hasAttribute('data-side')); return; }
        switch (control.dataset.act) {
            case 'add': if (isMusic()) addToPlaylist(); break;
            case 'toggle': toggle(); break;
            case 'back': jump(-offers.back); break;
            case 'forward': jump(offers.forward); break;
            case 'prev': step(-1); break;
            case 'next': step(1); break;
            case 'shuffle': saveQueue(false, { isShuffled: !state.music.shuffled }).then(refreshQueue); break;
            case 'repeat': state.music.repeat = nextRepeat(state.music.repeat); state.prepared = null; saveQueue(false, { repeat: state.music.repeat }); render(); break;
            case 'like': if (isMusic()) like(item().workUnitId, control); break;
            case 'retry': state.retried = false; state.failed.clear(); state.skips = 0; goTo(state.place, true); break;
        }
    });

    document.addEventListener('sorted', event => { if (inside(event.target)) moveSong(Number(event.detail.key), event.detail.before === null ? null : Number(event.detail.before)); });
    document.addEventListener('pointerdown', event => { if (event.target.matches?.('input[data-act="seek"]')) event.target.dataset.held = '1'; });
    document.addEventListener('input', event => {
        if (!inside(event.target)) return;
        const input = event.target;
        if (input.dataset.act === 'volume') { state.volume = input.value / 100; audio.volume = state.volume; }
    });
    document.addEventListener('change', event => {
        const input = event.target, now = item();
        if (!inside(input)) return;
        if (input.name === 'listen-speed') { speed(Number(input.value)); return; }
        if (input.name === 'listen-sleep') { sleep(input.value); return; }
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
        if (isMusic()) prepare(item());
        render();
    });
    audio.addEventListener('play', () => {
        saved = Date.now(); state.wanted = true; render();
        // starting to play tells the server where; after a load or a loss it also takes the queue over, so another device stops
        if (isMusic()) { saveQueue(false, state.claim ? { takeOver: true } : null); state.claim = false; }
    });
    audio.addEventListener('pause', () => { if (!state.loading && !audio.ended && !audio.error) { state.wanted = false; report(); } render(); });
    audio.addEventListener('ended', () => {
        const now = item(), session = state.session;
        if (!now || !session) return;
        report(true, true);
        if (now.kind === 'music') { songEnded(); return; }
        const next = nextPart(now.parts, session.part);
        if (next) goTo(next.offsetMs, state.wanted);
        else { state.wanted = false; state.place = now.totalMs; render(); }
    });
    audio.addEventListener('error', () => { if (audio.getAttribute('src')) probe(); });

    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') report(); });
    addEventListener('pagehide', () => {
        // the report below may arrive after the next page has asked for the place: the tab keeps its own note for that moment
        const now = item();
        if (now) sessionStorage.setItem(NOTE, JSON.stringify({ id: noteId(now), place: Math.round(state.place), time: Date.now() }));
        report(false, false, true);
    });

    // ---- the pages: the play keys and the chapter lines of a page turn on; data-listen names the recording, data-at the place ----

    document.addEventListener('click', event => {
        // the card of the queue that runs or stood last: its cover plays on where one is
        const on = event.target instanceof Element ? event.target.closest('a.media-cover[href="/listen"]') : null;
        if (on && !event.button && !event.ctrlKey && !event.metaKey && !event.shiftKey) {
            event.preventDefault();
            event.stopPropagation();
            if (!isMusic()) loadQueue({ play: true }); else if (audio.paused) toggle();
            return;
        }
        const heart = event.target instanceof Element ? event.target.closest('[data-like]') : null;
        if (heart && !inside(heart)) { like(Number(heart.dataset.like), heart); return; }
        // an album, a playlist, the liked songs, an artist or the songs of the page: all of it, shuffled, or from one song
        const music = event.target instanceof Element ? event.target.closest('[data-listen-album], [data-listen-playlist], [data-listen-liked], [data-listen-artist], [data-listen-songs]') : null;
        if (music && !inside(music)) {
            event.preventDefault();
            const start = Number(music.dataset.song) || null;
            const data = music.dataset;
            // the list of all songs has no source of its own: the songs the page shows are queued
            const source = data.listenAlbum ? { albumWorkId: Number(data.listenAlbum) } : data.listenPlaylist ? { playlistId: Number(data.listenPlaylist) } : data.listenArtist ? { artistId: Number(data.listenArtist) }
                : data.listenSongs ? { workUnitIds: [...document.querySelectorAll('[data-listen-songs][data-song]')].map(line => Number(line.dataset.song)) } : { liked: true };
            if (start && isMusic() && item().workUnitId === start) toggle();
            else startMusic({ ...source, startWorkUnitId: start, shuffle: music.dataset.shuffle !== undefined });
            return;
        }
        const key = event.target instanceof Element ? event.target.closest('[data-listen]') : null;
        if (!key || inside(key)) return;
        event.preventDefault();
        const id = key.dataset.listen, at = key.dataset.at === undefined ? undefined : Number(key.dataset.at);
        if (item()?.kind !== 'audiobook' || item().assetId !== id) load(id, true, at);
        else if (at !== undefined) goTo(at, true);
        else if (audio.paused) toggle();
    }, true);

    // the title page (/title/{id}) and the artist page (/person/{id}): a link to /Player/{asset} is a song's row of an album, else a recording's key or chapter; the play form (play, shuffle, from here) becomes the queue
    document.addEventListener('click', event => {
        const link = event.target instanceof Element ? event.target.closest('a[href*="/Player/"]') : null;
        if (!link || inside(link) || event.button || event.ctrlKey || event.metaKey || event.shiftKey) return;
        const url = new URL(link.href, location.href), asset = url.pathname.match(/^\/Player\/(\d+)$/)?.[1];
        if (!asset) return;
        event.preventDefault();
        event.stopPropagation();
        const row = link.closest('.track-list .episode-row[id^="u"]'), album = location.pathname.match(/^\/title\/(\d+)$/)?.[1], artist = location.pathname.match(/^\/person\/(\d+)$/)?.[1];
        if (row && (album || artist)) {
            const song = Number(row.id.slice(1)), source = album ? { albumWorkId: Number(album) } : { artistId: Number(artist) };
            if (isMusic() && item().workUnitId === song) toggle(); else startMusic({ ...source, startWorkUnitId: song, shuffle: false });
            return;
        }
        const at = url.searchParams.has('t') ? Number(url.searchParams.get('t')) * 1000 : undefined;
        if (link.closest('.episode-row.playing')) toggle();
        else if (item()?.kind !== 'audiobook' || item().assetId !== asset) load(asset, true, at, link.href);
        else if (at !== undefined) goTo(at, true);
        else if (audio.paused) toggle();
    }, true);

    document.addEventListener('submit', event => {
        const form = event.target, by = event.submitter;
        const path = new URL(by?.hasAttribute('formaction') ? by.formAction : form.action, location.href).pathname;
        // a playlist's page (/playlist/{id}, /playlist/liked): a song's row (start) and the keys of its head (act=play, shuffle); its other posts (remove, undo) stay the page's own
        const list = path.match(/^\/playlist\/(\d+|liked)$/);
        if (list) {
            const sent = new FormData(form, by), start = Number(sent.get('start')) || null, act = sent.get('act');
            if (!start && act !== 'play' && act !== 'shuffle') return;
            event.preventDefault();
            event.stopPropagation();
            if (start && isMusic() && item().workUnitId === start) toggle();
            else startMusic({ ...(list[1] === 'liked' ? { liked: true } : { playlistId: Number(list[1]) }), startWorkUnitId: start, shuffle: act === 'shuffle' });
            return;
        }
        const to = path.match(/^\/(title|person)\/(\d+)\/play$/);
        if (!to) return;
        const data = new FormData(form, by);
        // "play next" and "play later" stay the page's own post: it says so itself, and the queue is read again with the page
        if (data.has('next') || data.has('later')) return;
        event.preventDefault();
        event.stopPropagation();
        startMusic({ ...(to[1] === 'title' ? { albumWorkId: Number(to[2]) } : { artistId: Number(to[2]) }), startWorkUnitId: Number(data.get('start')) || null, shuffle: data.get('shuffle') === '1' });
    }, true);

    // an old address of the player (/Player/{file}) leads to the big player with what to start: an album from a song on, or a recording's file
    let opened = false;
    function startAsked() {
        const asked = new URLSearchParams(location.search), file = asked.get('file'), album = Number(asked.get('album'));
        if (!stage() || !(album || /^\d+$/.test(file ?? ''))) return false;
        // once: a reload goes on where the player then stands
        history.replaceState(history.state, '', location.pathname);
        opened = true;
        // the page has just been loaded: a read comes first, it brings the token the write of the queue needs
        if (album) api('/api/v1/music/queue').catch(() => {}).then(() => startMusic({ albumWorkId: album, startWorkUnitId: Number(asked.get('song')) || null, shuffle: false }));
        else load(file, true, asked.has('t') ? Number(asked.get('t')) * 1000 : undefined);
        return true;
    }

    onPage(() => {
        for (const line of document.querySelectorAll('.track[data-listen], .music-tracks .track, [data-like]')) line.disabled = false;
        // under the big player nothing of the frame is in reach of the keyboard
        if (stage()) side(!!localStorage.getItem('jularr.listen.side'));
        if (stage()) for (const part of document.querySelectorAll('.side, .shell-head, .shell-tabs, .skip')) part.inert = true;
        show();
        if (startAsked()) return;
        if (!item()) { bar.hidden = true; markEmpty(); if (!film() && sessionStorage.getItem('jularr.listen') === 'music') loadQueue({}); }
        else { render(); if (isMusic()) refreshQueue(); }
    });

    // where this page stood, for the small film that leads back to it
    addEventListener('pagehide', () => sessionStorage.setItem('jularr.place', JSON.stringify([location.pathname + location.search, scrollY])));

    const last = sessionStorage.getItem('jularr.listen');
    (film() || opened ? Promise.resolve() : last && /^\d+$/.test(last) ? load(last, false) : loadQueue({})).finally(() => { state.looked = true; markEmpty(); });
}

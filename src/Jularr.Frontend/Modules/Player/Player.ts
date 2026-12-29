import { updateRangeValue } from "../../Framework/Components/Range";
import { progressReporter } from "../Tracking/Progress";
import type { Frame } from "./Frame";
import { Choices } from "./Choices";
import { enableMiniDrag, savedCorner } from "./MiniDrag";
import type { CastSender, CastState } from "./Cast";
import { CastQueue, type QueueApi, type QueueChoice, type QueueEntry, type QueueItem } from "./CastQueue";
import { awake, focus } from "../Playback/MediaFocus";
import type { StyledSubtitles } from "./StyledSubtitles";
import { deviceKind, libassWanted } from "./Device";
import { Automatic, nextQuality, recordStall, StallSeconds, troubled } from "./AutoQuality";
import { subtitleLines } from "./SubtitleLines";
import { lookPanel } from "./SubtitleLook";
import { AudioLimit, Neutral, offsetText as shiftText, splitLanguages, startsNow, SubtitleLimit, videoTime, type Timing } from "./SyncMath";
import { syncStrip } from "./SyncStrip";
import { waveform } from "./Waveform";
import { pickSecondSubtitle, pickTranslationSource, SecondSubtitleLine, type SubtitleOption } from "./Subtitles";
import { healed, AttemptsBeforeNotice, LostProbeSeconds, replanDelay, restartPoint, sessionLost, stallStep } from "./Recovery";
import { activeMarker, chapterIndexAt, markerKey, modeFor, parseMarkers, parseMode, shouldAutoSkip, skipPlan, skipShown, SkipShowSeconds, type Marker } from "./Skip";

// Playback client: capability probe, server PlaybackPlan, transport and progress reporting.
interface PlaybackPlan {
    playbackSessionId: string;
    playbackModeTypeId: number;
    streamUrl: string;
    resumePositionMs: number;
    isReduced?: boolean;
    // The Owner's choices: seconds to load ahead, seconds of a standing picture before asking after the session.
    audioOffsetMs?: number;
    audioTempo?: number;
    bufferSeconds?: number;
    reconnectSeconds?: number;
}

const Modes = ["", "DirectPlay", "Remux", "Transcode"];
const ReportInterval = 15_000;
// Seconds a conversion loads ahead when the server names none.
const DefaultBufferSeconds = 120;
// Safari's own extension of the video element for AirPlay.
interface AirPlayVideo extends HTMLVideoElement { webkitShowPlaybackTargetPicker?(): void; }

const IdleDelay = 3_000;
const MaxRecoveries = 5;
const WakeRetries = 6;
const TvAddress = "/api/v1/playback/tvs";

// The view the player is in is shared by every item it plays one after the other: the bar or the whole screen, and whether the whole screen holds a history entry of its own
// (a Back then shrinks it instead of leaving the page).
const view = { mini: false, pushed: false };
let frame: Frame;

// Starts the player that is in the page and not started yet; the launcher asks for it again when it brings a player into a page that has none.
function mount(): void {
    const element = document.querySelector<HTMLElement>('.player[data-start-url]:not([data-start-url=""]):not([data-mounted])');
    if (!element) return;
    element.dataset.mounted = "";
    void start(element).catch(() => {
        const status = element.querySelector<HTMLElement>('[data-role=status]');
        if (status) {
            status.textContent = element.querySelector('[data-status=failed]')?.textContent ?? '';
            status.hidden = false;
        }
        const loading = element.querySelector<HTMLElement>('[data-role=loading]');
        if (loading) loading.hidden = true;
    });
}

// The entry of a page gives the player its frame and starts it.
export function run(around: Frame): void {
    frame = around;
    window.addEventListener("jularr:player-mount", mount);
    mount();
    document.documentElement.dataset.playerReady = "";
}

// After the end: from the whole screen the viewer is taken back to where they came from; the bar just goes away.
function leave(wasMini: boolean, backHref: string): void {
    if (wasMini) { view.mini = false; return; }
    if (view.pushed) {
        view.pushed = false;
        history.back();
    } else if (frame.ownPage()) {
        // The player's own page: back to the page before it, else to the title. A new page names itself to no other page, so the browser is asked for the one before.
        if (cameFromHere()) history.back();
        else location.replace(backHref);
    }
}

function cameFromHere(): boolean {
    if (document.referrer) return history.length > 1 && new URL(document.referrer).origin === location.origin;
    return (window as { navigation?: { canGoBack: boolean } }).navigation?.canGoBack === true;
}

async function start(player: HTMLElement, keepView = false): Promise<void> {
    const video = player.querySelector<HTMLVideoElement>(".player__video")!;
    const status = player.querySelector<HTMLElement>("[data-role=status]")!;
    const timeline = player.querySelector<HTMLInputElement>("[data-role=timeline]")!;
    const volume = player.querySelector<HTMLInputElement>("[data-role=volume]")!;
    const toggle = player.querySelector<HTMLButtonElement>("[data-action=toggle]")!;
    const mute = player.querySelector<HTMLButtonElement>("[data-action=mute]")!;
    const loading = player.querySelector<HTMLElement>("[data-role=loading]")!;
    const feedback = player.querySelector<HTMLElement>("[data-role=transport-feedback]")!;
    const gesture = player.querySelector<HTMLElement>("[data-role=gesture]")!;
    // Fullscreen belongs to the page's main element, which stays when the next episode replaces the player inside it.
    const host = player.closest<HTMLElement>(".player-main") ?? player;
    const playerAddress = player.dataset.address || location.pathname + location.search;
    const choices = new Choices(player);
    // A key the browser cannot serve stands hidden, on the new page with the element around it.
    const offerKey = (key: Element, visible: boolean) => { (key.closest<HTMLElement>("[data-when]") ?? key as HTMLElement).hidden = !visible; };
    player.querySelectorAll<HTMLButtonElement>("button[data-none]").forEach(key => { key.disabled = true; });
    // The folder of the player's address: the page of another file stands beside this one.
    const addressOf = (assetId: number) => playerAddress.replace(/\d+(?=$|\?)/, String(assetId));
    const assetAt = (href: string) => Number(/\/(\d+)(?=$|\?)/.exec(href)?.[1]);
    const isAudio = player.classList.contains("player--audio");
    // The launcher says where the player starts (a song in the bar, a film on the whole screen); the next item of a playback keeps the view; the player's own page is the whole screen.
    const startView = host.dataset.start;
    delete host.dataset.start;
    if (!keepView) {
        view.mini = startView === "mini";
        view.pushed = false;
    }
    applyView();
    if (!keepView && startView === "full") {
        frame.pushAddress(playerAddress);
        view.pushed = true;
    }
    frame.keepAddress(playerAddress, () => expand(false), () => { view.pushed = false; shrink(); });
    // A film or an episode wants the whole screen, a song stays in the bar.
    if (keepView && !isAudio && view.mini && !frame.staysSmall) expand(true);
    // Everything that listens beyond the player's own elements ends with it.
    const lifetime = new AbortController();
    const { signal } = lifetime;
    const linesBox = player.querySelector<HTMLElement>("[data-role=lines]");
    const lines = subtitleLines(video, linesBox, signal);
    // the wave of the sound behind the strip's ruler: of the track that plays, moved as the sound is
    const ruler = player.querySelector<HTMLElement>("[data-role=sync-ruler]");
    const wave = ruler ? waveform(ruler, () => {
        const stream = choices.selected("audio")?.value;
        return stream ? `${(player.dataset.startUrl ?? "").replace(/sessions$/, "audio")}/${stream}/waveform` : null;
    }, () => audio) : undefined;
    const strip = syncStrip(player, video, () => {
        placeCues();
        // drawn as in the file again after the lines were set
        const current = choices.selected("subtitle");
        if (!strip?.isOpen && current?.styled && libassOn()) showSubtitle(current.value, current.language);
    }, signal, wave);
    lookPanel(player, lines);
    let loadingTimer = 0;
    let feedbackTimer = 0;
    let lastPointerType = "mouse";

    // Avoid showing a spinner for very short buffer/seek events.
    function stopLoading(): void {
        clearTimeout(loadingTimer);
        loading.hidden = true;
    }

    function showLoading(): void {
        clearTimeout(loadingTimer);
        loadingTimer = window.setTimeout(() => {
            // A transient waiting/seek event is not buffering while future frames are ready.
            if (status.hidden && !video.error && !video.ended
                && (video.readyState < HTMLMediaElement.HAVE_FUTURE_DATA)
                && (!video.paused || !video.currentSrc)) loading.hidden = false;
        }, 220);
    }

    // Only explicit transport actions flash a symbol; automatic starts and track changes do not.
    function showTransportFeedback(action: "play" | "pause"): void {
        if (player.classList.contains("player--mini")) return;
        clearTimeout(feedbackTimer);
        feedback.dataset.state = action;
        feedback.hidden = false;
        feedback.classList.remove("player__feedback--animate");
        void feedback.offsetWidth; // Restart the animation on rapid repeated taps.
        feedback.classList.add("player__feedback--animate");
        feedbackTimer = window.setTimeout(() => {
            feedback.hidden = true;
            feedback.classList.remove("player__feedback--animate");
        }, 600);
    }

    let antiforgery = player.dataset.antiforgery ?? "";
    let plan: PlaybackPlan | null = null;
    let hls: { destroy(): void } | null = null;
    let hlsPlayer: { recoverMediaError(): void; startLoad(): void } | null = null;
    let save: (value: object, leaving?: boolean) => void = () => undefined;
    let switching = false;
    // A Chromecast showing this playback: its own session, its own position.
    let casting = false;
    let castSender: CastSender | null = null;
    let castState: CastState = { connected: false, paused: true, currentTime: 0, duration: 0, device: "", volume: 1, muted: false, contentId: "" };
    let castWasPlaying = false;
    // The device plays a queue of episodes, each on a session of its own.
    let castQueue: CastQueue | null = null;
    let castPrevious: number | null = null;
    // What the page's own track fields and neighbour buttons held before the device took over.
    let castFields: Map<string, { fields: Node[][]; value: string }> | null = null;
    let castButtons: { name: string; disabled: boolean }[] = [];
    let castLabels: { title: string; context: string } | null = null;
    // What the Info pane shows besides the server's facts: measured while it is open.
    let hlsCodecs = "";
    let hlsSegmentMs = 0;
    let hlsBandwidth: () => number = () => 0;
    let idle = 0;
    let seeking = false;
    let recoveries = 0;
    // Repairing in place did not help: the same video is planned again, a fresh session at the same place.
    let replans = 0;
    let replannedAt = 0;
    // The last place the picture played and whether the person wants it to play, kept while a broken source is torn down.
    let playedAt = 0;
    let wantsPlay = false;
    let escalating = false;
    let sourceReady = false;
    let attachments = 0;
    let sourcePosition = 0;
    let lastSubtitle: { key: string; language: string | undefined } | undefined;
    let styledSubtitles: StyledSubtitles | undefined;
    let styledVersion = 0;
    let secondKey = "";
    let statusTimer = 0;
    let firstSubtitleShown = false;
    // The profile's choices come with the page; the settings change them for this playback only, the quality is this playback's own (the device's applies until then).
    const preferredSpeed = Number(player.dataset.preferredSpeed) || 1;
    const countdownSeconds = Number(player.dataset.countdown) || 0;
    let autoplay = player.dataset.autoplay === "true";
    let audioIndex: number | null = selectedAudio();
    // Sound and subtitles moved against the picture: the sound is delivered by a new conversion, the subtitles are shifted in the browser. What the person set on this file
    // before comes with the plan (sound) and with the page (each subtitle track).
    let audio: Timing = Neutral;
    let delivered: Timing = Neutral;
    let audioKnown = false;
    const timings = new Map<string, Timing>();
    let oldOffset = 0;
    const syncSaves = new Map<string, number>();
    let offsetTimer = 0;
    const cueBase = new WeakMap<TextTrackCue, { start: number; end: number }>();
    let quality: number | null = null;
    const initialQuality = choices.selected("quality")?.value ?? "";
    let countdown = 0;
    const next = player.querySelector<HTMLElement>("[data-role=next]")!;

    // Skippable stretches come with the page, so a new plan (another quality or audio track) keeps them.
    const markers = parseMarkers(player.dataset.markers);
    let introMode = parseMode(player.dataset.skipIntro);
    let outroMode = parseMode(player.dataset.skipOutro);
    const skip = player.querySelector<HTMLElement>("[data-action=skip]")!;
    const skipped = player.querySelector<HTMLElement>("[data-role=skipped]")!;
    const chapters = Array.from(player.querySelectorAll<HTMLButtonElement>(".player__chapter[data-chapter]"));
    const handled = new Set<string>();
    let offered: Marker | null = null;
    let skipAged = false;
    let skipAgeTimer = 0;
    let currentChapter = -1;
    let undoPosition: number | null = null;
    let skippedTimer = 0;
    let leaving = false;
    const settings = player.querySelector<HTMLElement>('#player-settings')!;
    const sidebar = player.querySelector<HTMLElement>('#player-sidebar');
    // The key only the old page has: this program arranges that page, the new one arranges itself.
    const theater = player.querySelector<HTMLElement>('[data-action=theater]');
    const narrow = matchMedia('(max-width: 1100px)');
    // The new page shows its episodes in a panel over the picture, and a phone held upright under it: one list, carried to where the window has it. The old page has its own.
    const episodesPanel = player.querySelector<HTMLElement>('#player-episodes.over-panel');
    const upright = matchMedia('(max-width: 699.9px) and (orientation: portrait)');
    player.querySelectorAll<HTMLElement>('[data-player-tabs]').forEach(wrapper => {
        const nav = wrapper.querySelector<HTMLElement>('nav')!;
        nav.setAttribute('role', 'tablist');
        const links = Array.from(nav.querySelectorAll<HTMLAnchorElement>('a'));
        selectTab(wrapper, links.find(link => link.hasAttribute('aria-current'))!.hash);
        nav.addEventListener('click', event => {
            const link = (event.target as Element).closest<HTMLAnchorElement>('a');
            if (link) { event.preventDefault(); selectTab(wrapper, link.hash); }
        });
        nav.addEventListener('keydown', event => {
            const index = links.indexOf(document.activeElement as HTMLAnchorElement);
            const delta = event.key === 'ArrowRight' ? 1 : event.key === 'ArrowLeft' ? -1 : 0;
            if (!delta && event.key !== 'Home' && event.key !== 'End') return;
            event.preventDefault();
            const target = links[event.key === 'Home' ? 0 : event.key === 'End' ? links.length - 1 : (index + delta + links.length) % links.length];
            selectTab(wrapper, target.hash); target.focus();
        });
    });
    player.querySelectorAll('[popover]').forEach(panel => panel.addEventListener('toggle', wake));
    player.querySelector('#player-episodes')?.addEventListener('toggle', showCurrent);
    const chapterPanel = player.querySelector<HTMLElement>('#player-chapters.over-panel');
    chapterPanel?.addEventListener('toggle', showChapter);
    player.querySelectorAll<HTMLElement>("[data-sorted]").forEach(panel => panel.addEventListener("beforetoggle", event => { if ((event as ToggleEvent).newState === "open") arrangeLanguages(panel); }));
    narrow.addEventListener('change', layout, { signal });
    upright.addEventListener('change', layout, { signal });
    if (episodesPanel) markEpisode(assetOf(player.dataset.startUrl!));
    for (const name of ["audio", "subtitle", "subtitle2", "quality", "fit"]) choices.show(name, choices.selected(name)?.label ?? "");
    showSync();
    showSpeed(preferredSpeed);
    document.addEventListener('fullscreenchange', () => { layout(); orient(); }, { signal });
    try { player.classList.toggle('player--theater', localStorage.getItem('jularr.player.layout') === 'wide'); } catch { /* Storage is optional. */ }
    layout();
    showCurrent();

    showLoading();
    video.playbackRate = preferredSpeed;
    // The keys below answer once something plays. The way out answers from the start: also while a storage wakes up, and when nothing can be played.
    const waiting = new AbortController();
    player.querySelectorAll("[data-action=close]").forEach(key => key.addEventListener("click", () => {
        waiting.abort();
        lifetime.abort();
        clearTimeout(loadingTimer);
        frame.releaseAddress();
        takeAway();
        leave(view.mini, player.dataset.back || "/");
    }, { signal: waiting.signal }));
    // The new page has no token in it; every answer of the server brings one.
    if (!antiforgery) antiforgery = (await fetch(TvAddress, { credentials: "same-origin" }).catch(() => null))?.headers.get("RequestVerificationToken") ?? "";
    plan = await requestPlan(audioIndex, quality);
    if (!plan || signal.aborted) return;
    waiting.abort();
    await attach(plan, plan.resumePositionMs / 1000);

    // The subtitle the profile's preferences picked shows from the start.
    const preferredSubtitle = choices.preferred("subtitle");
    if (preferredSubtitle) {
        lastSubtitle = { key: preferredSubtitle.value, language: preferredSubtitle.language };
        showSubtitle(preferredSubtitle.value, preferredSubtitle.language);
        startSecondSubtitle(preferredSubtitle.value, preferredSubtitle.language);
    }
    document.body.classList.add("player-active");
    const minimizeButton = player.querySelector<HTMLButtonElement>("[data-action=minimize]");
    if (minimizeButton) minimizeButton.hidden = false;
    const backHref = player.dataset.back || "/";

    // Save acknowledged progress only; each plan has its own session.
    const report = (ended: boolean, completed = ended) => {
        // A device goes on without this page: leaving only saves the place of the item it plays, no session ends.
        if (casting) { castQueue?.report(); return; }
        if (!plan || !sourceReady && !ended) return;
        save({
            positionMs: Math.floor((sourceReady ? video.currentTime : sourcePosition) * 1000),
            durationMs: Number.isFinite(video.duration) && video.duration > 0 ? Math.round(video.duration * 1000) : null,
            isEnded: ended,
            isCompleted: completed
        }, ended);
        if (ended) plan = null;
    };
    const reportTimer = setInterval(() => { if (casting ? !castState.paused : !video.paused) report(false); }, ReportInterval);
    // The pause before an end is no position worth saving.
    video.addEventListener("pause", () => { if (!video.ended) report(false); });
    video.addEventListener("ended", () => {
        // A source that broke before it loaded (a lost session being planned again) ends nothing: the title is not over.
        if (!sourceReady || escalating) return;
        report(true);
        // An album continues with the next track at once; a season's next episode follows after a countdown, and not at all when the profile turned autoplay off.
        // The mini player of an episode on an old page stops where it is; a song's bar goes on.
        const href = player.querySelector<HTMLElement>("[data-action=next][data-href]")?.dataset.href;
        if (!href || view.mini && !frame.staysSmall && countdownSeconds !== 0) return;
        if (countdownSeconds === 0) void openEpisode(href);
        else if (autoplay) startCountdown(href);
    });
    video.addEventListener("play", stopCountdown);

    // The countdown ends with a tap on Cancel, a new play, or Play now; at zero the next episode opens.
    function startCountdown(href: string): void {
        stopCountdown();
        countdown = countdownSeconds;
        const label = next.querySelector<HTMLElement>("[data-role=next-text]")!;
        const tick = () => { label.textContent = (label.dataset.template ?? "").replace("{0}", String(countdown)); };
        tick();
        next.hidden = false;
        next.dataset.href = href;
        next.dataset.timer = String(window.setInterval(() => {
            countdown--;
            if (countdown <= 0) { stopCountdown(); void openEpisode(href); } else tick();
        }, 1000));
    }

    function stopCountdown(): void {
        window.clearInterval(Number(next.dataset.timer));
        delete next.dataset.timer;
        next.hidden = true;
    }
    document.addEventListener("visibilitychange", () => { if (document.hidden) report(false); }, { signal });
    window.addEventListener("pagehide", event => report(!event.persisted, false), { signal });

    function go(direction: "previous" | "next") {
        if (casting) { void castGo(direction); return; }
        const href = player.querySelector<HTMLElement>(`[data-action=${direction}][data-href]`)?.dataset.href;
        if (!href) return;
        report(true, false);
        void openEpisode(href);
    }

    // The next item replaces the player inside its main element, which stays: the view, fullscreen and the page below are as they were.
    async function openEpisode(href: string): Promise<void> {
        try {
            const response = await fetch(href, { credentials: "same-origin", headers: { Accept: "text/html" } });
            const address = new URL(response.url);
            if (!response.ok || address.origin !== location.origin) throw new Error("episode");
            const page = new DOMParser().parseFromString(await response.text(), "text/html");
            const main = page.querySelector<HTMLElement>(".player-main");
            if (!main?.querySelector('.player[data-start-url]:not([data-start-url=""])')) throw new Error("episode");
            dispose();
            host.replaceChildren(...Array.from(main.childNodes));
            // The address follows only where the player owns it.
            if (location.pathname + location.search === playerAddress) {
                history.replaceState(history.state, "", address.pathname + address.search);
                document.title = page.title;
            }
            frame.inserted(host);
            const replacement = host.querySelector<HTMLElement>('.player[data-start-url]:not([data-start-url=""])')!;
            replacement.dataset.mounted = "";
            void start(replacement, true).catch(() => undefined);
        } catch {
            location.assign(href);
        }
    }

    // The old playback ends without touching the file's progress: the next episode starts its own session.
    function dispose(): void {
        lifetime.abort();
        clearInterval(reportTimer);
        clearTimeout(idle);
        clearTimeout(loadingTimer);
        stopCountdown();
        video.pause();
        hls?.destroy();
        hls = null;
        hlsPlayer = null;
        video.removeAttribute("src");
        video.load();
    }

    // Always show the target time while hovering or dragging; trickplay images are optional.
    async function previews(): Promise<void> {
        const preview = player.querySelector<HTMLElement>("[data-role=preview]");
        if (!preview) return;
        const url = player.dataset.trickplayUrl;
        let layout: Layout | null = null;
        let dragging = false;
        const time = document.createElement("span");
        time.className = "player__preview-time";
        const chapterName = document.createElement("span");
        chapterName.className = "player__preview-chapter";
        preview.append(time, chapterName);

        const show = (seconds: number, x: number) => {
            const duration = Number(timeline.max);
            if (!Number.isFinite(duration) || duration <= 0) return;
            const target = Math.min(duration, Math.max(0, seconds));
            time.textContent = clock(target);
            const title = chapterTitleAt(target);
            chapterName.textContent = title;
            chapterName.hidden = title === "";
            if (url && layout && layout.frames > 0 && layout.intervalSeconds > 0 && layout.columns > 0 && layout.rows > 0) {
                const frame = Math.min(layout.frames - 1, Math.max(0, Math.floor(target / layout.intervalSeconds)));
                const perSheet = layout.columns * layout.rows;
                const tile = frame % perSheet;
                preview.style.backgroundImage = `url("${url}/${Math.floor(frame / perSheet) + 1}")`;
                preview.style.backgroundPosition = `-${(tile % layout.columns) * layout.tileWidth}px -${Math.floor(tile / layout.columns) * layout.tileHeight}px`;
            }
            preview.hidden = false;
            const area = (preview.offsetParent ?? timeline).getBoundingClientRect();
            preview.style.left = `${Math.max(0, Math.min(x - area.left - preview.offsetWidth / 2, area.width - preview.offsetWidth))}px`;
        };
        const showAtPointer = (clientX: number) => {
            const bounds = timeline.getBoundingClientRect();
            show(Number(timeline.max) * Math.min(1, Math.max(0, (clientX - bounds.left) / Math.max(bounds.width, 1))), clientX);
        };
        timeline.addEventListener("pointermove", event => showAtPointer(event.clientX));
        timeline.addEventListener("pointerdown", event => { dragging = true; showAtPointer(event.clientX); });
        timeline.addEventListener("input", () => {
            const bounds = timeline.getBoundingClientRect();
            show(Number(timeline.value), bounds.left + bounds.width * (Number(timeline.value) / Math.max(1, Number(timeline.max))));
        });
        timeline.addEventListener("pointerleave", () => { if (!dragging) preview.hidden = true; });
        for (const name of ["pointerup", "pointercancel", "change"]) timeline.addEventListener(name, () => { dragging = false; preview.hidden = true; });
        if (!url) return;
        const response = await fetch(url, { credentials: "same-origin" }).catch(() => null);
        if (!response?.ok) return;
        const result = await (response.json() as Promise<Layout>).catch(() => null);
        if (!result || result.frames < 1 || result.intervalSeconds <= 0 || result.columns <= 0 || result.rows <= 0) return;
        layout = result;
        paintChapterPictures(url, result);
        preview.classList.add("player__preview--image");
        preview.style.width = `${result.tileWidth}px`;
        preview.style.height = `${result.tileHeight}px`;
    }

    type Layout = { intervalSeconds: number; frames: number; columns: number; rows: number; tileWidth: number; tileHeight: number };

    // Each chapter shows the small picture from just after its start.
    function paintChapterPictures(url: string, sheets: Layout): void {
        chapterPanel?.querySelectorAll<HTMLElement>(".player__chapter").forEach(card => {
            const picture = card.querySelector<HTMLElement>(".player__chapter-picture > span")!;
            const frame = Math.min(sheets.frames - 1, Math.floor(Number(card.dataset.chapter) / sheets.intervalSeconds) + 1);
            const perSheet = sheets.columns * sheets.rows;
            const tile = frame % perSheet;
            card.classList.add("player__chapter--pictured");
            // In shares of the sheet, so it fits a card of any width, shown or not.
            const share = (place: number, of: number) => of > 1 ? place * 100 / (of - 1) : 0;
            picture.style.aspectRatio = `${sheets.tileWidth} / ${sheets.tileHeight}`;
            picture.style.backgroundImage = `url("${url}/${Math.floor(frame / perSheet) + 1}")`;
            picture.style.backgroundSize = `${sheets.columns * 100}% ${sheets.rows * 100}%`;
            picture.style.backgroundPosition = `${share(tile % sheets.columns, sheets.columns)}% ${share(Math.floor(tile / sheets.columns), sheets.rows)}%`;
        });
    }

    // The audio track the profile's preferences picked, where the server marked one.
    function selectedAudio(): number | null {
        const chosen = choices.preferred("audio")?.value;
        return chosen === undefined ? null : Number(chosen);
    }

    // Planning needs the real browser capabilities; another audio track or quality asks for a new plan.
    async function requestPlan(audioStreamIndex: number | null, qualityChoice: number | null): Promise<PlaybackPlan | null> {
        for (let attempt = 0; ; attempt++) {
            const response = await fetch(player.dataset.startUrl!, {
                method: "POST",
                credentials: "same-origin",
                headers: { "Content-Type": "application/json", RequestVerificationToken: antiforgery },
                // without a value of its own the server takes what it remembers for this file
                body: JSON.stringify({ ...capabilities(), audioStreamIndex, quality: qualityChoice, ...audioKnown ? { audioOffsetMs: audio.offsetMs, audioTempo: audio.tempo } : {} })
            });
            if (response.ok) {
                status.hidden = true;
                const planned = await response.json() as PlaybackPlan;
                if (planned.isReduced) notice("playback_reduced");
                delivered = { offsetMs: planned.audioOffsetMs ?? 0, tempo: planned.audioTempo ?? 1 };
                if (!audioKnown) audio = delivered;
                audioKnown = true;
                showSync();
                return planned;
            }

            const code = await errorCode(response);
            show(code);
            if (code !== "storage_waking" || attempt >= WakeRetries) return null;
            await new Promise(resolve => setTimeout(resolve, 10_000));
        }
    }

    // Conversions use HLS: native where available, otherwise hls.js on demand.
    async function attach(next: PlaybackPlan, position: number, autoplay = true): Promise<void> {
        if (autoplay) showLoading();
        else stopLoading();
        sourceReady = false;
        // The page says which conversion is in and how far it is (data-source: loading, ready or playing), so a test can wait for it.
        const attached = ++attachments;
        player.dataset.sourceSession = next.playbackSessionId;
        player.dataset.source = "loading";
        sourcePosition = position;
        const rate = video.playbackRate;
        hls?.destroy();
        hls = null;
        hlsPlayer = null;
        hlsCodecs = "";
        hlsSegmentMs = 0;
        hlsBandwidth = () => 0;
        player.querySelector<HTMLElement>("[data-role=mode]")!.textContent = text("data-mode", Modes[next.playbackModeTypeId] ?? "");
        save = progressReporter(player.dataset.sessionUrl + next.playbackSessionId, antiforgery, failed => {
            const feedback = player.querySelector<HTMLElement>('[data-role=save-error]');
            if (feedback) feedback.hidden = !failed;
        });
        if (next.playbackModeTypeId !== 1 && video.canPlayType("application/vnd.apple.mpegurl") === "") {
            const { default: Hls } = await import("hls.js/light");
            // The server holds a segment until FFmpeg has it (up to two minutes) and answers a passing stall with 503: wait that long and try
            // again instead of giving up, and keep a minute ahead so a slow moment of the storage does not stop the picture.
            const ahead = next.bufferSeconds ?? DefaultBufferSeconds;
            const instance = new Hls({
                startPosition: position,
                maxBufferLength: ahead,
                maxMaxBufferLength: ahead * 2,
                fragLoadPolicy: {
                    default: {
                        maxTimeToFirstByteMs: 125_000,
                        maxLoadTimeMs: 180_000,
                        timeoutRetry: { maxNumRetry: 2, retryDelayMs: 0, maxRetryDelayMs: 0 },
                        errorRetry: { maxNumRetry: 6, retryDelayMs: 1_000, maxRetryDelayMs: 8_000 }
                    }
                }
            });
            instance.on(Hls.Events.ERROR, (_, data) => {
                // A session the server lost (a restart) or stopped for room never answers again: a fresh one is planned at once, where the picture stands, and plays on.
                if (sessionLost(data.response?.code)) { instance.stopLoad(); void escalate(true); return; }
                if (!data.fatal) return;
                console.warn("Playback error", data.type, data.details, data.response?.code);
                // A dropped connection or a broken segment in the middle of the film is retried in place a few times before the player gives up,
                // so the page needs no reload; a picture that plays again resets the count.
                if (recoveries < MaxRecoveries) {
                    recoveries++;
                    if (data.type === Hls.ErrorTypes.NETWORK_ERROR) { instance.startLoad(); return; }
                    if (data.type === Hls.ErrorTypes.MEDIA_ERROR) { instance.recoverMediaError(); return; }
                }
                void escalate();
            });
            instance.on(Hls.Events.BUFFER_CODECS, (_, data) => { hlsCodecs = [data.video?.codec, data.audio?.codec].filter(Boolean).join(" \u00b7 "); });
            instance.on(Hls.Events.FRAG_LOADED, (_, data) => { hlsSegmentMs = data.frag.stats.loading.end - data.frag.stats.loading.start; });
            hlsBandwidth = () => instance.bandwidthEstimate;
            instance.loadSource(next.streamUrl);
            instance.attachMedia(video);
            hls = instance;
            hlsPlayer = instance;
        } else {
            // Metadata loads at once so the position applies before the first frame.
            video.preload = "metadata";
            video.src = next.streamUrl;
        }

        // A new source resets the speed; the chosen one stays.
        video.addEventListener("loadedmetadata", () => {
            // A source replaced before its metadata came leaves its listener behind: only the newest one sets the position and plays.
            if (attached !== attachments) return;
            timeline.max = String(Math.floor(video.duration));
            showTime(position, video.duration);
            if (position > 0 && position < video.duration) video.currentTime = position;
            video.playbackRate = rate;
            sourceReady = true;
            player.querySelector('[data-role=resolution]')!.textContent = video.videoWidth > 0 ? `${video.videoWidth} × ${video.videoHeight}` : '';
            placeMarks();
            if (autoplay) {
                video.addEventListener("playing", () => { if (attached === attachments) player.dataset.source = "playing"; }, { once: true });
                void video.play().catch(() => stopLoading());
            } else {
                video.pause();
                player.dataset.source = "ready";
            }
        }, { once: true });
    }

    // A device that plays in Automatic and stalls twice within a minute asks for a lower quality, once per step; an explicit choice is never changed.
    let stalls: number[] = [];
    let waitingSince = 0;
    let loweredByPlayer = false;
    video.addEventListener("waiting", () => { if (!video.paused && !video.seeking && !switching && !waitingSince) waitingSince = performance.now(); });
    video.addEventListener("seeking", () => { waitingSince = 0; });
    video.addEventListener("pause", () => { waitingSince = 0; });
    video.addEventListener("playing", () => {
        const waited = waitingSince ? (performance.now() - waitingSince) / 1000 : 0;
        waitingSince = 0;
        if (waited < StallSeconds) return;
        stalls = recordStall(stalls, Date.now());
        if (troubled(stalls)) void lowerQuality();
    });

    async function lowerQuality(): Promise<void> {
        const current = quality ?? Number(initialQuality);
        if (switching || casting || (current !== Automatic && !loweredByPlayer)) return;
        const target = nextQuality(current, hlsBandwidth());
        if (target === null) return;
        stalls = [];
        if (await replan(audioIndex, target)) {
            loweredByPlayer = true;
            setChoice("quality", String(target));
            notice("playback_slow");
        }
    }

    // The new plan comes first; only then the old session ends and playback continues at the same position.
    async function replan(streamIndex: number | null, qualityChoice: number | null): Promise<boolean> {
        if (switching) return false;
        switching = true;
        try {
            // A repair goes on where the picture played, and plays when the person wanted it to.
            const position = escalating ? restartPoint(video.currentTime, playedAt) : video.currentTime;
            const playing = escalating ? wantsPlay || !video.paused : !video.paused;
            const replacement = await requestPlan(streamIndex, qualityChoice);
            if (!replacement) return false;
            report(true, false);
            plan = replacement;
            audioIndex = streamIndex;
            quality = qualityChoice;
            await attach(replacement, position, playing);
            return true;
        } catch {
            show('failed');
            return false;
        } finally {
            switching = false;
        }
    }

    // Subtitles are WebVTT tracks on the same video, ASS and SSA ones are drawn by libass; Off removes them.
    function showSubtitle(key: string, language: string | undefined): void {
        video.querySelectorAll("track:not([data-second])").forEach(track => track.remove());
        const note = player.querySelector<HTMLElement>("[data-role=subtitle-state]");
        if (note) note.hidden = true;
        firstSubtitleShown = !!key;
        if (key && key === secondKey) showSecondSubtitle("");
        syncSecondSubtitle();
        styledVersion++;
        styledSubtitles?.destroy();
        styledSubtitles = undefined;
        player.querySelector('[data-action=subtitle-toggle]')?.setAttribute('aria-pressed', String(!!key));
        if (!key) return;
        if (choices.all("subtitle").find(item => item.value === key)?.styled && libassOn() && timingOf(key).tempo === 1 && !strip?.isOpen && typeof WebAssembly === "object" && typeof OffscreenCanvas === "function") {
            const version = styledVersion;
            void import("./StyledSubtitles")
                .then(async module => module.showStyledSubtitles(video, (player.dataset.subtitleUrl ?? "") + encodeURIComponent(key) + "?styled=true", timingOf(key).offsetMs / 1000, await embeddedFonts()))
                .then(styled => { if (version === styledVersion) styledSubtitles = styled; else styled.destroy(); })
                .catch(() => { if (version === styledVersion) showPlainSubtitle(key, language); });
            return;
        }
        showPlainSubtitle(key, language);
    }

    // A second language runs beside the first, a few lines above it; it shows only while the first subtitle is on.
    function showSecondSubtitle(key: string): void {
        video.querySelectorAll("track[data-second]").forEach(track => track.remove());
        secondKey = key;
        setChoice("subtitle2", key);
        if (!key) return;
        const track = document.createElement("track");
        track.kind = "subtitles";
        track.dataset.second = "true";
        track.dataset.key = key;
        track.src = (player.dataset.subtitleUrl ?? "") + encodeURIComponent(key);
        const raise = () => {
            placeCues();
            applySubtitleOffset();
        };
        track.addEventListener("load", () => { raise(); syncSecondSubtitle(); });
        track.addEventListener("error", () => { track.remove(); secondKey = ""; setChoice("subtitle2", ""); });
        video.append(track);
        lines.add(track);
        tellSubtitles(track);
        syncSecondSubtitle();
    }

    // Subtitles stand at the bottom of the picture and move above the keys while those are shown. A cue the file has placed itself stays where it is.
    const placed = new WeakSet<TextTrackCue>();
    let raised = 0;
    function placeCues(): void {
        let keys = player.classList.contains("player--idle") ? 0 : player.querySelector<HTMLElement>(".player__bottom")?.offsetHeight ?? 0;
        if (strip?.isOpen) keys = Math.max(0, linesBox!.getBoundingClientRect().bottom - player.querySelector<HTMLElement>("[data-role=sync]")!.getBoundingClientRect().top);
        // drawn here they stand right above the bar; the browser's own only know whole lines
        if (linesBox) { linesBox.style.setProperty("--bar-now", `${keys}px`); keys = 0; }
        // a line of a subtitle is a little over a twentieth of the picture's height
        raised = keys === 0 ? 0 : Math.ceil(keys / Math.max(1, video.clientHeight * 0.0533));
        for (const element of Array.from(video.querySelectorAll<HTMLTrackElement>("track"))) {
            for (const cue of Array.from(element.track.cues ?? []) as VTTCue[]) {
                if (cue.line !== "auto" && !placed.has(cue)) continue;
                placed.add(cue);
                const second = element.dataset.second === "true";
                cue.snapToLines = true;
                cue.line = second ? SecondSubtitleLine - raised : raised === 0 ? "auto" : -raised - cue.text.split("\n").length;
            }
        }
    }

    function syncSecondSubtitle(): void {
        for (const track of Array.from(video.querySelectorAll<HTMLTrackElement>("track[data-second]"))) track.track.mode = firstSubtitleShown ? lines.mode() : "disabled";
        lines.paint();
    }

    // A track that takes its time says that it loads, one that fails says so.
    function tellSubtitles(track: HTMLTrackElement): void {
        const note = player.querySelector<HTMLElement>("[data-role=subtitle-state]");
        if (!note) return;
        const say = (words: string | undefined) => { note.textContent = words ?? ""; note.hidden = !words; };
        const wait = window.setTimeout(() => say(note.dataset.loading), 600);
        say(undefined);
        track.addEventListener("load", () => { clearTimeout(wait); say(undefined); });
        track.addEventListener("error", () => { clearTimeout(wait); say(note.dataset.failed); window.setTimeout(() => say(undefined), 8_000); });
    }

    // The person's languages and what runs stand first in the list, the rest is folded away, with a field to find one among many.
    function arrangeLanguages(panel: HTMLElement): void {
        const list = panel.querySelector<HTMLElement>("[data-choices]");
        const fold = panel.querySelector<HTMLDetailsElement>("details[data-more]");
        if (!list || !fold) return;
        const entries = Array.from(list.querySelectorAll<HTMLElement>("label.over-line")).map((line, place) => {
            const input = line.querySelector<HTMLInputElement>("input")!;
            line.dataset.order ??= String(place);
            line.hidden = false;
            return { line, language: input.dataset.language, label: line.querySelector(".over-name")?.textContent ?? "", chosen: input.value === "" || input.checked };
        }).sort((a, b) => Number(a.line.dataset.order) - Number(b.line.dataset.order));
        const wanted = [...(player.dataset.languages ?? "").split(","), document.documentElement.lang.slice(0, 2)].filter(code => code !== "");
        const { near, more } = splitLanguages(entries, wanted);
        // "Off" stays on top.
        near.sort((a, b) => Number(b.line.querySelector("input")!.value === "") - Number(a.line.querySelector("input")!.value === ""));
        // the person's own languages have a heading, under "Off"
        const heading = panel.querySelector<HTMLElement>("h3.over-group");
        const own = near.filter(entry => entry.line.querySelector("input")!.value !== "");
        if (heading) heading.hidden = own.length === 0;
        list.append(...near.filter(entry => !own.includes(entry)).map(entry => entry.line), ...heading ? [heading] : [], ...own.map(entry => entry.line), fold);
        const body = fold.querySelector<HTMLElement>(".fold-quiet-body")!;
        body.append(...more.map(entry => entry.line));
        const find = body.querySelector<HTMLInputElement>("input[type=search]")!;
        find.value = "";
        (find.closest<HTMLElement>(".search") ?? find).hidden = more.length < 12;
        fold.hidden = more.length === 0;
        const summary = fold.querySelector("summary")!;
        summary.replaceChildren(summary.firstElementChild!, (fold.dataset.more ?? "").replace("{0}", String(more.length)));
    }


    // The local model translates a subtitle into the profile's language: the server works in the background, the player follows its status and then shows the result as the second subtitle.
    let translating = false;
    async function translateSubtitle(): Promise<void> {
        const url = player.dataset.translateUrl;
        const language = player.dataset.translateLanguage;
        if (!url || !language || translating) return;
        const options = subtitleOptions("subtitle");
        const source = pickTranslationSource(options, choices.selected("subtitle")?.value ?? "", language);
        const status = player.querySelector<HTMLElement>("[data-role=translate-status]");
        const say = (message: string) => { if (status) { status.textContent = message; status.hidden = message === ""; } };
        if (!source) { say(player.dataset.translateFailedLabel ?? ""); return; }
        translating = true;
        const headers = { "Content-Type": "application/json", RequestVerificationToken: antiforgery };
        try {
            let result = await (await fetch(url, { method: "POST", credentials: "same-origin", headers, signal, body: JSON.stringify({ sourceKey: source.key, sourceLanguage: source.language ?? null, language }) })).json() as { key: string; state: string; done: number; total: number };
            while (result.state === "queued" || result.state === "running") {
                say((player.dataset.translatingLabel ?? "").replace("{0}", String(result.total > 0 ? Math.floor(result.done * 100 / result.total) : 0)));
                await new Promise(resolve => setTimeout(resolve, 2000));
                if (signal.aborted) return;
                result = await (await fetch(`${url}/${encodeURIComponent(result.key)}`, { credentials: "same-origin", signal })).json();
            }
            if (result.state !== "done") throw new Error("failed");
            const label = (player.dataset.translatedLabel ?? "{0}").replace("{0}", new Intl.DisplayNames(document.documentElement.lang || undefined, { type: "language" }).of(language) ?? language);
            choices.add("subtitle2", { value: result.key, label, language });
            say("");
            showSecondSubtitle(result.key);
        } catch {
            if (!signal.aborted) say(player.dataset.translateFailedLabel ?? "");
        } finally {
            translating = false;
        }
    }

    function subtitleOptions(name: string): SubtitleOption[] {
        return choices.usable(name).map(option => ({ key: option.value, language: option.language, forced: option.forced }));
    }

    // The profile's second language starts beside the preferred first subtitle.
    function startSecondSubtitle(primaryKey: string, primaryLanguage: string | undefined): void {
        const second = pickSecondSubtitle(subtitleOptions("subtitle2").filter(option => option.key !== "translate"), player.dataset.secondLanguage || undefined, primaryKey, primaryLanguage);
        if (second) showSecondSubtitle(second.key);
    }

    // The fonts the file carries, asked for once: the server takes them out of the file on the first ask.
    let fontAddresses: Promise<string[]> | undefined;
    function embeddedFonts(): Promise<string[]> {
        fontAddresses ??= (async () => {
            const base = (player.dataset.subtitleUrl ?? "").replace(/subtitles\/$/, "fonts");
            try {
                const response = await fetch(base, { credentials: "same-origin" });
                if (!response.ok) return [];
                return (await response.json() as { key: number }[]).map(font => `${base}/${font.key}`);
            } catch {
                return [];
            }
        })();
        return fontAddresses;
    }

    // libass is the device's own choice (the Subtitles tab); a touch device starts with the plain lines.
    function libassOn(): boolean {
        let stored: string | null = null;
        try { stored = localStorage.getItem("jularr.player.libass"); } catch { /* Storage is optional. */ }
        return libassWanted(stored, deviceKind(matchMedia("(pointer: coarse)").matches, screen.width, screen.height));
    }

    function showPlainSubtitle(key: string, language: string | undefined): void {
        const track = document.createElement("track");
        track.kind = "subtitles";
        track.dataset.key = key;
        track.src = (player.dataset.subtitleUrl ?? "") + encodeURIComponent(key);
        if (language) track.srclang = language;
        track.default = true;
        track.addEventListener("load", () => { track.track.mode = lines.mode(); });
        track.addEventListener("error", () => {
            if (!linesBox) show("failed");
            track.remove();
            setChoice("subtitle", "");
            player.querySelector('[data-action=subtitle-toggle]')?.setAttribute('aria-pressed', 'false');
        });
        video.append(track);
        lines.add(track);
        tellSubtitles(track);
        track.track.mode = lines.mode();
        track.addEventListener("load", () => { applySubtitleOffset(); placeCues(); });
        applySubtitleOffset();
    }

    // The picture element reports a broken stretch as well (decoding, a segment that does not fit): an HLS playback is repaired in place first, like a fatal error of the loader.
    video.addEventListener("error", () => {
        if (hlsPlayer && recoveries < MaxRecoveries) { recoveries++; hlsPlayer.recoverMediaError(); return; }
        // A file the browser cannot play at all is no passing fault: planning it again would give the same answer.
        if (plan?.playbackModeTypeId === 1 && video.error?.code === MediaError.MEDIA_ERR_SRC_NOT_SUPPORTED) { void failure(); return; }
        void escalate();
    });
    video.addEventListener("waiting", () => { if (!video.paused) showLoading(); });
    video.addEventListener("stalled", () => { if (!video.paused) showLoading(); });
    video.addEventListener("seeking", () => showLoading());
    video.addEventListener("canplay", stopLoading);
    video.addEventListener("seeked", () => { if (video.readyState >= HTMLMediaElement.HAVE_FUTURE_DATA) stopLoading(); });
    video.addEventListener("playing", () => { recoveries = 0; wantsPlay = true; stopLoading(); });
    video.addEventListener("play", () => { wantsPlay = true; });
    // Only a pause the person chose counts: one with a picture loaded. A source that breaks or is replaced pauses the element too, and its pause arrives a moment later,
    // when the new source has nothing loaded yet; that keeps the wish to play.
    video.addEventListener("pause", () => {
        if (!escalating && !switching && !video.ended && !video.error && sourceReady && video.readyState >= HTMLMediaElement.HAVE_CURRENT_DATA) wantsPlay = false;
    });
    video.addEventListener("pause", stopLoading);
    video.addEventListener("ended", stopLoading);

    // A picture that stands still while it should play, with no error at all (a segment the server never delivers), is what a reload would cure:
    // the loader is nudged after twenty seconds, a fresh session is planned after sixty.
    let watchedTime = -1;
    let progressAt = performance.now();
    let nudged = false;
    let probed = false;
    window.setInterval(() => {
        const now = performance.now();
        if (video.paused || video.ended || !plan || casting || leaving || escalating || switching || Math.abs(video.currentTime - watchedTime) > 0.01) {
            watchedTime = video.currentTime;
            progressAt = now;
            nudged = false;
            probed = false;
            return;
        }
        // The browser's own HLS player says nothing when the server lost the session (a restart): after a short stand still the player asks whether the session
        // is still there, and plans a fresh one at once when it is not.
        if (!probed && plan.playbackModeTypeId !== 1 && (now - progressAt) / 1000 >= (plan.reconnectSeconds ?? LostProbeSeconds)) {
            probed = true;
            void probeSession(plan.streamUrl);
        }
        const step = stallStep((now - progressAt) / 1000);
        if (step === "resume" && !nudged) {
            nudged = true;
            hlsPlayer?.startLoad();
        } else if (step === "replan") {
            progressAt = now;
            nudged = false;
            void escalate();
        }
    }, 1_000);

    async function probeSession(address: string): Promise<void> {
        const response = await fetch(address, { credentials: "same-origin", cache: "no-store" }).catch(() => null);
        if (response && sessionLost(response.status) && plan?.streamUrl === address) void escalate(true);
    }

    // Transport state.
    video.addEventListener("play", () => setPlaying(true));
    video.addEventListener("pause", () => setPlaying(false));
    video.addEventListener("timeupdate", () => {
        if (video.readyState >= HTMLMediaElement.HAVE_FUTURE_DATA) stopLoading();
        if (replans > 0 && !escalating && healed(replannedAt, video.currentTime)) replans = 0;
        if (sourceReady && video.currentTime > 0.5) playedAt = video.currentTime;
        if (!seeking) timeline.value = String(Math.floor(video.currentTime));
        fill(timeline);
        if (!seeking) showTime(video.currentTime, video.duration);
        const currentProgress = player.querySelector<HTMLProgressElement>('.episode-card[aria-current=true] progress');
        if (currentProgress && Number.isFinite(video.duration)) { currentProgress.max = video.duration; currentProgress.value = video.currentTime; }
        offerSkip();
        markChapter();
        showBuffered();
    });
    video.addEventListener("progress", showBuffered);

    // The timeline shows how far the picture is loaded beyond the position.
    function showBuffered(): void {
        let end = 0;
        for (let index = 0; index < video.buffered.length; index++) {
            if (video.buffered.start(index) <= video.currentTime + 0.5) end = Math.max(end, video.buffered.end(index));
        }
        (linesBox ? timeline : timeline.parentElement!).style.setProperty("--buffered", `${Math.min(100, end / Math.max(1, Number(timeline.max)) * 100)}%`);
    }

    // Once the duration is known the chapters show on the line: here as thin gaps in it at their starts, on the old page as ticks over it.
    function placeMarks(): void {
        if (!Number.isFinite(video.duration) || video.duration <= 0) return;
        if (linesBox) {
            // where the knob stands at that second: its 18 px travel inside the line's ends
            const places = chapters.map(chapter => Number(chapter.dataset.chapter) / video.duration).filter(share => share > 0 && share < 1)
                .map(share => `calc(${share * 100}% + ${(9 - share * 18).toFixed(2)}px`);
            if (places.length > 0) timeline.style.setProperty("--gaps", `linear-gradient(to right, #0000 0, ${places.map(at => `#0000 ${at} - 1.5px), rgb(0 0 0 / 0.85) 0 ${at} + 1.5px), #0000 0`).join(", ")})`);
            return;
        }
        const marks = player.querySelector<HTMLElement>(".player__marks");
        if (!marks) return;
        marks.querySelectorAll<HTMLElement>("[data-chapter]").forEach(mark => mark.style.setProperty("--at", String(Number(mark.dataset.chapter) / video.duration * 100)));
        marks.dataset.ready = "";
    }

    // A Skip button while playback is inside a stretch the profile wants offered; Automatic skips once on arrival and says so with a way back.
    function offerSkip(): void {
        const marker = leaving || !sourceReady || player.classList.contains("player--mini") ? null : activeMarker(markers, video.currentTime, introMode, outroMode);
        if (marker && modeFor(marker.kind, introMode, outroMode) === "Automatic" && shouldAutoSkip(marker, video.currentTime, handled)) {
            handled.add(markerKey(marker));
            skipMarker(marker, true);
            return;
        }
        if (marker === offered) return;
        offered = marker;
        ageSkip();
        if (!marker) return;
        // The old page has one key with changing words, the new one a key for each kind.
        const words = skip.querySelector<HTMLElement>("[data-role=skip-text]");
        if (words) words.textContent = text("data-skip-label", marker.kind);
        else skip.querySelectorAll<HTMLElement>("[data-skip-kind]").forEach(key => { key.hidden = key.dataset.skipKind !== marker.kind; });
    }

    // The button shows for a few seconds when a stretch begins; afterwards it returns only while the controls are shown and the stretch lasts.
    function ageSkip(): void {
        clearTimeout(skipAgeTimer);
        skipAged = false;
        if (offered) skipAgeTimer = window.setTimeout(() => { skipAged = true; refreshSkip(); }, SkipShowSeconds * 1000);
        refreshSkip();
    }

    function refreshSkip(): void {
        skip.hidden = !skipShown(offered !== null, skipAged, !player.classList.contains("player--idle"));
    }
    const controlsWatch = new MutationObserver(() => { refreshSkip(); if (linesBox || raised > 0 === player.classList.contains("player--idle")) placeCues(); });
    window.addEventListener("resize", () => placeCues(), { signal });
    controlsWatch.observe(player, { attributes: true, attributeFilter: ["class"] });
    signal.addEventListener("abort", () => { clearTimeout(skipAgeTimer); controlsWatch.disconnect(); awake.drop("player"); focus.release("player"); styledSubtitles?.destroy(); });

    // Jump to the end of the stretch, or to the next episode where credits run out and it follows by itself.
    function skipMarker(marker: Marker, automatic: boolean): void {
        handled.add(markerKey(marker));
        offered = null;
        ageSkip();
        const hasNext = !!player.querySelector("[data-action=next][data-href]");
        const plan = skipPlan(marker, video.duration, hasNext, autoplay);
        const from = video.currentTime;
        if (plan.type === "next") {
            if (!automatic) { go("next"); return; }
            // The note is the chance to cancel before the next episode opens.
            leaving = true;
            announceSkip(text("data-skipped-label", "Next"), null);
            skippedTimer = window.setTimeout(() => { hideSkipped(); go("next"); }, 5_000);
            return;
        }
        video.currentTime = plan.to;
        if (automatic) announceSkip(text("data-skipped-label", marker.kind), from);
    }

    function announceSkip(text: string, position: number | null): void {
        clearTimeout(skippedTimer);
        undoPosition = position;
        skipped.querySelector<HTMLElement>("[data-role=skipped-text]")!.textContent = text;
        skipped.hidden = false;
        skippedTimer = window.setTimeout(hideSkipped, 6_000);
    }

    function hideSkipped(): void {
        clearTimeout(skippedTimer);
        leaving = false;
        skipped.hidden = true;
        undoPosition = null;
    }

    function undoSkip(): void {
        const position = undoPosition;
        hideSkipped();
        if (position !== null) video.currentTime = position;
    }

    // The chapter at a position; the hover preview names it.
    function chapterTitleAt(seconds: number): string {
        if (chapters.length === 0) return "";
        const index = chapterIndexAt(chapters.map(chapter => ({ start: Number(chapter.dataset.chapter) })), seconds);
        return index < 0 ? "" : chapters[index].dataset.title ?? "";
    }

    // The chapter playing is marked in the menu and named under the timeline.
    function markChapter(): void {
        if (chapters.length === 0) return;
        const index = chapterIndexAt(chapters.map(chapter => ({ start: Number(chapter.dataset.chapter) })), video.currentTime);
        if (index === currentChapter) return;
        currentChapter = index;
        const now = player.querySelector<HTMLElement>("[data-role=chapter-now]");
        if (now) { now.textContent = chapterTitleAt(video.currentTime); now.hidden = index < 0; }
        chapters.forEach((chapter, position) => chapter.setAttribute(chapterPanel ? "aria-current" : "aria-pressed", String(position === index)));
        showChapter();
    }

    // The list of chapters opens at the one that plays.
    function showChapter(): void {
        const card = chapters[currentChapter];
        const box = card?.closest<HTMLElement>("#player-chapters.over-panel > .over-body");
        if (box && box.clientHeight > 0) box.scrollTop += card.getBoundingClientRect().top - box.getBoundingClientRect().top - (box.clientHeight - card.offsetHeight) / 2;
    }

    // How much of a line lies behind its knob.
    function fill(line: HTMLInputElement): void {
        const share = `${(Number(line.value) - Number(line.min)) / Math.max(1, Number(line.max) - Number(line.min)) * 100}%`;
        // the old page's line of the picture lies under its marks, so the element around it draws it
        (line === timeline && !linesBox ? timeline.parentElement! : line).style.setProperty("--played", share);
        line.style.setProperty("--p", share);
    }

    // Where the picture stands, and how long it still goes on.
    function showTime(position: number, duration: number): void {
        const set = (role: string, value: string) => { const target = player.querySelector(`[data-role=${role}]`); if (target) target.textContent = value; };
        set("time", clock(position));
        if (!Number.isFinite(duration) || duration <= 0) return;
        player.style.setProperty("--at", `${position / duration * 100}%`);
        set("duration", clock(duration));
        set("remaining", "\u2212" + clock(duration - position));
    }

    // The volume of the picture here, or of the device while one plays it.
    function showVolume(level: number, muted: boolean): void {
        volume.value = String(muted ? 0 : level);
        fill(volume);
        mute.setAttribute("aria-pressed", String(muted));
        mute.toggleAttribute("data-on", muted);
        player.classList.toggle("player--muted", muted);
        player.dataset.volumeLevel = muted || level === 0 ? "0" : level > 0.66 ? "3" : level > 0.33 ? "2" : "1";
    }
    video.addEventListener("volumechange", () => { if (!casting) showVolume(video.volume, video.muted); });

    function setVolume(level: number): void {
        const value = Math.max(0, Math.min(1, level));
        if (casting) { castSender?.setVolume(value); castSender?.setMuted(value === 0); return; }
        video.volume = value;
        video.muted = value === 0;
    }
    timeline.addEventListener('input', () => {
        seeking = true;
        fill(timeline);
        showTime(Number(timeline.value), casting ? castState.duration : video.duration);
    });
    timeline.addEventListener('change', () => { if (casting) castSender?.seek(Number(timeline.value)); else jumpTo(Number(timeline.value)); seeking = false; wake(); });
    timeline.addEventListener('pointercancel', () => { seeking = false; timeline.value = String(Math.floor(video.currentTime)); wake(); });
    void previews();
    volume.addEventListener("input", () => setVolume(Number(volume.value)));
    offerKey(player.querySelector("[data-action=pip]")!, document.pictureInPictureEnabled);
    offerKey(player.querySelector("[data-action=fullscreen]")!, document.fullscreenEnabled);
    showVolume(video.volume, video.muted);

    const actions: Record<string, (from?: HTMLElement) => void> = {
        "audio-offset": from => setAudioOffset(audio.offsetMs + Number(from?.dataset.by)),
        "subtitle-offset": from => setSubtitleOffset(oldOffset + Number(from?.dataset.by)),
        "sync-sound": syncSound,
        "sync-subtitle": () => syncSubtitles(),
        "sync-second": () => syncSubtitles(true),
        "audio-offset-reset": () => void resetAudio(),
        "subtitle-offset-reset": () => setSubtitleOffset(0),
        airplay: () => (video as AirPlayVideo).webkitShowPlaybackTargetPicker?.(),
        cast: () => { if (casting) castSender?.stop(); else void chooseCastTarget(); },
        "copy-info": () => void copyInfo(),
        toggle: () => {
            if (casting) { castSender?.playOrPause(); return; }
            if (video.paused) {
                showTransportFeedback("play");
                void video.play().catch(() => {
                    feedback.hidden = true;
                    stopLoading();
                });
            } else {
                video.pause();
                showTransportFeedback("pause");
            }
        },
        "mini-toggle": () => actions.toggle(),
        back: () => seek(-10),
        forward: () => seek(30),
        mute: () => { if (casting) castSender?.setMuted(!castState.muted); else video.muted = !video.muted; },
        fullscreen: () => void (document.fullscreenElement ? document.exitFullscreen() : host.requestFullscreen()).catch(() => show('failed')),
        pip: () => void (document.pictureInPictureElement ? document.exitPictureInPicture() : video.requestPictureInPicture()).catch(() => show('failed')),
        theater: () => {
            const wide = player.classList.toggle('player--theater');
            try { localStorage.setItem('jularr.player.layout', wide ? 'wide' : 'normal'); } catch { /* Storage is optional. */ }
            layout();
        },
        'subtitle-toggle': () => {
            const on = !!choices.selected("subtitle")?.value;
            const choice = on ? { key: "", language: undefined } : lastSubtitle ?? firstSubtitle();
            if (!choice) return;
            setChoice('subtitle', choice.key);
            if (casting) castQueue?.setSubtitle(choice.key || null);
            else showSubtitle(choice.key, choice.language);
        },
        close: () => void closePlayer(),
        details: () => void showDetails(),
        'next-now': () => { const href = next.dataset.href; stopCountdown(); if (href) void openEpisode(href); },
        'next-cancel': stopCountdown,
        skip: () => { if (offered) skipMarker(offered, false); },
        'skip-undo': undoSkip,
        previous: () => go("previous"),
        next: () => go("next"),
        minimize,
        expand: () => expand(true)
    };
    player.addEventListener("click", event => {
        const target = event.target as Element;
        // A key pressed with the mouse does not keep the focus, so Space stays play and pause and the keys can hide again.
        if (lastPointerType === "mouse" && event.detail > 0) target.closest<HTMLButtonElement>("button")?.blur();
        const chapter = target.closest<HTMLButtonElement>("[data-chapter]");
        if (chapter) {
            video.currentTime = Number(chapter.dataset.chapter);
            chapter.closest<HTMLElement>("[popover]")?.hidePopover();
            return;
        }

        // The usual speeds are one tap away.
        const point = target.closest<HTMLElement>(".player__speed-point[data-speed]");
        if (point) { setSpeed(Number(point.dataset.speed), true); return; }

        const episode = target.closest<HTMLAnchorElement>(".player__episodes a[href]");
        if (episode && !(event.ctrlKey || event.metaKey || event.shiftKey)) {
            event.preventDefault();
            const href = episode.getAttribute("href")!;
            if (casting || assetAt(href) === assetOf(player.dataset.startUrl!)) return;
            report(true, false);
            void openEpisode(href);
            return;
        }

        const pressed = target.closest<HTMLElement>("[data-action]");
        const action = pressed?.dataset.action;
        if (pressed && action && actions[action]) { if (action === 'details') event.preventDefault(); actions[action](pressed); }
        // The bar opens the whole player where its cover or its title is tapped (a drag of the bar is no tap).
        else if (view.mini && target.closest(".player__cover, .player__heading, .player__video") && !host.hasAttribute("data-dragged")) expand(true);
        else if (target === video && lastPointerType === "mouse") actions.toggle();
    });
    // A double click of the mouse toggles fullscreen; a double tap of a finger seeks (below).
    video.addEventListener("dblclick", () => { if (lastPointerType === "mouse") actions.fullscreen(); });

    // The settings are native fields; the same choice shown in two panes stays one choice.
    player.addEventListener("change", event => {
        const field = event.target as HTMLInputElement | HTMLSelectElement;
        switch (field.dataset.setting) {
            case "audio": {
                const previous = audioIndex === null ? field.value : String(audioIndex);
                if (switching || field.value === "") { setChoice("audio", previous); break; }
                if (casting) {
                    // The device plays another conversion of the item, at the same place; the next episodes follow the language.
                    void castQueue!.setAudio(field.value).then(() => { audioIndex = Number(field.value); }, () => { setChoice("audio", previous); show("failed"); });
                    break;
                }
                void replan(Number(field.value), quality).then(success => setChoice("audio", success ? field.value : previous));
                break;
            }
            case "quality": {
                const previous = quality === null ? initialQuality : String(quality);
                if (switching) { setChoice("quality", previous); break; }
                void replan(audioIndex, Number(field.value)).then(success => setChoice("quality", success ? field.value : previous));
                break;
            }
            case "subtitle": {
                const language = choices.selected("subtitle")?.language;
                if (field.value) lastSubtitle = { key: field.value, language };
                setChoice("subtitle", field.value);
                if (casting) castQueue?.setSubtitle(field.value || null);
                else showSubtitle(field.value, language);
                break;
            }
            case "subtitle2": if (field.value === "translate") { setChoice("subtitle2", secondKey); void translateSubtitle(); } else showSecondSubtitle(field.value); break;
            case "speed-range": case "speed-number": case "rate": setSpeed(Number(field.value), true); break;
            case "fit": setChoice("fit", field.value); for (const mode of ["cover", "original"]) player.classList.toggle(`player--fit-${mode}`, field.value === mode); break;
            case "autoplay": autoplay = (field as HTMLInputElement).checked; break;
            case "libass": {
                const on = (field as HTMLInputElement).checked;
                try { localStorage.setItem("jularr.player.libass", on ? "on" : "off"); } catch { /* Storage is optional. */ }
                player.querySelectorAll<HTMLInputElement>("[data-setting=libass]").forEach(input => { input.checked = on; });
                const current = choices.selected("subtitle");
                if (current?.value) showSubtitle(current.value, current.language);
                break;
            }
            case "skip-intro": introMode = parseMode(field.value); handled.clear(); break;
            case "skip-outro": outroMode = parseMode(field.value); handled.clear(); break;
        }
    });
    player.addEventListener("input", event => {
        const field = event.target as HTMLInputElement;
        if (field.dataset.setting === "speed-range") setSpeed(Number(field.value), false);
        if (field.type === "search") {
            const wanted = field.value.trim().toLocaleLowerCase();
            field.closest("details")?.querySelectorAll<HTMLElement>("label.over-line").forEach(line => { line.hidden = !line.textContent!.toLocaleLowerCase().includes(wanted); });
        }
    });

    // One speed for every control that shows it; the profile remembers it once the viewer has chosen.
    function setSpeed(value: number, remember: boolean): void {
        if (!Number.isFinite(value)) return;
        const speed = Math.min(4, Math.max(0.25, Math.round(value * 100) / 100));
        video.playbackRate = speed;
        showSpeed(speed);
        // The profile keeps every speed the player offers, 0.25 to 4.
        if (remember && player.dataset.speedUrl) {
            void fetch(player.dataset.speedUrl, {
                method: "PUT",
                credentials: "same-origin",
                headers: { "Content-Type": "application/json", RequestVerificationToken: antiforgery },
                body: JSON.stringify({ speed })
            }).then(saved).catch(unsaved);
        }
    }

    function showSpeed(speed: number): void {
        player.querySelectorAll<HTMLInputElement>("[data-setting^=speed-]").forEach(input => {
            if (input !== document.activeElement || input.type === "range") input.value = String(speed);
            if (input.type !== "range") return;
            updateRangeValue(input);
            fill(input);
            const number = input.parentElement?.querySelector<HTMLElement>("[data-over-number]");
            if (number) number.textContent = speed.toLocaleString(document.documentElement.lang || undefined) + "\u00d7";
        });
        player.querySelectorAll<HTMLElement>("[data-speed]").forEach(item => item.setAttribute("aria-pressed", String(Number(item.dataset.speed) === speed)));
        choices.set("rate", String(speed));
        choices.show("speed", speed.toLocaleString(document.documentElement.lang || undefined) + "\u00d7");
    }

    // Every field of one setting shows the same value; the facts of the Info pane follow.
    function setChoice(name: string, value: string): void {
        choices.set(name, value);
        const fact = name === "audio" || name === "quality" ? player.querySelector(`[data-role=fact-${name}]`) : null;
        if (fact) fact.textContent = choices.selected(name)?.label ?? "";
        if (name !== "quality" && name !== "fit") showSync();
    }

    function firstSubtitle(): { key: string; language: string | undefined } | undefined {
        const [option] = choices.usable("subtitle");
        return option && { key: option.value, language: option.language };
    }

    // Keyboard baseline from the Player specification; the mini player leaves the page's keys alone.
    document.addEventListener("keydown", event => {
        // A key that the focused element answers itself stays its own: a button its space, a line its arrows, a field everything.
        const focused = (event.target as Element).closest<HTMLElement>("input, select, textarea, button, a, label, [role=tablist]");
        if (event.ctrlKey || event.metaKey || event.altKey) return;
        if (focused?.matches("input[type=range]") ? event.key.startsWith("Arrow") : focused?.matches("button, a") ? event.key === " " : focused) return;
        if (player.classList.contains("player--mini") && !player.contains(event.target as Node)) return;
        const keys: Record<string, () => void> = {
            " ": actions.toggle, k: actions.toggle, ArrowLeft: () => seek(-10), j: () => seek(-10), ArrowRight: () => seek(30), l: () => seek(30),
            ArrowUp: () => setVolume((casting ? castState.volume : video.volume) + 0.05), ArrowDown: () => setVolume((casting ? castState.volume : video.volume) - 0.05),
            m: actions.mute, f: actions.fullscreen, c: actions["subtitle-toggle"], i: view.mini ? actions.expand : actions.minimize
        };
        const handler = keys[event.key.length === 1 ? event.key.toLowerCase() : event.key];
        if (!handler) return;
        event.preventDefault();
        handler();
        wake();
    }, { signal });

    // Chrome hides only while playing without an open panel.
    player.addEventListener("pointermove", event => { if (event.pointerType !== "touch") wake(); });
    player.addEventListener("pointerdown", event => { lastPointerType = event.pointerType; if (event.pointerType === "touch" && event.target !== video) wake(); }, { capture: true });
    deviceLayout();
    keySizes();
    touchGestures();
    mediaSession();
    castSupport();
    airplaySupport();
    infoPane();
    offsetFields();
    // A mouse leaving the picture hides the controls at once; touch and open panels keep them.
    player.addEventListener("pointerleave", event => {
        if (event.pointerType !== "mouse" || video.paused || seeking || player.classList.contains("player--mini") || player.querySelector(":popover-open")) return;
        clearTimeout(idle);
        player.classList.add("player--idle");
    });
    player.addEventListener("focusin", wake);
    wake();
    // A link to a player while this one is here: another item replaces the playing one, the same item comes to the front.
    window.addEventListener("jularr:player-open", event => {
        const href = (event as CustomEvent<{ href: string }>).detail.href;
        if (href === playerAddress) { if (view.mini) expand(true); } else void openEpisode(href);
    }, { signal });
    enableMiniDrag(host, view, signal);
    // Music that starts ends the small film: one sound at a time, and the one started last is there.

    // Where the keys of the picture stand in its middle (a finger, a narrow picture) they are the large ones; in the bar the small ones (the stylesheet's limit).
    function keySizes(): void {
        const stage = player.querySelector<HTMLElement>(".player__stage");
        if (!stage || !linesBox) return;
        const watch = new ResizeObserver(() => {
            const big = matchMedia("(pointer: coarse)").matches || stage.clientWidth < 700;
            player.classList.toggle("player--big", big);
            player.querySelectorAll<HTMLElement>(".player__middle .over-key").forEach(key => {
                const main = key.dataset.action === "toggle";
                key.classList.toggle("large", big && !main);
                key.classList.toggle("main", big && main);
                key.classList.toggle("go", main);
                key.classList.toggle("in-bar", !big && main);
            });
        });
        watch.observe(stage);
        signal.addEventListener("abort", () => watch.disconnect());
    }

    // A long list of episodes opens at the one that plays.
    function showCurrent(): void {
        const list = player.querySelector<HTMLElement>('.player__episodes');
        const current = list?.querySelector<HTMLElement>('[aria-current=true], .current');
        // Under an upright picture the names stand above the list, so the page stays at its start.
        const box = list?.closest<HTMLElement>('.player__side') ? null : list?.closest<HTMLElement>('.over-body') ?? list;
        if (box && current) box.scrollTop += current.getBoundingClientRect().top - box.getBoundingClientRect().top - (box.clientHeight - current.offsetHeight) / 2;
    }

    function placeEpisodes(): void {
        const list = player.querySelector<HTMLElement>('.player__episodes');
        const panel = episodesPanel?.querySelector<HTMLElement>('.over-body');
        if (!list || !panel) return;
        const under = upright.matches && document.fullscreenElement !== host;
        const place = under ? player.querySelector<HTMLElement>('.player__side')! : panel;
        if (list.parentElement === place) return;
        if (under && episodesPanel!.matches(':popover-open')) episodesPanel!.hidePopover();
        place.append(list);
        showCurrent();
    }

    // The view: the whole screen over the page, or the bar in a corner. The page below is out of reach (and keeps its place) while the whole screen is open.
    function applyView(): void {
        player.classList.toggle("player--mini", view.mini);
        // "player-active" is set only when the player is ready and its controls answer; it is the sign that tests and other scripts wait for.
        document.body.classList.toggle("player-mini", view.mini);
        document.documentElement.classList.toggle("player-open", !view.mini);
        // Only a page of the app below the player is shut off; the player's own page holds the player itself.
        const content = document.getElementById("app-content");
        if (content?.dataset.shell === "app") content.toggleAttribute("inert", !view.mini);
        host.toggleAttribute("data-mini", view.mini);
        if (view.mini) host.dataset.corner = savedCorner();
    }

    // Minimize keeps the same session in a bar while the app is browsed around it: over the page the player came from, or, in the player's own page, over the page it came from.
    function minimize(): void {
        shrink();
        if (view.pushed) {
            view.pushed = false;
            history.back();
        } else if (frame.ownPage()) {
            void frame.visit(frame.returnAddress?.(backHref) ?? backHref);
        }
    }

    function shrink(): void {
        player.querySelectorAll<HTMLElement>(':popover-open').forEach(panel => panel.hidePopover());
        if (document.fullscreenElement) void document.exitFullscreen().catch(() => undefined);
        view.mini = true;
        host.removeAttribute("id");
        document.body.classList.remove("player-page");
        applyView();
    }

    function expand(push: boolean): void {
        view.mini = false;
        document.body.classList.add("player-page");
        applyView();
        if (push && location.pathname + location.search !== playerAddress) frame.pushAddress(playerAddress);
        view.pushed = true;
    }

    // The details of the title open in the app while the player shrinks into the bar.
    async function showDetails(): Promise<void> {
        shrink();
        view.pushed = false;
        if (frame.shownPath() !== backHref) await frame.visit(backHref);
    }

    // Close: the playback ends. From the whole screen the viewer is taken back to where they came from; the bar just goes away.
    function closePlayer(): void {
        const wasMini = view.mini;
        stop();
        leave(wasMini, backHref);
    }

    // Stop ends the session and leaves the app as it is; progress stays.
    function stop(): void {
        // Stop ends the casting too: every session of the queue ends and the device lets go.
        if (casting) { casting = false; castQueue?.close(); castQueue = null; castSender?.stop(); }
        report(true, false);
        video.pause();
        hls?.destroy();
        video.removeAttribute("src");
        video.load();
        if (navigator.mediaSession) { navigator.mediaSession.metadata = null; navigator.mediaSession.playbackState = "none"; }
        frame.releaseAddress();
        dispose();
        takeAway();
        view.mini = false;
    }

    function takeAway(): void {
        document.body.classList.remove("player-active", "player-mini", "player-page");
        document.documentElement.classList.remove("player-open");
        document.getElementById("app-content")?.removeAttribute("inert");
        if (document.fullscreenElement) void document.exitFullscreen().catch(() => undefined);
        player.closest(".player-main")?.remove();
    }

    function seek(seconds: number): void {
        if (casting) { castSender?.seek(Math.max(0, Math.min(castState.duration || 0, castState.currentTime + seconds))); return; }
        jumpTo(Math.max(0, Math.min(video.duration || 0, video.currentTime + seconds)));
    }

    // A jump shows at once, playing or paused: the position moves before the picture is there, and the picture says that it is loading.
    function jumpTo(time: number): void {
        video.currentTime = time;
        showPosition(time);
        if (video.paused) showLoading();
    }

    function showPosition(time: number): void {
        if (!Number.isFinite(time)) return;
        timeline.value = String(Math.floor(time));
        fill(timeline);
        showTime(time, video.duration);
    }

    // The offset fields of the old page: the sound asks the server for a new conversion that plays on from here, the subtitles move at once.
    function offsetFields(): void {
        const value = (input: HTMLInputElement) => Math.max(-10_000, Math.min(10_000, Math.round(Number(input.value) || 0)));
        // Both delays stand in the Audio and the Subtitles tab; every field of one delay shows and sets the same value.
        player.querySelectorAll<HTMLInputElement>("[data-setting=audio-offset]").forEach(input => input.addEventListener("change", () => void setAudioOffset(value(input))));
        player.querySelectorAll<HTMLInputElement>("[data-setting=subtitle-offset]").forEach(input => input.addEventListener("input", () => setSubtitleOffset(value(input))));
    }

    function setAudioOffset(milliseconds: number): void {
        setAudio({ ...audio, offsetMs: Math.max(-AudioLimit, Math.min(AudioLimit, milliseconds)) });
    }

    // Every step shows at once; the new conversion waits until the person has stopped.
    function setAudio(timing: Timing, settled = true): void {
        audio = timing;
        audioKnown = true;
        player.querySelectorAll<HTMLInputElement>("[data-setting=audio-offset]").forEach(input => { input.value = String(audio.offsetMs); });
        choices.show("audio-offset", offsetText(audio.offsetMs));
        showSync();
        clearTimeout(offsetTimer);
        if (settled) offsetTimer = window.setTimeout(() => void deliverAudio(), 600);
    }

    async function deliverAudio(): Promise<void> {
        const wanted = audio;
        if (signal.aborted || wanted.offsetMs === delivered.offsetMs && wanted.tempo === delivered.tempo) return;
        // while another new conversion is on its way this one waits for it
        if (switching) { offsetTimer = window.setTimeout(() => void deliverAudio(), 600); return; }
        // the server keeps a shift until it is told to forget it: a start with the sound at zero leaves the old one standing
        if (wanted.offsetMs === 0 && wanted.tempo === 1) await forgetAudio();
        if (!await replan(audioIndex, quality)) setAudio(delivered, false);
    }

    // Back to the file's own sound: what was remembered is forgotten.
    async function resetAudio(): Promise<void> {
        await forgetAudio();
        setAudio(Neutral);
    }

    function forgetAudio(): Promise<unknown> { return forget((player.dataset.startUrl ?? "").replace(/sessions$/, "audio-sync")); }

    function forget(url: string): Promise<unknown> {
        return fetch(url, { method: "DELETE", credentials: "same-origin", headers: { RequestVerificationToken: antiforgery } }).then(saved).catch(unsaved);
    }

    // A choice the server did not take is said; the old page has no words for it and stays quiet.
    function saved(response: Response): void { if (!response.ok) unsaved(); }

    function unsaved(): void { if (text("data-status", "setting_not_saved")) show("setting_not_saved"); }

    function offsetText(milliseconds: number): string { return `${milliseconds > 0 ? "+" : milliseconds < 0 ? "\u2212" : ""}${Math.abs(milliseconds)} ms`; }

    // The timing of one subtitle track: as set here, else as the page says it was set before.
    function timingOf(key: string): Timing {
        const known = timings.get(key);
        if (known) return known;
        const entry = player.querySelector<HTMLInputElement>(`input[data-setting=subtitle][value="${CSS.escape(key)}"]`);
        return { offsetMs: Number(entry?.dataset.offset ?? 0), tempo: Number(entry?.dataset.tempo ?? 1) };
    }

    // A translation is no track of the file, so nothing is remembered for it.
    const remembered = (key: string) => /^[sf]\d+$/.test(key);

    function setTiming(key: string, timing: Timing, settled: boolean): void {
        timings.set(key, timing);
        applySubtitleOffset();
        showSync();
        if (!settled || !remembered(key)) return;
        clearTimeout(syncSaves.get(key));
        syncSaves.set(key, window.setTimeout(() => void fetch(`${player.dataset.subtitleUrl}${key}/sync`, {
            method: "PUT", credentials: "same-origin", headers: { "Content-Type": "application/json", RequestVerificationToken: antiforgery },
            body: JSON.stringify({ offsetMs: timing.offsetMs, tempo: timing.tempo })
        }).catch(() => undefined), 800));
    }

    // The old page moves both subtitles that show by the same figure.
    function setSubtitleOffset(milliseconds: number): void {
        const offsetMs = Math.max(-10_000, Math.min(10_000, milliseconds));
        for (const track of Array.from(video.querySelectorAll<HTMLTrackElement>("track[data-key]"))) timings.set(track.dataset.key!, { offsetMs, tempo: 1 });
        oldOffset = offsetMs;
        choices.show("subtitle-offset", offsetText(offsetMs));
        player.querySelectorAll<HTMLInputElement>("[data-setting=subtitle-offset]").forEach(input => { if (input !== document.activeElement) input.value = String(offsetMs); });
        applySubtitleOffset();
    }

    // What is moved is seen where it is chosen: the key that sets it, the line of its track, and the line of the settings.
    function showSync(): void {
        if (!linesBox) return;
        const mark = (timing: Timing) => [
            timing.offsetMs === 0 ? "" : shiftText(timing.offsetMs, document.documentElement.lang || undefined),
            timing.tempo === 1 ? "" : `${(timing.tempo * 100).toLocaleString(document.documentElement.lang || undefined, { maximumFractionDigits: 1 })} %`
        ].filter(part => part !== "").join(" · ");
        const sound = mark(audio), shown = choices.selected("subtitle")?.value ?? "";
        for (const [action, moved] of [["sync-sound", sound], ["sync-subtitle", shown ? mark(timingOf(shown)) : ""]]) {
            const word = player.querySelector<HTMLElement>(`[data-action=${action}] > span`);
            if (!word) continue;
            word.dataset.word ??= word.textContent ?? "";
            word.textContent = moved ? `${word.dataset.word}\n${moved}` : word.dataset.word;
        }
        player.querySelectorAll<HTMLInputElement>("input[data-setting=audio], input[data-setting=subtitle], input[data-setting=subtitle2]").forEach(input => {
            // one shift of the sound for the whole file; every subtitle track has its own
            const moved = input.dataset.setting === "audio" ? input.checked ? sound : "" : input.value ? mark(timingOf(input.value)) : "";
            const line = input.closest("label")!;
            let note = line.querySelector<HTMLElement>("[data-role=moved]");
            if (!note) {
                if (!moved) return;
                note = document.createElement("span");
                note.className = "over-value";
                note.dataset.role = "moved";
                line.querySelector(".over-tick")!.before(note);
            }
            note.textContent = moved;
        });
        for (const [name, moved] of [["audio", sound], ["subtitle", shown ? mark(timingOf(shown)) : ""]]) {
            choices.show(name, [choices.selected(name)?.label ?? "", moved].filter(part => part !== "").join(" · "));
        }
    }

    // Every cue keeps its own times; its place is worked out from those, so moving it again never adds up.
    function applySubtitleOffset(): void {
        styledSubtitles?.setOffset(timingOf(choices.selected("subtitle")?.value ?? "").offsetMs / 1000);
        for (const element of Array.from(video.querySelectorAll<HTMLTrackElement>("track[data-key]"))) {
            const timing = timingOf(element.dataset.key!);
            for (const cue of Array.from(element.track.cues ?? [])) {
                const base = baseOf(cue);
                cue.startTime = Math.max(0, videoTime(base.start * 1000, timing) / 1000);
                cue.endTime = Math.max(cue.startTime, videoTime(base.end * 1000, timing) / 1000);
            }
        }
        lines.paint();
    }

    function baseOf(cue: TextTrackCue): { start: number; end: number } {
        let base = cueBase.get(cue);
        if (!base) { base = { start: cue.startTime, end: cue.endTime }; cueBase.set(cue, base); }
        return base;
    }

    // The strip over the picture: what it moves, sound or one of the subtitles that show.
    function syncSound(): void {
        strip?.open({
            name: player.dataset.syncSound ?? "", limit: AudioLimit,
            get: () => audio, set: setAudio, reset: () => void resetAudio(),
            note: () => audio.offsetMs === delivered.offsetMs && audio.tempo === delivered.tempo && !switching ? "" : player.dataset.syncLoading ?? ""
        });
    }

    function syncSubtitles(second = false): void {
        const key = second ? secondKey : choices.selected("subtitle")?.value ?? "";
        const track = () => video.querySelector<HTMLTrackElement>(`track[data-key="${CSS.escape(key)}"]`);
        if (!strip || !key) return;
        const name = choices.all(second ? "subtitle2" : "subtitle").find(choice => choice.value === key)?.label;
        const own = (): { start: number; end: number; text: string }[] => Array.from(track()?.track.cues ?? []).map(cue => {
            const base = baseOf(cue);
            return { start: base.start * 1000, end: base.end * 1000, text: (cue as VTTCue).text.replace(/<[^>]*>/g, "") };
        });
        strip.open({
            name: `${(second ? player.dataset.syncSecond : player.dataset.syncSubtitles) ?? ""}: ${name ?? ""}`, limit: SubtitleLimit,
            get: () => timingOf(key), set: (timing, settled) => setTiming(key, timing, settled),
            reset: () => {
                clearTimeout(syncSaves.get(key));
                setTiming(key, Neutral, false);
                if (remembered(key)) void forget(`${player.dataset.subtitleUrl}${key}/sync`);
            },
            lines: own,
            startLine: start => setTiming(key, startsNow(start, video.currentTime * 1000, timingOf(key)), true)
        });
        // the ruler needs the lines themselves, which the file's own drawing does not give
        if (!track()) showSubtitle(key, choices.selected("subtitle")?.language);
    }

    // The Info pane: what the server knows of the file and its conversion, and what the player measures meanwhile, refreshed every second while the settings are open.
    function infoPane(): void {
        const info = player.querySelector<HTMLElement>(".player__info");
        if (!info) return;
        const set = (role: string, value: string) => { const target = player.querySelector(`[data-role=${role}]`); if (target) target.textContent = value; };
        const rate = (bits: number) => (bits / 1_000_000).toFixed(1) + " Mbit/s";
        const copyText = info.dataset.copied ?? "";
        const convertedText = info.dataset.converted ?? "";
        let factsFor = "";
        let sample: { at: number; frames: number } | null = null;
        let measured = "";
        let timer = 0;

        const loadFacts = async () => {
            if (!plan || factsFor === plan.playbackSessionId) return;
            const id = plan.playbackSessionId;
            factsFor = id;
            try {
                const response = await fetch(`/api/v1/playback/sessions/${id}/facts`, { credentials: "same-origin" });
                if (!response.ok) { factsFor = ""; return; }
                const facts = await response.json() as {
                    container: string | null; bitRate: number | null; videoCodec: string | null; videoWidth: number | null; videoHeight: number | null; bitDepth: number | null; dynamicRange: string | null;
                    audioCodec: string | null; audioChannels: number | null; audioLanguage: string | null; copyVideo: boolean | null; copyAudio: boolean | null;
                    targetHeight: number | null; videoKilobits: number | null; audioKilobits: number | null; encoder: string | null;
                };
                const join = (...parts: (string | number | null | undefined | false)[]) => parts.filter(part => part !== null && part !== undefined && part !== false && part !== "").join(" \u00b7 ") || "\u2013";
                set("fact-container", facts.container ?? "\u2013");
                set("fact-bitrate", facts.bitRate ? rate(facts.bitRate) : "\u2013");
                set("fact-video", join(facts.videoCodec?.toUpperCase(), facts.videoWidth && facts.videoHeight && `${facts.videoWidth}\u00d7${facts.videoHeight}`, facts.bitDepth && `${facts.bitDepth}-bit`, facts.dynamicRange));
                set("fact-audiofile", join(facts.audioCodec?.toUpperCase(), facts.audioChannels && `${facts.audioChannels} ch`, facts.audioLanguage));
                set("fact-videopath", facts.copyVideo === null ? "\u2013" : facts.copyVideo ? copyText
                    : join(convertedText, facts.encoder, facts.targetHeight && `${facts.targetHeight}p`, facts.videoKilobits && `${facts.videoKilobits} kbit/s`));
                set("fact-audiopath", facts.copyAudio === null ? "\u2013" : facts.copyAudio ? copyText : join(convertedText, facts.audioKilobits && `${facts.audioKilobits} kbit/s`));
            } catch {
                factsFor = "";
            }
        };

        const refresh = () => {
            const quality = video.getVideoPlaybackQuality?.();
            if (quality && !video.paused) {
                const now = performance.now();
                if (sample && now > sample.at) measured = ((quality.totalVideoFrames - sample.frames) / ((now - sample.at) / 1000)).toFixed(2);
                sample = { at: now, frames: quality.totalVideoFrames };
            } else {
                sample = null;
            }
            set("fact-frames", quality ? `${quality.totalVideoFrames} / ${quality.droppedVideoFrames}${measured ? " \u00b7 " + measured : ""}` : "\u2013");
            let ahead = 0;
            for (let index = 0; index < video.buffered.length; index++) {
                if (video.buffered.start(index) <= video.currentTime && video.buffered.end(index) >= video.currentTime) ahead = video.buffered.end(index) - video.currentTime;
            }
            set("fact-buffer", `${ahead.toFixed(1)} s`);
            set("fact-codecs", hlsCodecs || "\u2013");
            set("fact-network", [hlsBandwidth() > 0 ? rate(hlsBandwidth()) : "", hlsSegmentMs > 0 ? `${Math.round(hlsSegmentMs)} ms` : ""].filter(Boolean).join(" \u00b7 ") || "\u2013");
            if (video.videoWidth > 0) set("resolution", `${video.videoWidth} \u00d7 ${video.videoHeight}`);
        };

        const panel = player.querySelector<HTMLElement>("[data-role=info-panel]") ?? settings;
        panel.addEventListener("toggle", () => {
            clearInterval(timer);
            if (!panel.matches(":popover-open")) { sample = null; return; }
            void loadFacts();
            refresh();
            timer = window.setInterval(refresh, 1000);
        }, { signal });
        const copy = info.querySelector<HTMLElement>("[data-action=copy-info]");
        if (copy && navigator.clipboard) copy.hidden = false;
    }

    // The facts as plain text for a bug report.
    async function copyInfo(): Promise<void> {
        const lines = Array.from(player.querySelectorAll(".player__facts > div")).map(row => `${row.querySelector("dt")?.textContent}: ${row.querySelector("dd")?.textContent}`);
        try { await navigator.clipboard.writeText(lines.join("\n")); } catch { /* The browser refused the clipboard. */ }
    }

    // AirPlay is Safari's own picker: the button shows only while Safari reports a target, and the stream goes through the picture's own element.
    function airplaySupport(): void {
        const button = player.querySelector<HTMLElement>("[data-action=airplay]");
        if (!button || typeof (video as AirPlayVideo).webkitShowPlaybackTargetPicker !== "function") return;
        video.addEventListener("webkitplaybacktargetavailabilitychanged", event => { offerKey(button, (event as Event & { availability?: string }).availability === "available"); }, { signal });
    }

    // The Cast button shows where Chrome and a secure page allow it; Google's library loads only when it is pressed.
    function castSupport(): void {
        const button = player.querySelector<HTMLElement>("[data-action=cast]");
        // Chrome shows the button; on an address that is not secure it says what is missing instead of vanishing.
        if (button) offerKey(button, chromecastPossible());
        // An open Jularr TV of this account and profile shows it in any browser.
        void tvTargets().then(targets => { if (button && targets.length) offerKey(button, true); });
    }

    // A function declaration, not a const: castSupport() runs while the player starts, before this line is reached.
    function chromecastPossible(): boolean { return /Chrome\//.test(navigator.userAgent); }

    interface TvTarget { id: string; name: string | null }
    interface TvLaunchState { isDelivered: boolean; isExpired: boolean; companionId: string | null }

    async function tvTargets(): Promise<TvTarget[]> {
        try {
            const response = await fetch(TvAddress, { credentials: "same-origin", headers: { Accept: "application/json" } });
            return response.ok ? await response.json() as TvTarget[] : [];
        } catch {
            return [];
        }
    }

    function chromecast(): void {
        if (!window.isSecureContext) notice("cast_insecure");
        else void startCastRequest();
    }

    // Like a streaming app's cast menu: the open Jularr TVs, then Chromecast. Without an open TV the button goes straight to Chromecast.
    async function chooseCastTarget(): Promise<void> {
        const targets = await tvTargets();
        if (!targets.length) { chromecast(); return; }
        const panel = player.querySelector<HTMLElement>("#player-cast");
        const list = panel?.querySelector<HTMLElement>("[data-role=cast-targets]");
        if (!panel || !list) { chromecast(); return; }
        const option = (label: string, choose: () => void): HTMLButtonElement => {
            const button = document.createElement("button");
            button.type = "button";
            button.className = list.dataset.line ?? "button player__option";
            button.append(Object.assign(document.createElement("span"), { textContent: label }));
            button.addEventListener("click", () => { panel.hidePopover(); choose(); });
            return button;
        };
        list.replaceChildren(
            ...targets.map(target => option(target.name || panel.dataset.tv || "", () => void playOnTv(target))),
            ...(chromecastPossible() ? [option(panel.dataset.chromecast || "", chromecast)] : []));
        panel.showPopover();
        list.querySelector<HTMLButtonElement>("button")?.focus();
    }

    // The TV plays the title itself; once it runs, this phone holds a remote grant for it and opens the remote page.
    async function playOnTv(target: TvTarget): Promise<void> {
        const headers = { "Content-Type": "application/json", Accept: "application/json", RequestVerificationToken: antiforgery };
        try {
            const started = await fetch(`/api/v1/playback/tvs/${encodeURIComponent(target.id)}/launches`, {
                method: "POST", credentials: "same-origin", headers, body: JSON.stringify({ mediaAssetId: assetOf(player.dataset.startUrl!) })
            });
            if (!started.ok) { show("tv_unanswered"); return; }
            const launch = await started.json() as { id: string };
            video.pause();
            show("tv_starting");
            const until = Date.now() + 40_000;
            while (Date.now() < until) {
                await new Promise(resolve => setTimeout(resolve, 1_000));
                const read = await fetch(`/api/v1/playback/launches/${encodeURIComponent(launch.id)}`, { credentials: "same-origin", headers: { Accept: "application/json" } });
                if (!read.ok) break;
                const state = await read.json() as TvLaunchState;
                if (state.isExpired) break;
                if (!state.companionId) continue;
                const remote = await fetch(`/api/v1/playback/companion/${encodeURIComponent(state.companionId)}`, { credentials: "same-origin", headers: { Accept: "application/json" } });
                if (!remote.ok) break;
                const { playbackSessionId } = await remote.json() as { playbackSessionId: string };
                // The remote page reads the same grant a QR pairing leaves there.
                sessionStorage.setItem("jularr.companion.grant.v1", JSON.stringify({ id: state.companionId, playbackSessionId }));
                closePlayer();
                void frame.visit("/settings/remote");
                return;
            }
            show("tv_unanswered");
        } catch {
            show("tv_unanswered");
        }
    }

    // A device cannot sign in and cannot see this computer's own address.
    async function startCastRequest(): Promise<void> {
        if (["localhost", "127.0.0.1", "[::1]"].includes(location.hostname)) { show("cast_unreachable"); return; }
        try {
            if (!castSender) {
                const { loadCast } = await import("./Cast");
                castSender = await loadCast(state => void onCastUpdate(state));
            }
            if (!castSender) { show("failed"); return; }
            await castSender.request();
        } catch {
            show("failed");
        }
    }

    // A device connected or disconnected, or its player changed: the playback moves there, comes back, or the controls follow it.
    async function onCastUpdate(state: CastState): Promise<void> {
        castState = state;
        if (state.connected && !casting) { await startCasting(); return; }
        if (!state.connected && casting) { await endCasting(); return; }
        if (!casting) return;
        castQueue?.update(state);
        if (state.duration > 0) {
            timeline.max = String(Math.floor(state.duration));
        }
        if (!seeking) timeline.value = String(Math.floor(state.currentTime));
        fill(timeline);
        showTime(state.currentTime, state.duration);
        showVolume(state.volume, state.muted);
        setPlaying(!state.paused);
    }

    // The asset of an address like /api/v1/playback/assets/12/sessions, and the same address for another asset.
    function assetOf(address: string): number { return Number(/\/assets\/(\d+)\//.exec(address)?.[1]); }
    const startUrlFor = (assetId: number): string => player.dataset.startUrl!.replace(/\/assets\/\d+\//, `/assets/${assetId}/`);

    // What the queue asks of the server: the items after an asset, a session and its device address for each, and the progress of each session.
    function castApi(): QueueApi {
        return {
            items: async (assetId, following) => {
                const response = await fetch(`/Player/${assetId}?handler=Queue&count=${following}`, { credentials: "same-origin", headers: { Accept: "application/json" } });
                if (!response.ok) throw new Error("cast_queue");
                return await response.json() as QueueItem[];
            },
            plan: async (assetId, audioKey) => {
                // The device plays HLS of H.264 and AAC from an address of its own session.
                const response = await fetch(startUrlFor(assetId), {
                    method: "POST",
                    credentials: "same-origin",
                    headers: { "Content-Type": "application/json", RequestVerificationToken: antiforgery },
                    body: JSON.stringify({ containers: ["hls"], videoCodecs: ["h264"], audioCodecs: ["aac"], audioStreamIndex: audioKey === null ? null : Number(audioKey), quality })
                });
                if (!response.ok) throw new Error("cast_plan");
                const planned = await response.json() as PlaybackPlan & { durationMs?: number | null };
                return { sessionId: planned.playbackSessionId, resumeSeconds: planned.resumePositionMs / 1000, durationSeconds: (planned.durationMs ?? 0) / 1000 };
            },
            address: async sessionId => {
                const response = await fetch(`/api/v1/playback/sessions/${sessionId}/cast`, { credentials: "same-origin" });
                if (!response.ok) throw new Error("cast_address");
                return location.origin + (await response.json() as { url: string }).url;
            },
            save: sessionId => progressReporter(player.dataset.sessionUrl + sessionId, antiforgery, failed => {
                const feedback = player.querySelector<HTMLElement>('[data-role=save-error]');
                if (feedback) feedback.hidden = !failed;
            })
        };
    }

    // The viewer's choices of this playback, as the queue follows them: the track keys of this item and the languages for the others.
    function castChoice(assetId: number): QueueChoice {
        const audio = choices.selected("audio");
        const subtitle = choices.selected("subtitle");
        return {
            assetId,
            audioKey: audioIndex === null ? null : String(audioIndex),
            audioLanguage: audio?.language ?? null,
            subtitleKey: subtitle?.value || null,
            subtitleLanguage: subtitle?.value ? subtitle.language ?? null : null,
            subtitleForced: subtitle?.forced === true
        };
    }

    // The item that plays on the device changed: names, the neighbouring controls and the shown subtitle follow it.
    function castChanged(entry: QueueEntry, index: number): void {
        const own = entry.item.assetId === assetOf(player.dataset.startUrl!);
        setLabels(entry.item.title, entry.item.context);
        // Chapters and skippable stretches are those of the episode this page was opened with.
        player.classList.toggle("player--cast-other", !own);
        markEpisode(entry.item.assetId);
        const neighbour = (name: string, enabled: boolean) => { const button = player.querySelector<HTMLButtonElement>(`[data-action=${name}]`); if (button) button.disabled = !enabled; };
        neighbour("previous", index > 0 || castPrevious !== null);
        neighbour("next", !!castQueue && (castQueue.canNext || castQueue.hasMore));
        setTrackOptions(entry, own);
    }

    // The list of episodes marks the one that plays.
    function markEpisode(assetId: number): void {
        player.querySelectorAll<HTMLElement>(".player__episodes li, .player__episodes > :not(.episode-wrap)").forEach(card => {
            const link = card.matches("a") ? card : card.querySelector("a");
            if (link && assetAt(link.getAttribute("href") ?? "") === assetId) card.setAttribute("aria-current", "true");
            else card.removeAttribute("aria-current");
        });
    }

    function setLabels(title: string, context: string): void {
        for (const [name, value] of [["title", title], ["context", context]]) {
            const line = player.querySelector(`.player__${name}`);
            const words = line?.querySelector("a") ?? line;
            if (words) words.textContent = value;
        }
    }

    // The two track fields list the tracks of the item on the device; for the page's own episode they are the ones it came with.
    function setTrackOptions(entry: QueueEntry, own: boolean): void {
        if (!castFields) return;
        for (const [name, kept] of castFields) {
            const audio = name === "audio";
            choices.restore(name, kept.fields);
            if (!own) choices.replace(name, (audio ? entry.item.audio : entry.item.subtitles).map(track => ({ value: track.key, label: track.label ?? track.key, language: track.language, forced: track.forced })));
            choices.set(name, audio ? entry.audioKey ?? "" : entry.activeSubtitle === null ? "" : entry.subtitles[entry.activeSubtitle].key);
        }
        player.querySelector("[data-action=subtitle-toggle]")?.setAttribute("aria-pressed", String(entry.activeSubtitle !== null));
    }

    // Previous and Next follow the queue of the device; before its first item the queue is built anew from the episode before.
    async function castGo(direction: "previous" | "next"): Promise<void> {
        if (!castQueue) return;
        if (direction === "next") { castQueue.next(); return; }
        if (castQueue.previous() || castPrevious === null) return;
        try {
            await castQueue.reopen(castPrevious, null);
            castPrevious = null;
        } catch {
            show("failed");
        }
    }

    async function startCasting(): Promise<void> {
        if (switching || !plan) { castSender?.stop(); return; }
        switching = true;
        casting = true;
        castWasPlaying = !video.paused;
        const position = video.currentTime;
        video.pause();
        try {
            const assetId = assetOf(player.dataset.startUrl!);
            const previous = player.querySelector<HTMLElement>("[data-action=previous][data-href]")?.dataset.href;
            castPrevious = previous ? assetAt(previous) : null;
            castFields = new Map(["audio", "subtitle"].map(name => [name, { fields: choices.keep(name), value: choices.selected(name)?.value ?? "" }]));
            castLabels = { title: player.querySelector(".player__title")?.textContent ?? "", context: player.querySelector(".player__context")?.textContent ?? "" };
            castButtons = ["previous", "next"].map(name => ({ name, disabled: player.querySelector<HTMLButtonElement>(`[data-action=${name}]`)?.disabled ?? true }));
            castQueue = new CastQueue(castApi(), castSender!, { get autoplay() { return autoplay; }, changed: castChanged, failed: () => show("failed") }, castChoice(assetId));
            await castQueue.open(assetId, position);
            // The device has the item now: the session of this page's own playback ends where it stands.
            save({ positionMs: Math.floor(position * 1000), durationMs: Number.isFinite(video.duration) && video.duration > 0 ? Math.round(video.duration * 1000) : null, isEnded: true, isCompleted: false }, true);
            plan = null;
            const panel = player.querySelector<HTMLElement>("[data-role=casting]")!;
            const label = panel.querySelector<HTMLElement>("[data-role=casting-text]")!;
            label.textContent = (label.dataset.template ?? "").replace("{0}", castState.device);
            panel.hidden = false;
            player.classList.add("player--casting");
            status.hidden = true;
            stopLoading();
        } catch {
            casting = false;
            castQueue = null;
            castSender?.stop();
            show("failed");
        } finally {
            switching = false;
        }
    }

    // The device let go: every session of the queue ends, and the page goes on with the episode and place the device had reached.
    async function endCasting(): Promise<void> {
        casting = false;
        const left = castQueue?.close() ?? null;
        castQueue = null;
        player.classList.remove("player--casting", "player--cast-other");
        player.querySelector<HTMLElement>("[data-role=casting]")!.hidden = true;
        video.dispatchEvent(new Event("volumechange"));
        const own = assetOf(player.dataset.startUrl!);
        for (const { name, disabled } of castButtons) { const button = player.querySelector<HTMLButtonElement>(`[data-action=${name}]`); if (button) button.disabled = disabled; }
        // The page's own fields come back, with the audio track the viewer chose meanwhile.
        for (const [name, kept] of castFields ?? []) {
            choices.restore(name, kept.fields);
            choices.set(name, name === "audio" && audioIndex !== null ? String(audioIndex) : kept.value);
        }
        castFields = null;
        markEpisode(own);
        if (castLabels) setLabels(castLabels.title, castLabels.context);
        // Another episode of the queue: its page opens at the place that was saved for it.
        if (left && !left.finished && left.assetId !== own) { await openEpisode(addressOf(left.assetId)); return; }
        const position = left?.finished ? 0 : left?.position ?? castState.currentTime;
        video.currentTime = position;
        if (await replan(audioIndex, quality) && castWasPlaying && !left?.finished) void video.play().catch(() => undefined);
    }

    // Android and desktop browsers show the playback as media: notification, lock screen and headset keys name the title and carry play, pause, seek and the neighbouring episodes.
    function mediaSession(): void {
        const session = navigator.mediaSession;
        if (!session) return;
        const text = (selector: string) => player.querySelector(selector)?.textContent?.trim() ?? "";
        // A song's artwork is the album's cover, the picture of a video its poster.
        const poster = player.querySelector<HTMLImageElement>(".player__cover img")?.getAttribute("src") ?? video.getAttribute("poster");
        session.metadata = new MediaMetadata({
            title: text(".player__title"),
            artist: text(".player__context"),
            artwork: poster ? [{ src: new URL(poster, location.href).href }] : []
        });
        const set = (action: string, handler: MediaSessionActionHandler | null) => {
            try { session.setActionHandler(action as MediaSessionAction, handler); } catch { /* The browser does not know this action. */ }
        };
        const neighbour = (direction: "previous" | "next") => player.querySelector<HTMLElement>(`[data-action=${direction}][data-href]`) ? () => go(direction) : null;
        set("play", () => { if (casting) { if (castState.paused) castSender?.playOrPause(); } else void video.play(); });
        set("pause", () => { if (casting) { if (!castState.paused) castSender?.playOrPause(); } else video.pause(); });
        set("seekbackward", details => seek(-(details.seekOffset ?? 10)));
        set("seekforward", details => seek(details.seekOffset ?? 30));
        set("seekto", details => { if (details.seekTime === undefined) return; if (casting) castSender?.seek(details.seekTime); else video.currentTime = details.seekTime; });
        set("previoustrack", neighbour("previous"));
        set("nexttrack", neighbour("next"));
        // A phone leaving the app with the video running may carry it into the small window.
        set("enterpictureinpicture", () => void video.requestPictureInPicture().catch(() => undefined));
        const position = () => {
            if (!Number.isFinite(video.duration) || video.duration <= 0) return;
            try { session.setPositionState({ duration: video.duration, playbackRate: video.playbackRate || 1, position: Math.min(video.currentTime, video.duration) }); } catch { /* A position outside the duration is refused. */ }
        };
        for (const name of ["timeupdate", "ratechange", "durationchange", "seeked"]) video.addEventListener(name, position, { signal });
        video.addEventListener("play", () => { session.playbackState = "playing"; }, { signal });
        video.addEventListener("pause", () => { session.playbackState = "paused"; }, { signal });
        video.addEventListener("ended", () => { session.playbackState = "none"; }, { signal });
    }

    function setPlaying(playing: boolean): void {
        player.classList.toggle("player--playing", playing);
        // A playing video keeps the screen on and takes the focus from another medium of this browser; a paused one gives both up.
        if (playing) { awake.hold("player"); focus.claim("player", () => video.pause()); }
        else { awake.drop("player"); focus.release("player"); }
        toggle.toggleAttribute("data-on", playing);
        player.querySelector("[data-action=mini-toggle]")?.toggleAttribute("data-on", playing);
        toggle.title = (playing ? toggle.dataset.labelPause : toggle.dataset.labelPlay) ?? "";
        toggle.setAttribute("aria-label", toggle.title);
        wake();
    }

    function wake(): void {
        player.classList.remove("player--idle");
        clearTimeout(idle);
        idle = window.setTimeout(() => {
            if (video.paused || seeking || player.classList.contains("player--mini") || player.querySelector(':popover-open') || player.querySelector(':focus-visible')) return;
            // A mouse that rests on the keys or on the chapters keeps them.
            if (!player.classList.contains("player--touch") && player.querySelector('.player__top:hover, .player__bottom:hover')) wake();
            else player.classList.add("player--idle");
        }, IdleDelay);
    }

    // A phone turns to landscape while the player is fullscreen, where the browser allows it (Android); leaving fullscreen releases it.
    function orient(): void {
        const orientation = screen.orientation as (ScreenOrientation & { lock?(orientation: string): Promise<void> }) | undefined;
        if (!orientation || !matchMedia("(pointer: coarse)").matches) return;
        if (document.fullscreenElement === host) void orientation.lock?.("landscape").catch(() => undefined);
        else orientation.unlock?.();
    }

    // Touch: double tap left/right seeks back/forward, a swipe up or down changes the volume (right half) or the picture's brightness (left half),
    // holding plays at double speed, a single tap shows or hides the controls.
    function touchGestures(): void {
        const DoubleTap = 320;
        const Hold = 450;
        const Slop = 14;
        let start: { x: number; y: number; at: number; side: "left" | "center" | "right"; width: number; height: number } | null = null;
        let kind: "" | "volume" | "brightness" | "speed" = "";
        let origin = 0;
        // The brightness slider rests at Auto on the bottom (no filter, the device decides); above it the picture goes from dim to bright.
        const AutoBelow = 0.04;
        const Dim = 0.3;
        const Bright = 1.6;
        let brightnessAt = 0;
        const brightnessOf = (position: number) => Dim + (position - AutoBelow) / (1 - AutoBelow) * (Bright - Dim);
        const positionOf = (value: number) => AutoBelow + (value - Dim) / (Bright - Dim) * (1 - AutoBelow);
        let heldRate = 1;
        let holdTimer = 0;
        let tapTimer = 0;
        let lastTap = 0;
        let lastSide = "";
        let hudTimer = 0;
        let seekTotal = 0;
        let seekTimer = 0;
        let seekSide = "";
        const text = gesture.querySelector<HTMLElement>("[data-role=gesture-text]")!;
        const fill = gesture.querySelector<HTMLElement>(".player__gesture-fill")!;

        const hud = (name: string, label: string, level?: number) => {
            gesture.dataset.kind = name;
            text.textContent = label;
            if (level !== undefined) fill.style.setProperty("--level", String(Math.min(1, Math.max(0, level))));
            gesture.hidden = false;
            clearTimeout(hudTimer);
        };
        const hideHud = (delay = 600) => { clearTimeout(hudTimer); hudTimer = window.setTimeout(() => { gesture.hidden = true; }, delay); };
        // The tapped half lights up with arrows and the total of this series of taps.
        const seekBy = (side: "left" | "right") => {
            const step = side === "left" ? -10 : 30;
            if (seekSide !== side) seekTotal = 0;
            seekSide = side;
            seek(step);
            seekTotal += step;
            const flashes = Array.from(player.querySelectorAll<HTMLElement>(".player__seek"));
            const flash = flashes.find(item => item.dataset.side === side)!;
            for (const other of flashes) if (other !== flash) { other.hidden = true; other.classList.remove("player__seek--show"); }
            flash.querySelector("[data-role=seek-text]")!.textContent = (seekTotal > 0 ? "+" : "−") + Math.abs(seekTotal) + " s";
            flash.hidden = false;
            flash.classList.remove("player__seek--show");
            void flash.offsetWidth;
            flash.classList.add("player__seek--show");
            clearTimeout(seekTimer);
            seekTimer = window.setTimeout(() => { flash.hidden = true; flash.classList.remove("player__seek--show"); seekTotal = 0; seekSide = ""; }, 700);
            wake();
        };
        const toggleChrome = () => {
            if (player.classList.contains("player--idle")) wake();
            else if (!video.paused) { clearTimeout(idle); player.classList.add("player--idle"); }
        };
        const endHold = () => {
            clearTimeout(holdTimer);
            if (kind === "speed") video.playbackRate = heldRate;
            if (kind) hideHud(kind === "speed" ? 0 : 700);
            kind = "";
        };

        video.addEventListener("pointerdown", event => {
            if (event.pointerType !== "touch" || player.classList.contains("player--mini")) return;
            const bounds = video.getBoundingClientRect();
            const x = event.clientX - bounds.left;
            start = { x: event.clientX, y: event.clientY, at: Date.now(), side: x < bounds.width / 3 ? "left" : x > bounds.width * 2 / 3 ? "right" : "center", width: bounds.width, height: bounds.height };
            kind = "";
            try { video.setPointerCapture(event.pointerId); } catch { /* A finger that is already gone cannot be captured. */ }
            holdTimer = window.setTimeout(() => {
                if (!start || kind || video.paused) return;
                kind = "speed";
                heldRate = video.playbackRate;
                video.playbackRate = 2;
                hud("speed", "2× ▶▶");
            }, Hold);
        });
        video.addEventListener("pointermove", event => {
            if (event.pointerType !== "touch" || !start || kind === "speed") return;
            const dx = event.clientX - start.x;
            const dy = event.clientY - start.y;
            if (!kind) {
                if (Math.abs(dy) < Slop && Math.abs(dx) < Slop) return;
                clearTimeout(holdTimer);
                if (Math.abs(dy) <= Math.abs(dx)) { start = null; return; }
                const left = start.x - video.getBoundingClientRect().left < start.width / 2;
                kind = left ? "brightness" : "volume";
                origin = left ? (brightnessAt === 0 ? positionOf(1) : brightnessAt) : casting ? (castState.muted ? 0 : castState.volume) : video.muted ? 0 : video.volume;
            }
            const level = Math.min(1, Math.max(0, origin - dy / (start.height * 0.7)));
            if (kind === "volume") {
                setVolume(level);
                hud(level === 0 ? "muted" : "volume", String(Math.round(level * 100)), level);
            } else {
                brightnessAt = level < AutoBelow ? 0 : level;
                video.style.filter = brightnessAt === 0 ? "" : `brightness(${brightnessOf(level)})`;
                hud("brightness", brightnessAt === 0 ? gesture.dataset.auto ?? "Auto" : String(Math.round(level * 100)), level);
            }
        });
        const release = (event: PointerEvent) => {
            if (event.pointerType !== "touch" || !start) return;
            const tap = !kind && Date.now() - start.at < Hold && Math.abs(event.clientX - start.x) < Slop && Math.abs(event.clientY - start.y) < Slop;
            const side = start.side;
            start = null;
            endHold();
            if (!tap || event.type === "pointercancel") return;
            const now = Date.now();
            const second = now - lastTap < DoubleTap && lastSide === side;
            if (side !== "center" && second) {
                clearTimeout(tapTimer);
                seekBy(side);
                lastTap = now;
                return;
            }
            lastTap = now;
            lastSide = side;
            clearTimeout(tapTimer);
            if (side === "center") toggleChrome();
            else tapTimer = window.setTimeout(toggleChrome, DoubleTap);
        };
        video.addEventListener("pointerup", release);
        video.addEventListener("pointercancel", release);
        video.addEventListener("contextmenu", event => { if (lastPointerType === "touch") event.preventDefault(); });
    }

    // A touch device gets a class for what it is, whatever the picture's width (a phone in fullscreen is wide): a phone, whose short side is under 600 px, has
    // one arrangement of its own; Picture in Picture goes up beside Cast, Episodes and Chapters take the place of the volume, which is the device's own.
    function deviceLayout(): void {
        player.querySelectorAll<HTMLInputElement>("[data-setting=libass]").forEach(input => { input.checked = libassOn(); });
        const kind = deviceKind(matchMedia("(pointer: coarse)").matches, screen.width, screen.height);
        player.classList.toggle("player--touch", kind !== "pointer");
        player.classList.toggle("player--phone", kind === "phone");
        // The new page arranges itself.
        if (kind !== "phone" || !theater) return;
        const top = player.querySelector<HTMLElement>(".player__top");
        const pip = player.querySelector<HTMLElement>("[data-action=pip]");
        if (top && pip) top.insertBefore(pip, top.querySelector("[data-action=close]"));
        const left = player.querySelector<HTMLElement>(".player__audio");
        if (left) for (const name of ["episodes", "chapters"]) { const button = player.querySelector<HTMLElement>(`[data-action=${name}]`); if (button) left.append(button); }
    }

    function layout(): void {
        player.classList.toggle('player--fullscreen', document.fullscreenElement === host);
        placeEpisodes();
        if (!theater) return;
        const wide = player.classList.contains('player--theater');
        theater.setAttribute('aria-pressed', String(wide));
        const overlay = wide || narrow.matches || document.fullscreenElement === host;
        player.querySelector<HTMLElement>('[data-action=episodes]')!.hidden = !sidebar || !overlay;
        if (!sidebar) return;
        if (sidebar.hasAttribute('popover')) sidebar.hidePopover();
        sidebar.toggleAttribute('popover', overlay);
        if (overlay) sidebar.setAttribute('popover', 'auto');
    }

    function selectTab(wrapper: HTMLElement, hash: string): void {
        const links = wrapper.querySelectorAll<HTMLAnchorElement>('a');
        links.forEach(link => {
            const active = link.hash === hash;
            link.id = link.hash.slice(1) + '-tab';
            link.setAttribute('role', 'tab'); link.setAttribute('aria-selected', String(active));
            link.setAttribute('aria-controls', link.hash.slice(1)); link.removeAttribute('aria-current');
            link.classList.toggle('navigation-tabs__link--active', active); link.tabIndex = active ? 0 : -1;
            const pane = wrapper.parentElement!.querySelector<HTMLElement>(link.hash)!;
            pane.hidden = !active; pane.setAttribute('role', 'tabpanel'); pane.setAttribute('aria-labelledby', link.id);
        });
    }

    function show(code: string): void {
        stopLoading();
        status.textContent = text("data-status", code) || text("data-status", "failed");
        status.hidden = false;
        // A message goes away by itself (a waking drive says so as long as it takes) and by a tap, so it never stays over the picture.
        clearTimeout(statusTimer);
        if (code !== "storage_waking") statusTimer = window.setTimeout(() => { status.hidden = true; }, 8_000);
    }
    status.addEventListener("click", () => { status.hidden = true; });

    // A message that goes away by itself.
    function notice(code: string): void {
        show(code);
        const shown = status.textContent;
        window.setTimeout(() => { if (status.textContent === shown) status.hidden = true; }, 8_000);
    }

    // The playback never ends on its own: when repairing in place fails, a new session is planned at the same position, after a growing pause
    // (at most fifteen seconds), for as long as it takes. After several tries in a row the message shows once as a note; the tries go on and a
    // session that plays again takes the message away.
    // A session the server lost is planned again at once; other failures wait a moment before each fresh session.
    async function escalate(lost = false): Promise<void> {
        if (escalating || switching || casting || leaving || !plan) return;
        escalating = true;
        let told = false;
        let first = lost;
        try {
            for (;;) {
                if (replans >= AttemptsBeforeNotice && !told) {
                    told = true;
                    await failure();
                }
                showLoading();
                const wait = first ? 0 : replanDelay(replans);
                replans++;
                first = false;
                if (wait > 0) await new Promise(resolve => window.setTimeout(resolve, wait));
                if (!plan || leaving || casting) return;
                if (await replan(audioIndex, quality)) {
                    recoveries = 0;
                    replannedAt = video.currentTime;
                    return;
                }
            }
        } finally {
            escalating = false;
        }
    }

    // A conversion the server stopped to make room says so; anything else is a plain failure.
    async function failure(): Promise<void> {
        stopLoading();
        if (!plan || plan.playbackModeTypeId === 1) {
            show("failed");
            return;
        }

        try {
            const response = await fetch(plan.streamUrl, { credentials: "same-origin" });
            show(response.ok ? "failed" : await errorCode(response));
        } catch {
            show("failed");
        }
    }

    function text(attribute: string, key: string): string {
        return player.querySelector(`[${attribute}="${CSS.escape(key)}"]`)?.textContent ?? "";
    }
}

function capabilities(): { containers: string[]; videoCodecs: string[]; audioCodecs: string[] } {
    const probe = document.createElement("video");
    const video = (type: string) => probe.canPlayType(type) !== "";
    const supported = (types: Record<string, string>) => Object.keys(types).filter(name => video(types[name]));
    const hls = video("application/vnd.apple.mpegurl") || typeof MediaSource !== "undefined" && MediaSource.isTypeSupported('video/mp4; codecs="avc1.42E01E,mp4a.40.2"');
    // A phone or tablet answers "maybe" for a Matroska file and then plays sound without a picture (HEVC in MKV on Android): there only the formats that
    // are known to work are offered directly, anything else is delivered as HLS, and HEVC counts only where the media source takes it.
    const touch = matchMedia("(pointer: coarse)").matches;
    const hevc = 'video/mp4; codecs="hvc1.1.6.L120.90"';
    const containers = supported({
        mp4: "video/mp4", webm: "video/webm", mkv: "video/x-matroska", mp3: "audio/mpeg", ogg: "audio/ogg", flac: "audio/flac", wav: "audio/wav", aac: "audio/aac"
    }).filter(name => !(touch && name === "mkv"));
    return {
        containers: [...(hls ? ["hls"] : []), ...containers],
        videoCodecs: supported({
            h264: 'video/mp4; codecs="avc1.640028"', hevc, vp9: 'video/webm; codecs="vp9"', av1: 'video/mp4; codecs="av01.0.05M.08"'
        }).filter(name => !(touch && name === "hevc" && !(typeof MediaSource !== "undefined" && MediaSource.isTypeSupported(hevc)))),
        audioCodecs: supported({
            aac: 'audio/mp4; codecs="mp4a.40.2"', mp3: "audio/mpeg", opus: 'audio/webm; codecs="opus"', vorbis: 'audio/webm; codecs="vorbis"',
            flac: "audio/flac", ac3: 'audio/mp4; codecs="ac-3"', eac3: 'audio/mp4; codecs="ec-3"'
        })
    };
}

async function errorCode(response: Response): Promise<string> {
    try {
        const problem = await response.json() as { code?: string };
        return problem.code ?? "failed";
    } catch {
        return "failed";
    }
}

function clock(seconds: number): string {
    const total = Math.max(0, Math.floor(seconds || 0));
    const hours = Math.floor(total / 3600);
    const minutes = Math.floor(total / 60) % 60;
    const rest = String(total % 60).padStart(2, "0");
    return hours > 0 ? `${hours}:${String(minutes).padStart(2, "0")}:${rest}` : `${minutes}:${rest}`;
}

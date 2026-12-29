// The film goes on while one looks round: the player's own page turns into the page one came from, and the player stands over it, beside the body,
// so that a soft page change (base's SoftNav, which only replaces what is in the body) never touches it. The picture is moved once, in one step, so it does not stop.
import type { Frame } from "./Frame";

/** Where the page left for the player stood: its address and how far it was scrolled (listen-player.js keeps it, every page of the app has it). */
function leftPlace(): [string?, number?] {
    try { return JSON.parse(sessionStorage.getItem("jularr.place") ?? "[]") as [string?, number?]; } catch { return []; }
}

/** The page one came from, when it is one of this server's that has the frame (no player, no open book, no sign-in); else the title's. */
export function cameFrom(previous: string | null | undefined, here: string, fallback: string): string {
    if (!previous) return fallback;
    const from = new URL(previous, here);
    return from.origin === new URL(here).origin && !/^\/(watch|listen|reader|sign-in)(\/|$)/.test(from.pathname) ? from.pathname + from.search : fallback;
}

const addressOf = (element: Element) => element.getAttribute("href") ?? element.getAttribute("src") ?? "";

// Links what the next page names and this document lacks, and waits until it is there (or failed): nothing is shown without its look.
function bring(next: Document, selector: string, make: (address: string) => HTMLElement): Promise<unknown> {
    const known = new Set(Array.from(document.querySelectorAll(selector), addressOf));
    return Promise.all(Array.from(next.querySelectorAll(selector), addressOf).filter(address => !known.has(address)).map(address => new Promise(done => {
        const element = make(address);
        element.addEventListener("load", done, { once: true });
        element.addEventListener("error", done, { once: true });
        setTimeout(done, 5000);
        document.head.append(element);
    })));
}

async function dock(address: string, host: HTMLElement): Promise<void> {
    const answer = await fetch(address, { credentials: "same-origin", headers: { Accept: "text/html" } });
    const next = new DOMParser().parseFromString(await answer.text(), "text/html");
    const url = new URL(answer.url);
    // Only a page with the frame's bar can change softly later, and one with a content policy of its own needs a plain load.
    if (!answer.ok || url.origin !== location.origin || !next.querySelector('[data-keep="frame"]') || next.querySelector('meta[name="style-nonce"]')) throw new Error("page");
    await bring(next, 'link[rel="stylesheet"]', href => Object.assign(document.createElement("link"), { rel: "stylesheet", href }));

    const root = document.documentElement as HTMLElement & { moveBefore?(node: Node, before: Node | null): void };
    if (root.moveBefore) root.moveBefore(host, null);
    else root.append(host);
    document.title = next.title;
    root.lang = next.documentElement.lang;
    for (const [from, to] of [[next.documentElement, root], [next.body, document.body]]) {
        const own = (name: string) => to === document.body || name.startsWith("data-");
        for (const { name } of [...to.attributes]) if (own(name) && !from.hasAttribute(name)) to.removeAttribute(name);
        for (const { name, value } of from.attributes) if (own(name)) to.setAttribute(name, value);
    }
    next.body.querySelectorAll("script, noscript").forEach(node => node.remove());
    document.body.replaceChildren(...Array.from(next.body.childNodes, node => document.importNode(node, true)));
    history.replaceState(history.state, "", url.pathname + url.search);
    document.querySelector('[data-keep="frame"]')!.setAttribute("data-keep-on", "");
    // the programs already here run on the new markup, then the ones this page lacks are started
    document.dispatchEvent(new CustomEvent("base:page"));
    // in the page's order: a module may need what an earlier script of it has set
    await bring(next, "script[src]", src => Object.assign(document.createElement("script"), { type: next.querySelector(`script[src="${CSS.escape(src)}"]`)!.getAttribute("type") ?? "", src, async: false }));
    const [path, top] = leftPlace();
    if (path === url.pathname + url.search) scrollTo(0, top ?? 0);
}

/** The frame of the player on its own page, which can become the frame of a small player over the other pages. */
export function ownPageFrame(): Frame {
    let docked = false;
    let kept: { address: string; back(): void; leave(): void } | null = null;
    // While docked, the address says whether the player is the whole window or small.
    const follow = () => {
        if (!docked || !kept) return;
        if (location.pathname === kept.address) kept.back();
        else kept.leave();
    };
    window.addEventListener("popstate", follow);
    document.addEventListener("base:page", follow);
    return {
        staysSmall: true,
        ownPage: () => !docked,
        inserted: () => undefined,
        keepAddress: (address, back, leave) => { kept = { address, back, leave }; },
        pushAddress: address => history.pushState(history.state, "", address),
        releaseAddress: () => {
            kept = null;
            // with no music either, every page loads again as a page
            const bar = document.querySelector<HTMLElement>('[data-keep="frame"]');
            if (bar?.hidden) bar.removeAttribute("data-keep-on");
        },
        shownPath: () => location.pathname,
        returnAddress: fallback => cameFrom(leftPlace()[0], location.href, fallback),
        visit: href => {
            const host = document.querySelector<HTMLElement>(".player-main[data-mini]");
            if (docked || !host || !("navigation" in window)) { location.assign(href); return; }
            docked = true;
            void dock(href, host).catch(() => location.assign(href));
        }
    };
}

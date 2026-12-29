// The subtitles drawn over the picture from the cues of its tracks, so that they can be set as the person likes (a browser's own cannot do all of it everywhere).
// Where the picture leaves the page (picture in picture, the whole screen of an iPhone) the browser draws them itself. A page without the element for the lines keeps the browser's own.
export interface SubtitleLines {
    /** A new track of the picture: its cues are drawn from now on. */
    add(element: HTMLTrackElement): void;
    /** How a track that shows has to be set: hidden while its cues are drawn here. */
    mode(): TextTrackMode;
    paint(): void;
    /** An example line of the first and the second subtitle instead of the track's own, while the look is set; null ends that. */
    sample(words: [string, string] | null): void;
}

export function subtitleLines(video: HTMLVideoElement, box: HTMLElement | null, signal: AbortSignal): SubtitleLines {
    let away = false;
    let example: [string, string] | null = null;
    const places = box && [
        { box: box.querySelector<HTMLElement>("[data-role=lines-first]")!, selector: "track:not([data-second])", drawn: "" },
        { box: box.querySelector<HTMLElement>("[data-role=lines-second]")!, selector: "track[data-second]", drawn: "" }
    ];
    const mode = (): TextTrackMode => !box || away ? "showing" : "hidden";

    function paint(): void {
        for (const [index, place] of (places || []).entries()) {
            if (example) {
                const paragraph = document.createElement("p");
                paragraph.append(document.createElement("span"));
                paragraph.firstElementChild!.textContent = example[index];
                place.drawn = "example";
                place.box.replaceChildren(paragraph);
                continue;
            }
            const track = video.querySelector<HTMLTrackElement>(place.selector)?.track;
            // of two lines at once the one that starts later stands above the other, as the browser draws it itself: the list comes in the order of the starts, so it is drawn from its end
            const cues = !away && track && track.mode !== "disabled" ? (Array.from(track.activeCues ?? []) as VTTCue[]).reverse() : [];
            const drawn = cues.map(cue => `${cue.startTime} ${cue.text}`).join("\n");
            if (drawn === place.drawn) continue;
            place.drawn = drawn;
            place.box.replaceChildren(...cues.map(line));
        }
    }

    function line(cue: VTTCue): HTMLElement {
        const paragraph = document.createElement("p");
        const words = document.createElement("span");
        words.append(cue.getCueAsHTML());
        paragraph.append(words);
        // A line the file has put near the upper edge stays there.
        if (typeof cue.line === "number" && cue.line >= 0 && cue.line < (cue.snapToLines ? 8 : 50)) paragraph.className = "player__line-top";
        return paragraph;
    }

    function leave(gone: boolean): void {
        away = gone;
        for (const element of Array.from(video.querySelectorAll("track"))) if (element.track.mode !== "disabled") element.track.mode = mode();
        paint();
    }

    if (box) {
        for (const [name, gone] of [["enterpictureinpicture", true], ["leavepictureinpicture", false], ["webkitbeginfullscreen", true], ["webkitendfullscreen", false]] as const) {
            video.addEventListener(name, () => leave(gone), { signal });
        }
        video.addEventListener("timeupdate", paint, { signal });
        video.addEventListener("seeked", paint, { signal });
    }

    return {
        mode,
        paint,
        sample(words) {
            example = words;
            paint();
        },
        add(element) {
            element.track.addEventListener("cuechange", paint);
            element.addEventListener("load", paint);
        }
    };
}

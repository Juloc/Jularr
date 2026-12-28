// The choices of the player (sound, subtitles, quality …): a list field of the old page, or the lines with a radio button of the new one. Every field of one choice shows the same value.
export interface Choice { value: string; label: string; language: string | undefined; styled: boolean; forced: boolean; disabled: boolean }
export interface NewChoice { value: string; label: string; language?: string | null; forced?: boolean }

export class Choices {
    constructor(private readonly root: HTMLElement) { }

    private fields(name: string): HTMLElement[] {
        return Array.from(this.root.querySelectorAll<HTMLElement>(`select[data-setting=${name}], [data-choices=${name}]`));
    }

    private static entries(field: HTMLElement): (HTMLOptionElement | HTMLInputElement)[] {
        return field instanceof HTMLSelectElement ? Array.from(field.options) : Array.from(field.querySelectorAll<HTMLInputElement>("input[type=radio]"));
    }

    private static read(entry: HTMLOptionElement | HTMLInputElement): Choice {
        const label = entry instanceof HTMLOptionElement ? entry.textContent : entry.closest("label")?.querySelector(".player__name")?.textContent;
        return { value: entry.value, label: label?.trim() ?? "", language: entry.dataset.language, styled: entry.dataset.styled === "true", forced: entry.dataset.forced === "true", disabled: entry.disabled };
    }

    all(name: string): Choice[] {
        const [field] = this.fields(name);
        return field ? Choices.entries(field).map(Choices.read) : [];
    }

    /** What can be chosen, without "off". */
    usable(name: string): Choice[] { return this.all(name).filter(choice => choice.value !== "" && !choice.disabled); }

    /** What the server marked: the person's preferences picked it. */
    preferred(name: string): Choice | undefined {
        const [field] = this.fields(name);
        const entry = field && Choices.entries(field).find(item => item.dataset.chosen !== undefined && item.value !== "" && !item.disabled);
        return entry && Choices.read(entry);
    }

    selected(name: string): Choice | undefined {
        const [field] = this.fields(name);
        const entry = field && Choices.entries(field).find(item => item instanceof HTMLOptionElement ? item.selected : item.checked);
        return entry && Choices.read(entry);
    }

    set(name: string, value: string): void {
        for (const field of this.fields(name)) {
            if (field instanceof HTMLSelectElement) field.value = value;
            else for (const entry of Choices.entries(field)) (entry as HTMLInputElement).checked = entry.value === value;
        }
        this.show(name, this.selected(name)?.label ?? "");
    }

    /** What is chosen, wherever the page shows it again. */
    show(name: string, text: string): void {
        this.root.querySelectorAll<HTMLElement>(`[data-shows=${name}]`).forEach(target => { target.textContent = text; });
    }

    /** One more choice, before the last one. */
    add(name: string, choice: NewChoice): void {
        if (this.all(name).some(item => item.value === choice.value)) return;
        for (const field of this.fields(name)) field.insertBefore(Choices.make(field, choice), field.lastElementChild);
    }

    /** What the fields hold now, to be given back to restore(). */
    keep(name: string): Node[][] { return this.fields(name).map(field => Array.from(field.children, child => child.cloneNode(true))); }

    restore(name: string, kept: Node[][]): void { this.fields(name).forEach((field, index) => field.replaceChildren(...(kept[index] ?? []).map(child => child.cloneNode(true)))); }

    /** Other choices; "off" stays where there is one. */
    replace(name: string, choices: NewChoice[]): void {
        for (const field of this.fields(name)) {
            const made = choices.map(choice => Choices.make(field, choice));
            const off = Choices.entries(field).find(entry => entry.value === "");
            const kept = off instanceof HTMLOptionElement ? off : off?.closest("label");
            field.replaceChildren(...(kept ? [kept] : []), ...made);
        }
    }

    private static make(field: HTMLElement, choice: NewChoice): HTMLElement {
        let line: HTMLElement, entry: HTMLOptionElement | HTMLInputElement;
        if (field instanceof HTMLSelectElement) line = entry = new Option(choice.label, choice.value);
        else {
            // a line like the others: its flag and its note belong to another choice
            line = field.querySelector("label")!.cloneNode(true) as HTMLElement;
            line.querySelectorAll("img, .player__value").forEach(part => part.remove());
            line.querySelector(".player__name")!.textContent = choice.label;
            entry = line.querySelector("input")!;
            entry.value = choice.value;
            entry.checked = entry.disabled = false;
            for (const name of ["chosen", "language", "styled", "forced"]) delete entry.dataset[name];
        }
        if (choice.language) entry.dataset.language = choice.language;
        if (choice.forced) entry.dataset.forced = "true";
        return line;
    }
}

// The player's arithmetic, without a page: the order of the languages.
export interface Language { language: string | undefined; label: string; chosen: boolean }

/** The languages of the person (in the order given) and what runs now stand first, everything else is sorted by its name. An entry without a value stays where it is by being chosen or by the caller. */
export function splitLanguages<T extends Language>(options: T[], wanted: string[]): { near: T[]; more: T[] } {
    const rank = (option: T) => {
        const place = option.language ? wanted.indexOf(option.language) : -1;
        return place < 0 ? wanted.length : place;
    };
    const near = options.filter(option => option.chosen || rank(option) < wanted.length).sort((a, b) => rank(a) - rank(b));
    const more = options.filter(option => !near.includes(option)).sort((a, b) => a.label.localeCompare(b.label));
    return { near, more };
}

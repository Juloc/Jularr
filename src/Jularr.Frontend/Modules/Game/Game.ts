// EmulatorJS ships these languages; others keep English.
const Languages: Record<string, string> = {
    af: "af-FR", ar: "ar-AR", bn: "ben-BEN", de: "de-GER", el: "el-GR", es: "es-ES", fa: "fa-AF", hi: "hi-HI", it: "it-IT", ja: "ja-JA",
    jv: "jv-JV", ko: "ko-KO", pt: "pt-BR", ro: "ro-RO", ru: "ru-RU", tr: "tr-TR", vi: "vi-VN", zh: "zh-CN"
};

export function emulatorLanguage(locale: string): string {
    return Languages[locale.split("-")[0].toLowerCase()] ?? "en-US";
}

export function toBase64(bytes: Uint8Array): string {
    let text = "";
    for (let index = 0; index < bytes.length; index += 0x8000) text += String.fromCharCode(...bytes.subarray(index, index + 0x8000));
    return btoa(text);
}

export function fromBase64(text: string): Uint8Array {
    const binary = atob(text);
    const bytes = new Uint8Array(binary.length);
    for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index);
    return bytes;
}

export function sameBytes(left: Uint8Array | undefined, right: Uint8Array): boolean {
    return !!left && left.length === right.length && left.every((value, index) => value === right[index]);
}

// EmulatorJS keeps every save of this browser in this one folder. The marker names whose files lie there; another person's files wait below .people/.
export const SavesFolder = "/data/saves";
const OwnerMarker = ".owner";
const People = ".people";

export interface SaveFiles {
    readdir(path: string): string[];
    stat(path: string): { mode: number };
    mkdir(path: string): void;
    rename(from: string, to: string): void;
    readFile(path: string): Uint8Array;
    writeFile(path: string, data: string): void;
}

// Gives the folder to this profile and reports whether it had no owner yet. Nothing is deleted. The marker changes only once the other person's
// files are away, so an exchange that broke off continues the next time.
export function claimSaves(files: SaveFiles, owner: string): boolean {
    const names = (folder: string) => files.readdir(folder).filter(name => name !== "." && name !== "..");
    const isFolder = (path: string) => (files.stat(path).mode & 0o170000) === 0o040000;
    const folder = (parent: string, name: string) => {
        const path = parent + "/" + name;
        if (!names(parent).includes(name)) files.mkdir(path);
        return path;
    };
    // A file that is already there stays: it moves aside for a newer one, or the one coming back waits.
    const move = (from: string, to: string, name: string, replace: boolean) => {
        const source = from + "/" + name;
        const target = to + "/" + name;
        if (names(to).includes(name)) {
            if (isFolder(source) && isFolder(target)) {
                for (const child of names(source)) move(source, target, child, replace);
                return;
            }

            if (!replace) return;
            let aside = name + ".earlier";
            while (names(to).includes(aside)) aside += ".earlier";
            files.rename(target, to + "/" + aside);
        }

        files.rename(source, target);
    };

    const marker = SavesFolder + "/" + OwnerMarker;
    const previous = names(SavesFolder).includes(OwnerMarker) ? String.fromCharCode(...files.readFile(marker)) : "";
    if (previous !== owner) {
        if (previous) {
            const kept = folder(folder(SavesFolder, People), previous);
            for (const name of names(SavesFolder)) {
                if (name !== OwnerMarker && name !== People) move(SavesFolder, kept, name, true);
            }
        }

        files.writeFile(marker, owner);
    }

    if (names(SavesFolder).includes(People) && names(SavesFolder + "/" + People).includes(owner)) {
        const mine = SavesFolder + "/" + People + "/" + owner;
        for (const name of names(mine)) move(mine, SavesFolder, name, false);
    }

    return !previous;
}

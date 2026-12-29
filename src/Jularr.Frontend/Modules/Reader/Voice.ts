import { installedModels, type InstalledModel } from '../Speech/ModelStore';
import { preferenceFor, type SpeechPreferences } from '../Speech/Preferences';
import { readerLifetime } from './Lifetime';

const Device = 1, Neural = 2;
const same = (tag: string, language: string) => tag.toLowerCase().split(/[-_]/)[0] === language.toLowerCase().split('-')[0];

// The voice that reads this book, its speed and its volume: chosen beside the open book, kept for the profile. Only the browser knows which voices a device has.
export function initializeVoice(reader: HTMLElement): void {
    const list = reader.querySelector<HTMLElement>('[data-role=voices] .over-lines');
    const panel = reader.querySelector<HTMLElement>('[data-panel=speech]');
    if (!list || !panel || !reader.dataset.speechPreferences) return;
    const signal = readerLifetime();
    const synth = globalThis.speechSynthesis;
    const pattern = list.querySelector<HTMLLabelElement>('label')!;
    const failure = reader.querySelector<HTMLElement>('[data-role=save-error]');
    let models: InstalledModel[] = [];
    let timer = 0;
    const preferences = () => JSON.parse(reader.dataset.speechPreferences!) as SpeechPreferences;
    const language = () => {
        const reading = reader.dataset.readingLanguage;
        return reading && reading !== 'original' ? reading : reader.dataset.speechOriginalLanguage!;
    };

    function show(): void {
        const spoken = language(), choice = preferenceFor(preferences(), spoken);
        const chosen = choice?.providerTypeId === Neural ? `${Neural}|${choice.modelId}|${choice.voiceId}` : choice?.voiceId ? `${Device}||${choice.voiceId}` : '';
        const voices = [
            ...models.filter(model => same(model.language, spoken)).map(model => ({ value: `${Neural}|${model.id}|${model.voice}`, name: model.name })),
            ...(synth?.getVoices() ?? []).filter(voice => same(voice.lang, spoken)).sort((a, b) => a.name.localeCompare(b.name)).map(voice => ({ value: `${Device}||${voice.voiceURI}`, name: voice.name }))
        ];
        list!.replaceChildren(pattern, ...voices.map(voice => {
            const line = pattern.cloneNode(true) as HTMLLabelElement;
            line.querySelector('input')!.value = voice.value;
            line.querySelector('.over-name')!.textContent = voice.name;
            return line;
        }));
        list!.querySelectorAll('input').forEach(input => { input.checked = input.value === chosen; });
        if (!list!.querySelector('input:checked')) pattern.querySelector('input')!.checked = true;
    }

    async function save(): Promise<void> {
        const url = reader.dataset.speechUrl!, spoken = language(), before = preferences();
        const kept = preferenceFor(before, spoken);
        const picked = list!.querySelector<HTMLInputElement>('input:checked')?.value ?? '';
        // the chosen voice may be on another device: as long as no other one is picked here, it stays
        const [provider, model, voice] = picked ? picked.split('|') : [String(Device), '', ''];
        const amount = (name: string) => panel!.querySelector<HTMLInputElement>(`input[name=${name}]`)!.valueAsNumber;
        const send = (version: number) => fetch(url, {
            method: 'PUT', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', RequestVerificationToken: reader.dataset.antiforgery! },
            body: JSON.stringify({ rate: amount('Rate'), pitch: before.pitch, volume: amount('Volume') / 100, version, language: kept?.language ?? spoken, providerTypeId: Number(provider), modelId: model || null, voiceId: voice || null })
        });
        const read = async () => {
            const response = await fetch(url, { credentials: 'same-origin', headers: { Accept: 'application/json' } });
            if (!response.ok) throw new Error('The voice could not be read.');
            reader.dataset.speechPreferences = JSON.stringify(await response.json());
        };
        try {
            // another device saved in between: once more on its state
            if (!(await send(before.version)).ok) { await read(); if (!(await send(preferences().version)).ok) throw new Error('The voice was not saved.'); }
            await read();
            if (failure) failure.hidden = true;
        } catch { if (failure) failure.hidden = false; }
    }

    show();
    void installedModels().then(found => { models = found; show(); }).catch(() => undefined);
    synth?.addEventListener('voiceschanged', show, { signal });
    reader.querySelectorAll('[data-language-choice]').forEach(button => button.addEventListener('click', () => window.setTimeout(show, 1000)));
    reader.addEventListener('change', event => {
        const field = event.target as HTMLInputElement;
        if (!panel.contains(field) && !list.contains(field)) return;
        window.clearTimeout(timer);
        timer = window.setTimeout(() => void save(), 300);
    });
}

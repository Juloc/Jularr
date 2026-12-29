// The small card above the line that says where one lands, while one points at the line or drags it.
import { cardPlace } from './LineMath';

// the knob's width: the line's ends lie half of it inside the slider
const Knob = 18;

export function initializeLineCard(reader: HTMLElement, input: HTMLInputElement, describe: (share: number) => { title: string; page: string }): void {
    const card = input.parentElement!.querySelector<HTMLElement>('[data-role=line-card]');
    if (!card) return;
    const rtl = () => reader.dataset.direction === 'rtl';
    const show = (share: number): void => {
        const { title, page } = describe(share);
        card.querySelector('b')!.textContent = title;
        card.querySelector('span')!.textContent = page;
        card.hidden = !title && !page;
        if (!card.hidden) card.style.left = `${cardPlace(share, input.clientWidth, card.offsetWidth, rtl())}px`;
    };
    const hide = (): void => { card.hidden = true; };
    input.addEventListener('pointermove', event => {
        if (event.buttons) return;
        const box = input.getBoundingClientRect(), share = Math.min(1, Math.max(0, (event.clientX - box.left - Knob / 2) / Math.max(1, box.width - Knob)));
        show(rtl() ? 1 - share : share);
    });
    input.addEventListener('input', () => {
        const low = Number(input.min || 0), span = Number(input.max) - low;
        show(span > 0 ? (input.valueAsNumber - low) / span : 0);
    });
    for (const name of ['pointerleave', 'pointerup', 'pointercancel', 'change', 'blur']) input.addEventListener(name, hide);
}

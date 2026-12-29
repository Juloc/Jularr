export interface MediaChannel {
    postMessage(message: string): void;
    onmessage: ((event: { data: unknown }) => void) | null;
}
export interface MediaFocus {
    claim(id: string, pause: () => void): void;
    release(id: string): void;
    owner(): string | null;
}
export function createFocus(channel: MediaChannel | null, tab?: string): MediaFocus;
export const focus: MediaFocus;

// What the page around the player does for it: the old pages swap their content under a running player, the new ones are pages of their own.
export interface Frame {
    /** The page holds nothing but the player. */
    ownPage(): boolean;
    /** Another player's markup has just come into the page. */
    inserted(host: HTMLElement): void;
    visit(href: string): unknown;
    shownPath(): string;
    keepAddress(address: string, back: () => void, leave: () => void): void;
    pushAddress(address: string): void;
    releaseAddress(): void;
    /** The small player stays small: the next episode plays in it, with the countdown in it. */
    staysSmall?: boolean;
    /** Where making the player small leads, when that is not the title. */
    returnAddress?(fallback: string): string;
}

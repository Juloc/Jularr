import { run } from "./Player";

// The player on its new page (src/Jularr.Web/Pages/Player): the page is the player, its styles and its markup come from there.
run({
    ownPage: () => true,
    inserted: () => undefined,
    keepAddress: () => undefined,
    pushAddress: address => history.pushState(null, "", address),
    releaseAddress: () => undefined,
    shownPath: () => location.pathname,
    visit: href => location.assign(href)
});

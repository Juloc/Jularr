# The Android phone app

Native app for phones in `clients/android/app-mobile`, with the look of the Android TV app. The owner approved pictures of every page and
state on 2026-12-22. First version: connect and pair, several accounts, home, library, watchlist, search, details, person, player, settings.
Not in it: reading, music, games, admin pages, offline downloads. The old web shell stays in the repository but no page leads to it.

## Structure

- `core-app` (new library module, no Compose UI): everything the app knows without a screen. Session and accounts, texts, card marks and
  languages, requests, and the repositories and pure rules of each page. Unit tests live here. The TV app has the same rules in its own
  packages today; it can move onto `core-app` later, so names here do not say "phone".
- `app-mobile`, package `de.juloc.jularr.phone`: only screens, view models and Android glue, one package per page (`connect`, `account`,
  `home`, `details`, `person`, `library`, `search`, `watchlist`, `request`, `player`, `settings`) plus `ui` (theme, shared parts),
  `nav` (own small back stack per tab) and `session` (what is alive for the current account).
- One file does one thing; aim under 300 lines. A screen gets a state and callbacks; it never calls an API. A view model owns the state;
  a repository talks to `core-api`.
- The player is its own activity (`PlayerActivity`): picture in picture shrinks only the player, and the pages stay usable behind it.
- Only `/api/v1` with the device's bearer token. `/api/client/v1` no longer exists on the server.

## Rules

- Colours only from `ui/PhoneTheme.kt`, sizes from a page's `Dimens`. The player's picture area is always dark.
- Texts: keys `mobile.*` in `UiResources.cs` and `de.json`; the app loads them at start and keeps them. Its `strings.xml` (English) and
  `values-de/strings.xml` carry the same words, for the time before a server is known. A test compares both sides.
- Tap targets at least 48 dp. Edge to edge. Nothing moves when data arrives: known content first, placeholders of the same size.
- Connecting: a server found at home (or typed with a home address) is kept under its public address when the administrator set one and
  the same server answers there; else the local address stays. This happens once, before the sign-in, because accounts belong to an
  address. Plain http to a public name is never used.
- No new packages beyond what the TV app already uses (Coil for pictures).
- Every card with a cover (poster, wide card, search row): a tap on the cover plays at once, a tap on the text below or beside it opens
  the details, holding either opens the bottom sheet menu with a short haptic. For a title that is not in the library the caller opens
  the details on the cover too, so nothing is downloaded by accident. The shared parts are in `ui/Cards.kt`.

## Steps

1. Foundation: `core-app`, theme and shared parts, texts, connect, sign in, accounts, the four tabs.
2. Home with card menu and requests; details with every request state; person.
3. Player: portrait, landscape, gestures, picture in picture, panels, next episode.
4. Search, library, watchlist, settings.
5. Icon, shrinking, speed, walk through every state in the emulator, test APK.

## Remote for the TV

The phone starts titles on a TV of the same account and steers it: "Play on" beside the main button on details and in the player's top
bar, a bar above the tabs while a TV's player is on, and the remote page with playback, the pad and typing. A server without the
remote (404) shows none of it. Rules without a screen are in `core-app` `remote`, the screens in `app-mobile` `phone/remote`.

Decided while building:

- Only one TV's state is waited for: the one on the remote page, else the one the bar stands for.
- The last steered TV is kept in memory only, so after a restart the first playing TV is shown.
- A tap on the pad is sent when the finger lifts, or after 70 ms of holding still, so a swipe never also presses a zone.
- Only the arrows repeat while held; OK does not.
- The remote page lies over the tabs instead of being a page of one tab, so it opens the same from anywhere.
- From the player the video pauses at the tap and the player closes once the server took the request.
- A command that did not arrive takes back what the screen showed early.


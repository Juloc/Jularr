# The Android phone app

Native app for phones in `clients/android/app-mobile`, with the look of the Android TV app. The owner approved pictures of every page and
state on 2026-12-22. First version: connect and pair, several accounts, home, library, watchlist, search, details, person, player, settings.
The watchlist is called Favorites here, as on the web (same list, route `/watchlist`): tab "Favorites", button "Favorite" with an
outlined heart, filled once kept.
Not in it: reading, music, games, admin pages, offline downloads. The old web shell stays in the repository but no page leads to it.

## Structure

- `core-app` (new library module, no Compose UI): everything the app knows without a screen. Session and accounts, texts, card marks and
  languages, requests, and the repositories and pure rules of each page. Unit tests live here. The TV app has the same rules in its own
  packages today; it can move onto `core-app` later, so names here do not say "phone".
- `app-mobile`, package `de.juloc.jularr.phone`: only screens, view models and Android glue, one package per page (`connect`, `account`,
  `home`, `details`, `person`, `library`, `search`, `watchlist`, `request`, `player`, `settings`) plus `ui` (theme, shared parts),
  `filter` (page head, filter sheet and the line of filters of Search and Library),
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
- Covers say what can be missing: "Verfügbar" (green) and "6 / 12" (orange) in Search, Top 10, the other Discover rows, Favorites,
  similar titles and a person's titles; in the library and "Recently added" only "6 / 12"; none in "Continue watching" and "Requested".
  A request's mark (requested, searching, percent) wins over the tag. The language (flag, with CC for subtitles only) stands at the end
  of the title line, not on the cover.
- Every cover but those on Favorites has a heart (48 dp) that adds or removes the favourite; while the state is unknown (an older
  server) a tap only adds. A search result's cover is too small for both, so its heart and tag stand at the end of the row.
- Units and favourites come from the list where it brings them, else from `GET /api/v1/library/availability`, asked once per loaded
  page in the background (`CoverFacts`), again on pull to refresh and when a request moves on.

## Player gestures and settings

- A tap shows or hides the controls at once; they fade in 90 ms and out 160 ms, without sliding (less motion: no fade). A second tap on
  the same outer third within 300 ms is a jump and hides them again; further taps jump on. The middle third only ever toggles.
- Jumping back and forward have their own seconds (5, 10, 15, 30, 60; back 10, forward 30), used by the double tap, the round buttons
  and picture in picture.
- Holding the picture for 400 ms while it plays runs at 2x until the finger leaves; the former speed comes back and nothing is saved.
  Not while paused or locked.
- A swipe up or down on the left half sets the brightness, on the right half the volume. 45 % of the picture's height (in portrait
  at least 120 dp) go from nothing to full. The shown brightness follows the eye (window value = level^2.2). Pulling on past the
  bottom gives the brightness back to the phone ("Automatic"); the level stands large in the middle of the picture.
- In landscape Chapters, Sound, Subtitles, Speed and Quality stand together at the right end (scrolling, from the right, on a
  narrow phone); "Next episode" stands above the seek bar at the right.
- The gear at the top right opens the settings: quality, speed, sound, subtitles, the two jumps, the swipe for brightness and volume, and
  picture in picture on leaving.
- The side panel in landscape keeps clear of the cutout at its own edge only and is 82 % opaque over the running picture, with
  brighter quiet words (4.5:1 even over white); the controls under it are hidden. A row that opens another panel ends in a chevron.
  Sheets in portrait are opaque.
- Subtitles: the app reads the WebVTT itself and draws the cue of the player's position; Media3 shows no text track, and choosing,
  switching off or shifting never reopens the stream. The server is asked with `positionMs` and may answer with a part
  (`Jularr-Subtitle-Until`); the next part is asked for 60 s before its end, or at once after a jump outside it. A server without
  parts sends the whole track. A failed load is said once and tried again after 10 s, at most three times; the choice stays.
- A playback start answered with `playback_file_missing` says on the error page that the file is no longer on the server.
- Settings > Playback keeps a default quality for Wi-Fi and one for mobile (metered) data on the phone. Until one is chosen the server
  decides. A choice in the player holds for that file only.

## Search and Library filters

- The head names the page, under it the medium (Everything, Films, Series, Anime); a tap opens the four as tiles.
- One filter button (in the Library at the right of the head, in Search at the end of the field) opens one sheet: genres (tap once
  with, twice without), years (this year, last year, decades back to the 1990s, older, and a slider from 1950 to next year), rating,
  watched (Library only) and order. A change works at once behind the sheet, the slider when the finger lets go. Only a sideways
  drag moves the slider, so scrolling the sheet over it changes nothing.
- The button carries the number of filters that are on, an order other than the first one counting as one. Under the head stands a
  line of them; each removes itself, "Clear all" all of them, and an empty list offers the same.
- While a text is typed in Search only years and rating are offered: a text search knows no genres and has no order.
- The Library names genres in the server's words (TMDB's in the metadata language, TheTVDB's in English). Words the app knows
  (`core-app`, `GenreWords.kt`) get the genre's translated name and icon, and two words for one genre are one entry.
- Sorting by rating needs a server with `librarySortTypeId` 5.

## Home and card menu

- The band of the filter pills (status bar, pills, 16 dp) opens no title; swiping the hero there works. Holding the hero picture opens
  the card menu.
- The card menu of a title that is not in the library and not asked for offers "Load" to who may request, with the rules of the details
  page. Where the language is not clear (several offered, none the viewer's audio language) the details page opens instead.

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


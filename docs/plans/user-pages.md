# User pages: what confuses a user, and the plan for stage 2

Looked at on 2026-12-19 on `origin/dev` (`dd5c0bd44`) with `scripts/dev-instance.sh` (owner account, fake catalog), at 375 px and wide, light and dark.
Only what a user sees; admin pages are out of scope. The comparison with other apps is in [user-pages-compare.md](user-pages-compare.md),
the mockups are outside the repository (handover `look/jularr-user-mockups/`). The pages are rebuilt on base in stage 2 (`docs/BASE-MIGRATION.md`),
so this list is input for that rebuild, not a list of fixes for the old Razor pages.

## 1. What is confusing or broken

### Media types: how you switch, what belongs where
- Two switches on top of each other: the "mode" capsule in the top bar (Watch, Anime and manga, Read, Listen, Play; icons only, the active one with a label)
  and the type tabs on the page (All, Movies, Series / Anime, Light novels, Manga / Books). On a phone the capsule is a row of unlabeled icons.
- Manga and light novels sit under "Anime and manga", not under "Read"; "Read" holds only books. A user looking for a manga under "Read" finds nothing.
- The mode is kept in a cookie, not in the address: `/` shows whatever mode was used last, and a shared link opens a different page.
- The mode also filters Library, Favorites, Requests and Calendar without saying so: in "Anime and manga" the Library's "All" shows only anime,
  and Favorites says "All favorites, 9 titles" above a list of 2.
- Those pages have their own type switch (All, play icon, book icon) with icons only; the phone shows no names.
- Anime cards call the kind "TV" (the AniList format) in rows like "Top 10 Anime", but "Anime" in "Recently added".

### Rows: trending, top, new
- Anime has "Top 10 Anime" and "Top 100 Anime" on the same page, mostly the same titles.
- The "All" page of "Anime and manga" stacks rows of three types one after another (Trending this season · Anime, Top 10 Anime, Trending · Manga,
  Trending · Light novels, Top 100 Anime, Top 100 Manga ...): long, and the type is only in the row title.
- Feed tabs differ per type and in order: "All" has Trending, Trending this season, Upcoming next season, All time popular, Popular manhwa, Top 100;
  "Anime" has Trending this season, Trending, Next season, Popular, Top 100. Books have "Most read", "Classics"; games "Retro".
- The rank numbers of a top list are large outlines that run under the next poster.
- Without an outside catalog (games in the dev instance) the page says only "Discovery is unavailable right now; your library still works."
  and shows nothing else, not even the games the library has.

### Filters
- Three places: the dropdowns under the tabs (Genres, Year, Season, Format, Status), genre chips under the banner, and the "More" sheet.
  The sheet repeats the feed tabs as "Result list" and holds Availability, Country, Source, Year, Episodes, Duration, Adult, German dub.
- Switching a feed tab drops the filters: on `?type=anime&genre=Fantasy&dub=true` every tab and genre link goes back to `?type=anime`.
  Switching the type drops them too. Nothing is kept per user or across visits (only the mode).
- The filter keys differ: "All" uses `feed=`, a type uses `view=`; one genre chip links to `?type=movies&genre=Horror`, another to `?genre=Action`.
- The sheet scrolls sideways at 1024 px (a horizontal scrollbar; the "To" field of the year range is cut off).
- With a filter on, no feed tab is marked as chosen ("For you" loses its mark).
- On a phone the type tabs ("Light novels", "Manga") and the feed tabs are cut off at the edge with no hint that they scroll.

### "In my language"
- Only anime has a language filter ("German dub", from MyDubList), and it is at the bottom of the "More" sheet.
  Films and series have none, although the files' audio and subtitle tracks are known; books, manga and light novels have none either.
- The details tag "German dub" means "a German dub exists somewhere", not "our file is German". On the checked anime the tag says "German dub"
  while the files have English and Japanese audio with German subtitles. A user reads it as "I can watch it in German".
- The card's "DE" mark has the same meaning and looks the same on titles we have and titles we don't.
- Details show the original language in its own script ("日本語") and the audio list mixes "English" and "日本語".

### Availability: have it / can request / requested / not available
- On a card "have it" is a small green dot in the corner with no word; "can request" is a big "+" in the middle of the poster; "requested" and
  "downloading" were not seen on any card. A user must learn what the dot means.
- The details head shows "Available" and a "Request" button at the same time (the title is there; the request is for the rest), without saying what is missing.
- Requests: the empty state is "No requests on this page." with no way to Discover; the tabs (Awaiting, Active, Available, Problems, History) are cut off on a phone.

### Duplicates
- A film and a series with the same title both show in search and "Recently added" with the same poster style; only the small kind word tells them apart.
- Feed tabs and the "Result list" in the sheet are the same thing twice; genre chips and the genre dropdown too.

### Empty states and wording
- Technical texts reach the user: "No answer from this source in time.", "Discovery is unavailable right now", "No highlights yet" as a section title.
- Calendar: an empty month shows "0 releases / No releases on this day." and no hint to the next release.
- Search searches the current mode only ("Search films, series"); "Search in every mode" is a hidden option.
- The dev instance starts in English; the wording of the German texts was not checked here.

### Small bugs found on the way
- `scripts/dev-instance.sh` failed on `origin/dev`: the seed inserted AniList's two trending lists although the started instance had already made them
  (`ExternalWorkFeeds_Key_key`). Fixed on `dev` since (the seed replaces them).
- The instance's sign-in works only on `localhost`, not on `127.0.0.1` (the cookie is refused there); the printed address uses `127.0.0.1`.

## 2. What other apps do (short; sources in user-pages-compare.md)
- Filters live in the address (Seerr, Komga), the filter button shows how many are on, one "Reset". Kept per user, not per device (Jellyfin's weak spot).
- One fixed status corner on every card, the same icons everywhere (Seerr: available, partly, pending, processing).
- On the details page the status is the action: "Available" plays, "Requested" shows progress (Seerr).
- Rows per media type; only personal rows (continue, recently added, my requests) mix types (Seerr, Netflix).
- Language as levels, never one "Dubbed" switch: dub and subtitles apart (Netflix, Steam), "German edition" for books (Open Library, Hardcover).
  Crunchyroll's mixed "Dubbed" filter is the example to avoid.
- A language preference per user that shows as a removable chip, never a silent filter (Steam's complaint).
- Anime browses by season first (AniList).

## 3. Mockups shown to the owner
The first mockups (own CSS and placeholder pictures) were rejected. The base is GPT's Jularr draft of 19 December (start and works page,
in the handover's `gpt/an-claude/`); the changes were built on top of it as add-on scripts (`zusatz.js`, `ansicht.js`, `filter.js`,
`start.js`, `detail.js`) and checked at 375 px and wide, light and dark (handover `look/jularr-user-mockups/gpt-start.html`; serve the
folder over http, local scripts do not run from a file). The app's browser pane reports no hover, so the mockup's hover rules use a
minimum width instead of `(hover: hover)`.

## 4. Decisions (docs/DECISIONS.md, 19 and 20 December 2026)
- One menu item per medium: Alles, Filme, Serien, Anime, Manga, Light Novels, Bücher, Musik, Spiele. "Alles" offers only filters that fit every medium.
  The medium replaces today's mode bar and type tabs; the other user pages no longer filter by it silently.
- One row of lists per page: Für dich, Im Trend, Top 100, Neu, plus the medium's own (Anime: Diese Saison, Nächste Saison, Allzeit beliebt;
  Manga: Manhwa; Filme, Serien, Spiele: Demnächst; Bücher: Klassiker). "Für dich" is the hero and rows; the Top 10 row opens as Top 100.
  Each kind of list exists once: the started titles are one row ("Weitermachen" in Alles, else the medium's verb), no floating resume bar.
- Wide there is no top bar: the search is at the front of the list row, the profile under "Einstellungen". The hero loses the counter,
  gets a small pause in front and a dot that fills until the picture changes. Icons a little smaller.
- Filter: one dialog, the groups on the left (a row on a phone), all groups below each other on the right; nothing moves when a tag is
  chosen. Each group has quick picks first and the exact control below: Zeitraum = "Erschienen | Bei uns seit", picks (Dieses Jahr,
  Letzte 5 Jahre, 2020er ...) and a two-handle range with Von/Bis fields; Bewertung and Länge the same; Genres: tap = with, tap again =
  without, "Mindestens eins | Alle gewählten"; Sprache = multi-select dropdowns for Ton, Untertitel and Ausgabe with the person's own
  languages (up to two) first. One text size and weight in the whole dialog; no hint texts. The live count is on the apply button.
- Sortieren is a split button in the row: the field name (Empfohlen, Beliebt, Bewertung, Erscheinung, Bei uns seit, Titel, Länge) opens a
  short menu, the arrow beside it alone shows and flips the direction.
- Ansicht: Kacheln or Liste, and a stepless size slider (each step changes the size; cards have a fixed width). The list is always one
  column: cover, title, line, description, tags, the main action. Sliders follow the meter rule: set-in track, accent fill, white raised knob.
- The card has two parts: the cover as its own raised plate like today's Jularr (green dot = we have it, a large accent plus in the middle
  = request, on started titles the episode line and progress), tapping it plays (or requests); below it its own pill with the title on
  one line and Typ · Jahr · DE (DE only when ours is German), tapping it opens the details. Wide hover lifts the cover and zooms the
  picture; the heart and "…" appear on hover (always on a phone).
- The details page is a page, not a dialog: a hero banner (the picture as background, a dark gradient, white text) with a small glass
  "Zurück" inside it; tags in one row (Typ, Jahr, Genre, Umfang, AniList rating, the state such as "Bei uns komplett"); the whole
  synopsis; how much is watched ("24 von 48 Folgen gesehen") and where it goes on ("Weiter bei S3 F1 … noch 10 Min."); every action as a
  spelled-out button (Weiterschauen · S3 F1, Von vorne, Trailer, Merken, Alles gesehen, Anfragen, Anfrage zurückziehen), no "…".
  One tab row: Übersicht, Folgen, Details, Ähnliches. Folgen opens on the season and episode where the person was, with an AniList box:
  the progress there, whether it syncs on its own, "Jetzt abgleichen", taking over either side when they differ, and setting it by hand.
  On a phone the cover is left out and the banner is compact.

Still open: Library, Favorites, Requests, Calendar and Search on the same row and menu (not yet shown).

### Proposal for "Meins" (20 December 2026; built as a preview, not yet seen by the owner)
- The side list has a group "Meins" under the media: Bibliothek, Kalender, Favoriten, Meine Anfragen; the foot keeps Einstellungen.
  Wide there is no top bar (base `look-pages`); the group heading is base's `Place.NavGroup`.
- Every one of these pages uses the same list row as Discover (search, lists, filter, sort with its arrow, view) and the same cards.
- Nine media do not fit the list row next to the search, so on Bibliothek and Favoriten the lists are states and the medium is a filter
  group (multi-select with counts): Bibliothek = Alles, Angefangen, Neu, Fertig (sort: Zuletzt gesehen, Hinzugefügt, Titel, Erscheinung;
  "Weitermachen" as the first row); Favoriten = Alles, Da, Anfragbar.
- Meine Anfragen: lists Offen, Da, Alle; one row per request with the cover, "Typ · Jahr · angefragt vor 3 Tagen", the state as a tag
  (Wartet, Lädt · 40 %, Da) and the download as a thin meter; the empty state leads to Entdecken.
- Kalender: lists Meine Titel, Alles; the week as a strip with a dot per release, then base's day list (Heute, Morgen, dates) with the
  cover, "Anime · S1 · F2 · 18:30 · DE" and a tag Kommt (automatic), Angefragt or Anfragbar. An empty time says when the next one comes.
- Suche: the search at the front of the row; in "Alles" the hits are grouped by medium ("Anime · 4"), each row leads to that medium
  with the same search. No separate search page.

## 5. Plan for stage 2 (browsing area of docs/BASE-MIGRATION.md)
1. Base parts first (C-14): a medium side list; the list row with search, filter, the sort split button and the view menu; the filter
   dialog (group list, quick picks, two-handle range with fields, multi-select dropdown, with/without chips) and the tag line; a 3D range
   slider (base has none yet: `elements.css` only sets the accent colour); the hero controls (pause, filling dot); MediaCard as cover plate
   plus info pill; a list row (cover, title, description, tags, action); the detail hero banner with tags, progress and buttons.
2. Jularr data: one filter model per medium with the generic groups shared; the language groups read MyDubList (anime) and the files'
   audio and subtitle tracks (ours), editions for books; filters and sort in the address, the view and size per person.
3. Pages: Discover per medium, then Details (with the AniList box), then Library, Favorites, Requests, Calendar, Search on the same row and menu.
4. Each page checked at 375 and 1440 px, light and dark, against the mockup, before the old page is removed.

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
  (`ExternalWorkFeeds_Key_key`). Fixed in this branch (the seed replaces them).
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
A: a calm start per type with fixed rows and the filter in a sheet. B: one list with an always visible filter bar and "Have it / Can request / All" first.
C: a details head with one main button per state and a language box, and the same states as one corner on the card.

## 4. Decisions and plan for stage 2
(filled in after the owner's choice)

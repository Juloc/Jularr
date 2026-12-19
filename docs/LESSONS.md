# Lessons

Three lines each: what happened, why, what prevents it now.

- **The walkthrough walked a maintenance page.** A local `pg_dump` 17 could not back up the test server 18, the update stopped before its migrations, and every page answered 503 while the walkthrough reported load times. Now the walkthrough stops when the instance serves the maintenance page, and the test instance uses the test server's own PostgreSQL tools.
- **An hour went to starting `scripts/dev-instance.sh` in a fresh worktree.** The worktree had no `node_modules` (the frontend build failed on a missing licence file), the seed broke on AniList's trending lists the started instance had already made, and in the browser pane the sign-in only held on `localhost`, not on the printed `127.0.0.1`. Now: `npm ci` in `src/Jularr.Frontend` first, the seed replaces those lists, and the instance is opened as `http://localhost:<port>`.

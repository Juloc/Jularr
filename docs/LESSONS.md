# Lessons

Three lines each: what happened, why, what prevents it now.

- **The walkthrough walked a maintenance page.** A local `pg_dump` 17 could not back up the test server 18, the update stopped before its migrations, and every page answered 503 while the walkthrough reported load times. Now the walkthrough stops when the instance serves the maintenance page, and the test instance uses the test server's own PostgreSQL tools.

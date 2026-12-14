# Decisions

One line per decision, with its reason. Newest last.

- 2026-12-11: Chats work on `dev` and merge into it themselves; `main` only with the owner's yes. *Why:* the family's way (agent rules C-04), so routine work does not wait for a yes per PR.
- 2026-12-11: `dev` restarted from `main` with a `-s ours` merge; the six unmerged October commits on `dev` stay in history only. *Why:* they were 1393 commits behind, and a force push is not allowed.
- 2026-12-11: Jularr moves onto the family framework `base` (plan in `docs/BASE-MIGRATION.md`). *Why:* the owner's choice; base brings the JulOS sign-in and desk window instead of Jularr adding its own.
- 2026-12-11: The `arr` stack (Sonarr, Radarr, SABnzbd) stays untouched. *Why:* the owner's choice.
- 2026-12-11: During the move onto base every step is checked on its own, backend and frontend, technically and by use, before the next starts (`docs/BASE-MIGRATION.md`). *Why:* the owner's rule; a big move only stays safe in small checked steps.
- 2026-12-12: Every small step of the move onto base is planned with the owner (technique, structure, look) and built only after his yes; he accepts it on the running app. *Why:* the owner's rule; the move is his product, and nothing is pushed on him.
- 2026-12-13: The authorship check skips commits already on `origin/main` or `origin/dev`, except on a push to `main`. *Why:* public history cannot change without a force push, and checking it again blocked every push to `dev`; new commits are still checked strictly.
- 2026-12-13: The maintenance page learns why an update stopped from the `Code` of `DatabaseUpgradeException` (a short safe word), never from the message. *Why:* the message can hold paths or SQL; the code picks a fitting text and to-do (a refusal is not a rolled-back migration).
- 2026-12-14: Changing the own password has its own permission `account.self.password`, given to every signed-in account but not to paired devices, instead of `profile.self.update`. *Why:* a person on a shared profile has no right to edit that profile but still owns the password; a device token must not change it.
- 2026-12-14: The authorship check lets exactly the six October commits of the old `dev` line into `main` (named in `scripts/verify-authorship.sh`, used by the pre-push hook and `authorship.yml`); every other commit is still checked. *Why:* they are public and cannot be rewritten, the same old address is already in older `main` history, and without them no release can leave `dev` (the owner's choice).
- 2026-12-14: Profiles go with stage 1: each account keeps exactly one hidden profile, extra profiles are dropped with their data, and sign-up keeps the owner's approval. *Why:* the owner needs accounts only (a TV may later hold several accounts); one hidden profile keeps every table that hangs on a profile working without a large rewrite.

# Jularr on base, stage 1: sign-in and desk through base (plan, 2026-12-13)

Read-only plan against Jularr origin/dev, the draft host on `origin/base/0.3-web-host`, and base tag v2.0.0 (newest tag seen: v2.0.1-dev.3).
Nothing was built or run. **[U]** marks a claim not verified in code. Every step is shown to the owner before it is built (BASE-MIGRATION.md).

## Facts the plan stands on (verified)

- Jularr: `Accounts.Id` is `bigint`; roles `owner`, `user`, `media_manager` (`database/Account.sql:64-100`). Passwords in `AccountPasswords` (PBKDF2, 600k). Browser sessions AND paired devices are rows of one table `AccountSessions`; a row also carries the active profile, the device id and the playback quality (`Account.sql:170-200`). Five foreign keys point at `AccountSessions` (migrations 0004, 0070). `AccountTotpFactors`/`AccountPasskeys` have no writer.
- Jularr has Plex sign-in on the login page and in `/api/v1/auth/plex` (`Service/Public/Authentication/V1/PlexAuthenticationServices.cs`, `Logic/Authentication/PlexAuthenticationLogic.cs`, table `AccountExternalLogins`). No client under `clients/` calls `auth/login`, `auth/plex` or `auth/register` (grep): the native apps only pair.
- base users: `users.id uuid`, `name`, `password_hash`, `totp_secret`, `roles text[]` (`Base.Accounts/Migrations/001_accounts.sql`). `PasswordHasher` is Argon2id only: `HashAsync`, `VerifyAsync -> (Ok, NeedsRehash)`; no PBKDF2 path in v2.0.0.
- base rule AUTH-06: a local sign-in **needs** a second factor; "a person without a confirmed authenticator is refused at the first step". Jularr people have a password only today.
- base hub sign-in (`docs/SIGN-IN-WITH-HUB.md`, `Logic/HubAccounts.cs`): a hub person is found by `sub` only, never joined to a local account by name; "joining a hub person to a local account" is listed as not done. `HubAccounts` does not call `IRegistrationHook`.
- base: `BaseAppOptions.Embeddable`, `.Registration` (`RegistrationOptions`, modes invite/members/approval/open), `.Roles`, `.Doors` (`ApiDoor`), `.Migrations` (`Base.Web/AppInfo.cs`); `IRegistrationHook.JoinedAsync` runs inside the transaction (`Logic/IRegistrationHook.cs`); `SessionStore.ResolveAsync(token, rotate)`, `ListAsync`, `DeleteByIdAsync`, `DeleteAllOfAsync` (`Logic/SessionStore.cs`); `Migrator.RunAsync` (`Base.Data/Migrator.cs`), no backup.
- Stage 0 draft host (`src/Jularr.Web/JularrWebHost.cs`): `AddBase/UseBase/MapBase/StartBaseAsync`, role `admin` only, schema `base` made by the host's own `EnsureSchemaAsync` and a Search Path. That own schema code is what the asked base part "own schema" replaces.
- base `docs/PLAN-PARTS.md` (origin/dev) puts "the Jularr parts (own schema, props inside base/, backup before migrations, importing old password hashes, device pairing)" in wave C (dev.5 and on). None is in a tag yet.

## Asked base parts (short names used below)

P1 own schema · P2 build settings in an existing repo · P3 backup before migrations · P4 one-time PBKDF2 import with id mapping · P5 device pairing + bearer tokens on an API door.

## New gaps this plan found (to ask of the base chief before the step that needs them; none may be bridged in Jularr)

- G1 **Imported people and AUTH-06**: what an imported person with a password and no authenticator meets at the first sign-in (belongs to P4; see owner question 1). Decided (the owner, 2026-12-14): no setup link; the account moves over during the sign-in itself (the old password is checked once and replaced by a base password). The step he has not seen: base asks every local sign-in for a second factor (AUTH-06), so such a person sets up an authenticator or passkey in the same sign-in, unless they sign in through JulOS.
- G2 **Linking a hub person to an imported account** (base: not done). Without it the owner signing in through JulOS becomes a second, empty person (owner question 2).
- G3 **A person-changed hook**: blocked, role changed, password changed, hub person created. `IRegistrationHook` covers invitation/registration only; `IPersonDeleting` exists since 2.0.1-dev.2; the rest [U]. Needed so Jularr's own rows and the paired devices follow.
- G4 **Session check from the old host**: `SessionStore.ResolveAsync` is public, but whether base supports a second process of the same app reading its session (cookie name, rotation by one side only) is [U].
- G5 **Paths base does not serve go to the old host**: whether base offers a pass-through, or the stack's proxy routes by path, is [U] (owner/ops choice, not a user-concept question).
- G6 **Plex sign-in**: base has no outside sign-in provider for the app's own form (`OutsideStore` connects accounts, it does not sign in) (owner question 3).

## Steps

### 1.1 The host's definition: roles, registration, desk flag (nothing deployed)
- Changes: `Jularr.Web` names Jularr's roles and switches on the parts stage 1 uses. No data, no old code touched.
- Files: `src/Jularr.Web/JularrWebHost.cs` (Options: `Roles` = admin, member, media manager; `Registration`; `Embeddable = true`; `Places`), `src/Jularr.Web/Texts/{en,de}.txt`, `tests/Jularr.Web.Tests/`, `docs/DECISIONS.md` (role mapping owner->admin, user->member, media_manager->own role).
- base parts: `BaseAppOptions`, `AppRole`, `RegistrationOptions` (`Base.Web/AppInfo.cs`, `Base.Accounts/Data/RegistrationRecords.cs`). Waits for: P1, P2 (stage 0 must be merged without its own schema code).
- Data: none.
- Tests: host starts; `/api/about` names the roles and `embed`; the start refuses an unknown registration role (base's own check).
- Person checks: local start beside the old host; base's sign-in, setup and settings pages open at 375 and 1440, light and dark.
- Way back: revert the commit; nothing is deployed.

### 1.2 Accounts move once into base's users (import, on a copy first)
- Changes: every `Accounts` row gets a base user; the PBKDF2 hash is handed to base's import; a mapping keeps `Accounts.Id` <-> `users.id`. `Accounts` stays Jularr's own person record (display name, mail, profiles, `MayConfirmSources`, `TranscodingPriority`).
- Files: new `database/migrations/NNNN_base_user_mapping.sql` (table `AccountBaseUsers`: `AccountId bigint` PK and FK to `Accounts`, `BaseUserId uuid` unique; no foreign key across schemas), `database/Account.sql`, new `src/Jularr.Backend/Logic/Account/BaseAccountImport.cs` (calls base's import only; no hashing in Jularr, C-13), `tests/Jularr.Backend.Tests/BaseAccountImportTests.cs`, `docs/DECISIONS.md`.
- base parts: P4 (the import call and how it stores a foreign hash), P3 (backup before it runs), P1; `UserStore`, `PasswordHasher.VerifyAsync(...).NeedsRehash` for the swap to Argon2id at the next sign-in. Waits for: **P4, P3, P1, G1**.
- Data: read `Accounts`, `AccountPasswords`, `AccountRoleTypes`; write base `users` and `AccountBaseUsers`. Disabled accounts become blocked people. Accounts without a password (Plex-only) are imported per owner question 3. Idempotent: an account already mapped is skipped. Nothing old is deleted or changed. Rollback: delete the mapped base users and the mapping rows (one script), or restore P3's backup; the old sign-in still works because `AccountPasswords` is untouched.
- Tests (protect): each account maps to exactly one user; a second run changes nothing; old password signs in once and the stored hash is Argon2id afterwards; wrong password fails; blocked stays blocked; role mapping. Pure logic: role mapping, name normalisation (`PasswordPolicy.NormalizeUserName` vs Jularr's `^[A-Za-z0-9._-]{3,32}$`; clashes after lower-casing [U]). Row counts before/after on a copy of a real-sized database (step rule 2).
- Person checks: on the copy, each family member's name is in base's people list with the right role.
- Way back: as under Data; no deploy in this step.

### 1.3 The old host accepts base's session; profile, device id and quality keep their place
- Changes: a browser signed in at `Jularr.Web` is signed in at the old host. The old host stops making browser sessions; device rows are untouched.
- Files: `src/Jularr.Backend/Service/Core/SessionAuthentication.cs`, `ServiceGate.cs`, `ServiceApi.cs` (scheme wiring), `src/Jularr.Frontend/Program.cs` (cookie scheme -> base session), `src/Jularr.Backend/Logic/Session/SessionLogic.cs`, new migration `NNNN_account_sessions_base.sql` (`AccountSessions.BaseSessionId uuid` unique, nullable; `TokenHash` nullable with a check "exactly one of the two"), `tests/Jularr.Backend.Tests/{FrontendAuthenticationTests,SessionLockTests,AuthenticationTests}.cs`.
- Design: the `AccountSessions` row stays the app's session state (active profile, `DeviceId`, `PlaybackQuality`; the five foreign keys keep working). For a browser it is made at the first request with a valid base session and is valid only while base says so; for a device it works as today (`DeviceBearerHandler.cs` unchanged).
- base parts: `SessionStore.ResolveAsync` (`Base.Accounts/Logic/SessionStore.cs`), `SessionAccess`. Waits for: **G4**, G3 (block / role change / password change must end device tokens through `CredentialRevision`), 1.2.
- Data: one additive migration; rollback = drop the column and the check (old rows untouched).
- Tests (protect): no base session -> 401/redirect; a base session of a blocked or deleted person -> refused; ended in base -> refused at once in the old host; a device token still works and never opens a base page; the account's one profile is set on the session without a choice; changing the password in base ends the devices (finding 1 of the auth review, fixed by this step).
- Person checks: local, both processes: sign in at base, open an old page, play (no profile choice); sign out everywhere, the old page asks for sign-in.
- Way back: revert; the old cookie scheme returns.

### 1.4 The front door: base serves sign-in and the account settings, the old sign-in pages go
- Changes: `/sign-in`, sign-out, password, authenticator, passkeys, sessions come from base; the old pages `Account/{Login,Logout,Register,ResetPassword,Sessions}` and the password part of `User/Settings` are removed, their addresses lead to base's. `Account/DeviceLink` stays in the old host; `Account/{Profiles,ProfilePin,ProfileNew}` and the profile choice after sign-in go (owner question 6). The admin's accounts page keeps Jularr's own fields and hands people management (invite, block, role) to base's people pages.
- Files: `src/Jularr.Frontend/Pages/Account/...` (removed ones), `Pages/User/Settings/Settings.cshtml(.cs)`, `Pages/Admin/Accounts/Accounts.cshtml(.cs)`, `src/Jularr.Backend/Service/Public/Authentication/V1/{AuthenticationServices,PasswordResetServices}.cs` (login, register, reset removed; `GET /api/v1/auth` stays if the apps read it [U]), `Service/User/Account/V1/AccountPasswordServices.cs`, `Dockerfile`, `compose.yaml` (second process), `README.md` (install), `docs/DECISIONS.md`, `tests/Jularr.E2E.Tests`.
- base parts: base's sign-in, settings and people pages (`Base.Web/Door/*`, `BasePageSet`), AUTH-02 cookie. Waits for: **G5**, P2, 1.3.
- Data: none. Old `AccountPasswords` stays until 1.8.
- Tests: every removed address redirects; no old page offers a password form; walkthrough 375/820/1440, light and dark, no console errors.
- Person checks: sign in with the old password, set up what question 1 decides, change the password, see and end sessions; the TV app's own sessions screen still lists and ends sessions (it reads `/api/v1`; browser sessions must appear there through `SessionStore.ListAsync` / `DeleteByIdAsync`).
- Way back: the image before (old host alone); passwords changed after the switch are not known to the old tables, named in the deploy note.

### 1.5 New people and the first owner come in through base (#1202)
- Changes: sign-up with the owner's approval becomes base's registration mode "approval"; invitations are base's; a fresh installation makes its owner through base's setup, then Jularr's setup wizard goes on with the instance toggles.
- Files: new `src/Jularr.Web/JoinHook.cs` (`IRegistrationHook`: writes `Accounts` + `AccountBaseUsers` in the same transaction), `src/Jularr.Frontend/Pages/Setup/*` (owner-account step removed), `Logic/Account/AccountLogic.cs` (create/enable/role paths that base now owns removed), `tests/Jularr.Web.Tests/JoinHookTests.cs`, `tests/Jularr.Backend.Tests/AdminAccountTests.cs`.
- base parts: `IRegistrationHook`, `RegistrationOptions`, `PeopleService`, setup code (AUTH-09), emergency access (AUTH-16). Waits for: G3 (hub people do not pass the hook), 1.4.
- Data: none moved. Rollback: revert.
- Tests (protect): a person and their Jularr row commit or roll back together; a waiting person cannot open anything; the last admin rule (AUTH-12) holds. Pure logic: the default role of a new person.
- Person checks: fresh database: setup makes the owner, the wizard finishes; register as a second person, approve as owner, sign in.
- Way back: the image before.

### 1.6 Sign in with JulOS, and Jularr in a desk window
- Changes: the hub connection is entered in base's settings; the button appears; the hub's role decides; the app is shown inside the desk.
- Files: `src/Jularr.Web/JularrWebHost.cs` (already `Embeddable`), the old host's frame headers for the paths it still serves (`src/Jularr.Frontend/Program.cs` or its security headers file [U]), `docs/` install page (what to enter in the hub), tests.
- base parts: `HubAccounts`, `HubSignInOffer`, `Embeddable` and `frame-ancestors` (`docs/SIGN-IN-WITH-HUB.md`, CONTRACT.md §1). Waits for: **G2** (per owner question 2), G3, 1.4. The old host's pages must name the same frame ancestor as base does; how the old host learns the hub's origin from base is [U] (a base question, not Jularr SQL).
- Data: linking writes the hub `sub` on the existing base user (base's part); no Jularr table changes.
- Tests (protect): a hub person with an unknown role gets nothing; back-channel logout ends the session in the old host too; old pages are framed by the hub only, by nobody else.
- Person checks (the stage's "done"): the owner signs in through JulOS and sees his own library and history; Jularr opens in a desk window at 375 and 1440; sign out at JulOS signs out Jularr; the TV app still plays.
- Way back: switch the hub connection off in settings (the own form keeps working); `Embeddable` off.

### 1.7 Plex sign-in (#911, #1200) as the owner decides
- Changes: either removed (the Plex *library* connection stays) or moved once base has the part (G6). Until then the old Plex sign-in cannot live beside base's session without a bridge, so it is off from 1.4 on: this must be said to the owner before 1.4.
- Files: `Logic/Authentication/PlexAuthenticationLogic.cs`, `Service/Public/Authentication/V1/PlexAuthenticationServices.cs`, `Pages/Account/Login/*`, tables `AccountExternalLogins`, `AccountExternalAuthFlows`; issues #911 and #1200 closed or re-scoped with the reason.
- Waits for: owner question 3; G6 if kept. Tests and checks follow the choice.
- Way back: the image before.

### 1.8 The old sign-in code and tables go
- Changes: after an agreed time on the live app without a way back being used.
- Files: `Logic/Account/AccountLogic.cs` (password, reset link, `AuthenticatePasswordAsync`), `AccountPasswordPolicy.cs`, the browser half of `SessionLogic.cs`, migration dropping `AccountPasswords`, `AccountPasskeys`, `AccountTotpFactors`, `AccountRecoveryCodes`, `AccountAuthChallenges` (+ purpose types) and, per 1.7, the external-login tables; `database/Account.sql`; `tests/Jularr.Backend.Tests/AccountSchemaTests.cs`; `docs/BASE-MIGRATION.md` (line 17 corrected: TOTP/passkey tables were unused).
- Kept: `DevicePairings`, `DevicePairingAttempts`, device rows of `AccountSessions`, `Service/Public/Device`, `DeviceBearerHandler.cs` (they move in stage 3 on P5).
- Waits for: P3 (backup before the drop). Data: destructive; the way back is P3's backup with a tested restore, so this step needs the owner's explicit yes.
- Tests: schema test; grep test that no PBKDF2 or own cookie code is left; `DeviceTests.cs` green.

### 1.9 Deploy and acceptance (after each of 1.4, 1.6, 1.8)
- Dev release, backup, restore tried once on a copy, deploy, the image before named in the note, the owner accepts on the running app. Checks of BASE-MIGRATION.md "How every step is checked" 2 to 7.

## What P5 blocks
Nothing in stage 1: `/api/v1`, pairing and device tokens stay in the old host by the stage's own definition. P5 blocks stage 3. It touches stage 1 only through G3 (base events must end device tokens).

## Open questions for the owner (user concept)

1. **Second factor.** Decided (the owner, 2026-12-15): password only, no second factor; JulOS sign-in offered where a hub is connected, its button hidden otherwise (base needs a password-only mode, AUTH-06). base asks every local sign-in for a second factor; today Jularr asks for the password only. Options: (a, recommended) the family signs in through JulOS, the own form with authenticator stays for the owner as the fallback; (b) everybody sets up an authenticator or a passkey at the first sign-in after the move; (c) ask base for password-only people in this app (a rule change of base, AUTH-06).
2. **JulOS and the existing accounts.** Decided (the owner, 2026-12-14): (a), he links each existing account to its JulOS person once by hand. Options: (a, recommended) the owner links each existing account to its JulOS person once, in the people list (needs G2 from base), so history and profiles stay; (b) JulOS people start as new, empty accounts; (c) no JulOS sign-in for existing people.
3. **Plex sign-in.** Decided (the owner, 2026-12-14, refined 2026-12-15): off for now, back later as an outside sign-in in base (G6); JulOS replaces it, Plex stays as a library source. Options: (a, recommended) drop it, JulOS replaces it, Plex stays as a library source (#911 and #1200 are closed as replaced); (b) keep it, base builds an outside sign-in first and stage 1 waits for it; (c) keep it for now by leaving sign-in in the old host (stage 1 then cannot start).
4. **Sign-up.** Decided (the owner, 2026-12-14): (a). Today a stranger may ask and the owner approves. Options: (a, recommended) the same in base (mode "approval"); (b) invitation links only.
5. **Sessions on the TV app.** Decided (the owner, 2026-12-14): (a). The TV app can list and end the other sessions today. Options: (a, recommended) keep it, including browser sessions; (b) a device sees and ends only itself.
6. **Profiles.** Decided (the owner, 2026-12-14): profiles go; accounts are enough, and the TV app may later hold several accounts to switch between. Each account keeps exactly one hidden profile (its main profile), so history, rules, shelves and player settings stay where they are; there is no profile choice and no PIN. Extra profiles of an account are dropped with their data (his answer 3b), in a migration with backup first, after a row count on a copy.

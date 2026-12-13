# Fix slice S1: sign-in (from the review of 2026-12-13)

Builder brief. Findings: `docs/reviews/2026-12-13-auth.md` 1, 2, 4 and `docs/reviews/2026-12-13-user.md` 1. Branch `fix/s1-sign-in` from `origin/dev`.

GOAL: changing the own password ends every other session and paired device and voids open reset links; the sign-in limiter groups IPv6 by network; a person on a shared profile can change the own password; the admin reset link uses the public address.

SPEC: `src/Jularr.Backend/Logic/Account/AccountLogic.cs` (`ChangePasswordAsync` 267-297, `WritePasswordAsync` 398-417, `ResetPasswordAsync` 385-396 as the model of a revoke), `src/Jularr.Backend/Logic/Session/SessionLogic.cs` (`RevokeOutdatedAccountSessionsAsync` :41, revision checks :267, :304), `src/Jularr.Backend/Service/User/Account/V1/AccountPasswordServices.cs`, `src/Jularr.Backend/Service/Core/ServiceGate.cs` (`GetPermissions` ~168-215), `src/Jularr.Backend/Service/Core/ServiceApi.cs` (limiter policies 452-503, `DeviceTokenFailures.Key`), `src/Jularr.Frontend/Pages/User/Settings/Settings.cshtml.cs` (:77, :120-128, :417-422), `src/Jularr.Frontend/Pages/Admin/Accounts/Accounts.cshtml.cs:216`, `src/Jularr.Frontend/Pages/Account/DeviceLink/DeviceLink.cshtml.cs:91-92` (`PairAddress`, the model for the public address).

BUILD (one commit each):
1. `ChangePasswordAsync`: after the hash is written, raise `Accounts.CredentialRevision` by 1, move the caller's own session row to the new revision (pass the caller's session public id in from the service), then `RevokeOutdatedAccountSessionsAsync`. The caller stays signed in; every other session, every paired device token and every open reset link (`AccountLogic.cs:359` checks the revision) stops working.
2. Password permission: a new key `account.self.password`, added in `GetPermissions` for every signed-in account (devices too only if a client in `clients/` calls `PUT /api/v1/account/password`; grep showed none, so: not for devices). `AccountPasswordServices` asks for it instead of `profile.self.update`. Settings shows the password form outside the `profile.self.update` block, for every signed-in browser session.
3. Limiter: the policies `public`, `cast`, `device-pairing`, `device-approval` partition by `DeviceTokenFailures.Key(RemoteIpAddress)` like the device-token policies. Do NOT change the row lock in `AuthenticatePasswordAsync` (it moves to base in stage 1).
4. `Accounts.cshtml.cs:216`: build the reset link from the instance `PublicUrl` when set, else the request address, through one helper shared with `DeviceLink.cshtml.cs` (no second copy).

NOT: no change to the sign-in flow, cookies or hashing; no UI beyond moving the existing password form; no new packages; no stopgap, workaround or copy of logic.

TESTS (backend, MSTest, isolated test DB only): password change keeps the own session, ends a second session and a device token, voids an open reset link (extend `AuthenticationTests.cs` or `AdminAccountTests.cs`); account on a shared profile changes the own password; a device token is refused; limiter key for two IPv6 addresses in one /64 is equal (pure logic).

CHECK: quick check only through `devq nice -n 10` (build + the touched test classes); the chief runs the full check before merging into `dev`.

DONE: all four steps committed on the branch, the tests above green, `git diff` shows only the files named here plus tests and `docs/DECISIONS.md` (one line for the new key, with its reason).

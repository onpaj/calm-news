# Admin Page Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement
> this plan task by task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An admin page at `/admin` where the owner e-mails or copies invitations, sees pending and used
ones, and sees and removes readers.

**Spec:** `docs/superpowers/specs/2027-01-02-admin-page-design.md`. Read it first; its "Autonomous
decisions" are binding.

**Architecture:** Thin minimal-API endpoints over `CalmDbContext`, as in the rest of the API; the page
composes states from two plain lists. A profile flag `IsAdmin` plus the `calm_profile` cookie opens
`/api/admin/*`; the admin key keeps working. E-mail goes through the existing `IEmailSender`.

**Tech stack:** .NET 10 minimal APIs, EF Core on Postgres (Testcontainers in tests, xUnit v3), React 19,
react-router, Tailwind 4, Vitest with Testing Library, Playwright.

## Global Constraints

- Everything in the repository is English, except texts the reader or owner sees in the web app and in
  e-mails, validation messages, and sample data in tests, which are Czech.
- No real addresses, keys or Azure identifiers anywhere. Test addresses use `@example.cz` only with the
  fake sender (`World`), never with a real one.
- Tests use the fake `IEmailSender` (`World` in `TestApp.cs`). Nothing may send a real message.
- The admin key (`X-Admin-Key`) keeps working on all existing endpoints, with the same request and
  response fields (`token`, `url`).
- No response of `/api/admin/*` contains a profile `Id` or a digest e-mail.
- A bearer token never gives admin rights.
- The migration must work on a database that already has profiles and invitations.
- Tests first: write the failing test, see it fail, then implement. `dotnet format --verify-no-changes`
  and `npm run build` must pass, as in CI.
- Commits are conventional (`feat:`, `test:`, `docs:`), in English, and end with
  a `Co-Authored-By` line naming the model that wrote the commit.
- Code style: small focused files, no mutation of shared objects in the web code, named constants
  instead of magic numbers, errors handled and never swallowed silently.
- Commands: backend `dotnet build && dotnet test` (needs Docker); one class:
  `dotnet test --filter-class '*AdminAccessTests'`. Web, in `web/`: `npm test`, `npm run build`.

## Review Focus

Each line has its test in the task named at its end.

- A request with an admin's key as a bearer token, with or without an ordinary reader's cookie → 401 on
  every admin endpoint (Task 2).
- An e-mail with spaces around it is trimmed; one with a display name (`Petr <petr@example.cz>`) or
  longer than 254 characters is refused with 400; a note of only spaces is saved as empty (Task 3).
- Removing a reader who was already removed, or with an `adminId` that is not a UUID → 404, not 500
  (Task 4).
- A double click on "Pozvat", "Poslat znovu" or "Opravdu odebrat" → one request (Tasks 5 and 6).
- The admin flag is cleared while the page is open → the next action answers 401 → the page shows an
  error line and keeps working, no crash and no endless loading (Task 5).

---

## Task 1: Data

**Files:** modify `src/CalmNews.Infrastructure/Data/Entities.cs`, `CalmDbContext.cs`; create the
migration `AdminPage` with `dotnet ef migrations add AdminPage --project src/CalmNews.Infrastructure --startup-project src/CalmNews.Api --output-dir Data/Migrations`
(tool: `dotnet tool restore`); test `tests/CalmNews.Tests/Integration/AdminMigrationTests.cs`.

**Produces:**

- `Invite.Email` (`string?`), `Invite.SentAt` (`DateTimeOffset?`), `public const int Invite.MaxUses = 5`
  (moved from `ProfileEndpoints.MaxInviteUses`, with its comment).
- `Profile.IsAdmin` (`bool`), `Profile.AdminId` (`Guid`, database default `gen_random_uuid()` through
  `HasDefaultValueSql`, unique index), `Profile.InviteToken` (`string?`, foreign key to `Invite.Token`,
  `OnDelete(DeleteBehavior.SetNull)`, no navigation property needed).

- [ ] Failing test `Migration_gives_existing_profiles_distinct_admin_ids_and_no_origin`: a `CalmDbContext`
      on `postgres.NewDatabase()`; `IMigrator.MigrateAsync("TopicPreferences")`; insert two profiles and
      one invitation with raw SQL; `Database.MigrateAsync()`; assert two different non-empty `AdminId`s,
      `IsAdmin == false`, `InviteToken == null`, and the invitation has `Email == null`,
      `SentAt == null`.
- [ ] Failing test `New_profile_gets_an_admin_id_of_its_own`: add two profiles through EF without setting
      `AdminId`; both are non-empty and differ.
- [ ] Implement, generate the migration, check that it contains no data loss warning, run the tests.
- [ ] `dotnet format`, whole backend suite green, commit `feat: store the origin of profiles and the address of invitations`.

## Task 2: Access

**Files:** modify `src/CalmNews.Api/Access.cs`, `Dtos.cs`, `Endpoints/ProfileEndpoints.cs`,
`Endpoints/AdminEndpoints.cs`; create `tests/CalmNews.Tests/Integration/AdminAccessTests.cs`; add
helpers to `tests/CalmNews.Tests/Integration/ApiCalls.cs`.

**Consumes:** `Profile.IsAdmin`.

**Produces:**

- `Access.RequireAdmin`: passes with the admin key, or with a `calm_profile` cookie of a profile whose
  `IsAdmin` is true. It reads the cookie only, never `Authorization`.
- `Access.RequireAdminKey`: the admin key only.
- `PUT /api/admin/admins`, body `SetAdminDto { Guid AccessKey; bool IsAdmin }`, filter
  `RequireAdminKey` (it must not pass through the cookie: map it outside the group or give the group
  endpoints their filter individually). 204; 404 for an unknown key.
- `ProfileDto.IsAdmin` (`bool`), filled by `ToDto`, never read in `UpdateAsync`.
- Test helpers in `ApiCalls`: `HttpClient KeyAdmin(TestApp app)` (client with `X-Admin-Key`),
  `Task<(HttpClient Client, string Key)> CookieAdminAsync(TestApp app)` (a reader made admin through
  the PUT), `const string AdminRoutes` data for the access matrix.

- [ ] Failing tests in `AdminAccessTests` (a `[Theory]` over every admin route that exists; later tasks
      add their routes to the same data):
  - `Admin_cookie_and_admin_key_get_in`: not 401 with either.
  - `Reader_cookie_bearer_token_and_nobody_stay_out`: 401 for an ordinary reader's cookie; for an
    admin's access key sent as `Authorization: Bearer`, without a cookie and with an ordinary reader's
    cookie; and with nothing.
  - `Flag_is_set_with_the_key_only`: PUT with an admin cookie → 401 and the flag unchanged; with the
    key → 204; clearing it → the cookie gets 401 on `/api/admin/status` again.
  - `Unknown_access_key_is_not_found`: 404.
  - `Profile_says_whether_it_is_admin_and_cannot_make_itself_one`: `GET /api/profile` has
    `isAdmin: false`; `PUT /api/profile` with `isAdmin: true` leaves it false; after the admin PUT it
    is true.
- [ ] Implement; run `AdminAccessTests` and `ApiTests`.
- [ ] Commit `feat: let an admin profile use the admin endpoints`.

## Task 3: Invitations

**Files:** create `src/CalmNews.Infrastructure/Email/InviteEmail.cs`,
`src/CalmNews.Api/Endpoints/InviteAdminEndpoints.cs`, `src/CalmNews.Api/EmailAddress.cs`; modify
`AdminEndpoints.cs` (invitation handlers move out), `ProfileEndpoints.cs` (accepting, shared e-mail
check), `Dtos.cs`, `ServiceRegistration.cs`, `Program.cs` (map); tests
`tests/CalmNews.Tests/Email/InviteEmailTests.cs`,
`tests/CalmNews.Tests/Integration/InviteAdminTests.cs`; add the new routes to the access matrix.

**Produces:**

- `InviteEmail(string baseUrl)` with `string Url(string token)` → `{baseUrl}/pozvanka/{token}` and
  `EmailContentParts Render(string token)`. Registered as a singleton beside `DigestEmail`. Subject
  `Pozvánka do calm-news`. HTML in the inline style of `DigestEmail`, and plain text, both with: the
  sentence `calm-news je denní přehled zpráv bez senzací: nejvýš deset událostí, na kterých záleží.`,
  the link (HTML text `Otevřít pozvánku`; the plain text has the address itself), and
  `Pokud tuhle pozvánku nečekáš, můžeš zprávu ignorovat.` The link is the existing page with a button,
  not an address that accepts by itself.
- `EmailAddress.IsValid(string email)`: the check `ProfileEndpoints.UpdateAsync` has today (at most 254
  characters, `MailAddress.TryCreate`, parsed address equal to the input), used by both.
- `InviteDto { Token, Url, Note, Email, SentAt, CreatedAt, RevokedAt, Uses, MaxUses, IsSent }`;
  `IsSent` is `bool?` with `JsonIgnore(WhenWritingNull)`.
- `CreateInviteDto` gains `string? Email`.
- `GET /api/admin/invites` → `InviteDto[]`, newest `CreatedAt` first.
- `POST /api/admin/invites` → 200 `InviteDto`. Note trimmed, at most 100 characters, else 400
  `Poznámka může mít nejvýš 100 znaků.`; e-mail trimmed, empty means none, invalid → 400
  `E-mail nemá správný tvar.` and nothing is saved. With an e-mail: save, then send; on success set
  `SentAt` and `isSent: true`; on failure keep the invitation, log a warning with the type of the error
  and its message with the address replaced by `[address]` (do not pass the exception object), and
  answer `isSent: false`.
- `POST /api/admin/invites/{token}/send` → 200 `InviteDto` with `isSent`; 404 unknown token; 409 when
  there is no address, it is revoked, or `Uses >= Invite.MaxUses`. A failure keeps the earlier `SentAt`.
- `DELETE /api/admin/invites/{token}` also sets `Email` to null.
- Accepting (`POST /api/invites/{token}/accept`): in one transaction, the existing conditional update
  also sets `Email` to null, and the new profile gets `InviteToken = token`.

- [ ] Failing `InviteEmailTests`: subject; both parts contain `https://calm.test/pozvanka/abc` and the
      two sentences; HTML has the link as `href`.
- [ ] Failing `InviteAdminTests` (fake sender `World`, `World.IsEmailDown`, `_app.Logs`):
  - `Invitation_without_an_address_sends_nothing`: no e-mail, `isSent` absent, `email` and `sentAt` null.
  - `Invitation_with_an_address_is_sent_there_with_its_link`: one message to `petr@example.cz`, its
    text contains the `url` of the answer; `isSent: true`; `sentAt` equals `World.Now`.
  - `Address_is_trimmed_and_checked` (`[Theory]`): `" petr@example.cz "` is stored trimmed;
    `"Petr <petr@example.cz>"`, `"petr"`, and 255 characters → 400 and no invitation saved.
  - `Note_is_trimmed_and_limited`: `"   "` → `""`; 101 characters → 400; 100 → 200.
  - `Failed_sending_keeps_the_invitation_and_logs_no_address`: `IsEmailDown` → 200, `isSent: false`,
    `sentAt` null, the invitation is listed, and no log entry contains `petr@example.cz`.
  - `Sending_again_works_until_the_invitation_stops_working`: second message to the same address and
    `sentAt` moves with `World.Now`; after a failure `sentAt` keeps the earlier time and
    `isSent: false`; no address → 409; revoked → 409; five uses → 409; unknown → 404.
  - `Address_is_erased_when_the_invitation_is_accepted_or_revoked`: both ways, checked in the list.
  - `Invitations_are_listed_newest_first_with_their_uses`: two invitations a minute apart, one accepted
    twice → order, `uses: 2`, `maxUses: 5`, `url`, `note`, `revokedAt`.
  - `Accepting_records_where_the_reader_came_from`: the profile's `InviteToken` in the database; a reader
    who opens the link again keeps the profile and does not use the invitation a second time.
  - `Old_script_still_gets_token_and_url`: `{ "note": "x" }` with the key → `token`, `url`.
- [ ] Implement; run `InviteAdminTests`, `InviteEmailTests`, `AdminAccessTests`, `ApiTests`.
- [ ] Commit `feat: list invitations and send them by e-mail`.

## Task 4: Readers

**Files:** create `src/CalmNews.Api/Endpoints/ReaderAdminEndpoints.cs`; modify `Dtos.cs`, `Program.cs`;
test `tests/CalmNews.Tests/Integration/ReaderAdminTests.cs`; add the routes to the access matrix.

**Produces:**

- `AdminProfileDto { AdminId, Name, CreatedAt, IsAdmin, InviteToken, InviteNote }`.
- `GET /api/admin/profiles` → `AdminProfileDto[]`, newest `CreatedAt` first (left join to invitations
  for the note).
- `DELETE /api/admin/profiles/{adminId}?revokeInvite=true` → 204. 404 for an unknown or malformed
  `adminId` (take it as a string and parse, so a bad value is not a 400 from binding). 409 for an admin
  profile. In one transaction: when `revokeInvite` is true and the profile has an invitation that is
  not revoked, set `RevokedAt` and clear `Email`; remove the profile as `DELETE /api/profile` does
  (cascades take reads, topic preferences and digests).

- [ ] Failing `ReaderAdminTests`:
  - `Readers_are_listed_with_their_origin_and_without_their_keys`: a reader from an invitation with the
    note `Petr`, a profile inserted without an invitation, and an admin → `inviteNote`, `inviteToken`
    null for the second, `isAdmin`, names; the raw text of the answer contains none of the access keys
    and no `digestEmail`.
  - `No_admin_answer_contains_an_access_key`: every GET of the access matrix plus the answers of create
    and send, as raw text, against all profile `Id`s.
  - `Removing_a_reader_takes_the_profile_and_what_belongs_to_it`: after 204 the reader's cookie gets 401,
    read marks and topic preferences are gone, the invitation still works (`revokeInvite` absent).
  - `Removing_with_the_invitation_revokes_it_and_erases_its_address`: `revokeInvite=true` → `revokedAt`
    set, `email` null, accepting → 404; another reader from the same invitation still gets in.
  - `Admin_cannot_be_removed`: 409, the profile stays.
  - `Unknown_or_malformed_reader_is_not_found` (`[Theory]`: a random UUID, `abc`): 404; removing the
    same reader twice → 204 then 404.
- [ ] Implement; whole backend suite and `dotnet format --verify-no-changes` green.
- [ ] Commit `feat: list and remove readers`.

## Task 5: Page with invitations

**Files:** modify `web/src/api.ts`, `web/src/App.tsx`, `web/src/components/Layout.tsx`,
`web/src/pages/Entry.tsx` only if needed for the reload of the link; create
`web/src/components/NotFound.tsx`, `web/src/pages/Admin.tsx`, `web/src/pages/admin/InviteForm.tsx`,
`web/src/pages/admin/InviteList.tsx`, `web/src/pages/admin/inviteState.ts`,
`web/src/pages/admin/ConfirmRow.tsx`; tests `web/src/pages/admin/inviteState.test.ts`,
`web/src/admin.test.tsx`, fixtures in `web/src/adminTesting.ts`. Leave `web/src/App.test.tsx` alone
unless one of its tests breaks.

**Produces:**

- In `api.ts`: `Profile.isAdmin?: boolean`; `AdminInvite { token, url, note, email: string | null,
  sentAt: string | null, createdAt, revokedAt: string | null, uses, maxUses, isSent?: boolean }`;
  `AdminReader { adminId, name, createdAt, isAdmin, inviteToken: string | null, inviteNote: string |
  null }`; `api.admin.invites()`, `.readers()`, `.createInvite(note: string, email: string)`,
  `.sendInvite(token)`, `.revokeInvite(token)`, `.removeReader(adminId: string, revokeInvite: boolean)`.
- `inviteState.ts`: `type InviteState = 'waiting' | 'used' | 'exhausted' | 'revoked'`,
  `inviteState(invite): InviteState` (revoked wins, then `uses >= maxUses`, then `uses > 0`),
  `isWorking(invite): boolean` (waiting or used), `stateLabel(invite): string`
  (`čeká` · `použito 2/5` · `vyčerpáno` · `zrušeno`; a waiting invitation with an address adds
  `, odesláno 2. 1.` or `, neodesláno`), `shortDate(iso): string` (`2. 1.`, locale `cs`).
- `NotFound` component with the text the `*` route has today; `App` uses it there.
- `ConfirmRow({ question, confirmLabel, onConfirm, onCancel, children? })`: the in-row confirmation
  used by both lists; the other button reads `Ponechat`.
- `Layout`: a `Správa` link to `/admin` after `Nastavení`, only when `/api/profile` answers with
  `isAdmin: true`; any error means no link. Loaded when the app starts and again when the path leaves
  `/pozvanka/…` or `/profil`.
- `Admin` page at `/admin`, inside `NarrowPage`: loads both lists; 401 from either → `NotFound`; other
  errors → `Problem`. Heading `Správa`, sections `Pozvánky` and `Čtenáři` (the second is Task 6; render
  an empty section here). After every action the lists are loaded again, so the page never edits its
  state in place.
- Invitations: form with `Pro koho` and `E-mail (nepovinný)` and the button `Pozvat`; after creating:
  `Pozvánka odeslána.`, or `Pozvánka je vytvořená, ale e-mail se nepodařilo odeslat. Zkopíruj odkaz a
  pošli ho jinak.` (`isSent === false`), or `Pozvánka je vytvořená. Zkopíruj odkaz a pošli ho.`; a 400
  shows the server's message. Under the form, always: `E-mail je odeslaný, ne nutně doručený. Když
  nedorazí, zkopíruj odkaz a pošli ho jinak.` Rows: note (or `Bez poznámky`), state, address or the
  date of creation, and the buttons `Poslat znovu` (working and with an address), `Kopírovat` and
  `Zrušit` (working). `Kopírovat` uses `navigator.clipboard.writeText`, then `Zkopírováno.`; when it
  is missing or rejects, the row shows the link as selectable text (`select-all`, as in Settings).
  `Zrušit` opens `ConfirmRow` with `Pozvánka přestane platit. Kdo ji už použil, čte dál.` and
  `Opravdu zrušit`. Rows wrap into lines on a phone (`flex-wrap`), within the look of Settings.

- [ ] Failing `inviteState.test.ts`: the four states and labels, with and without an address, 5/5.
- [ ] Failing `admin.test.tsx` (with `open` from `testSupport.tsx`):
  - `link to the admin page shows only to an admin` (profile with and without `isAdmin`, and a 401).
  - `admin page does not exist for a reader`: both lists 401 → `Tahle stránka neexistuje.`
  - `invitations show their states`: the four rows of the sketch in the spec, and that a revoked or
    exhausted one has no buttons.
  - `creating with an e-mail says it was sent`, `creating without one asks to copy`,
    `failed sending asks to copy`, `invalid e-mail shows the message of the server`; each checks the
    body of the POST and that the list is loaded again.
  - `sending again reports the result`, both results.
  - `copying puts the link on the clipboard`, and `link is shown when copying fails`.
  - `revoking asks first`: `Ponechat` sends nothing, `Opravdu zrušit` sends the DELETE.
  - `double click sends one request` for `Pozvat` and `Poslat znovu` (answer held open).
  - `action after losing admin rights shows an error`: POST answers 401 → an alert line, the rows stay.
- [ ] Implement; `npm test` and `npm run build` green.
- [ ] Commit `feat: admin page with invitations`.

## Task 6: Readers on the page

**Files:** create `web/src/pages/admin/ReaderList.tsx`; modify `web/src/pages/Admin.tsx`; tests in
`web/src/adminReaders.test.tsx`.

**Consumes:** `AdminReader`, `AdminInvite`, `isWorking`, `shortDate`, `ConfirmRow`, `api.admin`.

**Produces:** rows with the name (or `Beze jména`), the origin (`správce` · `z pozvánky „Petr“` ·
`původ neznámý`; an invitation with an empty note reads `z pozvánky`), `od 2. 1.`, and `Odebrat` for
everyone but admins. `Odebrat` opens `ConfirmRow` with `Čtenář přijde o přístup i o své nastavení.` and
`Opravdu odebrat`. Inside it, only when the reader's invitation is in the list and `isWorking`: the
checkbox `Zrušit i pozvánku`, ticked, and, when other readers share the invitation,
`Další čtenáři z téže pozvánky: 2. Přístup jim zůstane.` The request carries `revokeInvite=true` only
when the checkbox is shown and ticked. A 409 or another failure shows `Odebrání se nepovedlo.` in the
row.

- [ ] Failing tests: `readers show where they came from` (the three rows of the sketch, no button for
      the admin); `removing asks first and revokes the invitation by default`;
      `unticking keeps the invitation`; `checkbox is missing when the invitation no longer works`
      (revoked, exhausted, unknown origin); `others from the same invitation are counted`;
      `failed removal says so`; `double click removes once`.
- [ ] Implement; `npm test` and `npm run build` green.
- [ ] Commit `feat: readers on the admin page`.

## Task 7: End to end and documentation

**Files:** create `web/e2e/admin.spec.ts`; modify `docs/operations.md` (and `README.md` or
`docs/infrastructure.html` only where they describe invitations or the admin key).

- [ ] `admin.spec.ts`, one test, `admin invites a reader, sees them and removes them`: create an
      invitation with the key (as `reader.spec.ts` does) and accept it in `page`; read `accessKey` from
      `GET /api/profile` with `page.request`; `PUT /api/admin/admins` with the key; reload; follow
      `Správa`; create an invitation with a unique note (`e2e-admin-<timestamp>`) and no e-mail; take
      its link from the clipboard fallback or the row (grant `clipboard-read`/`clipboard-write` only if
      the project supports it; otherwise read the `url` from the response of the POST); a second
      browser context opens the link and presses `Otevřít přehled`; back in `page` reload and find the
      reader row `z pozvánky „<note>“`; `Odebrat`, keep `Zrušit i pozvánku` ticked, `Opravdu odebrat`;
      the row is gone, the invitation reads `zrušeno`, and the second browser, reloaded, shows
      `Přehled je jen na pozvánku`. No horizontal scrolling and no console errors, as in
      `reader.spec.ts`. At the end clear the admin flag with the key. Runs in both projects.
- [ ] Run it against `docker compose up --build` (see `docs/operations.md`; if port 5080 is taken, use a
      compose override with another port and `E2E_URL`). Run the whole e2e suite once.
- [ ] `docs/operations.md`, section Administration: the page at `/admin`; how to make a profile admin
      (`PUT /api/admin/admins` with the access key from Settings, in the body) and how to clear it; that
      the profile's device link, RSS address and MCP header are then admin credentials, to be kept like
      the admin key, and that a bearer token alone does not open the admin API; that "odesláno" means
      accepted by Azure, not delivered, and the link can be copied; the new endpoints in the `curl`
      list. No real values.
- [ ] Commit `test: cover the admin page end to end` and `docs: describe the admin page`.

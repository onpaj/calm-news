# Admin page for invitations and readers

Date: 2027-01-02. Status: built; approved by the owner on 2027-01-02; the approach to building it and the
decisions under "Autonomous decisions" were added by the building agent the same day.

## Goal

The owner creates invitations and sees who is invited and who reads, in the web app instead of `curl`
with a key from Key Vault.

Not included: sources, costs and jobs (they stay in `/api/admin/status` and scripts), tracking whether
an e-mail was delivered, and managing admins on the page.

## Current state

- `/api/admin/invites` can create and revoke an invitation. Nothing lists invitations or profiles.
- `/api/admin/*` needs the `X-Admin-Key` header (`Access.RequireAdmin`).
- A profile does not record which invitation it came from.
- `IEmailSender` sends the digest through Azure Communication Services. It returns once Azure accepts the
  message, so the application does not learn about a later bounce.
- A profile's `Id` is also its access key: cookie, device link, RSS address and MCP header.

## Approaches

Signing in:

- **A. Admin key exchanged for a session cookie.** Small, but a second sign-in and a shared secret.
- **B. Microsoft sign-in.** No key to handle, but an app registration and more setup, also locally.
- **C. Admin flag on the reader's profile.** No extra sign-in, but anyone holding that profile's RSS,
  device or MCP link can become admin. **Chosen by the owner**, who was told about this risk.

Delivering invitations:

- **Copying the link only.** No addresses to store, but the owner has to send it.
- **E-mail from the application.** Uses the sender the digest already has. The sender address is
  unfamiliar, so messages may end in spam, and addresses have to be stored. **Chosen by the owner.**
  Copying stays as a fallback.

How it is built (chosen on 2027-01-02 by the agent that builds it, after reading the code):

- **1. Thin endpoints, the page composes.** The two lists return plain rows. The page works out the
  state of an invitation, whether it still works, and how many other readers came through it. Handlers
  use `CalmDbContext` directly, like the rest of the API. **Chosen:** it is the API this design already
  lists, it keeps Czech wording in the web app, and it follows the existing code.
- **2. One `GET /api/admin/overview` with ready-made rows.** One request instead of two, but it is not
  the API below, it puts presentation on the server, and scripts would get states as text.
- **3. Services and repositories between the endpoints and EF.** Testable without a database, but the
  code base has no such layer and tests everything against real Postgres, so it would double the code.

Where the web app learns that the reader is an admin:

- **a. `Layout` loads `/api/profile` once.** One more request per start of the app. **Chosen.**
- **b. A context shared with Settings.** Saves one request on one page for a new shared state.
- **c. Remembering it in the browser.** The link could show to someone who is no longer an admin.

The server stays the authority either way: `/admin` shows "Tahle stránka neexistuje." whenever the lists
answer 401.

## Design

### Access

- `Profile.IsAdmin`, false by default.
- `RequireAdmin` accepts the admin key, as today, or the `calm_profile` cookie of an admin profile.
  A bearer token is not accepted, so an MCP client is not handed admin rights directly. This does not
  remove the risk in C: a leaked key can still be turned into a cookie.
- `PUT /api/admin/admins` with `{ "accessKey": "...", "isAdmin": true }` sets or clears the flag. It
  accepts only the admin key, never the cookie. The access key travels in the body, not in the address.
- `GET /api/profile` also returns `isAdmin`; on input it is ignored.

### Data

One migration:

- `Invite.Email`: nullable. Erased when the invitation is first accepted or is revoked; the note still
  says whom it was for.
- `Invite.SentAt`: nullable, when Azure last accepted the e-mail.
- `Profile.IsAdmin`.
- `Profile.AdminId`: a random unique UUID, filled in for existing rows. It identifies a reader in the
  admin API and opens nothing.
- `Profile.InviteToken`: nullable link to the invitation, set when it is accepted. Existing profiles
  stay without one.

### API

- `GET /api/admin/invites`: token, url, note, e-mail, sent, created, revoked, uses, maximum uses. Newest
  first.
- `GET /api/admin/profiles`: `adminId`, name, created, `isAdmin`, and the token and note of the
  invitation. Never `Id`, and not the digest e-mail, which the page does not need.
- `DELETE /api/admin/profiles/{adminId}?revokeInvite=true`: deletes the profile the same way as when
  readers delete their own, and optionally revokes its invitation, in one transaction. An admin profile
  answers 409.
- `POST /api/admin/invites` takes an optional `email`, validated like the digest e-mail. The invitation is
  saved first and then sent. If sending fails, the invitation stays, the error is logged without the
  address, and the response says it was not sent. Without `email` it works as today. The note gets a
  limit of 100 characters.
- `POST /api/admin/invites/{token}/send` sends it again. It answers 409 if the invitation has no address
  or no longer works.
- `DELETE /api/admin/invites/{token}` stays, and also erases the address.

### E-mail

Czech, HTML and plain text, in the style of the digest: one sentence about what calm-news is, the
invitation link, and a note that whoever did not expect it can ignore it. The link opens the existing
page with a button, so mail scanners that only open links do not use the invitation up.

### Page

`/admin`, in Czech, in the style of Settings. The "Správa" link in the navigation shows only to admins;
anyone else who opens the address gets the usual "Tahle stránka neexistuje."

```
Správa

Pozvánky     [ Pro koho: ______ ] [ E-mail (nepovinný): ____________ ] [ Pozvat ]
  Petr       čeká, odesláno 2. 1.     petr@example.cz   [Poslat znovu] [Kopírovat] [Zrušit]
  Eva        čeká, neodesláno         eva@example.cz    [Poslat znovu] [Kopírovat] [Zrušit]
  Rodiče     použito 2/5              28. 12.                          [Kopírovat] [Zrušit]
  Jana       zrušeno                  20. 12.

Čtenáři
  Ondra      správce       od 1. 1.
  Petr       z pozvánky „Petr“        od 2. 1.         [Odebrat]
  Beze jména původ neznámý            od 29. 12.       [Odebrat]
```

- Invitation states: "čeká" (no use), "použito n/5", "vyčerpáno" (5/5, nothing to copy), "zrušeno".
- The page says "odesláno", never "doručeno", and tells the owner to copy the link if the e-mail does not
  arrive.
- "Zrušit" and "Odebrat" ask for confirmation in the row, not in a browser dialog. "Odebrat" has a
  checkbox "Zrušit i pozvánku", ticked by default, shown only when the invitation still works. It says
  how many other readers came through the same invitation; they keep their access.
- If copying fails, the link is shown as text to select.
- On a phone each row stacks into lines.

### Tests and documentation

- Integration: admin cookie, ordinary cookie, bearer token and no access on every admin endpoint;
  the flag cannot be set with a cookie; no response contains a profile `Id`; origin is recorded;
  removal with and without revoking; an admin cannot be removed.
- Integration, e-mail: content and link, no address, invalid address, failed sending keeps the
  invitation, sending again, the address erased after accepting and after revoking.
- Web: invitation states, creating with and without an e-mail, sending again, copying, both confirmations, the page for a non-admin.
- E2E: an admin creates an invitation, a second browser accepts it, the reader appears and is removed.
- `docs/operations.md`: how to make a profile admin, and that its links are then admin credentials.

## Autonomous decisions

Made on 2027-01-02 by the agent that builds this, while the owner was away. Each is a call of the agent,
not something the owner agreed to.

1. Approach 1 and (a) above, for the reasons given there.
2. `POST /api/admin/invites` and `.../send` answer with the row of the invitation as the list has it,
   plus `isSent`: true or false when sending was tried, left out otherwise. `token` and `url` stay, so
   scripts keep working. A failed send answers 200 with `isSent: false`, because the invitation exists
   and the page must offer copying; only the log knows the reason.
3. `.../send` answers 404 for an unknown token, 409 when the invitation has no address, is revoked or is
   used up. A failed resend keeps the earlier `SentAt`.
4. The log entry of a failed send has the type of the error and its message with the address replaced,
   and not the exception itself, whose inner errors could hold the address. The token is not logged.
5. `Profile.AdminId` gets the database default `gen_random_uuid()`, which Postgres evaluates for every
   existing row, and a unique index. `Profile.InviteToken` is a foreign key that is set to null if an
   invitation is ever deleted. A test migrates a database with rows from the previous migration.
6. Accepting an invitation counts the use, erases the address and creates the profile in one
   transaction. Today a failure between the two steps would lose a use.
7. `PUT /api/admin/admins` answers 204, and 404 for an unknown access key. Status and jobs accept the
   admin cookie too, because `RequireAdmin` guards the whole group, as the design says.
8. Readers are listed newest first. "How many others came through the same invitation" is counted in
   the page from the list of readers.
9. The link "Správa" is loaded when the app starts and again after an invitation or a device link is
   opened, so an admin sees it on a new device without reloading.
10. The end-to-end test creates its invitation without an e-mail, so no run can send a message, whatever
    the server is configured with. E-mail is covered by integration and web tests with a fake sender.
11. Validation messages for the owner are Czech, like those for readers: the page shows them.
12. Deleting one's own profile in Settings is unchanged, also for an admin. The admin key can always make
    another profile admin.
13. Removing a reader does not give the use back: "použito 2/5" stays 2/5.
14. An invitation that is neither accepted nor revoked keeps its address; there is no expiry.
15. Web tests of this work go into new files, and `web/src/App.test.tsx` is left alone where possible,
    because the open pull request on swipe directions changes it.
16. Added after the code review: sending an invitation is cut off after 10 seconds
    (`Email:InviteSendTimeoutSeconds`) and then reported as not sent. The Azure-managed domain allows
    5 e-mails a minute and 10 an hour, and the client would otherwise wait out the limit for minutes.
17. `main` was merged into the branch before pushing, and all test suites were run again on the result.

A fresh agent read this design as a builder on 2027-01-02 and found no question that would change the
plan. Its assumptions are decisions 7, 13 and 14 and the notes on the cookie in Access.

## Left to the builder

Component structure, exact wording of messages, and styling within the existing look.

## Decisions

- The reader's profile carries the admin flag (C above). The owner picked it after hearing the risk.
- Invitations are sent by e-mail from the application, because a sender already exists; copying the link
  stays as a fallback. This replaced an earlier choice of copying only.
- The owner approved the rest of this design as written.

## Rejected options

- Admin key or Microsoft sign-in for the page, and copying as the only delivery: see Approaches.
- Sources, costs and jobs on the page: outside the purpose, which is invitations and readers.

## Constraints

- The repository is public and in English (`CLAUDE.md`); texts of the web app and e-mails are in Czech.
  No real addresses, keys or Azure resource identifiers in code, tests, documentation or the pull request.
- The admin key keeps working for scripts on the existing endpoints.
- Delivery of e-mail in production is not proven: the only message in the week to 2027-01-02 bounced
  (SMTP 501, 5.1.5) and the cause is unknown. Test with a fake `IEmailSender`; do not send real messages.
- Merging to `main` deploys to production and runs the migration. The migration must work on existing rows.
- The pull request "swap the swipe directions in the overview" is open and also changes the web app.

## Open questions

None from the owner. Small choices are under Left to the builder.

## Next step

The implementation plan, in `docs/superpowers/plans/`.

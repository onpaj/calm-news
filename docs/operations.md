# Operations

[infrastructure.html](infrastructure.html) shows what runs where and how to start it (open it in a browser).

## Locally

You need Docker. The keys `ANTHROPIC_API_KEY` and `OPENAI_API_KEY` belong in `.env` in the root of the repo.

```sh
docker compose up --build                     # only the web and the API, nothing is downloaded or paid for
JOBS_ENABLED=true docker compose up --build   # also fetching and the models, at most 2 reviews a day
```

The application runs at http://localhost:5080. Access is by invitation, and the local admin key is `e2e`:

```sh
curl -X POST -H 'X-Admin-Key: e2e' -H 'Content-Type: application/json' -d '{"note":"me"}' http://localhost:5080/api/admin/invites
```

Tests: `dotnet test` (needs Docker), then in `web/` `npm test` and, against a running application, `npm run e2e`.

## Deployment

- `infra/deploy.sh` creates and changes the Azure resources (group `rg-calmnews`). It can be run repeatedly: it generates passwords only the first time and leaves the running version alone.
- After merging the version with the local worker, run `infra/deploy.sh` once more, even if you have already deployed: it creates the worker key and the new alert.
- GitHub Actions deploy the code after every merge to `main`, once the tests pass.
- An open or installed web app keeps its version until the reader taps "Obnovit" in the bar that offers the new one, or closes the app completely. It looks for a new version when it returns to the foreground and every hour.
- Database migrations run by themselves when the application starts.

Every deployment has a version, computed from the commits since the last release. `fix` and `perf` raise the last number (1.4.2 to 1.4.3), `feat` the middle one (1.5.0), and a breaking change, such as `feat!`, the first one (2.0.0). Other types, such as `docs` and `chore`, are deployed under the same number. When several merges come quickly after each other, an earlier one may keep the old number too; the last one then releases all the changes.

The tag and the [release on GitHub](https://github.com/onpaj/calm-news/releases) with notes appear after the new version has answered in Azure. The running version is in the footer of every page, and with the commit at `/version`. Builds outside the deployment show `local`.

CI checks that commits and the title of the pull request are conventional. With a merge commit the title has no effect on the version, so a breaking change has to be marked on a commit; with squashing the title is the commit. Editing the title does not start CI again: push a commit, or close and reopen the pull request.

## Administration

Invitations and readers are managed in the web app at `/admin`, which an admin profile reaches through "Správa" in the header. Everything else (sources, counts, usage, jobs) is only in the API, with the admin key.

The page creates, lists and revokes invitations, and lists and removes readers. An invitation can be given an e-mail address and is then sent there. "odesláno" means that Azure accepted the e-mail, not that it was delivered: when it does not arrive, copy the link and send it another way.

The Azure-managed e-mail domain sends at most 5 e-mails a minute and 10 an hour, and invitations share this limit with the digests. An invitation e-mail which Azure does not take within 10 seconds (`Email__InviteSendTimeoutSeconds`) is reported as not sent; the invitation stays, so copy its link.

An invitation can be used five times, or until you revoke it. Whoever has already used it keeps their access. Removing a reader deletes their profile and settings, and by default also revokes their invitation. An admin cannot be removed; clear the flag first.

### Admin profiles

Only the admin key can make a profile an admin or clear it, not the page and not another admin. You need the access key of the profile: in Settings, "Ukázat odkazy" shows the link for another device, and the key is the part after `#`.

From then on the profile's device link, RSS address and MCP `Authorization` header are admin credentials, because each of them contains the access key. Keep them like the admin key. The admin API accepts only the cookie of the admin profile or the admin key: a bearer token alone does not open it. If one of those values leaks, clear the flag. Whoever had the value may have invited others in the meantime, so also:

1. Revoke the invitations which still work.
2. Check the list of readers for ones you do not know, and remove them.
3. Remove the profile whose value leaked: its key still opens it as a reader.
4. Make a new profile admin.

The commands for all of this are below.

### With the admin key

The key is in Key Vault:

```sh
VAULT=$(az keyvault list -g rg-calmnews --query '[0].name' -o tsv)
URL=https://$(az webapp list -g rg-calmnews --query '[0].defaultHostName' -o tsv)
KEY=$(az keyvault secret show --vault-name "$VAULT" --name Admin--Key --query value -o tsv)

curl -H "X-Admin-Key: $KEY" "$URL/api/admin/status"                       # sources, counts, usage
curl -X POST -H "X-Admin-Key: $KEY" "$URL/api/admin/jobs/collect"         # run now: collect, review, digest, retention

curl -X PUT -H "X-Admin-Key: $KEY" -H 'Content-Type: application/json' \
  -d '{"accessKey":"ACCESS_KEY","isAdmin":true}' "$URL/api/admin/admins"  # make a profile admin, false clears it

curl -H "X-Admin-Key: $KEY" "$URL/api/admin/invites"                      # list invitations
curl -X POST -H "X-Admin-Key: $KEY" -H 'Content-Type: application/json' \
  -d '{"note":"for whom"}' "$URL/api/admin/invites"                       # new invitation, "email" also sends it
curl -X POST -H "X-Admin-Key: $KEY" "$URL/api/admin/invites/TOKEN/send"   # send it again
curl -X DELETE -H "X-Admin-Key: $KEY" "$URL/api/admin/invites/TOKEN"      # revoke it

curl -H "X-Admin-Key: $KEY" "$URL/api/admin/profiles"                     # list readers
curl -X DELETE -H "X-Admin-Key: $KEY" \
  "$URL/api/admin/profiles/ADMIN_ID?revokeInvite=true"                    # remove a reader, ADMIN_ID from the list
```

## Local worker

Your computer can score articles and check facts through `claude` on your subscription, instead of the paid API. Embeddings still run on OpenAI and are paid for even while the worker runs.

You need the .NET 10 SDK and `claude` in `PATH`, logged in with the subscription (not with an API key). Without a login the worker ends at once with a message. It runs the CLI without access to files, and with web search only for fact-checking.

```sh
scripts/worker.sh           # for the server in Azure, needs az login
scripts/worker.sh local     # for a local server, which it also starts
```

The worker for Azure needs the key `Worker--Key`, which the first run of `infra/deploy.sh` creates. The local one generates its key into `.env` by itself, starts the server with `JOBS_ENABLED=true` and `API_FALLBACK=false`, and so pays nothing for Claude.

`--stats` starts the worker and shows live statistics instead of its log:

```sh
scripts/worker.sh local --stats     # without "local" for Azure
```

Every 2 seconds it updates the requests and tokens of the last minute, the queue, and today's calls, tokens and cost against the daily ceiling. Ctrl+C stops both. The log of the worker is in `src/CalmNews.Worker/bin/worker.log`.

If a worker already runs on this computer, or the output is redirected, `--stats` only shows the statistics and starts nothing. Ctrl+C then leaves the worker running. Only one worker runs at a time: with a worker for the local server, the statistics of Azure show `not connected`.

In the `-local` rows the cost is only indicative: it is what the API would charge, while in fact the subscription covers it.

- `CALM_CONCURRENCY` is the number of requests at once, 1 to 16 (default 4). Do not use 1 with `Pipeline__ApiFallback` on: articles that wait too long for a free slot go to the paid API.
- Ctrl+C stops the worker and interrupts the work in progress.
- When the subscription reaches its limit, the server does not use the worker until the limit resets (30 minutes if it does not know when). Depending on `Pipeline__ApiFallback`, it meanwhile does the work through the API or lets it wait. The worker also gets a half-hour break after three failed requests in a row.
- It is better to keep paid usage beyond the subscription (extra usage) off. The worker stops taking work as soon as it notices it, but something may already have been charged by then.
- `claude` tells the model the e-mail address of your account. The worker discards any answer in which it appears.
- With `Pipeline__ApiFallback` on, an article that the worker repeatedly fails to score may end up on the API in one of the next rounds.
- With it off, work waits for the worker: events scored later may miss the e-mail digest, and events older than 24 hours are no longer fact-checked. An event scored more than 24 hours after its last article appears neither in the digest on the web nor in the e-mail.
- `/api/admin/status` (`worker`) shows whether the worker is connected. Its usage is listed there as `triage-local` and `review-local`.

## Cost settings

| Setting | Default | Meaning |
|---|---|---|
| `Pipeline__MaxReviewsPerDay` | 10 | Ceiling on reviews through the API per day (UTC). One costs about 0.34 USD on Opus. |
| `Pipeline__ReviewModel` | `claude-opus-5-6` | `claude-sonnet-5-6` is about a third cheaper. |
| `Pipeline__MaxTriagesPerDay` | 3000 | Ceiling on articles scored through the API per day. |
| `Pipeline__ApiFallback` | `true` | The API may be used when the worker cannot do the work. |
| `Pipeline__MaxLocalReviewsPerDay` | 30 | Ceiling on reviews through the worker per day, so that some of your subscription is left. With `ApiFallback` on, work above the ceiling goes to the paid API. |
| `Pipeline__MaxLocalTriagesPerDay` | 3000 | The same for scored articles, including the paid API above the ceiling. |
| `Pipeline__MaxWaitHours` | 12 | With `ApiFallback` off: after how many hours of waiting articles an e-mail is sent. |

A permanent change belongs in `src/CalmNews.Api/appsettings.json`, not in the portal: `deploy.sh` overwrites settings made in the portal.

## When something goes wrong

The owners of the subscription get an e-mail when no article has arrived for two hours, a source keeps failing, a processing step failed, a daily ceiling is close, or (only with `Pipeline__ApiFallback` off) articles have been waiting for the local worker for longer than `Pipeline__MaxWaitHours` (12 hours by default). In the last case the worker either is not running, or it runs but has reached the limit of the subscription or a daily ceiling: `worker` in `/api/admin/status` shows whether it is connected and has a break (`coolDownUntil`), and you can tell the ceiling from `usageToday` and `limits`. Details are in Application Insights `appi-calmnews`:

```kusto
traces | where severityLevel >= 2 | order by timestamp desc
```

The message `You have reached your specified workspace API usage limits` means that the monthly spending limit set in the Claude Console has run out. Once it is raised, processing resumes by itself with the next fetch and catches up on what has arrived since. The outage itself does not cause any article to be dropped.

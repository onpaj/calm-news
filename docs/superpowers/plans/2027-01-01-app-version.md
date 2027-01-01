# App Version Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every deployed build gets a semantic version from conventional commits, shown in a footer, returned by `/version` and recorded as a GitHub release.

**Architecture:** A small Node package in `release/` computes the version with a `semantic-release` dry run and holds the commit check. The deploy job passes `<version>+<commit>` to the Docker build as `APP_VERSION`, which reaches both the server and the web bundle, and creates the release once the new version answers.

**Tech Stack:** semantic-release 26, commitlint 21, Vite `define`, GitHub Actions, `gh`.

**Spec:** `docs/superpowers/specs/2027-01-01-app-version-design.md`

## Global Constraints

- Everything in the repo is English; texts shown to readers are Czech. The footer is `calm-news <version>`.
- First release `1.0.0`; tags `v1.2.3`; `/version` returns `1.4.2+<commit>` or `local`.
- No version commits to `main`, no `CHANGELOG.md`, no package published.
- Only the deploy job has `contents: write`.
- `release/` needs Node >= 26.13 (semantic-release 26); the web stays on Node 22.
- GitHub Actions are pinned by commit hash, as in the existing workflow.
- Docker image tags stay the plain commit hash: `+` is not allowed in them.

## Review Focus

- `feat!:` must raise the major version; the default preset silently ignores it (Task 2).
- `main` moved on during CI: keep the last version, do not fail the deployment (Task 2).
- A merge with only docs or chores: same number, no second release (Task 2).
- An empty `APP_VERSION`: the footer shows `local`, not a bare "calm-news" (Task 1).
- A pull request title with shell characters must not be executed by CI (Task 3, passed through `env`).

---

### Task 1: Footer with the version

**Files:**
- Create: `web/src/version.ts`, `web/src/version.test.ts`
- Modify: `web/vite.config.ts`, `web/src/components/Layout.tsx`, `Dockerfile`, `web/src/App.test.tsx`, `web/e2e/reader.spec.ts`

**Interfaces:**
- Produces: the Docker build argument `APP_VERSION` (`<version>+<commit>`, default `local`) reaches the web bundle; `displayVersion(build: string | undefined): string`.

- [ ] **Step 1: Write the failing tests**

`web/src/version.test.ts`:

```ts
test('shows the version without the commit', () => expect(displayVersion('1.4.2+abc123')).toBe('1.4.2'))
test.each([undefined, '', 'local'])('shows a build without a version as local (%s)', (build) =>
  expect(displayVersion(build)).toBe('local'))
```

`web/src/App.test.tsx`:

```tsx
test.each(['/', '/nastaveni', '/neexistuje'])('%s ends with the version of the app', async (path) => {
  open(path, { 'GET /api/events': [200, [event]], 'GET /api/profile': [200, profile] })
  expect(await screen.findByText('calm-news local')).toBeTruthy()
})
```

- [ ] **Step 2: Run `npm test` in `web/`.** Expected: FAIL, `./version` does not exist and the text is missing.

- [ ] **Step 3: Implement**

- `web/src/version.ts`: `displayVersion` as above. No imports, because `vite.config.ts` uses it too.
- `web/vite.config.ts`: `define: { __APP_VERSION__: JSON.stringify(displayVersion(process.env.APP_VERSION)) }`. Dropping the commit here keeps the bundle identical when only the commit changes.
- `web/src/components/Layout.tsx`: `declare const __APP_VERSION__: string`, and after `<main>` a `<footer>` with the single string `` {`calm-news ${__APP_VERSION__}`} ``, classes `mt-16 text-center text-xs text-slate`.
- `Dockerfile`, `web` stage, just before `RUN npm run build`: `ARG APP_VERSION=local` and `ENV APP_VERSION=$APP_VERSION`. The final stage keeps its own `ARG`.

- [ ] **Step 4: Run `npm test` and `npm run build` in `web/`.** Expected: PASS.

- [ ] **Step 5: Cover it end to end.** In `web/e2e/reader.spec.ts`, after the first `toHaveURL('/')`:

```ts
await expect(page.getByText(/^calm-news (local|\d+\.\d+\.\d+)$/)).toBeVisible()
```

- [ ] **Step 6: Check the image**

Run: `docker build --build-arg APP_VERSION=1.4.2+abc -t calm-news:version-check . && docker run --rm --entrypoint sh calm-news:version-check -c 'echo $AppVersion; grep -l "1\.4\.2" wwwroot/assets/*.js'`
Expected: `1.4.2+abc` and one file name. Then run the e2e test against `docker compose up --build`.

- [ ] **Step 7: Commit** `feat: show the app version in a footer`

### Task 2: Compute the version

**Files:**
- Create: `release/package.json`, `release/package-lock.json`, `release/nextVersion.mjs`, `release/main.mjs`, `release/nextVersion.test.mjs`
- Modify: `.gitignore` if it does not cover `release/node_modules`

**Interfaces:**
- Produces: `nextVersion({ cwd, env, repositoryUrl }): Promise<{ version: string, notes: string | null }>`; `notes` is `null` when there is nothing to release.
- Produces: `node release/main.mjs <notes-file>`, run from the repo root. Appends `version=<version>` and `release=true|false` to `$GITHUB_OUTPUT` and writes the notes file only when releasing.

- [ ] **Step 1: Create the package.** Private, `"type": "module"`, `"engines": { "node": ">=26.13" }`, `"test": "node --test"`. Dev dependencies `semantic-release@^26.0.3`, `conventional-changelog-conventionalcommits@^10.4.3`, `@commitlint/cli@^21.3.0`, `@commitlint/config-conventional@^21.3.0`.

- [ ] **Step 2: Write the failing tests** in `release/nextVersion.test.mjs`. Each creates a bare repository and a clone on `main` in a temporary directory, with empty commits. Pass `env` with only `PATH`, `HOME` and the git author variables; otherwise the CI variables of a pull request make semantic-release refuse.

| Test | History | Expected |
|---|---|---|
| first release | `feat: a` | `1.0.0`, notes contain `a` |
| fix raises the patch | `v1.0.0`, `fix: b` | `1.0.1` |
| feature raises the minor | `v1.0.0`, `fix: b`, `feat: c` | `1.1.0` |
| breaking change raises the major | `v1.0.0`, `feat!: d` | `2.0.0` |
| commits behind a merge commit count | `v1.0.0`, branch with `feat: c` merged with `--no-ff` and the message `Merge pull request #1 from x/y` | `1.1.0` |
| docs release nothing | `v1.0.0`, `docs: e` | `1.0.0`, notes `null` |
| main has moved on | `v1.0.0`, `feat: c`, remote has one more commit | `1.0.0`, notes `null` |
| main has moved on before the first release | `feat: a`, remote has one more commit | `0.0.0`, notes `null` |

- [ ] **Step 3: Run `npm test` in `release/` with Node 26.** Expected: FAIL, the module does not exist.

- [ ] **Step 4: Implement `nextVersion`.** Call the `semantic-release` API with `dryRun: true`, `branches: ['main']`, `tagFormat: 'v${version}'`, and the plugins `@semantic-release/commit-analyzer` and `@semantic-release/release-notes-generator`, both with `preset: 'conventionalcommits'`. This replaces the default npm and GitHub plugins. When it returns `false`, take the version from `git describe --tags --abbrev=0 --match 'v*'`, or `0.0.0` if no tag exists (check with `git tag --list 'v*'`, so that other git errors still fail). Errors from semantic-release propagate and fail the job.

- [ ] **Step 5: Implement `main.mjs`** as specified above, with `cwd: process.cwd()`, `env: process.env` and `repositoryUrl` from `${GITHUB_SERVER_URL}/${GITHUB_REPOSITORY}`. Fail with a clear message if an argument or variable is missing.

- [ ] **Step 6: Run `npm test`.** Expected: 8 tests PASS.

- [ ] **Step 7: Commit** `ci: compute the version from conventional commits`

### Task 3: Check commits, deploy and release

**Files:**
- Create: `release/commitlint.config.mjs`
- Modify: `.github/workflows/ci.yml`, `docs/operations.md`, `docs/infrastructure.html`, `README.md`

**Interfaces:**
- Consumes: `APP_VERSION` from Task 1; `release/main.mjs` from Task 2.

- [ ] **Step 1: Configure commitlint.** Extend `@commitlint/config-conventional`; switch off `body-max-line-length` and `footer-max-line-length`.

- [ ] **Step 2: Check it locally in `release/`**

Run: `npx commitlint --from 0071ee9 --to HEAD` — expected: exit code 0.
Run: `echo 'add footer' | npx commitlint` — expected: exit code 1, `type-empty`.

- [ ] **Step 3: Add the job `release-tools`** to `ci.yml`, in the style of the job `web`: working directory `release`, Node 26, checkout with `fetch-depth: 0`, then `npm ci --ignore-scripts`, `npm test` and, only for pull requests:

```yaml
      - if: github.event_name == 'pull_request'
        env:
          BASE: ${{ github.event.pull_request.base.sha }}
          HEAD: ${{ github.event.pull_request.head.sha }}
          TITLE: ${{ github.event.pull_request.title }}
        run: |
          npx commitlint --from "$BASE" --to "$HEAD" --verbose
          printf '%s\n' "$TITLE" | npx commitlint --verbose
```

- [ ] **Step 4: Change the job `deploy`:** add `release-tools` to `needs`, set `contents: write`, check out with `fetch-depth: 0`, set up Node 26 the same way, and before `azure/login`:

```yaml
      - run: npm ci --ignore-scripts
        working-directory: release
      - id: version
        env: { GITHUB_TOKEN: "${{ github.token }}" }
        run: node release/main.mjs "$RUNNER_TEMP/notes.md"
```

Add the job-level variable `COMMIT: ${{ github.sha }}`. Build with `--build-arg APP_VERSION=${{ steps.version.outputs.version }}+$COMMIT`, and compare `/version` with the same value in the waiting step. `IMAGE` stays as it is. The last step:

```yaml
      - if: steps.version.outputs.release == 'true'
        env:
          GH_TOKEN: ${{ github.token }}
          TAG: v${{ steps.version.outputs.version }}
        run: gh release create "$TAG" --target "$COMMIT" --title "$TAG" --notes-file "$RUNNER_TEMP/notes.md"
```

- [ ] **Step 5: Validate the workflow.** Run: `docker run --rm -v "$PWD":/repo -w /repo rhysd/actionlint:latest`. Expected: no output.

- [ ] **Step 6: Document.** `docs/operations.md`, section Deployment: what raises which number, that docs and chores keep it, that the release appears after the deployment, and where to see the running version (footer, `/version`). `docs/infrastructure.html`: one sentence in "How a change gets to Azure". `README.md`: one line that commits and pull request titles follow Conventional Commits and CI checks them.

- [ ] **Step 7: Run the full checks** in parallel: `dotnet test`, `npm test` in `web/` and in `release/`. Expected: PASS.

- [ ] **Step 8: Commit** `ci: release a version with every deployment`

- [ ] **Step 9: After the merge** (the owner merges), check that the release `v1.0.0` exists, `/version` returns `1.0.0+<commit>` and the footer shows `calm-news 1.0.0`.

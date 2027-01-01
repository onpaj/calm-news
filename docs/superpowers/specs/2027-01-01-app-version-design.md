# App version — design

Date: 2027-01-01. Status: approach and design approved by the owner on 2027-01-01.

## Intent

Every deployed build has a semantic version derived from conventional commits, and readers see it in
a footer. Until now a build was identified only by its commit hash at `/version`.

## Goals

- The version follows from the commits; nobody edits a number by hand.
- Every page shows the version the reader is actually running.
- Every released version has a git tag and a GitHub release with notes.

## Non-goals

- No version commits to `main`, no `CHANGELOG.md`, no npm or NuGet package.
- No separate version of the local worker or the evaluation tool.

## Anti-goals

- A tag for a version that was never deployed successfully.
- A deployment check that passes while the old container is still answering.

## Approaches

1. **Release automatically on every merge to `main` (chosen by the owner).** Matches the deployment,
   which already runs on every merge. Costs many small releases.
2. **A release pull request.** Groups changes, but everything merged before it would be live without
   a version.
3. **A number edited by hand.** No tooling, but it drifts from what is deployed.

## Design

**Number.** `semantic-release` computes it from the commits since the last tag: `fix` and `perf` raise
the patch, `feat` the minor, a breaking change the major. Other types release nothing, and the build
keeps the last version. The first release is `1.0.0`. Tags have the form `v1.2.3`.

**Release.** The deploy job computes the version before building the image, and creates the tag and
the GitHub release only after the new version answers. Only this job may write repository contents.

**Footer.** One quiet line, `calm-news 1.4.2`, at the end of every page. The number is built into the
web bundle, because the installed app can run from its cache while the server is already newer. Builds
outside the deployment show `calm-news local`.

**`/version`.** Returns `1.4.2+<commit>`, or `local`. The deployment check compares the whole value,
because a merge that releases nothing keeps the number.

**Commit check.** CI fails a pull request containing a commit that is not conventional: such a commit
would silently release nothing. Merge commits are exempt, and so are reverts with the message written by
git, which release a patch.

## Calls made while writing

- `semantic-release` runs once, as a dry run before the build. The tag and the release are created from
  that result, because a second run could compute something else or refuse after another merge.
- If `main` has already moved on when the version is computed, `semantic-release` refuses. The build then
  keeps the last released version, and the deployment of the newer merge releases both changes.
- Before the first release, such a build shows `0.0.0`.
- The `conventionalcommits` preset is used: the default one ignores `feat!:`.
- The commit check also covers the pull request title, which becomes the commit when squashing.
  Line lengths in commit bodies are not checked.

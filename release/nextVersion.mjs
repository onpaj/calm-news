import { execFileSync } from 'node:child_process'
import semanticRelease from 'semantic-release'

const PRESET = { preset: 'conventionalcommits' }
const UNRELEASED = '0.0.0'

/** The last version released from this commit or its ancestors. */
function lastVersion({ cwd, env }) {
  const git = (...args) => execFileSync('git', args, { cwd, env, encoding: 'utf8' }).trim()
  // Asked first, because describe fails the same way without a tag as on any other error.
  if (!git('tag', '--list', 'v*', '--merged', 'HEAD')) return UNRELEASED
  return git('describe', '--tags', '--abbrev=0', '--match', 'v*').slice(1)
}

/**
 * The version of the current commit, and notes when it should be released.
 * A dry run: the tag and the release are created only after the version has been deployed.
 */
export async function nextVersion({ cwd, env, repositoryUrl }) {
  const result = await semanticRelease(
    {
      dryRun: true,
      branches: ['main'],
      repositoryUrl,
      tagFormat: 'v${version}',
      // Replaces the default list, which would also publish to npm and GitHub.
      plugins: [
        ['@semantic-release/commit-analyzer', PRESET],
        ['@semantic-release/release-notes-generator', PRESET],
      ],
    },
    { cwd, env },
  )

  // Nothing to release, or main has moved on and the deployment of the newer commit releases both.
  if (!result) return { version: lastVersion({ cwd, env }), notes: null }
  return { version: result.nextRelease.version, notes: result.nextRelease.notes }
}

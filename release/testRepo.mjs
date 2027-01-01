import { execFileSync } from 'node:child_process'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { pathToFileURL } from 'node:url'
import { nextVersion } from './nextVersion.mjs'

/** A clone of an empty bare repository, on main. */
export function createRepo(t) {
  const root = mkdtempSync(join(tmpdir(), 'calm-news-release-'))
  t.after(() => rmSync(root, { recursive: true, force: true }))

  const remote = join(root, 'remote.git')
  const cwd = join(root, 'clone')
  // Nothing else from the environment: with the CI variables of a pull request semantic-release refuses.
  const env = {
    PATH: process.env.PATH, HOME: root,
    GIT_AUTHOR_NAME: 'Test', GIT_AUTHOR_EMAIL: 'test@example.com',
    GIT_COMMITTER_NAME: 'Test', GIT_COMMITTER_EMAIL: 'test@example.com',
  }
  const run = (dir, ...args) => execFileSync('git', args, { cwd: dir, env, stdio: 'pipe' })
  run(root, 'init', '--bare', '--initial-branch=main', remote)
  run(root, 'init', '--initial-branch=main', cwd)

  const git = (...args) => run(cwd, ...args)
  git('remote', 'add', 'origin', remote)
  return {
    root, remote, cwd, env, git,
    commit: (message) => git('commit', '--allow-empty', '-m', message),
    push: () => git('push', '--tags', 'origin', 'main'),
    next: () => nextVersion({ cwd, env, repositoryUrl: pathToFileURL(remote).href }),
  }
}

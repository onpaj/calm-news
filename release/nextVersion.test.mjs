import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'
import { pathToFileURL } from 'node:url'
import { nextVersion } from './nextVersion.mjs'

/** A clone of an empty bare repository, on main. */
function createRepo(t) {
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
    git,
    commit: (message) => git('commit', '--allow-empty', '-m', message),
    push: () => git('push', '--tags', 'origin', 'main'),
    next: () => nextVersion({ cwd, env, repositoryUrl: pathToFileURL(remote).href }),
  }
}

/** The same with v1.0.0 released from the first commit. */
function createReleasedRepo(t) {
  const repo = createRepo(t)
  repo.commit('feat: a')
  repo.git('tag', 'v1.0.0')
  return repo
}

/** Pushes one more commit and leaves the clone behind it. */
function moveMainOn(repo) {
  repo.commit('feat: later')
  repo.push()
  repo.git('reset', '--hard', 'HEAD~1')
}

test('first release is 1.0.0', async (t) => {
  const repo = createRepo(t)
  repo.commit('feat: a')
  repo.push()

  const { version, notes } = await repo.next()

  assert.equal(version, '1.0.0')
  assert.match(notes, /^\* a\b/m)
})

for (const [name, messages, expected] of [
  ['fix raises the patch', ['fix: b'], '1.0.1'],
  ['feature raises the minor', ['fix: b', 'feat: c'], '1.1.0'],
  ['breaking change raises the major', ['feat!: d'], '2.0.0'],
]) {
  test(name, async (t) => {
    const repo = createReleasedRepo(t)
    messages.forEach(repo.commit)
    repo.push()

    const { version, notes } = await repo.next()

    assert.equal(version, expected)
    assert.ok(notes)
  })
}

test('commits behind a merge commit count', async (t) => {
  const repo = createReleasedRepo(t)
  repo.git('checkout', '-b', 'feature')
  repo.commit('feat: c')
  repo.git('checkout', 'main')
  repo.git('merge', '--no-ff', '-m', 'Merge pull request #1 from x/y', 'feature')
  repo.push()

  assert.equal((await repo.next()).version, '1.1.0')
})

test('docs release nothing and keep the version', async (t) => {
  const repo = createReleasedRepo(t)
  repo.commit('docs: e')
  repo.push()

  assert.deepEqual(await repo.next(), { version: '1.0.0', notes: null })
})

test('keeps the last version when main has moved on', async (t) => {
  const repo = createReleasedRepo(t)
  repo.commit('feat: c')
  moveMainOn(repo)

  assert.deepEqual(await repo.next(), { version: '1.0.0', notes: null })
})

test('is 0.0.0 when main has moved on before the first release', async (t) => {
  const repo = createRepo(t)
  repo.commit('feat: a')
  moveMainOn(repo)

  assert.deepEqual(await repo.next(), { version: '0.0.0', notes: null })
})

test('is 0.0.0 when only a later commit has been released', async (t) => {
  const repo = createRepo(t)
  repo.commit('feat: a')
  repo.commit('feat: later')
  repo.git('tag', 'v1.0.0')
  repo.push()
  repo.git('reset', '--hard', 'HEAD~1')

  assert.deepEqual(await repo.next(), { version: '0.0.0', notes: null })
})

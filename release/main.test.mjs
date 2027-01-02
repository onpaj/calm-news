import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync } from 'node:fs'
import { basename, join } from 'node:path'
import { test } from 'node:test'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { createRepo } from './testRepo.mjs'

const MAIN = fileURLToPath(new URL('main.mjs', import.meta.url))

/** Runs the script the way the deploy job does. */
function runMain({ root, remote, cwd, env }) {
  const notesFile = join(root, 'notes.md')
  const outputFile = join(root, 'output')
  execFileSync(process.execPath, [MAIN, notesFile], {
    cwd,
    env: {
      ...env,
      GITHUB_OUTPUT: outputFile,
      GITHUB_SERVER_URL: pathToFileURL(root).href,
      GITHUB_REPOSITORY: basename(remote),
    },
    stdio: 'pipe',
  })
  return {
    output: readFileSync(outputFile, 'utf8'),
    notes: existsSync(notesFile) ? readFileSync(notesFile, 'utf8') : null,
  }
}

test('passes a release and its notes to the workflow', (t) => {
  const repo = createRepo(t)
  repo.commit('feat: a')
  repo.push()

  const { output, notes } = runMain(repo)

  assert.equal(output, 'version=1.0.0\nrelease=true\n')
  assert.match(notes, /^\* a\b/m)
})

test('passes the last version and writes no notes when there is nothing to release', (t) => {
  const repo = createRepo(t)
  repo.commit('feat: a')
  repo.git('tag', 'v1.0.0')
  repo.commit('docs: b')
  repo.push()

  assert.deepEqual(runMain(repo), { output: 'version=1.0.0\nrelease=false\n', notes: null })
})

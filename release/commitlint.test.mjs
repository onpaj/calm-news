import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { test } from 'node:test'
import { fileURLToPath } from 'node:url'

const CLI = fileURLToPath(new URL('node_modules/@commitlint/cli/cli.js', import.meta.url))

const isAccepted = (message) => {
  const { status, error } = spawnSync(process.execPath, [CLI], { cwd: import.meta.dirname, input: message })
  if (error) throw error
  return status === 0
}

for (const message of [
  'feat: a',
  'feat!: a',
  'Merge pull request #1 from x/y',
  "Merge branch 'main' into feature",
  'Revert "feat: a"\n\nThis reverts commit 0123456789abcdef0123456789abcdef01234567.',
]) {
  test(`accepts ${JSON.stringify(message)}`, () => assert.ok(isAccepted(message)))
}

for (const message of ['Add a', 'fixup! feat: a', 'v1.2.3', 'Revert "feat: a"']) {
  test(`rejects ${JSON.stringify(message)}`, () => assert.ok(!isAccepted(message)))
}

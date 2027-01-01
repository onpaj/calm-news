// Usage, from the root of the repo: node release/main.mjs <notes-file>
// Adds version and release (true or false) to the outputs of the GitHub Actions step.
import { appendFileSync, writeFileSync } from 'node:fs'
import { nextVersion } from './nextVersion.mjs'

function required(name) {
  const value = process.env[name]
  if (!value) throw new Error(`The environment variable ${name} is missing.`)
  return value
}

const [notesFile] = process.argv.slice(2)
if (!notesFile) throw new Error('Usage: node release/main.mjs <notes-file>')
const outputFile = required('GITHUB_OUTPUT')
const repositoryUrl = `${required('GITHUB_SERVER_URL')}/${required('GITHUB_REPOSITORY')}`

const { version, notes } = await nextVersion({ cwd: process.cwd(), env: process.env, repositoryUrl })
const isRelease = notes !== null
if (isRelease) writeFileSync(notesFile, notes)
appendFileSync(outputFile, `version=${version}\nrelease=${isRelease}\n`)

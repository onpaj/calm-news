import { expect, test } from 'vitest'
import { displayVersion } from './version'

test('shows the version without the commit', () => expect(displayVersion('1.4.2+abc123')).toBe('1.4.2'))

test.each([undefined, '', 'local'])('shows a build without a version as local (%s)', (build) =>
  expect(displayVersion(build)).toBe('local'))

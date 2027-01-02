import { describe, expect, test } from 'vitest'
import { revokedInvite, sentInvite, unsentInvite, usedInvite } from '../../adminTesting'
import { inviteState, isWorking, shortDate, stateLabel } from './inviteState'

const exhaustedInvite = { ...usedInvite, uses: 5 }
const waitingWithoutAddress = { ...unsentInvite, email: null }

describe('state of an invitation', () => {
  test.each([
    ['sent and unused', sentInvite, 'waiting', 'čeká, odesláno 2. 1.', true],
    ['with an address and not sent', unsentInvite, 'waiting', 'čeká, neodesláno', true],
    ['without an address', waitingWithoutAddress, 'waiting', 'čeká', true],
    ['used twice', usedInvite, 'used', 'použito 2/5', true],
    ['used five times', exhaustedInvite, 'exhausted', 'vyčerpáno', false],
    ['revoked', revokedInvite, 'revoked', 'zrušeno', false],
    ['revoked and used up', { ...exhaustedInvite, revokedAt: '2027-01-02T12:00:00Z' }, 'revoked', 'zrušeno', false],
  ])('%s', (_name, invite, state, label, working) => {
    expect(inviteState(invite)).toBe(state)
    expect(stateLabel(invite)).toBe(label)
    expect(isWorking(invite)).toBe(working)
  })

  test('short date has the day and the month', () => {
    expect(shortDate('2026-12-28T12:00:00Z')).toBe('28. 12.')
  })
})

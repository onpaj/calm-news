import type { AdminInvite } from '../../api'

export type InviteState = 'waiting' | 'used' | 'exhausted' | 'revoked'

export function inviteState(invite: AdminInvite): InviteState {
  if (invite.revokedAt !== null) return 'revoked'
  if (invite.uses >= invite.maxUses) return 'exhausted'
  return invite.uses > 0 ? 'used' : 'waiting'
}

/** Whether somebody can still come in through it. */
export function isWorking(invite: AdminInvite) {
  const state = inviteState(invite)
  return state === 'waiting' || state === 'used'
}

export const shortDate = (iso: string) => new Date(iso).toLocaleDateString('cs', { day: 'numeric', month: 'numeric' })

export function stateLabel(invite: AdminInvite) {
  switch (inviteState(invite)) {
    case 'revoked':
      return 'zrušeno'
    case 'exhausted':
      return 'vyčerpáno'
    case 'used':
      return `použito ${invite.uses}/${invite.maxUses}`
    case 'waiting':
      if (invite.email === null) return 'čeká'
      return invite.sentAt === null ? 'čeká, neodesláno' : `čeká, odesláno ${shortDate(invite.sentAt)}`
  }
}

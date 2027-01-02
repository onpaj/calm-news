// Sample data of the admin page, shared by its tests.
import type { AdminInvite, AdminReader } from './api'
import { open, profile, type Reply } from './testSupport'

const invite = (token: string, note: string, part: Partial<AdminInvite> = {}): AdminInvite => ({
  token,
  url: `https://calm.example.cz/pozvanka/${token}`,
  note,
  email: null,
  sentAt: null,
  createdAt: '2027-01-02T12:00:00Z',
  revokedAt: null,
  uses: 0,
  maxUses: 5,
  ...part,
})

export const sentInvite = invite('petr', 'Petr', { email: 'petr@example.cz', sentAt: '2027-01-02T12:00:00Z' })
export const unsentInvite = invite('eva', 'Eva', { email: 'eva@example.cz' })
export const usedInvite = invite('rodice', 'Rodiče', { uses: 2, createdAt: '2026-12-28T12:00:00Z' })
export const revokedInvite = invite('jana', 'Jana', { createdAt: '2026-12-20T12:00:00Z', revokedAt: '2026-12-21T12:00:00Z' })
export const invites = [sentInvite, unsentInvite, usedInvite, revokedInvite]

export const readers: AdminReader[] = [
  { adminId: 'a1', name: 'Ondra', createdAt: '2027-01-01T12:00:00Z', isAdmin: true, inviteToken: null, inviteNote: null },
  { adminId: 'a2', name: 'Petr', createdAt: '2027-01-02T12:00:00Z', isAdmin: false, inviteToken: 'petr', inviteNote: 'Petr' },
  { adminId: 'a3', name: '', createdAt: '2026-12-29T12:00:00Z', isAdmin: false, inviteToken: null, inviteNote: null },
]

/** Opens the admin page as an admin, with both lists answered. Given routes replace or add to these. */
export function openAdmin(routes: Parameters<typeof open>[1] = {}) {
  const ok = (body: unknown): Reply => [200, body]
  return open('/admin', {
    'GET /api/profile': ok({ ...profile, isAdmin: true }),
    'GET /api/admin/invites': ok(invites),
    'GET /api/admin/profiles': ok(readers),
    ...routes,
  })
}

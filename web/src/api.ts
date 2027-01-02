export type Verdict = 'confirmed' | 'single_source' | 'developing' | 'disputed' | 'misleading' | 'likely_false'
export type ClaimStatus = 'confirmed' | 'reported' | 'disputed' | 'speculation'

export type KeywordKind = 'topic' | 'person' | 'org' | 'place'

export interface Keyword {
  text: string
  kind: KeywordKind
}

export interface EventImage {
  url: string
  source: string
  articleUrl: string
}

export interface EventSummary {
  id: number
  title: string
  summary: string
  category: string
  significance: number
  sensationalism: number
  negativity: number
  sourceCount: number
  articleCount: number
  verdict: Verdict | null
  lastArticleAt: string
  isRead: boolean
  /** The keywords that "more" and "less" would move. */
  topics: string[]
  /** Missing in lists cached before photos were added. */
  image?: EventImage | null
}

export interface Claim {
  text: string
  status: ClaimStatus
  sources: string[]
}

/** The detail of an event comes without its topics. */
export interface EventDetail extends Omit<EventSummary, 'topics'> {
  /** Missing in details cached before keywords were added. */
  keywords?: Keyword[]
  review: {
    claims: Claim[]
    context: string
    unknowns: string
    primarySourceUrl: string | null
    hypeScore: number
    confidence: 'low' | 'medium' | 'high'
    sources: string[]
    createdAt: string
  } | null
  articles: { title: string; url: string; source: string; publishedAt: string }[]
}

export interface Thresholds {
  minSignificance: number
  maxSensationalism: number
  maxNegativity: number
  categories: Record<string, number>
  /** Category keys in the reader's order; the missing ones follow in the default order. */
  categoryOrder: string[]
}

export interface Profile {
  name: string
  thresholds: Thresholds
  digestEmail: string | null
  digestHour: number
  accessKey: string
  /** Sent only by the server, which ignores it when the profile is saved. */
  isAdmin?: boolean
}

export interface AdminInvite {
  token: string
  url: string
  note: string
  email: string | null
  sentAt: string | null
  createdAt: string
  revokedAt: string | null
  uses: number
  maxUses: number
  /** Only after an action that tried to send the e-mail. */
  isSent?: boolean
}

export interface AdminReader {
  adminId: string
  name: string
  createdAt: string
  isAdmin: boolean
  inviteToken: string | null
  inviteNote: string | null
}

export interface TopicLevel {
  keyword: string
  level: number
}

export type Direction = 'more' | 'less'

export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message)
  }
}

async function request<T>(path: string, method = 'GET', body?: unknown): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, {
      method,
      headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(0, 'Nejde se spojit se serverem. Zkontroluj připojení a zkus to znovu.')
  }

  if (!response.ok) {
    // Only validation messages are written for people.
    const message = response.status === 400 ? ((await response.json().catch(() => null)) as unknown) : null
    throw new ApiError(response.status, typeof message === 'string' ? message : 'Server teď neodpovídá správně. Zkus to za chvíli znovu.')
  }

  return (response.status === 204 ? undefined : await response.json()) as T
}

/** The service worker can answer with a list it cached before events had topics. */
type ListedEvent = Omit<EventSummary, 'topics'> & { topics?: string[] }

const withTopics = (event: ListedEvent): EventSummary => ({ ...event, topics: event.topics ?? [] })

export const api = {
  events: async ({ q, category, includeRead }: { q: string; category: string; includeRead: boolean }) => {
    const params = { q, category, includeRead: includeRead ? 'true' : '' }
    const query = new URLSearchParams(Object.entries(params).filter(([, value]) => value !== ''))
    const events = await request<ListedEvent[]>(`/api/events${query.size > 0 ? `?${query}` : ''}`)
    return events.map(withTopics)
  },
  event: (id: string) => request<EventDetail>(`/api/events/${encodeURIComponent(id)}`),
  markRead: (id: number, verdict: Verdict | null) => request<void>(`/api/events/${id}/read`, 'PUT', { verdict }),
  markUnread: (id: number) => request<void>(`/api/events/${id}/read`, 'DELETE'),
  prefer: (id: number, direction: Direction) => request<TopicLevel[]>(`/api/events/${id}/preference`, 'POST', { direction }),
  profile: () => request<Profile>('/api/profile'),
  saveProfile: (profile: Profile) => request<Profile>('/api/profile', 'PUT', profile),
  deleteProfile: () => request<void>('/api/profile', 'DELETE'),
  topics: () => request<TopicLevel[]>('/api/profile/topics'),
  forgetTopic: (keyword: string) => request<void>(`/api/profile/topics?keyword=${encodeURIComponent(keyword)}`, 'DELETE'),
  forgetAllTopics: () => request<void>('/api/profile/topics', 'DELETE'),
  acceptInvite: (token: string) => request<Profile>(`/api/invites/${encodeURIComponent(token)}/accept`, 'POST'),
  openProfile: (key: string) => request<Profile>(`/api/profile/open/${encodeURIComponent(key)}`, 'POST'),
  admin: {
    invites: () => request<AdminInvite[]>('/api/admin/invites'),
    readers: () => request<AdminReader[]>('/api/admin/profiles'),
    createInvite: (note: string, email: string) => request<AdminInvite>('/api/admin/invites', 'POST', { note, email }),
    sendInvite: (token: string) => request<AdminInvite>(`/api/admin/invites/${encodeURIComponent(token)}/send`, 'POST'),
    revokeInvite: (token: string) => request<void>(`/api/admin/invites/${encodeURIComponent(token)}`, 'DELETE'),
    removeReader: (adminId: string, revokeInvite: boolean) =>
      request<void>(`/api/admin/profiles/${encodeURIComponent(adminId)}?revokeInvite=${revokeInvite}`, 'DELETE'),
  },
}

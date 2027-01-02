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
  /** Missing in lists cached before photos were added. */
  image?: EventImage | null
}

export interface Claim {
  text: string
  status: ClaimStatus
  sources: string[]
}

export interface EventDetail extends EventSummary {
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
}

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

export const api = {
  events: ({ q, category, includeRead }: { q: string; category: string; includeRead: boolean }) => {
    const params = { q, category, includeRead: includeRead ? 'true' : '' }
    const query = new URLSearchParams(Object.entries(params).filter(([, value]) => value !== ''))
    return request<EventSummary[]>(`/api/events${query.size > 0 ? `?${query}` : ''}`)
  },
  event: (id: string) => request<EventDetail>(`/api/events/${encodeURIComponent(id)}`),
  markRead: (id: number, verdict: Verdict | null) => request<void>(`/api/events/${id}/read`, 'PUT', { verdict }),
  markUnread: (id: number) => request<void>(`/api/events/${id}/read`, 'DELETE'),
  profile: () => request<Profile>('/api/profile'),
  saveProfile: (profile: Profile) => request<Profile>('/api/profile', 'PUT', profile),
  deleteProfile: () => request<void>('/api/profile', 'DELETE'),
  acceptInvite: (token: string) => request<Profile>(`/api/invites/${encodeURIComponent(token)}/accept`, 'POST'),
  openProfile: (key: string) => request<Profile>(`/api/profile/open/${encodeURIComponent(key)}`, 'POST'),
}

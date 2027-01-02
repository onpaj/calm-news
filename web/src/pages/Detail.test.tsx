import { cleanup, render, screen, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router'
import { afterEach, expect, test, vi } from 'vitest'
import type { EventDetail } from '../api'
import { Detail } from './Detail'

const event: EventDetail = {
  id: 7, title: 'Brusel prověřuje sociální sítě', summary: 'Shrnutí.', category: 'world_politics',
  significance: 6.2, sensationalism: 3, negativity: 5.25, sourceCount: 3, articleCount: 4,
  verdict: 'confirmed', lastArticleAt: '2027-01-04T05:00:00Z', isRead: false, review: null, articles: [],
  keywords: [
    { text: 'Donald Trump', kind: 'person' },
    { text: 'DSA', kind: 'org' },
    { text: 'USA', kind: 'place' },
    { text: 'komunismus', kind: 'topic' },
  ],
}

async function open(detail: EventDetail) {
  vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(detail))))
  render(
    <MemoryRouter initialEntries={['/udalost/7']}>
      <Routes>
        <Route path="/udalost/:id" element={<Detail />} />
      </Routes>
    </MemoryRouter>,
  )
  await screen.findByRole('heading', { name: detail.title })
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

test('detail shows the three scores in words', async () => {
  await open(event)

  expect(screen.getByText('Významnost 6,2 z 10')).toBeTruthy()
  expect(screen.getByText('Míra senzace 3 z 10')).toBeTruthy()
  expect(screen.getByText('Míra negativity 5,3 z 10')).toBeTruthy()
})

test('detail lists keywords with their kind', async () => {
  await open(event)

  const list = screen.getByRole('list', { name: 'Klíčová slova' })
  expect(within(list).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
    'Osoba: Donald Trump', 'Organizace: DSA', 'Místo: USA', 'Téma: komunismus',
  ])
  expect(within(list).queryByRole('link')).toBeNull()
})

test.each([[[]], [undefined]])('detail without keywords (%j) has no keyword row', async (keywords) => {
  await open({ ...event, keywords })

  expect(screen.queryByRole('list', { name: 'Klíčová slova' })).toBeNull()
})

test('detail explains the context before the claims', async () => {
  await open({
    ...event,
    review: {
      claims: [{ text: 'Komise si vyžádala dokumenty.', status: 'confirmed', sources: [] }],
      context: 'Nařízení platí od roku 2024.', unknowns: 'Výsledek prověrky.', primarySourceUrl: null,
      hypeScore: 2, confidence: 'high', sources: [], createdAt: '2027-01-04T05:10:00Z',
    },
  })

  expect(screen.getAllByRole('heading', { level: 2 }).map((heading) => heading.textContent)).toEqual([
    'Souvislosti', 'Co je doložené a co ne', 'Co se zatím neví', 'Kdo o tom píše',
  ])
})

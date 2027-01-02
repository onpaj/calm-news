import { useEffect, useRef, useState } from 'react'
import { categoryLabel } from '../labels'

/** A section whose top is above this line counts as being read. A little below the place where a jump puts it. */
const READING_LINE_PX = 120
/** Scroll positions may be fractions of a pixel. */
const ROUNDING_PX = 1

interface Jump {
  category: string
  /** Where the page stopped. */
  scrollY: number
}

/** An unknown category has an empty key. */
export const sectionId = (category: string) => `kategorie-${category || 'ostatni'}`

const sectionOf = (category: string) => document.getElementById(sectionId(category))

function categoryBeingRead(categories: string[]): string | undefined {
  const isAtEnd = window.scrollY > 0 && window.scrollY + window.innerHeight >= document.documentElement.scrollHeight - ROUNDING_PX
  if (isAtEnd) return categories.at(-1)
  const hasStarted = (category: string) => (sectionOf(category)?.getBoundingClientRect().top ?? Infinity) <= READING_LINE_PX
  return categories.findLast(hasStarted) ?? categories[0]
}

/** Jumps to the sections of the overview. Lies in the space left of them, so its parent has to be positioned. */
export function CategoryNav({ categories }: { categories: string[] }) {
  const [current, setCurrent] = useState(categories[0])
  const jumpRef = useRef<Jump | undefined>(undefined)
  const navRef = useRef<HTMLElement>(null)

  // After every render, because an event marked as read moves the sections without scrolling.
  useEffect(() => {
    const update = () => {
      const jump = jumpRef.current
      // A short section near the end cannot reach the top, so the chosen one counts until the reader scrolls.
      const isStillThere = jump && categories.includes(jump.category) && Math.abs(window.scrollY - jump.scrollY) <= ROUNDING_PX
      if (!isStillThere) jumpRef.current = undefined
      setCurrent(isStillThere ? jump.category : categoryBeingRead(categories))
    }
    update()
    window.addEventListener('scroll', update, { passive: true })
    window.addEventListener('resize', update)
    return () => {
      window.removeEventListener('scroll', update)
      window.removeEventListener('resize', update)
    }
  })

  // In a low window the list scrolls by itself. Not scrollIntoView, which could move the page too.
  useEffect(() => {
    const nav = navRef.current
    const button = nav?.querySelector<HTMLElement>('[aria-current]')
    if (nav && button) nav.scrollTop = button.offsetTop - nav.clientHeight / 2
  }, [current])

  const jumpTo = (category: string) => {
    const section = sectionOf(category)
    if (!section) return
    section.scrollIntoView()
    section.querySelector('h2')?.focus({ preventScroll: true })
    jumpRef.current = { category, scrollY: window.scrollY }
    setCurrent(category)
  }

  // The height leaves room for the footer of the page, which would otherwise push the list out of view at the end.
  return (
    <div className="absolute inset-y-0 right-full mr-12 hidden w-40 lg:block">
      <nav ref={navRef} aria-label="Přejít na kategorii" className="sticky top-8 max-h-[calc(100vh-12rem)] overflow-y-auto text-sm">
        <ul>
          {categories.map((category) => (
            <li key={category}>
              <button
                type="button"
                aria-current={category === current ? 'true' : undefined}
                onClick={() => jumpTo(category)}
                className="w-full border-l-2 border-line py-1.5 pl-3 text-left text-slate focus-visible:-outline-offset-2! hover:text-ink aria-[current]:border-deep aria-[current]:font-semibold aria-[current]:text-deep"
              >
                {categoryLabel(category)}
              </button>
            </li>
          ))}
        </ul>
      </nav>
    </div>
  )
}

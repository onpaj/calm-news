import type { Announcements, UniqueIdentifier } from '@dnd-kit/core'
import { CATEGORIES } from '../labels'

export const DRAG_INSTRUCTIONS =
  'Mezerníkem nebo Enterem kategorii zvedneš, šipkami nahoru a dolů ji přesuneš a stejnou klávesou položíš. Escape přesun zruší.'

export const movedText = (key: string, index: number, count: number) => `${CATEGORIES[key]}: přesunuto na ${index + 1}. místo z ${count}.`

/** What a screen reader says while a category is being dragged. */
export function announcementsFor(order: string[]): Announcements {
  const nameOf = (id: UniqueIdentifier) => CATEGORIES[id]
  const placeOf = (id: UniqueIdentifier) => order.indexOf(String(id)) + 1
  const staysText = (id: UniqueIdentifier) => `${nameOf(id)}: přesun zrušen, zůstává na ${placeOf(id)}. místě z ${order.length}.`
  const pickedUpText = (id: UniqueIdentifier) => `${nameOf(id)}: zvednuto, ${placeOf(id)}. místo z ${order.length}.`
  return {
    onDragStart: ({ active }) => pickedUpText(active.id),
    onDragOver: ({ active, over }) => {
      if (!over) return undefined
      // Right after the start the category is over its own place, which would replace the first announcement.
      if (over.id === active.id) return pickedUpText(active.id)
      return `${nameOf(active.id)}: ${placeOf(over.id)}. místo z ${order.length}.`
    },
    onDragEnd: ({ active, over }) => (over ? movedText(String(active.id), placeOf(over.id) - 1, order.length) : staysText(active.id)),
    onDragCancel: ({ active }) => staysText(active.id),
  }
}

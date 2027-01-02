import { CATEGORIES } from './labels'

/** Listed keys first, then the rest of CATEGORIES in its own order. Unknown keys are dropped. */
export const fullOrder = (preferred: string[]): string[] => {
  const all = Object.keys(CATEGORIES)
  return [...new Set([...preferred.filter((key) => all.includes(key)), ...all])]
}

/** A new array with `key` at `index`. Unchanged for an unknown key and for a place outside the list. */
export const moveTo = (order: string[], key: string, index: number): string[] => {
  if (!order.includes(key) || index < 0 || index >= order.length) return order
  const others = order.filter((item) => item !== key)
  return [...others.slice(0, index), key, ...others.slice(index)]
}

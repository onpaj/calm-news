import { expect, test } from 'vitest'
import { fullOrder, move } from './categoryOrder'
import { CATEGORIES } from './labels'

test('full order puts the chosen categories first and keeps every category once', () => {
  const rest = Object.keys(CATEGORIES).filter((key) => key !== 'sport')
  expect(fullOrder(['sport'])).toEqual(['sport', ...rest])
})

test('full order ignores a category that no longer exists', () => {
  const order = fullOrder(['horoskopy', 'sport'])
  expect(order[0]).toBe('sport')
  expect(order).not.toContain('horoskopy')
})

test('move swaps a category with its neighbour and does not change the input', () => {
  const order = Object.freeze(['a', 'b', 'c']) as string[]
  expect(move(order, 'b', -1)).toEqual(['b', 'a', 'c'])
  expect(move(order, 'b', 1)).toEqual(['a', 'c', 'b'])
  expect(order).toEqual(['a', 'b', 'c'])
})

test('move at either end changes nothing', () => {
  expect(move(['a', 'b'], 'a', -1)).toEqual(['a', 'b'])
  expect(move(['a', 'b'], 'b', 1)).toEqual(['a', 'b'])
})

test('moving a category that is not in the order changes nothing', () => {
  expect(move(['a', 'b'], 'x', 1)).toEqual(['a', 'b'])
})

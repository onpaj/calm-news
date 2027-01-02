import { expect, test } from 'vitest'
import { fullOrder, moveTo } from './categoryOrder'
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

test('move puts a category at the given place and does not change the input', () => {
  const order = Object.freeze(['a', 'b', 'c', 'd']) as string[]
  expect(moveTo(order, 'c', 0)).toEqual(['c', 'a', 'b', 'd'])
  expect(moveTo(order, 'b', 3)).toEqual(['a', 'c', 'd', 'b'])
  expect(order).toEqual(['a', 'b', 'c', 'd'])
})

test.each([-1, 2])('move to place %i outside the list changes nothing', (index) => {
  expect(moveTo(['a', 'b'], 'a', index)).toEqual(['a', 'b'])
})

test('moving a category that is not in the order changes nothing', () => {
  expect(moveTo(['a', 'b'], 'x', 1)).toEqual(['a', 'b'])
})

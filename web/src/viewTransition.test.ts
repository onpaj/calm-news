import { afterEach, expect, test, vi } from 'vitest'
import { withTransition } from './viewTransition'

function support(isMotionReduced: boolean) {
  const start = vi.fn((change: () => void) => {
    change()
    return { ready: Promise.reject(new Error('skipped')) }
  })
  Object.assign(document, { startViewTransition: start })
  vi.stubGlobal('matchMedia', () => ({ matches: isMotionReduced }))
  return start
}

afterEach(() => {
  Reflect.deleteProperty(document, 'startViewTransition')
  vi.unstubAllGlobals()
})

test('change is made without support for transitions', () => {
  const change = vi.fn()
  withTransition(change)
  expect(change).toHaveBeenCalledOnce()
})

test.each([
  ['animated', false, 1],
  ['not animated with reduced motion', true, 0],
])('change is %s', (_name, isMotionReduced, transitions) => {
  const start = support(isMotionReduced)
  const change = vi.fn()
  withTransition(change)
  expect(change).toHaveBeenCalledOnce()
  expect(start).toHaveBeenCalledTimes(transitions)
})

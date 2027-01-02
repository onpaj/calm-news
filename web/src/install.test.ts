import { act, cleanup, renderHook } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { DIALOG_SHOWN_KEY, LINE_HIDDEN_KEY, dialogOpened, getInstall, hideLine, requestInstall, startInstall, useInstall } from './install'
import { ANDROID, IPHONE, MAC, fireInstallEvent, useDevice } from './installTesting'

let stop = () => {}
const start = () => {
  stop()
  stop = startInstall()
}

afterEach(() => {
  cleanup()
  stop()
  localStorage.clear()
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

test.each([
  ['iPhone', IPHONE, 5, 'instructions'],
  ['iPad that reports itself as a Mac', MAC, 5, 'instructions'],
  ['Mac', MAC, 0, 'unavailable'],
  ['Android before the install event', ANDROID, 5, 'unavailable'],
])('state on %s', (_, userAgent, touchPoints, state) => {
  useDevice(userAgent, touchPoints)
  start()
  expect(getInstall().state).toBe(state)
})

test('keeps an install event fired before anything subscribes', () => {
  useDevice(ANDROID, 5)
  start()
  const event = fireInstallEvent()
  expect(getInstall().state).toBe('prompt')
  expect(event.defaultPrevented).toBe(true)
})

test('leaves the install event to a desktop browser', () => {
  useDevice(MAC)
  start()
  const event = fireInstallEvent()
  expect(getInstall().state).toBe('unavailable')
  expect(event.defaultPrevented).toBe(false)
})

test('installed app offers nothing', () => {
  useDevice(IPHONE, 5)
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: query === '(display-mode: standalone)' }))
  start()
  expect(getInstall().state).toBe('unavailable')
})

test('app opened from the iPhone home screen offers nothing', () => {
  vi.stubGlobal('navigator', { userAgent: IPHONE, maxTouchPoints: 5, standalone: true })
  start()
  expect(getInstall().state).toBe('unavailable')
})

test('install event is used once', async () => {
  useDevice(ANDROID, 5)
  start()
  const prompt = vi.fn(() => Promise.resolve())
  fireInstallEvent(prompt)
  await requestInstall()
  await requestInstall()
  expect(prompt).toHaveBeenCalledTimes(1)
  expect(getInstall().state).toBe('unavailable')
})

test('asking to install without an event keeps the instructions', async () => {
  useDevice(IPHONE, 5)
  start()
  await requestInstall()
  expect(getInstall().state).toBe('instructions')
})

test('a refused system dialog does not throw', async () => {
  useDevice(ANDROID, 5)
  start()
  fireInstallEvent(() => Promise.reject(new Error('refused')))
  await expect(requestInstall()).resolves.toBeUndefined()
  expect(getInstall().state).toBe('unavailable')
})

test('installing withdraws the offer', () => {
  useDevice(ANDROID, 5)
  start()
  const prompt = vi.fn(() => Promise.resolve())
  fireInstallEvent(prompt)
  expect(getInstall().state).toBe('prompt')

  window.dispatchEvent(new Event('appinstalled'))
  void requestInstall()

  expect(getInstall().state).toBe('unavailable')
  expect(prompt).not.toHaveBeenCalled()
})

const writeInAnotherTab = (key: string, newValue: string | null) => window.dispatchEvent(new StorageEvent('storage', { key, newValue }))

test.each([DIALOG_SHOWN_KEY, LINE_HIDDEN_KEY])('withdraws the offer when another tab writes %s', (key) => {
  start()
  expect(getInstall().offer).toBe('dialog')

  writeInAnotherTab(key, '1')

  expect(getInstall().offer).toBe('none')
})

test('keeps the offer when another tab removes a flag or writes something else', () => {
  start()

  writeInAnotherTab(DIALOG_SHOWN_KEY, null)
  writeInAnotherTab('unrelated', '1')

  expect(getInstall().offer).toBe('dialog')
})

test('stopping removes the listeners and resets the store', () => {
  useDevice(ANDROID, 5)
  start()
  stop()
  const event = fireInstallEvent()
  expect(getInstall()).toEqual({ state: 'unavailable', offer: 'none' })
  expect(event.defaultPrevented).toBe(false)
})

test('a subscribed component follows the store', () => {
  useDevice(ANDROID, 5)
  start()
  const { result } = renderHook(useInstall)
  fireInstallEvent()
  expect(result.current.state).toBe('prompt')
  act(() => dialogOpened())
  expect(result.current.offer).toBe('none')
})

test('offer goes from dialog to line to nothing over three visits', () => {
  start()
  expect(getInstall().offer).toBe('dialog')
  dialogOpened()
  expect(getInstall().offer).toBe('none')
  expect(localStorage.getItem(DIALOG_SHOWN_KEY)).not.toBeNull()

  start()
  expect(getInstall().offer).toBe('line')
  hideLine()
  expect(getInstall().offer).toBe('none')
  expect(localStorage.getItem(LINE_HIDDEN_KEY)).not.toBeNull()

  start()
  expect(getInstall().offer).toBe('none')
})

test('offers nothing when storage is blocked', () => {
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
    throw new DOMException('blocked', 'SecurityError')
  })
  start()
  expect(getInstall().offer).toBe('none')
  expect(() => dialogOpened()).not.toThrow()
  expect(() => hideLine()).not.toThrow()
})

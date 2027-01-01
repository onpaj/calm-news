import { afterEach, beforeEach, expect, test, vi } from 'vitest'
import { applyUpdate, CHECK_INTERVAL_MS, getHasUpdate, startUpdates } from './update'
import { FakeRegistration, FakeWorker, removeServiceWorker, stubServiceWorker } from './updateTesting'

let registration: FakeRegistration
let stop = () => {}
const reload = vi.fn()

const start = async () => {
  const register = stubServiceWorker(() => Promise.resolve(registration))
  stop = startUpdates(reload)
  await vi.advanceTimersByTimeAsync(0)
  return register
}

const changeVisibility = (state: DocumentVisibilityState) => {
  vi.spyOn(document, 'visibilityState', 'get').mockReturnValue(state)
  document.dispatchEvent(new Event('visibilitychange'))
}

beforeEach(() => {
  vi.useFakeTimers()
  registration = new FakeRegistration()
  registration.active = new FakeWorker()
})

afterEach(() => {
  stop()
  removeServiceWorker()
  reload.mockReset()
  vi.restoreAllMocks()
  vi.useRealTimers()
})

test('registers the service worker', async () => {
  expect(await start()).toHaveBeenCalledWith('/sw.js')
  expect(getHasUpdate()).toBe(false)
})

test('leaves the connection to the page until it has loaded', async () => {
  const readyState = vi.spyOn(document, 'readyState', 'get').mockReturnValue('interactive')
  const register = await start()
  expect(register).not.toHaveBeenCalled()
  readyState.mockReturnValue('complete')
  window.dispatchEvent(new Event('load'))
  expect(register).toHaveBeenCalledTimes(1)
})

test('stopping before the page has loaded prevents the registration', async () => {
  vi.spyOn(document, 'readyState', 'get').mockReturnValue('interactive')
  const register = await start()
  stop()
  window.dispatchEvent(new Event('load'))
  expect(register).not.toHaveBeenCalled()
})

test('the first installation is not an update', async () => {
  registration.active = null
  await start()
  registration.download()
  expect(getHasUpdate()).toBe(false)
})

test('a new version is offered only once it is downloaded', async () => {
  await start()
  const worker = registration.findWorker()
  expect(getHasUpdate()).toBe(false)
  worker.become('installed')
  expect(getHasUpdate()).toBe(true)
})

test('a version downloaded earlier is offered right away', async () => {
  registration.waiting = new FakeWorker()
  await start()
  expect(getHasUpdate()).toBe(true)
})

test('a version whose download started before the page is offered too', async () => {
  const worker = new FakeWorker()
  registration.installing = worker
  await start()
  worker.become('installed')
  expect(getHasUpdate()).toBe(true)
})

test('checks when the app returns to the foreground, not when it leaves', async () => {
  await start()
  changeVisibility('hidden')
  expect(registration.update).not.toHaveBeenCalled()
  changeVisibility('visible')
  expect(registration.update).toHaveBeenCalledTimes(1)
})

test('checks every hour until stopped', async () => {
  await start()
  await vi.advanceTimersByTimeAsync(CHECK_INTERVAL_MS * 2)
  expect(registration.update).toHaveBeenCalledTimes(2)
  stop()
  await vi.advanceTimersByTimeAsync(CHECK_INTERVAL_MS)
  changeVisibility('visible')
  expect(registration.update).toHaveBeenCalledTimes(2)
})

test('a failed check is tried again next time', async () => {
  registration.update.mockRejectedValueOnce(new TypeError('offline'))
  await start()
  changeVisibility('visible')
  await vi.advanceTimersByTimeAsync(0)
  changeVisibility('visible')
  expect(registration.update).toHaveBeenCalledTimes(2)
})

test('reloads only after the new version has taken over', async () => {
  await start()
  const worker = registration.download()
  applyUpdate()
  expect(worker.postMessage).toHaveBeenCalledWith({ type: 'SKIP_WAITING' })
  worker.become('activating')
  expect(reload).not.toHaveBeenCalled()
  worker.become('activated')
  expect(reload).toHaveBeenCalledTimes(1)
})

test('switches to a yet newer version that replaces the accepted one', async () => {
  await start()
  const accepted = registration.download()
  applyUpdate()
  const newer = registration.download()
  accepted.become('redundant')
  expect(reload).not.toHaveBeenCalled()
  expect(newer.postMessage).toHaveBeenCalledWith({ type: 'SKIP_WAITING' })
  newer.become('activated')
  expect(reload).toHaveBeenCalledTimes(1)
})

test('does not reload when another tab switches to the new version', async () => {
  await start()
  registration.download().become('activated')
  expect(reload).not.toHaveBeenCalled()
  expect(getHasUpdate()).toBe(true)
})

test('just reloads when another tab has already switched', async () => {
  await start()
  registration.download()
  registration.waiting = null
  applyUpdate()
  expect(reload).toHaveBeenCalledTimes(1)
})

test('does nothing without service workers', () => {
  stop = startUpdates(reload)
  expect(getHasUpdate()).toBe(false)
})

test('a refused registration leaves the app working', async () => {
  stubServiceWorker(() => Promise.reject(new Error('refused')))
  stop = startUpdates(reload)
  await vi.advanceTimersByTimeAsync(0)
  expect(getHasUpdate()).toBe(false)
})

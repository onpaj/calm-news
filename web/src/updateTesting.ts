import { act } from '@testing-library/react'
import { vi } from 'vitest'

/** jsdom has no service workers; these are the parts of them the app relies on. */
export class FakeWorker extends EventTarget {
  state: ServiceWorkerState = 'installing'
  postMessage = vi.fn()

  become(state: ServiceWorkerState): void {
    this.state = state
    act(() => {
      this.dispatchEvent(new Event('statechange'))
    })
  }
}

export class FakeRegistration extends EventTarget {
  installing: FakeWorker | null = null
  waiting: FakeWorker | null = null
  active: FakeWorker | null = null
  update = vi.fn(() => Promise.resolve())

  findWorker(): FakeWorker {
    const worker = new FakeWorker()
    this.installing = worker
    this.dispatchEvent(new Event('updatefound'))
    return worker
  }

  /** A new version is found and downloaded. */
  download(): FakeWorker {
    const worker = this.findWorker()
    this.installing = null
    this.waiting = worker
    worker.become('installed')
    return worker
  }
}

/** Restore with removeServiceWorker. */
export const stubServiceWorker = (register: () => Promise<FakeRegistration>) => {
  const mock = vi.fn(register)
  Object.defineProperty(navigator, 'serviceWorker', { value: { register: mock }, configurable: true })
  return mock
}

export const removeServiceWorker = (): void => {
  Reflect.deleteProperty(navigator, 'serviceWorker')
}

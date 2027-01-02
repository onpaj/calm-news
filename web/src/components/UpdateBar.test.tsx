import { act, cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { afterEach, expect, test } from 'vitest'
import { startUpdates } from '../update'
import { FakeRegistration, FakeWorker, removeServiceWorker, stubServiceWorker } from '../updateTesting'
import { Layout } from './Layout'

let stop = () => {}

afterEach(() => {
  cleanup()
  stop()
  removeServiceWorker()
})

test('the bar appears with a new version and its button applies it', async () => {
  const registration = new FakeRegistration()
  registration.active = new FakeWorker()
  stubServiceWorker(() => Promise.resolve(registration))
  stop = startUpdates(() => {})
  render(<MemoryRouter><Layout>obsah</Layout></MemoryRouter>)
  await act(async () => {})
  expect(screen.queryByRole('button', { name: 'Obnovit' })).toBeNull()

  // The same element before and after, otherwise screen readers would not announce the change.
  const status = screen.getByRole('status')
  expect(status.textContent).toBe('')
  const worker = registration.download()
  expect(status.textContent).toBe('Je tu nová verze.')
  await userEvent.click(screen.getByRole('button', { name: 'Obnovit' }))
  expect(worker.postMessage).toHaveBeenCalledTimes(1)
})

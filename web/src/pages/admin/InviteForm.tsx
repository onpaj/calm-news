import { useState } from 'react'
import { api } from '../../api'
import { NoticeLine } from './NoticeLine'
import { creationResult, useAction } from './useAction'

const inputClass = 'mt-1 block w-full border-b border-line bg-transparent py-2 text-base text-ink'

export function InviteForm({ reload }: { reload: () => Promise<void> }) {
  const [note, setNote] = useState('')
  const [email, setEmail] = useState('')
  const { isBusy, notice, run } = useAction(reload)
  const create = () =>
    run(async () => {
      const invite = await api.admin.createInvite(note, email)
      setNote('')
      setEmail('')
      return creationResult(invite)
    })

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        void create()
      }}
    >
      <div className="mt-3 flex flex-wrap items-end gap-6">
        <label className="flex-1 basis-40 text-sm text-slate">
          Pro koho
          <input type="text" autoComplete="off" className={inputClass} value={note} onChange={(event) => setNote(event.target.value)} />
        </label>
        <label className="flex-1 basis-60 text-sm text-slate">
          E-mail (nepovinný)
          <input type="email" autoComplete="off" className={inputClass} value={email} onChange={(event) => setEmail(event.target.value)} />
        </label>
        <button type="submit" disabled={isBusy} className="bg-ink px-6 py-3 text-mist hover:bg-deep disabled:opacity-60">
          Pozvat
        </button>
      </div>
      <div className="mt-3">
        <NoticeLine notice={notice} />
      </div>
      <p className="mt-2 text-sm text-slate">E-mail je odeslaný, ne nutně doručený. Když nedorazí, zkopíruj odkaz a pošli ho jinak.</p>
    </form>
  )
}

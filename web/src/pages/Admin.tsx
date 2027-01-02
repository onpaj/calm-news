import { useCallback, useEffect, useRef, useState } from 'react'
import { api, type AdminInvite, type AdminReader, type ApiError } from '../api'
import { Loading, Problem } from '../components/Layout'
import { NotFound } from '../components/NotFound'
import { asApiError } from '../useLoad'
import { InviteForm } from './admin/InviteForm'
import { InviteList } from './admin/InviteList'

const UNAUTHORIZED = 401

interface Lists {
  invites: AdminInvite[]
  readers: AdminReader[]
}

/** Unlike useLoad, keeps what is shown while it loads again, and also when that fails. */
function useAdminLists() {
  const [state, setState] = useState<{ lists?: Lists; error?: ApiError }>({})
  const latest = useRef(0)
  const reload = useCallback(async () => {
    const current = ++latest.current
    try {
      const [invites, readers] = await Promise.all([api.admin.invites(), api.admin.readers()])
      if (current === latest.current) setState({ lists: { invites, readers } })
    } catch (error) {
      if (current === latest.current) setState(({ lists }) => ({ lists, error: asApiError(error) }))
    }
  }, [])
  useEffect(() => {
    void reload()
  }, [reload])
  return { ...state, reload }
}

export function Admin() {
  const { lists, error, reload } = useAdminLists()
  if (!lists) {
    if (!error) return <Loading />
    // The page does not exist for anyone but an admin.
    return error.status === UNAUTHORIZED ? <NotFound /> : <Problem error={error} />
  }

  return (
    <div className="mt-6">
      <h1 className="font-serif text-4xl">Správa</h1>
      {error && (
        <p role="alert" className="mt-4 text-rust">
          Seznamy se nepodařilo obnovit. Zkus stránku načíst znovu.
        </p>
      )}
      <section className="mt-10">
        <h2 className="font-serif text-xl">Pozvánky</h2>
        <InviteForm reload={reload} />
        <InviteList invites={lists.invites} reload={reload} />
      </section>
      <section className="mt-16 border-t border-line pt-8">
        <h2 className="font-serif text-xl">Čtenáři</h2>
      </section>
    </div>
  )
}

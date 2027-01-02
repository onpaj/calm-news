import { useEffect, useState, type ReactNode } from 'react'
import { Link, NavLink, Outlet, useLocation } from 'react-router'
import { api, type ApiError } from '../api'
import { UpdateBar } from './UpdateBar'

/** Filled in by the build, see vite.config.ts. */
declare const __APP_VERSION__: string

const navClass = ({ isActive }: { isActive: boolean }) =>
  `py-2 underline-offset-4 hover:underline ${isActive ? 'font-semibold text-ink' : 'text-slate'}`

/**
 * Asked at the start and again after a page that signs a reader in, so a new device needs no reload.
 * Not asked on those pages: opening an invitation link sends nothing until the button is clicked.
 */
function useIsAdmin() {
  const { pathname } = useLocation()
  const isSigningIn = pathname.startsWith('/pozvanka/') || pathname === '/profil'
  const [isAdmin, setIsAdmin] = useState(false)
  useEffect(() => {
    if (isSigningIn) return
    let isCurrent = true
    api.profile().then(
      (profile) => isCurrent && setIsAdmin(profile.isAdmin === true),
      // Only decides whether to offer a link; the page itself asks the server and reports its own errors.
      () => isCurrent && setIsAdmin(false),
    )
    return () => {
      isCurrent = false
    }
  }, [isSigningIn])
  return isAdmin
}

export function Layout({ children }: { children: ReactNode }) {
  const isAdmin = useIsAdmin()
  return (
    // Clipped, so that an event swiped to the right does not make the page scroll sideways.
    <div className="mx-auto max-w-2xl overflow-x-clip px-5 pb-20 sm:px-8 lg:max-w-[67rem]">
      <UpdateBar />
      <header className="flex items-baseline justify-between py-6 text-sm">
        <Link to="/" className="py-2 font-serif text-lg">
          calm-news
        </Link>
        <nav className="flex gap-6">
          <NavLink to="/" end className={navClass}>
            Přehled
          </NavLink>
          <NavLink to="/nastaveni" className={navClass}>
            Nastavení
          </NavLink>
          {isAdmin && (
            <NavLink to="/admin" className={navClass}>
              Správa
            </NavLink>
          )}
        </nav>
      </header>
      <main>{children}</main>
      <footer className="mt-16 text-center text-xs text-slate" style={{ viewTransitionName: 'version' }}>
        {`calm-news ${__APP_VERSION__}`}
      </footer>
    </div>
  )
}

/** Pages for reading and forms, which do not use the whole width on desktop. */
export function NarrowPage() {
  return (
    <div className="mx-auto lg:max-w-[38rem]">
      <Outlet />
    </div>
  )
}

export function Loading() {
  return (
    <p role="status" className="py-16 text-slate">
      Načítám…
    </p>
  )
}

const UNAUTHORIZED = 401

export function Problem({ error }: { error: ApiError }) {
  if (error.status === UNAUTHORIZED) {
    return (
      <section className="py-16">
        <h1 className="font-serif text-3xl">Přehled je jen na pozvánku</h1>
        <p className="mt-4 max-w-prose text-slate">
          Otevři odkaz z pozvánky. Pokud už přehled používáš jinde, najdeš tam v Nastavení odkaz pro další zařízení.
        </p>
      </section>
    )
  }

  return (
    <p role="alert" className="py-16 text-rust">
      {error.message}
    </p>
  )
}

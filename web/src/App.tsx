import { Link, Route, Routes, useLocation } from 'react-router'
import { Layout, NarrowPage } from './components/Layout'
import { Detail } from './pages/Detail'
import { Invite, OpenProfile } from './pages/Entry'
import { Overview } from './pages/Overview'
import { Settings } from './pages/Settings'

export function App() {
  // A link to the overview from the overview itself has to open a fresh one too.
  const { key } = useLocation()
  return (
    <Layout>
      <Routes>
        <Route path="/" element={<Overview key={key} />} />
        <Route element={<NarrowPage />}>
          <Route path="/udalost/:id" element={<Detail />} />
          <Route path="/nastaveni" element={<Settings />} />
          <Route path="/pozvanka/:token" element={<Invite />} />
          <Route path="/profil" element={<OpenProfile />} />
          <Route
            path="*"
            element={
              <p className="py-16">
                Tahle stránka neexistuje.{' '}
                <Link to="/" className="underline underline-offset-4">
                  Zpět na přehled
                </Link>
              </p>
            }
          />
        </Route>
      </Routes>
    </Layout>
  )
}

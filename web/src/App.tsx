import { Link, Route, Routes } from 'react-router'
import { Layout } from './components/Layout'
import { Detail } from './pages/Detail'
import { Invite, OpenProfile } from './pages/Entry'
import { Overview } from './pages/Overview'
import { Settings } from './pages/Settings'

export function App() {
  return (
    <Layout>
      <Routes>
        <Route path="/" element={<Overview />} />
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
      </Routes>
    </Layout>
  )
}

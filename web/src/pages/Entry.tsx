import { useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { api, ApiError } from '../api'

const NOT_FOUND = 404

/** A button instead of opening right away: link previews in chat apps must not use the invitation up. */
function Entry({ title, text, button, open }: { title: string; text: string; button: string; open: () => Promise<unknown> }) {
  const navigate = useNavigate()
  const [error, setError] = useState('')
  const enter = async () => {
    try {
      await open()
      await navigate('/', { replace: true })
    } catch (e) {
      setError(e instanceof ApiError && e.status !== NOT_FOUND ? e.message : 'Tenhle odkaz neplatí. Řekni si o nový.')
    }
  }

  return (
    <section className="rise py-12">
      <h1 className="font-serif text-4xl leading-tight text-balance sm:text-5xl">{title}</h1>
      <p className="mt-6 max-w-prose text-lg leading-relaxed">{text}</p>
      <button type="button" className="mt-8 bg-ink px-6 py-3 text-mist hover:bg-deep" onClick={() => void enter()}>
        {button}
      </button>
      {error && (
        <p role="alert" className="mt-4 text-rust">
          {error}
        </p>
      )}
    </section>
  )
}

export function Invite() {
  const { token = '' } = useParams()
  return (
    <Entry
      title="Zprávy, které nekřičí"
      text="Jednou denně nejvýš deset událostí, na kterých záleží. Věcné titulky, u každé zprávy vidíš, co je doložené a co jen někdo tvrdí. A pak seznam skončí."
      button="Otevřít přehled"
      open={() => api.acceptInvite(token)}
    />
  )
}

export function OpenProfile() {
  return (
    <Entry
      title="Tvůj přehled na tomhle zařízení"
      text="Uvidíš stejné události a stejné nastavení jako tam, odkud odkaz máš."
      button="Otevřít přehled"
      open={() => api.openProfile(window.location.hash.slice(1))}
    />
  )
}

import { Link } from 'react-router'

export function NotFound() {
  return (
    <p className="py-16">
      Tahle stránka neexistuje.{' '}
      <Link to="/" className="underline underline-offset-4">
        Zpět na přehled
      </Link>
    </p>
  )
}

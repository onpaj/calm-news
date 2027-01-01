import type { ReactNode } from 'react'
import { isWebLink } from '../labels'

export function ExternalLink({ url, children }: { url: string; children: ReactNode }) {
  if (!isWebLink(url)) return <>{children}</>
  return (
    <a href={url} target="_blank" rel="noreferrer" className="text-deep underline decoration-line underline-offset-4 hover:decoration-deep">
      {children}
    </a>
  )
}

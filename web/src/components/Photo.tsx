import { useState } from 'react'
import type { EventImage } from '../api'
import { ExternalLink } from './ExternalLink'

interface PhotoProps {
  image: EventImage | null | undefined
}

// The alt is empty on purpose: the headline says what matters.

export function Thumbnail({ image }: PhotoProps) {
  const [hasFailed, setHasFailed] = useState(false)
  if (!image || hasFailed) return null
  return (
    <figure className="mt-1.5 ml-3 w-24 sm:ml-5 sm:w-32">
      <img src={image.url} alt="" loading="lazy" draggable={false} onError={() => setHasFailed(true)} className="aspect-[3/2] w-full bg-haze object-cover" />
      <figcaption className="mt-1 text-xs text-slate">{image.source}</figcaption>
    </figure>
  )
}

export function DetailPhoto({ image }: PhotoProps) {
  const [state, setState] = useState<'loading' | 'loaded' | 'failed'>('loading')
  if (!image || state === 'failed') return null
  // Holds the place of a typical photo, so that the text below does not jump.
  const size = state === 'loading' ? 'aspect-[3/2] w-full bg-haze' : 'max-w-full'
  return (
    <figure className="mt-6">
      <img src={image.url} alt="" draggable={false} onLoad={() => setState('loaded')} onError={() => setState('failed')} className={`max-h-96 ${size}`} />
      <figcaption className="mt-2 text-sm text-slate">
        Foto: <ExternalLink url={image.articleUrl}>{image.source}</ExternalLink>
      </figcaption>
    </figure>
  )
}

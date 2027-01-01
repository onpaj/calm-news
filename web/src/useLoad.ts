import { useEffect, useState } from 'react'
import { ApiError } from './api'

export type Loaded<T> = { data: T; error?: undefined } | { data?: undefined; error: ApiError } | { data?: undefined; error?: undefined }

/** Loads again whenever the key changes and ignores answers that arrive too late. */
export function useLoad<T>(key: string, load: () => Promise<T>): Loaded<T> {
  const [state, setState] = useState<{ key: string; result: Loaded<T> }>({ key, result: {} })
  useEffect(() => {
    let isCurrent = true
    load().then(
      (data) => isCurrent && setState({ key, result: { data } }),
      (error: unknown) =>
        isCurrent && setState({ key, result: { error: error instanceof ApiError ? error : new ApiError(0, 'Něco se nepovedlo. Zkus stránku načíst znovu.') } }),
    )
    return () => {
      isCurrent = false
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the key describes everything the loader depends on
  }, [key])
  return state.key === key ? state.result : {}
}

import { useEffect, useState } from 'react'
import { ApiError } from './api'

export type Loaded<T> = { data: T; error?: undefined } | { data?: undefined; error: ApiError } | { data?: undefined; error?: undefined }

export const asApiError = (error: unknown) =>
  error instanceof ApiError ? error : new ApiError(0, 'Něco se nepovedlo. Zkus stránku načíst znovu.')

/** Loads again whenever the key changes and ignores answers that arrive too late. Initial data stands in for the first load. */
export function useLoad<T>(key: string, load: () => Promise<T>, initial?: T): Loaded<T> {
  const [state, setState] = useState<{ key: string; result: Loaded<T> }>(() => ({ key, result: initial === undefined ? {} : { data: initial } }))
  useEffect(() => {
    if (state.key === key && state.result.data !== undefined) return
    let isCurrent = true
    load().then(
      (data) => isCurrent && setState({ key, result: { data } }),
      (error: unknown) => isCurrent && setState({ key, result: { error: asApiError(error) } }),
    )
    return () => {
      isCurrent = false
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the key describes everything the loader depends on
  }, [key])
  return state.key === key ? state.result : {}
}

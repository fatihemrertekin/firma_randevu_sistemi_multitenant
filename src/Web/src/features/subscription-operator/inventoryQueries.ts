import { useEffect, useState } from 'react'
import { InventoryError, readServerCatalog, readTargetCatalog, type CatalogItem, type Installation, type InventoryPage } from './inventoryApi'

type Reader<T> = (page: number, pageSize: number, signal: AbortSignal) => Promise<InventoryPage<T>>
type CatalogReader = (page: number, signal: AbortSignal) => Promise<InventoryPage<CatalogItem>>
type PageResult<T> = { result: InventoryPage<T> | null; error: InventoryError | null; retry: () => void }
const failure = (value: unknown) => value instanceof InventoryError ? value : new InventoryError('invalid')

export function useInventoryPage<T>(read: Reader<T>, page: number, size: number, active: boolean, onExpired: () => void): PageResult<T> {
  const [revision, setRevision] = useState(0)
  const key = `${page}:${size}:${revision}`
  const [settled, setSettled] = useState<{ key: string; result: InventoryPage<T> | null; error: InventoryError | null }>()
  useEffect(() => {
    if (!active) return
    const abort = new AbortController()
    const signal = AbortSignal.any([abort.signal, AbortSignal.timeout(15000)])
    void read(page, size, signal).then(result => {
      if (!abort.signal.aborted) setSettled({ key, result, error: null })
    }).catch(error => {
      if (abort.signal.aborted) return
      const problem = failure(error)
      setSettled({ key, result: null, error: problem })
      if (problem.kind === 'session') onExpired()
    })
    return () => abort.abort()
  }, [active, key, onExpired, page, read, size])
  return { result: settled?.key === key ? settled.result : null, error: settled?.key === key ? settled.error : null,
    retry: () => setRevision(value => value + 1) }
}

export function useCatalog(read: CatalogReader, active: boolean, onExpired: () => void) {
  const [request, setRequest] = useState({ page: 1, revision: 0 })
  const [settled, setSettled] = useState<{ request: typeof request; items: CatalogItem[]; hasMore: boolean; error: InventoryError | null }>()
  useEffect(() => {
    if (!active) return
    const abort = new AbortController()
    void read(request.page, AbortSignal.any([abort.signal, AbortSignal.timeout(15000)])).then(result => {
      if (abort.signal.aborted) return
      setSettled(previous => {
        const items = new Map((request.page === 1 ? [] : previous?.items ?? []).map(item => [item.id, item]))
        result.items.forEach(item => items.set(item.id, item))
        return { request, items: [...items.values()], hasMore: result.hasMore, error: null }
      })
    }).catch(error => {
      if (abort.signal.aborted) return
      const problem = failure(error)
      setSettled(previous => ({ request, items: previous?.items ?? [], hasMore: previous?.hasMore ?? false, error: problem }))
      if (problem.kind === 'session') onExpired()
    })
    return () => abort.abort()
  }, [active, onExpired, read, request])
  const loading = settled?.request !== request
  const error = loading ? null : settled?.error ?? null
  return { items: settled?.items ?? [], error, loading, hasMore: !!settled?.hasMore,
    more: () => {
      if (!loading && !error && settled?.hasMore) setRequest(current => current === request ? { page: current.page + 1, revision: 0 } : current)
    },
    retry: () => setRequest(current => ({ ...current, revision: current.revision + 1 })) }
}

async function resolveNames(read: CatalogReader, ids: Set<string>, names: Map<string, string>, signal: AbortSignal) {
  for (let page = 1; page <= 4 && ids.size; page++) {
    const result = await read(page, signal)
    result.items.forEach(item => { if (ids.delete(item.id)) names.set(item.id, item.name) })
    if (!result.hasMore) return
  }
}

export function useInstallationNames(result: InventoryPage<Installation> | null, active: boolean, onExpired: () => void) {
  const [resolved, setResolved] = useState<{ result: typeof result; servers: Map<string, string>; targets: Map<string, string>; error: InventoryError | null }>()
  useEffect(() => {
    if (!result?.items.length || !active) return
    const abort = new AbortController()
    const signal = AbortSignal.any([abort.signal, AbortSignal.timeout(15000)])
    const serverIds = new Set(result.items.map(row => row.serverId))
    const targetIds = new Set(result.items.flatMap(row => row.subscriptionTargetId ? [row.subscriptionTargetId] : []))
    const servers = new Map<string, string>(), targets = new Map<string, string>()
    void Promise.allSettled([resolveNames(readServerCatalog, serverIds, servers, signal), resolveNames(readTargetCatalog, targetIds, targets, signal)])
      .then(results => {
        if (abort.signal.aborted) return
        const rejected = results.find(value => value.status === 'rejected')
        const error = rejected?.status === 'rejected' ? failure(rejected.reason) : null
        setResolved({ result, servers, targets, error })
        if (results.some(value => value.status === 'rejected' && failure(value.reason).kind === 'session')) onExpired()
      })
    return () => abort.abort()
  }, [active, onExpired, result])
  return resolved?.result === result ? resolved : undefined
}

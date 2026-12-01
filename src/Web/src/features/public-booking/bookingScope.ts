import { isTenantSlug } from '../auth/tenantIdentityScope'

const bookingHost = 'randevu.firma.test'
const bookingApi = /^\/api\/public-booking\/(?:catalog|staff|availability|csrf|appointments(?:\/[0-9a-f-]{36}(?:\/(?:access|cancel))?)?)$/u
const requests = new AbortController()

export const isTenantBookingHost = () => typeof window !== 'undefined' && window.location.hostname === bookingHost
const documentSlug = isTenantBookingHost() ? window.location.pathname.split('/')[1] : undefined

export function bookingBase(path: string): string | null {
  if (!isTenantBookingHost()) return '/randevu'
  if (!documentSlug || !isTenantSlug(documentSlug) || path.split('/')[1] !== documentSlug) return null
  return '/' + documentSlug
}

export function bookingApiUrl(path: string): string {
  const base = bookingBase(window.location.pathname)
  if (!isTenantBookingHost() || !base || !bookingApi.test(path.split('?', 1)[0]) || path.includes('#'))
    throw new Error('Rezervasyon isteği doğrulanmış bir işletme yolu gerektiriyor.')
  return base + path
}

export function bookingSignal(signal: AbortSignal): AbortSignal {
  return isTenantBookingHost() ? AbortSignal.any([signal, requests.signal]) : signal
}

export function observeBookingDocument(): () => void {
  const hide = () => requests.abort()
  const restore = (event: PageTransitionEvent) => { if (event.persisted) window.location.reload() }
  window.addEventListener('pagehide', hide)
  window.addEventListener('pageshow', restore)
  return () => {
    window.removeEventListener('pagehide', hide)
    window.removeEventListener('pageshow', restore)
  }
}

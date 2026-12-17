import { hasSyntheticDelivery, isTenantSlug } from '../auth/tenantIdentityScope'

const bookingHosts = new Set(['randevu.firma.test', 'randevu-staging.firma.test', 'randevu-staging.firmarandevu.com'])
const bookingApi = /^\/api\/public-booking\/(?:catalog|staff|availability|csrf|otp\/(?:send|verify)|appointments(?:\/[0-9a-f-]{36}(?:\/(?:access|cancel|session(?:\/forget)?))?)?)$/u
const lookupApi = /^\/api\/public-booking\/my-appointments(?:\/otp\/(?:send|verify)|\/forget|\/[0-9a-f-]{36}\/cancel)?$/u
const requests = new AbortController()

export const isTenantBookingHost = () => typeof window !== 'undefined' && (bookingHosts.has(window.location.hostname) ||
  window.location.hostname === 'randevu.firmarandevu.com' && document.getElementById('root')?.hasAttribute('data-mt-management') === true)
export const hasBookingLookup = () => document.getElementById('root')?.hasAttribute('data-booking-otp') === true
const documentSlug = isTenantBookingHost() ? window.location.pathname.split('/')[1] : undefined

export function bookingBase(path: string): string | null {
  if (!isTenantBookingHost()) return '/randevu'
  if (!documentSlug || !isTenantSlug(documentSlug) || path.split('/')[1] !== documentSlug) return null
  return '/' + documentSlug
}

export function bookingApiUrl(path: string): string {
  const base = bookingBase(window.location.pathname)
  const pathname = path.split('?', 1)[0]
  const notification = hasSyntheticDelivery() &&
    (/^\/api\/public-booking\/appointments\/[0-9a-f-]{36}\/whatsapp-consent(?:\/start)?$/.test(pathname) ||
      /^\/api\/whatsapp-reminders\/view\/[0-9a-f-]{36}(?:\/revoke)?$/.test(pathname))
  if (!isTenantBookingHost() || !base || (!bookingApi.test(pathname) && !notification && !(hasBookingLookup() && lookupApi.test(pathname))) || path.includes('#'))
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

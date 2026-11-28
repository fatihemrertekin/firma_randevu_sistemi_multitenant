const panelHost = 'panel.firma.test'
const route = /^\/isletme\/([a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)(?=\/|$)/
const reserved = new Set(['admin', 'api', 'assets', 'giris', 'health', 'isletme', 'localhost', 'operator',
  'panel', 'randevu', 'www', 'favicon', 'robots', 'sitemap', 'hatirlatma', 'yonetim'])
const identityPath = /^\/api\/(?:auth|staff-invitations|staff-password-resets|staff-accounts)(?:\/|$)/
const documentRequests = new AbortController()
const sessionChannel = 'firma-randevu-mt04b-session'
let commonChannel: BroadcastChannel | null = null

export const isTenantIdentityHost = () => typeof window !== 'undefined' && window.location.hostname === panelHost
export const isTenantSlug = (slug: string) => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(slug) && !reserved.has(slug)
export const tenantPrefix = (slug: string) => {
  if (!isTenantSlug(slug)) throw new Error('Geçersiz işletme kodu.')
  return `/isletme/${slug}`
}
export const tenantSlugFromPath = (path: string) => {
  const slug = route.exec(path)?.[1]
  return slug && isTenantSlug(slug) ? slug : undefined
}
export function identityApiUrl(path: string, selectedSlug?: string) {
  if (!isTenantIdentityHost()) return path
  const slug = selectedSlug ?? tenantSlugFromPath(window.location.pathname)
  if (!slug || !identityPath.test(path) || path.includes('\\') || /(?:^|\/)\.{1,2}(?:\/|$)|%/i.test(path))
    throw new Error('Kimlik isteği doğrulanmış bir işletme yolu gerektiriyor.')
  return tenantPrefix(slug) + path
}

export const identitySignal = (signal: AbortSignal) =>
  isTenantIdentityHost() ? AbortSignal.any([signal, documentRequests.signal]) : signal

export function observeTenantSession() {
  const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel(sessionChannel)
  commonChannel = channel
  const hide = () => documentRequests.abort()
  const restore = (event: PageTransitionEvent) => { if (event.persisted) window.location.reload() }
  if (channel) channel.onmessage = event => {
    if (event.data === 'session-changed') window.location.reload()
  }
  window.addEventListener('pagehide', hide)
  window.addEventListener('pageshow', restore)
  return () => {
    channel?.close()
    if (commonChannel === channel) commonChannel = null
    window.removeEventListener('pagehide', hide)
    window.removeEventListener('pageshow', restore)
  }
}

export function announceTenantSession() {
  if (isTenantIdentityHost()) commonChannel?.postMessage('session-changed')
}

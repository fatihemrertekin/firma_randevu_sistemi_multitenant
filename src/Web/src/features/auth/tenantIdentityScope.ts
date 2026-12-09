const panelHosts = new Set(['panel.firma.test', 'panel-staging.firma.test', 'panel-staging.firmarandevu.com'])
const route = /^\/isletme\/([a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)(?=\/|$)/
const reserved = new Set(['admin', 'api', 'assets', 'giris', 'health', 'isletme', 'localhost', 'operator',
  'panel', 'randevu', 'www', 'favicon', 'robots', 'sitemap', 'hatirlatma', 'yonetim'])
const identityPath = /^\/api\/(?:auth|staff-invitations|staff-password-resets|staff-accounts)(?:\/|$)/
const managementPath = /^\/api\/(?:business-profile|business-hours|booking-policy|services|staff-members|appointments|audit-log)(?:\/|$)/
const documentRequests = new AbortController()
const sessionChannel = 'firma-randevu-mt04b-session'
let commonChannel: BroadcastChannel | null = null

export const isTenantIdentityHost = () => typeof window !== 'undefined' && (panelHosts.has(window.location.hostname) ||
  window.location.hostname === 'panel.firmarandevu.com' && document.getElementById('root')?.hasAttribute('data-mt-management') === true)
export const isTenantManagement = () => isTenantIdentityHost() && document.getElementById('root')?.hasAttribute('data-mt-management') === true
export const hasSyntheticDelivery = () => typeof document !== 'undefined' &&
  document.getElementById('root')?.hasAttribute('data-mt05c') === true
export const isTenantSubscriptionEnabled = () => isTenantManagement() && document.getElementById('root')?.hasAttribute('data-mt05b') === true
export const isTenantSlug = (slug: string) => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(slug) && !reserved.has(slug)
export const tenantPrefix = (slug: string) => {
  if (!isTenantSlug(slug)) throw new Error('Geçersiz işletme kodu.')
  return `/isletme/${slug}`
}
export const tenantSlugFromPath = (path: string) => {
  const slug = route.exec(path)?.[1]
  return slug && isTenantSlug(slug) ? slug : undefined
}
export const ownerSetupSlug = () => {
  if (typeof window === 'undefined' || window.location.hostname !== 'panel.firmarandevu.com' ||
    document.getElementById('root')?.hasAttribute('data-owner-access') !== true) return undefined
  const slug = tenantSlugFromPath(window.location.pathname)
  return slug && window.location.pathname === `${tenantPrefix(slug)}/hesap-kurulumu` ? slug : undefined
}
const documentSlug = typeof window === 'undefined' ? undefined : tenantSlugFromPath(window.location.pathname)
export function identityApiUrl(path: string, selectedSlug?: string) {
  if (!isTenantIdentityHost()) return path
  const slug = selectedSlug ?? documentSlug
  const pathname = path.split('?', 1)[0]
  if (selectedSlug !== undefined && (documentSlug || (pathname !== '/api/auth/login' && pathname !== '/api/auth/csrf')))
    throw new Error('İşletme seçimi yalnız ortak giriş isteğinde kullanılabilir.')
  const allowed = identityPath.test(pathname) || (selectedSlug === undefined && isTenantManagement() &&
    (managementPath.test(pathname) || pathname === '/api/subscription/access' ||
      hasSyntheticDelivery() && /^\/api\/whatsapp-reminders\/(?:history|settings|disconnect)?$/.test(pathname) ||
      pathname === '/api/subscription' && isTenantSubscriptionEnabled()))
  if (!slug || !allowed || !isTenantSlug(slug) || path.includes('#') || !/^\/api\/[a-z0-9/-]+$/i.test(pathname) ||
      pathname.includes('//'))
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
    if (event.data === 'session-changed') {
      documentRequests.abort()
      window.location.reload()
    }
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

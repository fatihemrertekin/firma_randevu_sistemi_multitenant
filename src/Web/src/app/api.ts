import { readPermissions, type StaffPermission } from '../features/staff/staffPermissions'
import { announceTenantSession, identityApiUrl, identitySignal } from '../features/auth/tenantIdentityScope'

export type Account = { email: string; mfaEnabled: boolean; ownerAccess: boolean; staffAccess: boolean; staffPermissions?: StaffPermission[] }

export async function getAccount(signal: AbortSignal = AbortSignal.timeout(15000)): Promise<Account | null> {
  const response = await fetch(identityApiUrl('/api/auth/me'), { cache: 'no-store', signal: identitySignal(signal) })
  if (response.status === 401) return null
  if (!response.ok) throw new Error('Hesap bilgisi alınamadı.')
  const body: unknown = await response.json()
  if (typeof body !== 'object' || body === null || !('email' in body) || typeof body.email !== 'string' ||
    !('mfaEnabled' in body) || typeof body.mfaEnabled !== 'boolean' ||
    !('ownerAccess' in body) || typeof body.ownerAccess !== 'boolean' ||
    !('staffAccess' in body) || typeof body.staffAccess !== 'boolean') throw new Error('Hesap yanıtı geçersiz.')
  const staffPermissions = body.staffAccess && body.mfaEnabled && !body.ownerAccess && 'staffPermissions' in body
    ? readPermissions(body.staffPermissions) : []
  return { email: body.email, mfaEnabled: body.mfaEnabled, ownerAccess: body.ownerAccess, staffAccess: body.staffAccess, staffPermissions }
}

export class RequestVerificationError extends Error {}
export function requestErrorMessage(problem: unknown, fallback: string) {
  return problem instanceof RequestVerificationError ? problem.message : fallback
}

export async function postWithCsrf(path: string, body: object, signal?: AbortSignal, bearer?: string, selectedSlug?: string): Promise<Response> {
  const requestSignal = identitySignal(signal ?? AbortSignal.timeout(15000))
  const destination = identityApiUrl(path, selectedSlug)
  let token: string
  try {
    const response = await fetch(identityApiUrl('/api/auth/csrf', selectedSlug), { cache: 'no-store', signal: requestSignal })
    if (!response.ok) throw new Error('csrf')
    const value: unknown = await response.json()
    if (typeof value !== 'object' || value === null || !('token' in value) || typeof value.token !== 'string' || !value.token) throw new Error('csrf')
    token = value.token
  } catch {
    throw new RequestVerificationError('İstek güvenlik doğrulaması alınamadı; işlem gönderilmedi. Bu ekranda yeniden deneyin. Sayfayı yenilerseniz kaydedilmemiş bilgileri yeniden girmeniz gerekebilir.')
  }
  const response = await fetch(destination, {
    method: 'POST',
    signal: requestSignal,
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token, ...(bearer ? { Authorization: `Bearer ${bearer}` } : {}) },
    cache: 'no-store',
    body: JSON.stringify(body),
  })
  if (response.ok && ['/api/auth/login', '/api/auth/logout', '/api/auth/change-password', '/api/auth/reset-password',
    '/api/auth/mfa/login', '/api/auth/mfa/recovery-login', '/api/auth/mfa/enable', '/api/auth/mfa/recovery-codes',
    '/api/staff-password-resets/complete'].includes(path)) announceTenantSession()
  if (response.status === 400) {
    const problem: unknown = await response.clone().json().catch(() => null)
    if (typeof problem === 'object' && problem !== null && 'code' in problem && problem.code === 'csrf_invalid') {
      throw new RequestVerificationError('İstek güvenlik doğrulaması geçersiz veya süresi dolmuş; işlem uygulanmadı. Bu ekranda yeniden deneyin. Sayfayı yenilerseniz kaydedilmemiş bilgileri yeniden girmeniz gerekebilir.')
    }
  }
  if (response.status === 403 || response.status === 503) {
    const problem: unknown = await response.clone().json().catch(() => null)
    if (typeof problem === 'object' && problem !== null && 'code' in problem &&
      (problem.code === 'subscription_read_only' || problem.code === 'subscription_unavailable')) {
      if (typeof window !== 'undefined') window.dispatchEvent(new Event('subscription-access-changed'))
      throw new RequestVerificationError(path.startsWith('/api/public-booking')
        ? 'İşletme şu anda yeni çevrim içi randevu alamıyor. İşletmeyle iletişime geçin.'
        : problem.code === 'subscription_read_only'
          ? 'Vadesi geçmiş abonelik borcu nedeniyle kayıt yapılamıyor. Mevcut randevuları görüntüleyebilir ve Excel alabilirsiniz. Ödeme durumunuz için hizmet sağlayıcınızla iletişime geçin.'
          : 'Abonelik durumu doğrulanamadı; bu işlem uygulanmadı. Bağlantıyı kontrol edip yeniden deneyin.')
    }
  }
  return response
}

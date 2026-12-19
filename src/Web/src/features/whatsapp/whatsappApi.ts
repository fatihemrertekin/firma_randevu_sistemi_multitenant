import { isId } from '../appointments/appointmentsApi'

export const endpoint = '/api/whatsapp-reminders'
export class WhatsAppRateLimitError extends Error {
  constructor(public retryAt: number) { super('İstek sınırına ulaşıldı. Belirtilen bekleme süresinden sonra güncel durumu yükleyin.') }
}
export type Settings = {
  version: string; synthetic?: boolean; available: boolean; configured: boolean; enabled: boolean; schedule: string; status: string; maskedPhone: string | null
  coexistence: boolean; templateApproved: boolean; paymentVerified: boolean; ready: boolean; dailyLimit: number; monthlyLimit: number
  monthlyCostLimit: string; timeZone: string; templateName: string; unitCost: string | null; currency: string | null
  rateSource: string | null; rateVerifiedAt: string | null; rateExpiresAt: string | null
  usage?: { attempts: number; accepted: number; delivered: number }
  rateVersion?: string | null
}
export type History = { page: number; pageSize: number; total: number; items: { id: string; appointmentId: string; startsAt: string; dueAt: string; leadMinutes: number; kind?: 'Reminder' | 'Confirmation' | 'Cancellation' | 'Pending' | 'Rescheduled'; status: string; attempts: number; estimatedMaximumCost: string; currency: string | null }[] }
const record = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null
const nullableText = (v: unknown) => v === null || typeof v === 'string'
export function isSettings(v: unknown): v is Settings {
  const usage = record(v) ? v.usage : undefined
  return record(v) && isId(v.version) && (v.synthetic === undefined || typeof v.synthetic === 'boolean') && ['available', 'configured', 'enabled', 'coexistence', 'templateApproved', 'paymentVerified', 'ready'].every(k => typeof v[k] === 'boolean') &&
    ['schedule', 'status', 'monthlyCostLimit', 'timeZone', 'templateName'].every(k => typeof v[k] === 'string') &&
    ['maskedPhone', 'unitCost', 'currency', 'rateSource', 'rateVerifiedAt', 'rateExpiresAt'].every(k => nullableText(v[k])) &&
    ['rateVerifiedAt', 'rateExpiresAt'].every(k => v[k] === null || typeof v[k] === 'string' && Number.isFinite(Date.parse(v[k]))) &&
    (v.rateVersion === undefined || v.rateVersion === null || typeof v.rateVersion === 'string' && /^[A-F0-9]{64}$/.test(v.rateVersion)) &&
    (usage === undefined || record(usage) && ['attempts', 'accepted', 'delivered'].every(k => Number.isSafeInteger(usage[k]) && Number(usage[k]) >= 0)) &&
    Number.isInteger(v.dailyLimit) && Number.isInteger(v.monthlyLimit) && ['Day', 'TwoHours', 'Both'].includes(String(v.schedule))
}
export function isHistory(v: unknown): v is History {
  return record(v) && Number.isInteger(v.page) && Number.isInteger(v.pageSize) && Number.isInteger(v.total) && Array.isArray(v.items) && v.items.every(x => record(x) &&
    isId(x.id) && isId(x.appointmentId) && typeof x.startsAt === 'string' && Number.isFinite(Date.parse(x.startsAt)) && typeof x.dueAt === 'string' && Number.isFinite(Date.parse(x.dueAt)) &&
    ((x.kind === undefined || x.kind === 'Reminder') && [120, 1440].includes(Number(x.leadMinutes)) ||
      typeof x.kind === 'string' && ['Confirmation', 'Cancellation', 'Pending', 'Rescheduled'].includes(x.kind) && x.leadMinutes === 0) && typeof x.status === 'string' && Number.isInteger(x.attempts) && typeof x.estimatedMaximumCost === 'string' && nullableText(x.currency))
}
export async function read<T>(response: Response, valid: (v: unknown) => v is T): Promise<T> {
  await success(response)
  const value: unknown = await response.json()
  if (!valid(value)) throw new Error('Sunucu yanıtı doğrulanamadı. Güncel durumu yeniden yükleyin.')
  return value
}
export async function success(response: Response) {
  if (response.ok) return
  if (response.status === 429) {
    const value = response.headers.get('Retry-After') ?? '60'
    const seconds = /^\d+$/.test(value) ? Math.max(1, Math.min(3600, Number(value))) : 60
    throw new WhatsAppRateLimitError(Date.now() + seconds * 1000)
  }
  throw new Error(response.status === 401 ? 'Oturumunuz sona erdi. Yeniden giriş yapın.' : response.status === 403 ? 'Bu işlem için işletme sahibi yetkisi ve geçerli oturum gerekir.' :
    response.status === 409 ? 'Kayıt değişti veya bağlantı, şablon, ödeme ve tarife doğrulaması eksik. Güncel durumu yeniden yükleyin.' :
    response.status === 429 ? `İstek sınırına ulaşıldı. ${response.headers.get('Retry-After') ?? 'Bir süre'} saniye sonra yeniden yükleyin.` :
    response.status === 400 ? 'Alanları ve güncel izin metnini kontrol edin.' : 'İşlem tamamlanamadı. Güncel durumu yeniden yükleyin.')
}
export const statusLabels: Record<string, string> = {
  Disconnected: 'Bağlı değil', Connecting: 'Bağlantı tamamlanmadı', Connected: 'Bağlı', ConnectionFailed: 'Bağlantı başarısız',
  CoexistenceUnsupported: 'Birlikte kullanım doğrulanamadı', ReauthorizationRequired: 'Yeniden yetkilendirme gerekli',
  Pending: 'Bekliyor', Processing: 'Gönderim başlatıldı', Accepted: 'Meta kabul etti', Delivered: 'Teslim edildi', Read: 'Okundu',
  Unknown: 'Sonuç belirsiz — yeniden gönderilmez', Failed: 'Başarısız', Cancelled: 'İptal edildi', Expired: 'Zamanı geçti', Budget: 'Gönderim limiti',
}
export function dateTime(value: string, zone: string) {
  return new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium', timeStyle: 'short', timeZone: zone }).format(new Date(value))
}

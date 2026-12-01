import { useEffect, useState } from 'react'
import Button from '../../components/ui/Button'
import { getApi, postWithCsrf } from '../../app/api'
import ErrorMessage from '../../components/ErrorMessage'
import { dateTime, endpoint, success, statusLabels } from './whatsappApi'
import styles from './WhatsAppSettings.module.css'
import { isId } from '../appointments/appointmentsApi'
import { bookingBase, isTenantBookingHost } from '../public-booking/bookingScope'
import { hasSyntheticDelivery } from '../auth/tenantIdentityScope'

type View = { businessName: string; serviceName: string; staffName: string; startsAt: string; endsAt: string; status: string; timeZone: string }
type ReminderAccess = { id: string; token: string } | null
export function readReminderAccess(): ReminderAccess {
  if (typeof window === 'undefined') return null
  const booking = isTenantBookingHost()
  const base = booking ? bookingBase(location.pathname) : ''
  if (base === null || booking && !hasSyntheticDelivery() ||
    !location.pathname.startsWith(base + '/hatirlatma/')) return null
  if (!location.hash) return null
  const id = location.pathname.split('/').at(-1) ?? '', token = location.hash.slice(1)
  history.replaceState(null, '', location.pathname)
  return isId(id) && /^[A-Za-z0-9_-]{43}$/.test(token) ? { id, token } : null
}
export default function WhatsAppAppointmentView({ initialAccess }: { initialAccess: () => ReminderAccess }) {
  const [proof, setProof] = useState(initialAccess)
  const [view, setView] = useState<View | null>(null), [error, setError] = useState(''), [busy, setBusy] = useState(false), [revoked, setRevoked] = useState(false)
  useEffect(() => {
    const capture = () => {
      const next = initialAccess()
      if (next) { setProof(next); setView(null); setError(''); setRevoked(false) }
    }
    window.addEventListener('hashchange', capture); window.addEventListener('popstate', capture)
    return () => { window.removeEventListener('hashchange', capture); window.removeEventListener('popstate', capture) }
  }, [initialAccess])
  useEffect(() => {
    if (!proof) return
    const controller = new AbortController()
    void getApi(`${endpoint}/view/${proof.id}`, { cache: 'no-store', headers: { Authorization: `Bearer ${proof.token}` }, signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(async response => { await success(response); const value: unknown = await response.json()
        if (typeof value !== 'object' || value === null || !['businessName', 'serviceName', 'staffName', 'startsAt', 'endsAt', 'status', 'timeZone'].every(k => k in value && typeof Reflect.get(value, k) === 'string')) throw new Error('Randevu bilgisi doğrulanamadı.')
        if (!controller.signal.aborted) setView(value as View)
      }).catch((failure: unknown) => { if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : 'Randevu yüklenemedi.') })
    return () => controller.abort()
  }, [proof])
  return <main className={`${styles.paper} ${styles.reminderView}`}><h1>Randevu detayınız</h1><ErrorMessage message={error} />
    {!proof && <p>Bağlantı yetkisi bulunamadı. Size gönderilen tam hatırlatma bağlantısını yeniden açın.</p>}
    {proof && !view && !error && <p role="status">Randevu yükleniyor…</p>}
    {view && <><h2>{view.businessName}</h2><p>{view.serviceName} · {view.staffName}</p><p>{dateTime(view.startsAt, view.timeZone)} · {view.timeZone}</p><p>{statusLabels[view.status] ?? ({ Confirmed: 'Onaylandı', Completed: 'Tamamlandı', NoShow: 'Gelinmedi' }[view.status]) ?? view.status}</p>
      <p>Bu bağlantı yalnız bu randevuyu görüntüler ve WhatsApp iznini geri alır. Randevu değişikliği için işletmeyle iletişime geçin.</p>
      {revoked ? <p role="status">Bu randevu için WhatsApp izniniz geri alındı.</p> : <Button disabled={busy || !proof} onClick={() => { if (busy || !proof) return; setBusy(true); void postWithCsrf(`${endpoint}/view/${proof.id}/revoke`, {}, AbortSignal.timeout(15000), proof.token)
        .then(success).then(() => setRevoked(true)).catch((failure: unknown) => setError(failure instanceof Error ? failure.message : 'İşlem doğrulanamadı.')).finally(() => setBusy(false)) }}>WhatsApp iznimi geri al</Button>}</>}
  </main>
}

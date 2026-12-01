import { useEffect, useRef, useState } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { formatBusinessDateTime } from '../../app/format'
import useNavigationGuard from '../../app/useNavigationGuard'
import { newRequestId, RequestVerificationError } from '../../app/api'
import { BookingError, businessDay, errorMessage, formatDay, formatTime, get, isResult, post, priceLabel, resultPath, type Receipt, type Result } from './publicBookingApi'
import { isTenantBookingHost } from './bookingScope'
import { useClock } from './BookingWizard'
import styles from './PublicBooking.module.css'
import { hasSyntheticDelivery } from '../auth/tenantIdentityScope'
import WhatsAppConsent from '../whatsapp/WhatsAppConsent'

const labels = { Pending: 'İşletme onayı bekleniyor', Confirmed: 'Randevunuz onaylandı', Cancelled: 'Randevu iptal edildi', Completed: 'Tamamlandı', NoShow: 'Gelinmedi' }
export default function BookingResult({ id, initialResult, initialToken, receipt }: { id: string; initialResult?: Result; initialToken?: string; receipt?: Receipt }) {
  const [result, setResult] = useState(initialResult), [token] = useState(initialToken ?? receipt?.token ?? '')
  const [busy, setBusy] = useState(false), [reading, setReading] = useState(!!initialToken), [failure, setFailure] = useState<unknown>(null), [notice, setNotice] = useState(''), [confirm, setConfirm] = useState(false), [showLink, setShowLink] = useState(false), [retryAt, setRetryAt] = useState(0)
  const cancelCommand = useRef<{ version: string; requestKey: string } | null>(null), pending = useRef(false), readPending = useRef(false), epoch = useRef(0)
  const guard = useRef({ dirty: false, profileDirty: false, busy: false })
  const heading = useRef<HTMLHeadingElement>(null)
  const cancelHeading = useRef<HTMLHeadingElement>(null)
  const cancelTrigger = useRef<HTMLButtonElement>(null), returningFocus = useRef(false)
  const now = useClock(), [unknownCancel, setUnknownCancel] = useState(false)
  useEffect(() => { guard.current = { dirty: !!receipt && !token || unknownCancel, profileDirty: false, busy } }, [receipt, token, unknownCancel, busy])
  useNavigationGuard(guard, () => {})
  const [revision, setRevision] = useState(0)
  function reload() { if (!token || pending.current || readPending.current || Date.now() < retryAt) return; setReading(true); setRevision(v => v + 1) }
  useEffect(() => {
    if (!token) return
    const controller = new AbortController(), generation = epoch.current
    readPending.current = true
    void get(`/appointments/${id}`, isResult, AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]), token).then(value => {
      if (controller.signal.aborted || generation !== epoch.current) return
      if (value.id !== id) throw new Error('invalid-response')
      setResult(value); setFailure(null)
    }).catch((e: unknown) => {
      if (controller.signal.aborted || generation !== epoch.current) return
      setFailure(e); if (e instanceof BookingError && e.status === 429) setRetryAt(e.retryAt)
    }).finally(() => { if (!controller.signal.aborted) { readPending.current = false; setReading(false) } })
    return () => { controller.abort(); readPending.current = false }
  }, [id, token, revision])
  useEffect(() => {
    const focus = () => { if (document.visibilityState === 'visible' && token && !pending.current && !readPending.current && Date.now() >= retryAt) { setReading(true); setRevision(v => v + 1) } }
    document.addEventListener('visibilitychange', focus)
    return () => document.removeEventListener('visibilitychange', focus)
  }, [token, retryAt])
  useEffect(() => { heading.current?.focus() }, [result?.status])
  useEffect(() => {
    if (confirm) cancelHeading.current?.focus()
    if (!confirm && returningFocus.current) { cancelTrigger.current?.focus(); returningFocus.current = false }
  }, [confirm])
  async function cancel() {
    if (!token || !result || pending.current || now < retryAt) return
    pending.current = true; epoch.current++; setBusy(true); setFailure(null); setNotice('')
    cancelCommand.current ??= { version: result.version, requestKey: newRequestId() }
    setUnknownCancel(true)
    try {
      const value = await post(`/appointments/${id}/cancel`, cancelCommand.current, isResult, token)
      if (value.id !== id) throw new Error('invalid-response')
      setResult(value); cancelCommand.current = null; setUnknownCancel(false); setConfirm(false); setNotice('Randevu iptal edildi.')
    } catch (e) {
      setFailure(e)
      if (!unknownCancel && e instanceof RequestVerificationError) { cancelCommand.current = null; setUnknownCancel(false); setConfirm(false) }
      if (e instanceof BookingError) {
        if (e.status === 429) setRetryAt(e.retryAt)
        if (e.status === 409) { setReading(true); setRevision(v => v + 1) }
        if (!unknownCancel && [400,403,409,429].includes(e.status)) { cancelCommand.current = null; setUnknownCancel(false); setConfirm(false) }
      }
    } finally { pending.current = false; setBusy(false) }
  }
  const canCancel = result && token && ['Pending','Confirmed'].includes(result.status) && now < Date.parse(result.startsAt) && now <= Date.parse(result.cancellationDeadline) && (result.status !== 'Pending' || !!result.pendingExpiresAt && now < Date.parse(result.pendingExpiresAt))
  const link = token ? `${window.location.origin}${resultPath(id)}#erisim=${token}` : ''
  async function copyLink() {
    try { await navigator.clipboard.writeText(link); setNotice('Sonuç bağlantısı kopyalandı. Güvenli bir yerde saklayın.'); setShowLink(false) }
    catch { setNotice('Bağlantı kopyalanamadı. Aşağıdaki bağlantıyı seçerek kendiniz kopyalayın.'); setShowLink(true) }
  }
  const noAuthority = failure instanceof BookingError && failure.status === 403
  const startDay = result && businessDay(new Date(result.startsAt))
  const endDay = result && businessDay(new Date(result.endsAt))
  return <section aria-label="Randevu sonucu">
    <div className={styles.resultHeader}><h1 tabIndex={-1} ref={heading}>{result ? labels[result.status] : 'Randevu sonucu'}</h1></div>
    <ErrorMessage message={noAuthority ? 'Bağlantı geçersiz veya süresi dolmuş. Kaydettiğiniz güncel bağlantıyı kullanın; açılmıyorsa işletmeyle iletişime geçin.' : failure ? errorMessage(failure) : ''}/>
    {notice && <p role="status">{notice}</p>}
    {!token && !receipt && <p>Bu randevuyu açmak için kaydettiğiniz tam sonuç bağlantısını kullanın. Yalnız randevu numarası erişim sağlamaz.</p>}
    {reading && <p role="status">Güncel sonuç yükleniyor…</p>}
    {result && <div className={`${styles.layout} ${styles.resultLayout}`}><div className={styles.form}>
      <h2>Sonuç bağlantısı ve işlemler</h2>
      {result.status === 'Pending' && <p>Talebiniz kaydedildi. Henüz onaylanmadı.</p>}
      {result.status === 'Cancelled' && <p>Bu randevu artık geçerli değil.</p>}
      {result.pendingExpiresAt && result.status === 'Pending' && <p>{now >= Date.parse(result.pendingExpiresAt) ? 'Onay süresi doldu; güncel durumu kontrol edin.' : `Onay son anı: ${formatBusinessDateTime(result.pendingExpiresAt)}`}</p>}
      <p>İptal son anı: {formatBusinessDateTime(result.cancellationDeadline)}</p>
      {!canCancel && ['Pending','Confirmed'].includes(result.status) && <p>Bu görünümden şu anda iptal edilemiyor. Güncel durumu kontrol edin; gerekirse işletmeyle iletişime geçin.</p>}
      {token && <p>Bu bağlantıyı kaydedin. Bağlantıya sahip olan kişi bu randevuyu görüntüleyebilir ve süre uygunsa iptal edebilir. Sayfayı yenilerseniz kaydettiğiniz bağlantıyı yeniden açmanız gerekir.</p>}
      {token && <div className={styles.resultControls}>
        <Button variant="primary" disabled={busy || noAuthority} onClick={() => void copyLink()}>Sonuç bağlantısını kopyala</Button>
        <Button disabled={busy || reading || now < retryAt} onClick={reload}>Durumu güncelle</Button>
      </div>}
      {showLink && <FormField id="result-link" label="Kopyalanacak sonuç bağlantısı"><Input readOnly value={link} onFocus={event => event.target.select()}/></FormField>}
      {canCancel && !confirm && !unknownCancel && <Button ref={cancelTrigger} variant="outline" disabled={busy || reading || noAuthority} onClick={() => setConfirm(true)}>Randevuyu iptal et</Button>}
      {(confirm || unknownCancel) && <div className={styles.note}>
        <h2 ref={cancelHeading} tabIndex={-1}>{busy ? 'İptal işleniyor…' : unknownCancel ? 'İptal sonucu doğrulanamadı' : 'Bu randevuyu iptal etmek istiyor musunuz?'}</h2>
        <p>{result.serviceName} · {formatBusinessDateTime(result.startsAt)}</p>
        <div className={styles.actions}>
          {!unknownCancel && <Button disabled={busy} onClick={() => { returningFocus.current = true; setConfirm(false) }}>Vazgeç</Button>}
          <Button variant="destructive" loading={busy} disabled={now < retryAt} onClick={() => void cancel()}>{busy ? 'İşleniyor…' : unknownCancel ? 'Aynı iptali yeniden dene' : 'Evet, randevuyu iptal et'}</Button>
        </div>
      </div>}
    </div><aside className={styles.summary} aria-label="Randevu özeti">
      <h2>Randevunuz</h2>
      <div><span>Hizmet</span><strong>{result.serviceName}</strong><p>Hizmet tutarı: {priceLabel(result.price, result.currency)}</p></div>
      <div><span>Çalışan</span><strong>{result.staffName}</strong></div>
      <div><span>Tarih ve saat · İstanbul saati</span>
        <strong>{startDay && formatDay(startDay)}</strong>
        <p>{formatTime(result.startsAt)} – {endDay && endDay !== startDay && `${formatDay(endDay)} · `}{formatTime(result.endsAt)}</p>
      </div>
    </aside></div>}
    {!result && token && <Button disabled={reading || now < retryAt} onClick={reload}>Yeniden dene</Button>}
    {now < retryAt && <p role="status">Yaklaşık {Math.ceil((retryAt - now) / 1000)} saniye bekleyin.</p>}
    {(!isTenantBookingHost() || hasSyntheticDelivery()) && token && result && !noAuthority && <div className={styles.resultConsent}><WhatsAppConsent id={id} token={token} /></div>}
  </section>
}

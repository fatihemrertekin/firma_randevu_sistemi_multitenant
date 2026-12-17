import { useEffect, useRef, useState } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { formatBusinessDateTime } from '../../app/format'
import useNavigationGuard from '../../app/useNavigationGuard'
import { newRequestId, RequestVerificationError } from '../../app/api'
import { BookingError, businessDay, cancellationReasons, errorMessage, formatDay, formatTime, get, isForgotten, isResult, post, priceLabel, resultPath, type Receipt, type Result } from './publicBookingApi'
import { bookingBase, isTenantBookingHost } from './bookingScope'
import { useClock } from './BookingWizard'
import styles from './PublicBooking.module.css'
import { hasSyntheticDelivery } from '../auth/tenantIdentityScope'
import WhatsAppConsent from '../whatsapp/WhatsAppConsent'

const labels = { Pending: 'İşletme onayı bekleniyor', Confirmed: 'Randevunuz onaylandı', Cancelled: 'Randevu iptal edildi', Completed: 'Tamamlandı', NoShow: 'Gelinmedi' }
export default function BookingResult({ id, initialResult, initialToken, receipt, lookupAvailable }: {
  id: string; initialResult?: Result; initialToken?: string; receipt?: Receipt; lookupAvailable?: boolean
}) {
  const usesSession = isTenantBookingHost()
  const [result, setResult] = useState(initialResult), [token] = useState(initialToken ?? receipt?.token ?? '')
  const linkToExchange = useRef(usesSession ? initialToken : undefined)
  const canRead = usesSession || !!token
  const [busy, setBusy] = useState(false), [reading, setReading] = useState(usesSession || !!initialToken), [failure, setFailure] = useState<unknown>(null), [notice, setNotice] = useState(''), [confirm, setConfirm] = useState(false), [showLink, setShowLink] = useState(false), [retryAt, setRetryAt] = useState(0)
  const cancelCommand = useRef<{ version: string; requestKey: string } | null>(null), pending = useRef(false), readPending = useRef(false), epoch = useRef(0)
  const guard = useRef({ dirty: false, profileDirty: false, busy: false })
  const heading = useRef<HTMLHeadingElement>(null)
  const cancelHeading = useRef<HTMLHeadingElement>(null)
  const cancelTrigger = useRef<HTMLButtonElement>(null), returningFocus = useRef(false)
  const now = useClock(), [unknownCancel, setUnknownCancel] = useState(false)
  useEffect(() => { guard.current = { dirty: !!receipt && !token || unknownCancel, profileDirty: false, busy } }, [receipt, token, unknownCancel, busy])
  useNavigationGuard(guard, () => {})
  const [revision, setRevision] = useState(0)
  function reload() { if (!canRead || pending.current || readPending.current || Date.now() < retryAt) return; setReading(true); setRevision(v => v + 1) }
  useEffect(() => {
    if (!canRead) return
    const controller = new AbortController(), generation = epoch.current
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(15000)])
    const endpoint = `/appointments/${id}`
    readPending.current = true
    const exchange = linkToExchange.current
    const request = exchange ? post(endpoint + '/session', {}, isResult, exchange, signal)
      : get(endpoint, isResult, signal, usesSession ? undefined : token)
    void request.then(value => {
      if (controller.signal.aborted || generation !== epoch.current) return
      if (value.id !== id) throw new Error('invalid-response')
      linkToExchange.current = undefined
      setResult(value); setFailure(null)
    }).catch((e: unknown) => {
      if (controller.signal.aborted || generation !== epoch.current) return
      setFailure(e)
      if (e instanceof BookingError && e.status === 429) setRetryAt(e.retryAt)
      if (e instanceof BookingError && e.status === 403) { setResult(undefined); setShowLink(false) }
    }).finally(() => { if (!controller.signal.aborted) { readPending.current = false; setReading(false) } })
    return () => { controller.abort(); readPending.current = false }
  }, [canRead, id, token, usesSession, revision])
  useEffect(() => {
    const focus = () => { if (document.visibilityState === 'visible' && canRead && !pending.current && !readPending.current && Date.now() >= retryAt) { setReading(true); setRevision(v => v + 1) } }
    document.addEventListener('visibilitychange', focus)
    return () => document.removeEventListener('visibilitychange', focus)
  }, [canRead, retryAt])
  useEffect(() => { heading.current?.focus() }, [result?.status])
  useEffect(() => {
    if (confirm) cancelHeading.current?.focus()
    if (!confirm && returningFocus.current) { cancelTrigger.current?.focus(); returningFocus.current = false }
  }, [confirm])
  async function cancel() {
    if (!canRead || !result || pending.current || now < retryAt) return
    pending.current = true; epoch.current++; setBusy(true); setFailure(null); setNotice('')
    cancelCommand.current ??= { version: result.version, requestKey: newRequestId() }
    setUnknownCancel(true)
    try {
      const value = await post(`/appointments/${id}/cancel`, cancelCommand.current, isResult, usesSession ? undefined : token)
      if (value.id !== id) throw new Error('invalid-response')
      setResult(value); cancelCommand.current = null; setUnknownCancel(false); setConfirm(false); setNotice('Randevu iptal edildi.')
    } catch (e) {
      setFailure(e)
      if (!unknownCancel && e instanceof RequestVerificationError) { cancelCommand.current = null; setUnknownCancel(false); setConfirm(false) }
      if (e instanceof BookingError) {
        if (e.status === 429) setRetryAt(e.retryAt)
        if (e.status === 403) { setResult(undefined); setShowLink(false); setUnknownCancel(false) }
        if (e.status === 409) { setReading(true); setRevision(v => v + 1) }
        if (!unknownCancel && [400,403,409,429].includes(e.status)) { cancelCommand.current = null; setUnknownCancel(false); setConfirm(false) }
      }
    } finally { pending.current = false; setBusy(false) }
  }
  async function forget() {
    if (!usesSession || pending.current || unknownCancel || Date.now() < retryAt) return
    const destination = bookingBase(window.location.pathname)
    if (!destination) return
    pending.current = true; epoch.current++; setBusy(true); setFailure(null)
    try {
      await post(`/appointments/${id}/session/forget`, {}, isForgotten)
      guard.current.busy = false
      window.location.replace(destination)
    } catch (e) {
      setFailure(e)
      if (e instanceof BookingError && e.status === 429) setRetryAt(e.retryAt)
    } finally { pending.current = false; setBusy(false) }
  }
  const approvalDeadline = result?.status === 'Pending' ? result.pendingExpiresAt : null
  const approvalExpired = approvalDeadline !== null && now >= Date.parse(approvalDeadline)
  const canCancel = result && canRead && ['Pending','Confirmed'].includes(result.status) && now < Date.parse(result.startsAt) && now <= Date.parse(result.cancellationDeadline) && (result.status !== 'Pending' || !!approvalDeadline && !approvalExpired)
  const link = token ? `${window.location.origin}${resultPath(id)}#erisim=${token}` : ''
  async function copyLink() {
    try { await navigator.clipboard.writeText(link); setNotice('Sonuç bağlantısı kopyalandı. Güvenli bir yerde saklayın.'); setShowLink(false) }
    catch { setNotice('Bağlantı kopyalanamadı. Aşağıdaki bağlantıyı seçerek kendiniz kopyalayın.'); setShowLink(true) }
  }
  const noAuthority = failure instanceof BookingError && failure.status === 403
  const startDay = result && businessDay(new Date(result.startsAt))
  const endDay = result && businessDay(new Date(result.endsAt))
  return <section aria-label="Randevu sonucu">
    <div className={styles.resultHeader}>
      <h1 tabIndex={-1} ref={heading}>{approvalExpired ? 'Onay süresi doldu' : result ? labels[result.status] : 'Randevu sonucu'}</h1>
      {approvalDeadline && <>
        <p><strong>Son onay zamanı</strong> <time dateTime={approvalDeadline}>{formatBusinessDateTime(approvalDeadline)}</time> (İstanbul saati)</p>
        <p>{approvalExpired
          ? 'Güncel sonucu görmek için durumu güncelleyin.'
          : 'Randevunuz işletmenin onayıyla kesinleşir. İşletme bu zamana kadar onay vermezse talebiniz iptal edilir.'}</p>
      </>}
    </div>
    <ErrorMessage message={noAuthority ? usesSession
      ? lookupAvailable ? 'Bu tarayıcıdaki erişim sona erdi. Randevularım bölümünde telefonunuzu doğrulayarak tekrar erişebilirsiniz.'
        : 'Bu tarayıcıda geçerli randevu erişimi yok. Erişim süresi dolmuşsa işletmeyle iletişime geçin.'
      : 'Bağlantı geçersiz veya süresi dolmuş. Kaydettiğiniz güncel bağlantıyı kullanın; açılmıyorsa işletmeyle iletişime geçin.' : failure ? errorMessage(failure) : ''}/>
    {notice && <p role="status">{notice}</p>}
    {!usesSession && !token && !receipt && <p>Bu randevuyu açmak için kaydettiğiniz tam sonuç bağlantısını kullanın. Yalnız randevu numarası erişim sağlamaz.</p>}
    {reading && <p role="status">Güncel sonuç yükleniyor…</p>}
    {result && <div className={`${styles.layout} ${styles.resultLayout}`}><div className={styles.form}>
      <h2>Sonuç bağlantısı ve işlemler</h2>
      {result.status === 'Cancelled' && <p>{result.cancellationReason ? cancellationReasons[result.cancellationReason] : 'Bu randevu artık geçerli değil.'}</p>}
      <p>İptal son anı: {formatBusinessDateTime(result.cancellationDeadline)}</p>
      {!canCancel && ['Pending','Confirmed'].includes(result.status) && <p>Bu görünümden şu anda iptal edilemiyor. Güncel durumu kontrol edin; gerekirse işletmeyle iletişime geçin.</p>}
      {usesSession ? <p>{lookupAvailable
        ? 'Başka bir cihazda veya oturumunuz sona erdiğinde Randevularım bölümünden telefonunuzu doğrulayabilirsiniz.'
        : 'Erişim süreniz boyunca bu sayfayı aynı tarayıcıda yeniden açabilirsiniz.'}</p>
        : token && <p>Bu bağlantıyı kaydedin. Bağlantıya sahip olan kişi bu randevuyu görüntüleyebilir ve süre uygunsa iptal edebilir. Sayfayı yenilerseniz kaydettiğiniz bağlantıyı yeniden açmanız gerekir.</p>}
      {canRead && <div className={styles.resultControls}>
        {token && <Button variant={usesSession ? 'outline' : 'primary'} disabled={busy || noAuthority} onClick={() => void copyLink()}>Sonuç bağlantısını kopyala</Button>}
        <Button variant={usesSession ? 'primary' : 'outline'} disabled={busy || reading || now < retryAt} onClick={reload}>Durumu güncelle</Button>
        {usesSession && <Button variant="ghost" disabled={busy || reading || unknownCancel || now < retryAt} onClick={() => void forget()}>Bu tarayıcıdaki erişimi kaldır</Button>}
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
      <h2>{result.status === 'Pending' ? 'Randevu talebiniz' : 'Randevunuz'}</h2>
      <div><span>Hizmet</span><strong>{result.serviceName}</strong><p>Hizmet tutarı: {priceLabel(result.price, result.currency)}</p></div>
      <div><span>Çalışan</span><strong>{result.staffName}</strong></div>
      <div><span>Tarih ve saat · İstanbul saati</span>
        <strong>{startDay && formatDay(startDay)}</strong>
        <p>{formatTime(result.startsAt)} – {endDay && endDay !== startDay && `${formatDay(endDay)} · `}{formatTime(result.endsAt)}</p>
      </div>
    </aside></div>}
    {!result && canRead && !noAuthority && <Button disabled={reading || now < retryAt} onClick={reload}>Yeniden dene</Button>}
    {now < retryAt && <p role="status">Yaklaşık {Math.ceil((retryAt - now) / 1000)} saniye bekleyin.</p>}
    {(!isTenantBookingHost() || hasSyntheticDelivery()) && token && result && !noAuthority && <div className={styles.resultConsent}><WhatsAppConsent id={id} token={token} /></div>}
  </section>
}

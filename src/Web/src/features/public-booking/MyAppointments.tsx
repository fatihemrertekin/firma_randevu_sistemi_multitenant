import { useEffect, useRef, useState } from 'react'
import { newRequestId } from '../../app/api'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { invalidPhone, isTurkishMobile, useClock } from './BookingWizard'
import { bookingBase } from './bookingScope'
import { BookingError, errorMessage, isEmptyResponse, isLookupPage, isResult, post, type Result } from './publicBookingApi'
import styles from './PublicBooking.module.css'
import useBookingOtp from './useBookingOtp'
import usePublicRead from './usePublicRead'

const api = '/my-appointments'
const appointmentTime = new Intl.DateTimeFormat('tr-TR', {
  timeZone: 'Europe/Istanbul', dateStyle: 'long', timeStyle: 'short',
})
type Props = { enabled: boolean; loading: boolean; catalogError?: unknown; phoneLink?: string | null }
type Cancel = { appointment: Result; requestKey: string; uncertain: boolean }

export default function MyAppointments({ enabled, loading, catalogError, phoneLink }: Props) {
  const now = useClock()
  const [phone, setPhone] = useState('')
  const [phoneError, setPhoneError] = useState('')
  const [page, setPage] = useState(1)
  const [revision, setRevision] = useState(0)
  const [cancel, setCancel] = useState<Cancel | null>(null)
  const [busy, setBusy] = useState(false)
  const [retryAt, setRetryAt] = useState(0)
  const [locking, setLocking] = useState(false)
  const [failure, setFailure] = useState('')
  const [notice, setNotice] = useState('')
  const phoneInput = useRef<HTMLInputElement>(null)
  const codeInput = useRef<HTMLInputElement>(null)
  const cancelHeading = useRef<HTMLHeadingElement>(null)
  const channel = useRef<BroadcastChannel | null>(null)
  const pending = useRef(false)
  const otp = useBookingOtp(phone, now, api + '/otp')
  const read = usePublicRead(enabled && !locking ? `${api}?page=${page}` : null, isLookupPage, revision)
  const expired = !!read?.data && now >= Date.parse(read.data.expiresAt)
  const needsPhone = expired || read?.error instanceof BookingError && read.error.status === 403
  const items = expired ? undefined : read?.data?.items
  const resendTime = `${Math.floor(otp.resendSeconds / 60)}:${String(otp.resendSeconds % 60).padStart(2, '0')}`

  useEffect(() => { if (otp.issued) codeInput.current?.focus() }, [otp.issued])
  useEffect(() => { if (cancel) cancelHeading.current?.focus() }, [cancel])
  useEffect(() => {
    if (!enabled || typeof BroadcastChannel === 'undefined') return
    const base = bookingBase(window.location.pathname)
    if (!base) return
    const notifications = new BroadcastChannel(`firma-randevu:my-appointments:${base}`)
    channel.current = notifications
    notifications.onmessage = event => {
      if (event.data !== 'logout') return
      setCancel(null)
      setFailure('')
      setNotice('Oturum kapatıldı.')
      setPage(1)
      setRevision(value => value + 1)
    }
    return () => { channel.current = null; notifications.close() }
  }, [enabled])

  function refresh(firstPage = false) {
    if (firstPage) setPage(1)
    setRevision(value => value + 1)
  }

  async function logout() {
    if (pending.current) return
    pending.current = true
    setLocking(true)
    setBusy(true)
    setCancel(null)
    setFailure('')
    setNotice('')
    try {
      await post(api + '/forget', {}, isEmptyResponse)
      otp.reset()
      setPhone('')
      setPhoneError('')
      setNotice('Oturum kapatıldı.')
      channel.current?.postMessage('logout')
      refresh(true)
      setLocking(false)
    } catch (error) {
      setFailure(errorMessage(error))
    } finally {
      pending.current = false
      setBusy(false)
    }
  }

  async function cancelAppointment() {
    if (!cancel || pending.current || Date.now() < retryAt) return
    pending.current = true
    setBusy(true)
    setFailure('')
    setNotice('')
    const { appointment, requestKey } = cancel
    try {
      const result = await post(`${api}/${appointment.id}/cancel`, { requestKey, version: appointment.version }, isResult)
      if (result.id !== appointment.id || result.status !== 'Cancelled') throw new Error('invalid-response')
      setCancel(null)
      setNotice('Randevu iptal edildi.')
      refresh()
    } catch (error) {
      setFailure(errorMessage(error))
      if (error instanceof BookingError && error.status === 429) setRetryAt(error.retryAt || Date.now() + 60_000)
      if (error instanceof BookingError && [400, 403, 404, 409].includes(error.status)) {
        setCancel(null)
        refresh(error.status === 403)
      } else setCancel({ appointment, requestKey, uncertain: true })
    } finally {
      pending.current = false
      setBusy(false)
    }
  }

  return <section aria-labelledby="my-appointments-title" className={styles.lookup}>
    <h1 id="my-appointments-title">Randevularım</h1>
    {notice && <p role="status">{notice}</p>}
    {failure && <ErrorMessage message={failure}/>}
    {(loading || enabled && read === null && !locking) && <p role="status">Yükleniyor…</p>}
    {catalogError != null && <ErrorMessage message={errorMessage(catalogError)}/>}
    {!loading && !enabled && catalogError == null && <p>Randevularınıza çevrim içi erişim şu anda kullanılamıyor.</p>}
    {locking && <Button loading={busy} onClick={() => void logout()}>{busy ? 'Oturum kapatılıyor…' : 'Oturumu kapatmayı yeniden dene'}</Button>}
    {enabled && !locking && read?.error != null && !needsPhone && <div>
      <ErrorMessage message={errorMessage(read.error)}/>
      <Button onClick={() => refresh()}>Yeniden dene</Button>
    </div>}
    {enabled && !locking && needsPhone && <div className={styles.form}>
      <p>{expired ? 'Oturumunuzun süresi doldu. Telefonunuzu yeniden doğrulayın.' : 'Randevularınızı görmek için rezervasyonda kullandığınız telefonu doğrulayın.'}</p>
      <form className={styles.otp} onSubmit={event => {
        event.preventDefault()
        if (!isTurkishMobile(phone)) { setPhoneError(invalidPhone); phoneInput.current?.focus(); return }
        if (otp.issued && !otp.expired && otp.code.length === 6) {
          void otp.verify().then(ok => { if (ok) { otp.reset(); setPhone(''); setNotice('Telefon doğrulandı.'); refresh(true) } })
        } else if (!otp.issued || otp.expired) void otp.send()
      }}>
        <FormField id="lookup-phone" label="Cep telefonu" error={phoneError}>
          <Input ref={phoneInput} type="tel" autoComplete="tel" disabled={otp.busy} value={phone}
            onChange={event => { setPhone(event.target.value); setPhoneError(''); otp.reset() }}/>
        </FormField>
        {otp.issued && <FormField id="lookup-code" label="WhatsApp doğrulama kodu" hint="Altı haneli kodu yazın veya yapıştırın.">
          <Input ref={codeInput} type="text" inputMode="numeric" autoComplete="one-time-code" value={otp.code}
            disabled={otp.busy || otp.expired} onChange={event => otp.setCode(event.target.value)}
            onPaste={event => { event.preventDefault(); otp.setCode(event.clipboardData.getData('text')) }}/>
        </FormField>}
        {otp.expired && <p role="status">Kodun süresi doldu. Yeni bir kod isteyin.</p>}
        {otp.error && <ErrorMessage message={otp.error}/>}
        {otp.issued && !otp.expired && <Button type="submit" variant="primary" loading={otp.busy} disabled={otp.code.length !== 6}>Kodu doğrula</Button>}
        <Button type={otp.issued && !otp.expired ? 'button' : 'submit'} loading={otp.busy} disabled={otp.resendSeconds > 0}
          onClick={otp.issued && !otp.expired ? () => void otp.send() : undefined}>
          {otp.resendSeconds > 0 ? `Yeni kod için ${resendTime} bekleyin` : otp.issued ? 'Yeni kod gönder' : 'WhatsApp kodu gönder'}
        </Button>
      </form>
    </div>}
    {items && <div>
      <Button variant="outline" loading={busy && !cancel} disabled={busy} onClick={() => void logout()}>Oturumu kapat</Button>
      {items.length === 0 && <p>Burada görüntülenebilen bir randevu yok. Varsa kayıtlı sonuç bağlantınızı açın veya işletmeyle iletişime geçin.</p>}
      <ul className={styles.lookupCards}>
        {items.map(item => {
          const approvalExpired = item.status === 'Pending' && item.pendingExpiresAt !== null && Date.parse(item.pendingExpiresAt) <= now
          const canCancel = (item.status === 'Confirmed' || item.status === 'Pending' && !!item.pendingExpiresAt && !approvalExpired) &&
            now < Date.parse(item.startsAt) && now <= Date.parse(item.cancellationDeadline)
          const status = item.status === 'Cancelled' ? 'İptal edildi' : approvalExpired ? 'Onay süresi doldu' : item.status === 'Pending' ? 'Onay bekliyor' : 'Onaylandı'
          return <li key={item.id} className={styles.form}>
            <h2>{item.serviceName}</h2>
            <p>{item.staffName} · <time dateTime={item.startsAt}>{appointmentTime.format(new Date(item.startsAt))}</time></p>
            <p><strong>{status}</strong></p>
            {canCancel && !cancel && <Button id={`cancel-${item.id}`} variant="outline" disabled={busy} onClick={() => {
              setCancel({ appointment: item, requestKey: newRequestId(), uncertain: false })
              setFailure('')
              setNotice('')
            }}>Randevuyu iptal et</Button>}
            {cancel?.appointment.id === item.id && <div className={styles.note}>
              <h3 ref={cancelHeading} tabIndex={-1}>{cancel.uncertain ? 'İptal sonucu doğrulanamadı' : 'Bu randevu iptal edilsin mi?'}</h3>
              <div className={styles.resultControls}>
                {!cancel.uncertain && <Button disabled={busy} onClick={() => {
                  setCancel(null)
                  requestAnimationFrame(() => document.getElementById(`cancel-${item.id}`)?.focus())
                }}>Vazgeç</Button>}
                <Button variant="destructive" loading={busy} disabled={now < retryAt} onClick={() => void cancelAppointment()}>
                  {cancel.uncertain ? 'Aynı iptali yeniden dene' : 'Evet, randevuyu iptal et'}
                </Button>
              </div>
            </div>}
          </li>
        })}
      </ul>
      {read?.data && (page > 1 || read.data.hasMore) && <nav aria-label="Randevu sayfaları" className={styles.resultControls}>
        <Button disabled={page === 1 || !!cancel || busy} onClick={() => setPage(value => value - 1)}>Önceki sayfa</Button>
        <Button disabled={!read.data.hasMore || !!cancel || busy} onClick={() => setPage(value => value + 1)}>Sonraki sayfa</Button>
      </nav>}
    </div>}
    {phoneLink && <p>Yardıma ihtiyacınız varsa <a href={`tel:${phoneLink}`}>işletmeyi arayın</a>.</p>}
  </section>
}

import { useEffect, useRef, useState } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import Pagination from '../../components/Pagination'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { formatBusinessDateTime } from '../../app/format'
import useNavigationGuard from '../../app/useNavigationGuard'
import { newRequestId, RequestVerificationError } from '../../app/api'
import { isDay } from '../appointments/appointmentsApi'
import { BookingError, businessDay, nextDay, formatDay, formatTime, priceLabel, errorMessage, isCatalog, isMembers, isAvailability, isResult, newBookingProof, post, type Catalog, type Service, type Member, type Intent, type Result, type Receipt } from './publicBookingApi'
import { isTenantBookingHost } from './bookingScope'
import usePublicRead from './usePublicRead'
import styles from './PublicBooking.module.css'
import BookingDatePicker from './BookingDatePicker'
import useBookingOtp from './useBookingOtp'

export function useClock(active = true) {
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    if (!active) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [active])
  return now
}
type Props = { onCreated: (value: Result, receipt: Receipt) => void; onBusiness: (value: Catalog['business'], otpRequired: boolean) => void }
export const invalidPhone = 'Geçerli bir Türkiye cep telefonu numarası girin.'

export function isTurkishMobile(input: string) {
  // Keep the accepted characters and prefixes aligned with TurkishPhone.TryNormalize.
  const phone = input.replace(/^\p{White_Space}+|\p{White_Space}+$/gu, '')
  if (phone.length > 32 || !/^\+?[0-9 ()-]+$/u.test(phone)) return false
  const digits = phone.replace(/[^0-9]/gu, '')
  return phone.startsWith('+') ? /^905[0-9]{9}$/u.test(digits) : /^(?:0|90)?5[0-9]{9}$/u.test(digits)
}

export default function BookingWizard({ onCreated, onBusiness }: Props) {
  const [step, setStep] = useState(1), [page, setPage] = useState(1), [memberPage, setMemberPage] = useState(1), [size, setSize] = useState(20), [revision, setRevision] = useState(0)
  const [service, setService] = useState<Service | null>(null), [member, setMember] = useState<Member | null>(null), [day, setDay] = useState(businessDay), [start, setStart] = useState('')
  const [name, setName] = useState(''), [phone, setPhone] = useState('')
  const [phoneError, setPhoneError] = useState(false)
  const phoneInput = useRef<HTMLInputElement>(null)
  const [busy, setBusy] = useState(false), [failure, setFailure] = useState<unknown>(null), [uncertain, setUncertain] = useState(false), [retryAt, setRetryAt] = useState(0)
  const pending = useRef(false), request = useRef<Intent | null>(null)
  const guard = useRef({ dirty: false, profileDirty: false, busy: false }), heading = useRef<HTMLHeadingElement>(null)
  const catalog = usePublicRead(`/catalog?page=${page}&pageSize=${size}`, isCatalog, revision)
  const members = usePublicRead(service ? `/staff?serviceId=${service.id}&page=${memberPage}&pageSize=${size}` : null, isMembers, revision)
  const availability = usePublicRead(service && member && isDay(day) ? `/availability?serviceId=${service.id}&staffMemberId=${member.id}&date=${day}` : null, isAvailability, revision)
  const now = useClock(step >= 4 || retryAt > 0), policy = catalog?.data?.policy
  const otpRequired = catalog?.data?.phoneVerificationRequired === true
  const otp = useBookingOtp(phone, now)
  const otpInput = useRef<HTMLInputElement>(null)
  const businessPhone = catalog?.data?.business.phone
  useEffect(() => { if (catalog?.data) onBusiness(catalog.data.business, otpRequired) }, [catalog, onBusiness, otpRequired])
  useEffect(() => { guard.current = { dirty: !!service || !!name || !!phone || uncertain, profileDirty: false, busy }; }, [service, name, phone, uncertain, busy])
  useNavigationGuard(guard, () => {})
  useEffect(() => { heading.current?.focus() }, [step])
  const readError = step === 1 ? catalog?.error : step === 2 ? members?.error : step === 3 ? availability?.error : null
  const shownError = failure ?? readError
  const fields = shownError instanceof BookingError ? shownError.fields : {}
  useEffect(() => {
    const field = shownError instanceof BookingError ? Object.keys(shownError.fields)[0] : undefined
    if (field) document.getElementById(`booking-${field}`)?.focus()
  }, [shownError])
  function invalidate() { request.current = null; setFailure(null) }
  function rejectPhone() {
    setPhoneError(true)
    phoneInput.current?.focus()
  }
  function changeStep(value: number) { if (busy || uncertain) return; invalidate(); setStep(value) }
  async function run(action: () => Promise<void>) {
    if (pending.current || Date.now() < retryAt) return
    pending.current = true; setBusy(true); setFailure(null)
    try { await action() }
    catch (e) { setFailure(e); if (e instanceof BookingError && Object.keys(e.fields).some(x => ['customerName', 'customerPhone'].includes(x))) setStep(4); if (e instanceof BookingError && e.status === 429) setRetryAt(e.retryAt) }
    finally { pending.current = false; setBusy(false) }
  }
  async function currentIntent(): Promise<Intent> {
    if (!service || !member || !availability?.data || !policy || !start || availability.data.serviceVersion !== service.version || availability.data.policyVersion !== policy.version) throw new BookingError(409)
    const proof = otpRequired ? otp.proof() : isTenantBookingHost() ? await newBookingProof() : {
      requestKey: newRequestId(),
      accessSecret: btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(32)))).replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', ''),
    }
    if (!proof) throw new BookingError(403, 'booking_phone_verification_required')
    return { ...proof, serviceId: service.id, serviceVersion: service.version, policyVersion: policy.version, staffMemberId: member.id, startsAt: start, customerName: name.trim(), customerPhone: phone }
  }
  const send = () => run(async () => {
    request.current ??= await currentIntent()
    // Once a create was sent, only the same receipt/content may resolve an unknown result.
    setUncertain(true)
    try {
      const value = await post('/appointments', request.current, isResult)
      guard.current.dirty = false; guard.current.busy = false
      onCreated(value, { token: request.current.accessSecret })
    } catch (e) {
      // A rejected retry cannot settle the earlier request whose response was lost.
      if (!uncertain && (e instanceof RequestVerificationError || e instanceof BookingError && [400,403,404,409,429].includes(e.status))) setUncertain(false)
      if (!uncertain && e instanceof BookingError && e.code === 'booking_phone_verification_required') {
        otp.reset()
        request.current = null
        setStep(4)
      }
      throw e
    }
  })
  const labels = ['Hizmet', 'Çalışan', 'Tarih ve saat', 'İletişim', 'Son kontrol']
  const waiting = busy || otp.busy || now < retryAt
  const deadline = policy && start ? Date.parse(start) - policy.customerCancellationLeadMinutes * 60000 : null
  const summary = <aside className={styles.summary} aria-label="Seçimleriniz"><h2>Randevu özeti</h2>
    {catalog?.data?.business.name && <p>{catalog.data.business.name}</p>}
    {!service && <p>Hizmetinizi seçtiğinizde süre ve ücret burada görünür.</p>}
    {service && <div><span>Hizmet</span><Button variant="ghost" disabled={busy || uncertain} onClick={() => changeStep(1)} aria-label="Hizmeti değiştir">Değiştir</Button><strong>{service.name}</strong><p>{service.durationMinutes} dk · {priceLabel(service.price, service.currency)}</p></div>}
    {member && <div><span>Çalışan</span><Button variant="ghost" disabled={busy || uncertain} onClick={() => changeStep(2)} aria-label="Çalışanı değiştir">Değiştir</Button><strong>{member.name}</strong></div>}
    {start && <div><span>Tarih ve saat</span><Button variant="ghost" disabled={busy || uncertain} onClick={() => changeStep(3)} aria-label="Zamanı değiştir">Değiştir</Button><strong>{formatDay(day)} · {formatTime(start)}</strong><p>İstanbul saati</p></div>}
  </aside>
  function paging(data: { page: number; pageSize: number; totalCount: number; hasMore: boolean; items: unknown[] }, staff = false) {
    return <Pagination page={data.page} pageSize={data.pageSize} itemCount={data.items.length} totalCount={data.totalCount} hasNext={data.hasMore} disabled={busy} label={staff ? 'Çalışan sayfaları' : 'Hizmet sayfaları'} onPageChange={staff ? setMemberPage : setPage} onPageSizeChange={value => { setSize(value); setPage(1); setMemberPage(1) }} />
  }
  const today = businessDay()
  const changeDay = (value: string) => {
    if (value === day) return
    invalidate(); setDay(value); setStart('')
  }
  const stepHeading = ['Hizmet seçin', 'Çalışan seçin', 'Tarih ve saat seçin', 'İletişim bilgileriniz', 'Son kontrol'][step - 1]
  const navigation = (back: number, next: number, enabled: boolean) => <div className={styles.actions}>
    {back > 0 && <Button onClick={() => changeStep(back)}>Geri</Button>}
    <Button variant="primary" disabled={!enabled} onClick={() => setStep(next)}>Devam et</Button>
  </div>
  return <div className={styles.wizard}>
    <div className={styles.intro}>
      <h1>Randevu alın</h1>
      <ol className={styles.steps} aria-label="Rezervasyon adımları">
        {labels.map((label, index) => <li key={label} data-complete={index + 1 < step || undefined} aria-current={step === index + 1 ? 'step' : undefined}><span>{index + 1}</span>{label}</li>)}
      </ol>
      <p className={styles.mobileStep}>Adım {step} / {labels.length} · {labels[step - 1]}</p>
    </div>
    <div className={styles.layout}>
      <section className={styles.form} aria-labelledby="booking-step">
        <h2 id="booking-step" ref={heading} tabIndex={-1}>{stepHeading}</h2>
        <ErrorMessage message={shownError instanceof BookingError && shownError.code === 'booking_phone_verification_required' ? 'Telefon doğrulamanızın süresi doldu. Yeni kod isteyin.' : shownError instanceof BookingError && shownError.status === 403 ? 'Bu istek için yetki doğrulanamadı.' : shownError ? errorMessage(shownError) : ''}/>
        {!!readError && <Button onClick={() => setRevision(value => value + 1)}>Yeniden dene</Button>}
        {failure instanceof BookingError && [404,409].includes(failure.status) && failure.code !== 'booking_request_restricted' && !uncertain && <Button onClick={() => { invalidate(); setRevision(value => value + 1); setService(null); setMember(null); setStart(''); setStep(1) }}>Güncel seçenekleri yükle</Button>}
        {failure instanceof BookingError && failure.status === 403 && !uncertain && <Button onClick={() => { invalidate(); setStep(4) }}>Bilgileri gözden geçir</Button>}
        {now < retryAt && <p role="status">Yeniden denemek için yaklaşık {Math.ceil((retryAt - now) / 1000)} saniye bekleyin.</p>}
        {step === 1 && <>
          {!catalog && <p role="status">Hizmetler yükleniyor…</p>}
          {catalog?.data && <>
            {catalog.data.totalCount === 0 ? <p>Çevrim içi seçilebilecek hizmet bulunmuyor. İşletmeyle iletişime geçin.</p> : <>
              <fieldset className={styles.choices} aria-label="Hizmetler">
                {catalog.data.items.map(item => <label className={styles.serviceChoice} key={item.id}>
                  <input type="radio" name="service" checked={service?.id === item.id} onChange={() => { invalidate(); setService(item); setMember(null); setMemberPage(1); setStart('') }}/>
                  <span className={styles.choiceName}>{item.name}</span>
                  <span className={styles.serviceFacts}><small>{item.durationMinutes} dk</small><strong>{priceLabel(item.price, item.currency)}</strong></span>
                </label>)}
              </fieldset>
              {paging(catalog.data)}
            </>}
            {navigation(0, 2, !!service)}
          </>}
        </>}
        {step === 2 && <>
          {!members && <p role="status">Çalışanlar yükleniyor…</p>}
          {members?.data && <>
            {members.data.totalCount === 0 ? <p>Bu hizmet için çevrim içi seçilebilecek çalışan bulunmuyor. Başka hizmet seçin veya işletmeyle iletişime geçin.</p> : <>
              <fieldset className={`${styles.choices} ${styles.staff}`} aria-label="Çalışanlar">
                {members.data.items.map(item => <label key={item.id}>
                  <input type="radio" name="member" checked={member?.id === item.id} onChange={() => { invalidate(); setMember(item); setStart('') }}/>
                  <span className={styles.choiceName}>{item.name}</span>
                </label>)}
              </fieldset>
              {paging(members.data, true)}
            </>}
          </>}
          {navigation(1, 3, !!member && !!members?.data)}
        </>}
        {step === 3 && <>
          <BookingDatePicker day={day} min={today} max={policy ? nextDay(today, policy.horizonDays) : undefined} error={fields.date} onChange={changeDay} />
          <div className={styles.timeHeading}><h3>Uygun saatler</h3><p>İstanbul saati</p></div>
          {!availability && isDay(day) && <p role="status">Saatler yükleniyor…</p>}
          {availability?.data && (availability.data.startsAt.length === 0
            ? <p>Bu çalışan için seçtiğiniz gün uygun saat bulunmuyor. Başka tarih veya çalışan seçin.</p>
            : <fieldset className={`${styles.choices} ${styles.times}`} aria-label="Uygun saatler">
              {[...availability.data.startsAt].sort().map(value => <label key={value}>
                <input type="radio" name="time" checked={start === value} onChange={() => setStart(value)}/>{formatTime(value)}
              </label>)}
            </fieldset>)}
          {navigation(2, 4, !!start && !!availability?.data?.startsAt.includes(start))}
        </>}
        {step === 4 && <form onSubmit={event => {
          event.preventDefault()
          if (!isTurkishMobile(phone)) { rejectPhone(); return }
          setPhoneError(false)
          if (otpRequired && !otp.verified) {
            if (otp.issued && !otp.expired && otp.code.length === 6) void otp.verify()
            else otpInput.current?.focus()
            return
          }
          setStep(5)
        }}>
          <FormField id="booking-customerName" label="Adınız ve soyadınız" error={fields.customerName}>
            <Input autoComplete="name" required minLength={2} maxLength={100} value={name} disabled={waiting} onChange={event => { invalidate(); setName(event.target.value) }}/>
          </FormField>
          <FormField id="booking-customerPhone" label="Cep telefonu" error={phoneError ? invalidPhone : fields.customerPhone}
            hint={phoneError || fields.customerPhone ? undefined : otpRequired ? 'Doğrulama kodu Firma Randevu WhatsApp hesabından gelir.' : 'İşletme bu numaradan size ulaşabilir. Numaranın size ait olup olmadığı doğrulanmaz.'}>
            <Input ref={phoneInput} type="tel" inputMode="tel" autoComplete="tel" required maxLength={32} value={phone} disabled={waiting}
              onInvalid={event => { event.preventDefault(); rejectPhone() }}
              onChange={event => { invalidate(); otp.reset(); setPhoneError(false); setPhone(event.target.value) }} />
          </FormField>
          {otpRequired && <div className={`${styles.note} ${styles.otp}`}>
            {otp.verified ? <p role="status">Telefon numaranız doğrulandı.</p> : <>
              <Button type="button" disabled={waiting || otp.resendSeconds > 0} onClick={() => {
                if (!isTurkishMobile(phone)) { rejectPhone(); return }
                void otp.send().then(sent => { if (sent) otpInput.current?.focus() })
              }}>{otp.resendSeconds > 0 ? `Yeniden gönder (${otp.resendSeconds} sn)` : otp.issued ? 'Yeni kod gönder' : 'WhatsApp kodu gönder'}</Button>
              {otp.issued && <>
                {!otp.expired && <p role="status">WhatsApp’taki kodu buraya girin.</p>}
                <FormField id="booking-otp" label="6 haneli doğrulama kodu" error={otp.error || undefined}>
                  <Input ref={otpInput} inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={otp.code}
                    onPaste={event => { event.preventDefault(); otp.setCode(event.clipboardData.getData('text')) }}
                    disabled={waiting || otp.expired} onChange={event => otp.setCode(event.target.value)} />
                </FormField>
                <Button type="button" disabled={waiting || otp.expired || otp.code.length !== 6} onClick={() => void otp.verify()}>Kodu doğrula</Button>
                {otp.expired && <p role="status">Kodun süresi doldu. Yeni kod isteyin.</p>}
              </>}
              {!otp.issued && <ErrorMessage message={otp.error}/>}
            </>}
            <p>WhatsApp kullanamıyorsanız {businessPhone ? <a href={`tel:${businessPhone}`}>işletmeyi arayarak</a> : 'işletmeyle iletişime geçerek'} randevu alabilirsiniz.</p>
          </div>}
          <div className={styles.actions}><Button disabled={waiting} onClick={() => changeStep(3)}>Geri</Button><Button variant="primary" type="submit" disabled={waiting}>Devam et</Button></div>
        </form>}
        {step === 5 && <>
          <div className={styles.reviewSummary}>{summary}</div>
          <p className={styles.contactReview}><strong>{name.trim()}</strong><span>{phone}</span></p>
          {policy && deadline !== null && <div className={styles.note}>
            <p>{policy.requiresBusinessApproval ? 'Talebiniz işletme onayına gönderilir. Son onay tarihi ve saati sonuç ekranında gösterilir.' : 'Randevunuz kaydedildiğinde onaylanır.'}</p>
            <p>{now > deadline ? 'Seçtiğiniz saat için bağlantıdan iptal süresi geçti.' : `İptal son anı: ${formatBusinessDateTime(new Date(deadline).toISOString())}`}</p>
          </div>}
          {!otpRequired && <p>Randevu almak için SMS veya WhatsApp zorunlu değildir. Telefon numaranız doğrulanmış sayılmaz.</p>}
          {otpRequired && !otp.verified && !uncertain && <p role="status">Doğrulama süresi doldu. Geri dönerek yeni kod isteyin.</p>}
          {uncertain && !busy && <p role="status">Talebin sonucu doğrulanamadı. Yeni randevu başlatmadan aynı talebi yeniden deneyin. Sayfayı kapatırsanız bu talebe ait erişim kanıtı kaybolur.</p>}
          {uncertain && failure instanceof BookingError && failure.status === 403 && <p>Bu talebin sonucu burada okunamıyor. Varsa sonuç bağlantısını açın; yoksa işletmeyle iletişime geçin. Yeni talep başlatmayın.</p>}
          <div className={styles.actions}><Button disabled={waiting || uncertain} onClick={() => changeStep(4)}>Geri</Button><Button variant="primary" loading={busy} disabled={waiting || otpRequired && !otp.verified && !uncertain} onClick={() => void send()}>{busy ? 'Gönderiliyor…' : uncertain ? 'Aynı talebi yeniden dene' : 'Randevu talebi gönder'}</Button></div>
        </>}
      </section>
      <div className={styles.desktopSummary}>{summary}</div>
    </div>
  </div>
}

import { getApi, newRequestId, RequestVerificationError } from '../../app/api'
import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type RefObject } from 'react'
import type { postWithCsrf } from '../../app/api'
import { hasSyntheticDelivery, isTenantManagement } from '../auth/tenantIdentityScope'
import { formatTryPrice } from '../../app/money'
import { formatBusinessDateTime } from '../../app/format'
import ErrorMessage from '../../components/ErrorMessage'
import NavigationLink from '../../app/NavigationLink'
import AppointmentEditor from './AppointmentEditor'
import AppointmentReminder from './AppointmentReminder'
import { appointmentEndpoint, AppointmentError, businessDay, formatDay, formatTime, readAppointment, signal, statusLabels, type Appointment, type AppointmentStatus } from './appointmentsApi'
import styles from './Appointments.module.css'
import Button from '../../components/ui/Button'
import AppointmentStatusBadge from './AppointmentStatusBadge'
import { appointmentStatusPermissions, type StaffPermission } from '../staff/staffPermissions'

type Props = { readOnly?: boolean; viewOnly?: boolean; canChangeStatus: boolean; canReschedule: boolean; canReassign: boolean; staffPermissions: StaffPermission[]; id: string; moving: boolean; initialDay: string; search: string; post: typeof postWithCsrf;
  onDirtyChange: (value: boolean) => void; onBusyChange: (value: boolean) => void; onUnauthorized: () => void;
  onSaved: (value: Appointment) => void; onCancel: () => void; headingRef?: RefObject<HTMLHeadingElement | null> }
type Action = { endpoint: string; label: string; target: Exclude<AppointmentStatus, 'Pending'> }
const actionDetails = {
  Confirmed: { label: 'Randevuyu onayla', message: 'Randevu onaylanacak. Ayrılan saat dolu kalır.' },
  Cancelled: { label: 'Randevuyu iptal et', message: 'Randevu iptal edilecek ve ayırdığı saat serbest kalacak. İptal edilen randevu yeniden açılamaz.' },
  Completed: { label: 'Tamamlandı olarak kaydet', message: 'Randevu tamamlandı olarak kaydedilecek. Geçmişteki zaman kaydı korunur; bu ekrandan durum yeniden değiştirilemez.' },
  NoShow: { label: 'Gelmedi olarak kaydet', message: 'Randevu gelmedi olarak kaydedilecek. Geçmişteki zaman kaydı korunur; bu ekrandan durum yeniden değiştirilemez.' },
}
type Attempt = { action: Action; payload: { version: string; requestKey: string } }
export default function AppointmentRecord({ readOnly = false, viewOnly = false, canChangeStatus, canReschedule, canReassign, staffPermissions, id, moving, initialDay, search, post, onDirtyChange, onBusyChange, onUnauthorized, onSaved, onCancel, headingRef }: Props) {
  const [data, setData] = useState<Appointment | null>(null), [loading, setLoading] = useState(true), [revision, setRevision] = useState(0)
  const [error, setError] = useState(''), [notice, setNotice] = useState(''), [locked, setLocked] = useState(false)
  const [busy, setBusy] = useState(false), [editorBusy, setEditorBusy] = useState(false), [retryUntil, setRetryUntil] = useState(0)
  const [reminderBusy, setReminderBusy] = useState(false)
  const [selected, setSelected] = useState<Action | null>(null), [attempt, setAttempt] = useState<Attempt | null>(null), [now, setNow] = useState(Date.now)
  const ownHeading = useRef<HTMLHeadingElement>(null), heading = headingRef ?? ownHeading
  const sending = useRef(false), modal = useRef<HTMLDialogElement>(null), confirmation = useRef<HTMLButtonElement>(null), opener = useRef<HTMLButtonElement | null>(null)
  const dismiss = useRef<HTMLButtonElement>(null)
  const cancelling = selected?.endpoint === 'cancel'
  const modalOpen = !!selected && (!attempt || busy)
  const allowed = (action: Action) => canChangeStatus && (!viewOnly || staffPermissions.includes(appointmentStatusPermissions[action.target]))
  useEffect(() => {
    if (modalOpen) { modal.current?.showModal(); (cancelling ? dismiss.current : confirmation.current)?.focus() }
    else if (opener.current) (opener.current.isConnected && !opener.current.disabled ? opener.current : heading.current)?.focus()
  }, [modalOpen, cancelling, heading])
  function wrapCancelDialogFocus(event: KeyboardEvent<HTMLDialogElement>) {
    if (!cancelling || event.key !== 'Tab' || busy || !dismiss.current || !confirmation.current) return
    const first = confirmation.current.disabled ? dismiss.current : confirmation.current
    const last = dismiss.current
    if (document.activeElement !== (event.shiftKey ? first : last)) return
    event.preventDefault()
    const next = event.shiftKey ? last : first
    next.focus()
  }
  function cancelConfirmation() { if (!sending.current) setSelected(null) }
  useEffect(() => { document.title = `${moving ? 'Randevuyu taşı' : data?.customerName ?? 'Randevu ayrıntısı'} · Randevu` }, [data?.customerName, moving])
  useEffect(() => { const timer = setInterval(() => setNow(Date.now()), 15000); return () => clearInterval(timer) }, [])
  useEffect(() => { onBusyChange(busy || editorBusy || reminderBusy); return () => onBusyChange(false) }, [busy, editorBusy, reminderBusy, onBusyChange])
  useEffect(() => { if (!retryUntil) return; const timer = setTimeout(() => setRetryUntil(0), Math.max(0, retryUntil - Date.now())); return () => clearTimeout(timer) }, [retryUntil])
  useEffect(() => {
    const controller = new AbortController()
    void getApi(appointmentEndpoint + id, { cache: 'no-store', signal: signal(controller) }).then(response => readAppointment(response, viewOnly)).then(value => {
      if (value.id !== id) throw new AppointmentError(500)
      if (!controller.signal.aborted) { setData(value); setLocked(false); setSelected(null); setError('') }
    }).catch((problem: unknown) => {
      if (controller.signal.aborted) return
      const failure = problem instanceof AppointmentError ? problem : problem instanceof RequestVerificationError ? new AppointmentError(400, {}, 0, problem.message) : new AppointmentError(500)
      setError(failure.message); setLocked(!(problem instanceof RequestVerificationError)); setRetryUntil(failure.retryAfter)
      if (failure.status === 401 || failure.status === 403 || failure.status === 404) setData(null)
      if (failure.status === 401) onUnauthorized()
    }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [id, revision, onUnauthorized, viewOnly])
  const reload = useCallback(() => { setLoading(true); setLocked(true); setError(''); setNotice(''); setRevision(value => value + 1) }, [])
  async function change(command: Attempt) {
    if (!allowed(command.action) || !data || sending.current || retryUntil) return
    sending.current = true; setBusy(true); setError(''); setNotice(''); setAttempt(command)
    try {
      const saved = await readAppointment(await post(`${appointmentEndpoint}${id}/${command.action.endpoint}`, command.payload, AbortSignal.timeout(15000)), viewOnly)
      if (saved.id !== id) throw new AppointmentError(500)
      setData(saved); setLocked(false); setSelected(null); setAttempt(null)
      setNotice(`Randevu güncellendi. Güncel durum: ${statusLabels[saved.status]}.`)
    } catch (problem: unknown) {
      const failure = problem instanceof AppointmentError ? problem : problem instanceof RequestVerificationError ? new AppointmentError(400, {}, 0, problem.message) : new AppointmentError(500)
      setError(failure.message); setLocked(!(problem instanceof RequestVerificationError)); setRetryUntil(failure.retryAfter)
      if (failure.status < 500) setAttempt(null)
      if (failure.status === 401) onUnauthorized()
    } finally { sending.current = false; setBusy(false) }
  }
  const actions: Action[] = data?.status === 'Pending' && data.pendingExpiresAt && Date.parse(data.pendingExpiresAt) > now && Date.parse(data.startsAt) > now
    ? [{ endpoint: 'confirm', label: 'Onayla', target: 'Confirmed' }, { endpoint: 'cancel', label: 'İptal et', target: 'Cancelled' }]
    : data?.status === 'Confirmed' ? Date.parse(data.startsAt) > now ? [{ endpoint: 'cancel', label: 'İptal et', target: 'Cancelled' }]
      : [{ endpoint: 'complete', label: 'Tamamlandı', target: 'Completed' }, { endpoint: 'no-show', label: 'Gelmedi', target: 'NoShow' }] : []
  const canMove = canReschedule || canReassign
  const moveAvailable = canMove && data?.status === 'Confirmed' && Date.parse(data.startsAt) > now
  const moveDescription = canReschedule && canReassign ? 'Mevcut randevunun çalışanını ve zamanını değiştirin.'
    : canReschedule ? 'Randevunun tarihini veya saatini değiştirin.' : 'Randevuyu aynı tarih ve saatte başka bir çalışana atayın.'
  return <>
    <header className={styles.titleRow}><div><h1 ref={heading} tabIndex={-1}>{moving ? 'Randevuyu taşı' : data?.customerName ?? 'Randevu ayrıntısı'}</h1><p>{moving ? moveDescription : canChangeStatus || canMove ? 'Randevu bilgilerini ve kullanılabilir işlemleri görüntüleyin.' : 'Randevu bilgilerini görüntüleyin.'}</p></div><NavigationLink to={`/yonetim/randevular${search}`} className={styles.linkButton} data-variant="ghost" disabled={busy || editorBusy || reminderBusy}><span className={styles.linkSurface}>Randevulara dön</span></NavigationLink></header>
    {loading && <p role="status">Randevu bilgileri yükleniyor…</p>}
    <ErrorMessage message={error} />
    {notice && <p role="status">{notice}</p>}
    {!moving && (error || locked || data?.status === 'Pending' && data.pendingExpiresAt && Date.parse(data.pendingExpiresAt) <= now) &&
      <Button disabled={busy || editorBusy || reminderBusy || loading || !!retryUntil} onClick={reload}>Güncel randevuyu yükle</Button>}
    {moving && data ? <AppointmentEditor key={data.version} readOnly={readOnly} staffMove={viewOnly} canReschedule={canReschedule} canReassign={canReassign} appointment={data} initialDay={initialDay} post={post} onSaved={onSaved} onDirtyChange={onDirtyChange}
      onBusyChange={setEditorBusy} onUnauthorized={onUnauthorized} onReload={reload} onCancel={onCancel} /> : data && <div className={styles.columns} data-view-only={!(canChangeStatus || canMove) || undefined}>
      <section className={styles.paper} aria-label="Randevu bilgileri"><h2>Randevu bilgileri</h2><AppointmentStatusBadge status={data.status} />
        <dl className={styles.detailGrid}>
          <div><dt>Hizmet</dt><dd>{data.serviceName}</dd></div><div><dt>Çalışan</dt><dd>{data.staffName}</dd></div>
          <div><dt>Tarih</dt><dd>{formatDay(businessDay(new Date(data.startsAt)))}</dd></div><div><dt>Saat</dt><dd>{formatTime(data.startsAt)}–{formatTime(data.endsAt)} · {data.durationMinutes} dk</dd></div>
          <div><dt>Telefon</dt><dd>{data.customerPhone ?? 'Görüntüleme izni gerekli'}</dd></div><div><dt>Hizmet bedeli</dt><dd>{formatTryPrice(data.price.toFixed(2))}</dd></div>
          {data.status === 'Pending' && data.pendingExpiresAt && <div><dt>Onay için son an</dt><dd>{formatBusinessDateTime(data.pendingExpiresAt)}</dd></div>}
        </dl>
      </section>
      {(canChangeStatus || canMove) && <section className={styles.paper} aria-label="Randevu işlemleri"><h2>Randevu işlemleri</h2>
        {!viewOnly && data.status === 'Confirmed' && Date.parse(data.startsAt) > now && <p>Randevu başlamadan önce zamanını değiştirebilir veya iptal edebilirsiniz.</p>}
        {!moveAvailable && !actions.some(allowed) && <p>{data.status === 'Pending' && !actions.length ? 'Bekleme süresi dolmuş olabilir. Güncel randevuyu yükleyin.' : 'Bu randevu için kullanılabilir işlem yok.'}</p>}
        <div className={styles.actions}>
          {moveAvailable && <NavigationLink className={styles.linkButton} to={`/yonetim/randevular/${id}/tasi${search}`} disabled={readOnly || busy || reminderBusy || loading || locked || !!selected || !!attempt}><span className={styles.linkSurface}>Randevuyu taşı</span></NavigationLink>}
          {actions.filter(allowed).map(action => <Button key={action.endpoint} type="button" variant={action.endpoint === 'cancel' ? 'destructive' : 'secondary'}
            disabled={readOnly || busy || reminderBusy || loading || locked || !!selected || !!attempt || !!retryUntil} onClick={event => { opener.current = event.currentTarget; setSelected(action) }}>{action.label}</Button>)}
        </div>
        {selected && modalOpen && <dialog ref={modal} className={styles.modal} aria-label="Randevu durum onayı" onKeyDown={wrapCancelDialogFocus} onCancel={event => { event.preventDefault(); cancelConfirmation() }}><div className={styles.confirmation}><p>{data.customerName} · {formatTime(data.startsAt)} randevusu “{statusLabels[selected.target]}” olarak kaydedilsin mi?</p>
          <p>{actionDetails[selected.target].message}</p>
          <div className={styles.actions}><Button ref={confirmation} variant={selected.endpoint === 'cancel' ? 'destructive' : 'primary'} disabled={readOnly || busy || reminderBusy || locked || loading || !!retryUntil}
            onClick={() => { void change({ action: selected, payload: { version: data.version, requestKey: newRequestId() } }) }}>{actionDetails[selected.target].label}</Button>
            <Button ref={dismiss} disabled={busy} onClick={cancelConfirmation}>Vazgeç</Button></div></div></dialog>}
        {attempt && !busy && <div className={styles.confirmation}><p>İşlemin sonucu belirsiz. Durum değişikliği kaydedilmiş olabilir. “Aynı işlemi yeniden dene” düğmesi aynı işlemi ikinci kez uygulamaz. İsterseniz “Güncel randevuyu yükle” ile sonucu kontrol edin.</p>
          <Button disabled={!!retryUntil || busy || reminderBusy} onClick={() => { void change(attempt) }}>Aynı işlemi yeniden dene</Button></div>}
        {!viewOnly && (!isTenantManagement() || hasSyntheticDelivery()) && <AppointmentReminder key={`${data.version}:${revision}`} id={id} version={data.version} disabled={busy || loading || locked || !!selected || !!attempt}
          post={post} onBusyChange={setReminderBusy} onUnauthorized={onUnauthorized} onReload={reload} />}
      </section>}
    </div>}
    {!data && !loading && <Button disabled={busy || !!retryUntil} onClick={reload}>Yeniden dene</Button>}
  </>
}

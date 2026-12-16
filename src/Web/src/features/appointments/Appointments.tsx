import { getApi } from '../../app/api'
import { useEffect, useRef, useState, type RefObject } from 'react'
import { useLocation, useNavigate } from 'react-router'
import type { postWithCsrf } from '../../app/api'
import { readPage, readPageSize, resolveRoute, sectionPaths } from '../../app/routes'
import { useCompletedNavigation } from '../../app/CompletedNavigation'
import { useNavigationChange } from '../../app/NavigationEvents'
import NavigationLink from '../../app/NavigationLink'
import ErrorMessage from '../../components/ErrorMessage'
import Pagination from '../../components/Pagination'
import AppointmentChoices from './AppointmentChoices'
import AppointmentEditor from './AppointmentEditor'
import AppointmentRecord from './AppointmentRecord'
import WeeklyAppointments from './WeeklyAppointments'
import AppointmentExport from './AppointmentExport'
import SubscriptionNotice from '../subscriptions/SubscriptionNotice'
import { appointmentStatusPermissions, type StaffPermission } from '../staff/staffPermissions'
import { appointmentEndpoint, appointmentSearch, AppointmentError, businessDay, formatDay, formatWeek, isDay, isId, nextDay, pendingAppointmentSearch, readAppointmentPage, readAppointmentWeekPage, readPendingAppointmentPage, signal, weekDates, type Appointment, type AppointmentPage, type AppointmentWeekPage, type PendingAppointmentPage } from './appointmentsApi'
import styles from './Appointments.module.css'
import Button, { IconButton } from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import AppointmentAgenda from './AppointmentAgenda'

type Props = { post: typeof postWithCsrf; onDirtyChange: (value: boolean) => void; onBusyChange: (value: boolean) => void; onUnauthorized: () => void;
  headingRef?: RefObject<HTMLHeadingElement | null>; viewOnly?: boolean; canCreate?: boolean; staffPermissions?: StaffPermission[] }
type ListResult = { view: 'day'; page: AppointmentPage } | { view: 'week'; page: AppointmentWeekPage } | { view: 'pending'; page: PendingAppointmentPage }
function Arrow({ right = false }: { right?: boolean }) {
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={right ? 'm9 6 6 6-6 6' : 'm15 6-6 6 6 6'} /></svg>
}
export default function Appointments({ post, onDirtyChange, onBusyChange, onUnauthorized, headingRef, viewOnly = false, canCreate = !viewOnly, staffPermissions = [] }: Props) {
  const location = useLocation(), navigate = useNavigate(), complete = useCompletedNavigation(), route = resolveRoute(location.pathname)
  const query = new URLSearchParams(location.search), requestedDay = query.get('tarih') ?? '', day = isDay(requestedDay) ? requestedDay : businessDay()
  const requestedStaff = query.get('calisan'), staff = isId(requestedStaff) ? requestedStaff : ''
  const weekly = query.get('gorunum') === 'hafta'
  const pending = query.get('gorunum') === 'bekleyen'
  const page = readPage(location.search), pageSize = readPageSize(location.search, weekly ? 10 : 20)
  const search = pending ? pendingAppointmentSearch(page, pageSize) : appointmentSearch(day, staff, page, pageSize, weekly)
  const id = route.kind === 'management' ? route.id : undefined
  const canReschedule = !viewOnly || staffPermissions.includes('AppointmentReschedule')
  const canReassign = !viewOnly || staffPermissions.includes('AppointmentReassign')
  const canMove = canReschedule || canReassign
  const creating = canCreate && route.kind === 'management' && route.create, moving = canMove && route.kind === 'management' && route.move
  const canChangeStatus = !viewOnly || staffPermissions.includes('AppointmentRead') &&
    Object.values(appointmentStatusPermissions).some(permission => staffPermissions.includes(permission))
  const [subscriptionReadOnly, setSubscriptionReadOnly] = useState<boolean | null>(null)
  const [result, setResult] = useState<ListResult | null>(null), [loading, setLoading] = useState(true), [error, setError] = useState('')
  const dated = result && result.view !== 'pending' && result.view === (weekly ? 'week' : 'day') && result.page.date === day ? result.page : null
  const data = pending ? result?.view === 'pending' ? result.page : null : dated
  const pendingCount = pending ? data?.totalCount : dated?.pendingCount
  const weekData = result?.view === 'week' && result.page.date === day ? result.page : null
  const [revision, setRevision] = useState(0), [notice, setNotice] = useState(''), [retryUntil, setRetryUntil] = useState(0)
  const ownHeading = useRef<HTMLHeadingElement>(null), heading = headingRef ?? ownHeading
  const [dateDraft, setDateDraft] = useState<string | null>(null), editingDate = useRef(false)
  useNavigationChange(next => {
    setDateDraft(null); editingDate.current = false
    setError('')
    if (next.pathname === sectionPaths.appointments) { setLoading(true); setResult(null) }
    else setNotice('')
  })
  useEffect(() => () => { onDirtyChange(false); onBusyChange(false) }, [onDirtyChange, onBusyChange])
  useEffect(() => { if (!retryUntil) return; const timer = setTimeout(() => setRetryUntil(0), Math.max(0, retryUntil - Date.now())); return () => clearTimeout(timer) }, [retryUntil])
  useEffect(() => {
    if (creating || id) return
    const controller = new AbortController()
    const parameters = new URLSearchParams(pending ? {} : { date: day })
    parameters.set('page', String(page))
    parameters.set('pageSize', String(pageSize))
    if (!pending && staff) parameters.set('staffMemberId', staff)
    void getApi(appointmentEndpoint + (pending ? 'pending' : weekly ? 'week' : '') + '?' + parameters, { cache: 'no-store', signal: signal(controller) })
      .then(async (response): Promise<ListResult> => {
        if (pending) return { view: 'pending', page: await readPendingAppointmentPage(response) }
        return weekly ? { view: 'week', page: await readAppointmentWeekPage(response) } : { view: 'day', page: await readAppointmentPage(response) }
      }).then(value => {
      if (controller.signal.aborted) return
      if (value.view !== 'pending' && value.page.date !== day || value.page.pageSize !== pageSize) throw new AppointmentError(500)
      setResult(value); setError('')
      if (value.page.page !== page) complete(sectionPaths.appointments + (pending ? pendingAppointmentSearch(value.page.page, pageSize)
        : appointmentSearch(day, staff, value.page.page, pageSize, weekly)), { replace: true })
    }).catch((problem: unknown) => {
      if (controller.signal.aborted) return
      const failure = problem instanceof AppointmentError ? problem : new AppointmentError(500)
      setError(failure.message); setResult(null); setRetryUntil(failure.retryAfter)
      if (failure.status === 401) onUnauthorized()
    }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [creating, id, day, staff, page, pageSize, weekly, pending, revision, location.key, complete, onUnauthorized])
  function filter(next = day, worker = staff, nextPage = 1, size = pageSize) {
    setDateDraft(null); editingDate.current = false
    setLoading(true); setResult(null); setError(''); setNotice('')
    const nextSearch = pending ? pendingAppointmentSearch(nextPage, size) : appointmentSearch(next, worker, nextPage, size, weekly)
    if (location.pathname !== sectionPaths.appointments || location.search !== nextSearch) void navigate(sectionPaths.appointments + nextSearch)
    else setRevision(value => value + 1)
  }
  function commitDate(value: string) {
    editingDate.current = false
    if (dateDraft === null) return
    setDateDraft(null)
    if (isDay(value) && value !== day) filter(value)
  }
  function saved(value: Appointment) {
    setNotice('Randevu kaydedildi.'); setLoading(true); setResult(null)
    complete(sectionPaths.appointments + (pending ? pendingAppointmentSearch(1, pageSize)
      : appointmentSearch(businessDay(new Date(value.startsAt)), staff && staff === value.staffMemberId ? staff : '', 1, pageSize, weekly)), { replace: true })
  }
  const cancel = () => { void navigate(sectionPaths.appointments + search) }
  const listStatus = <>{notice && <p role="status">{notice}</p>}<ErrorMessage message={error} />
    {loading && <div className={styles.stateSurface}><p role="status">Randevular yükleniyor…</p><div className={styles.skeleton} aria-hidden="true" /></div>}</>
  if (creating || id) return <section className={styles.surface}>
    {(creating || canChangeStatus || canMove) && <SubscriptionNotice canExport={!viewOnly} onChange={setSubscriptionReadOnly} onUnauthorized={onUnauthorized} loadingClassName={creating || moving ? styles.srOnly : undefined} />}
    {creating ? <><header className={styles.titleRow}><div><h1 ref={heading} tabIndex={-1}>Yeni randevu</h1><p>Hizmet ve uygun zaman seçin; müşteri bilgileriyle tamamlayın.</p></div>
      <NavigationLink to={sectionPaths.appointments + search} className={styles.linkButton} data-variant="ghost"><span className={styles.linkSurface}>Randevulara dön</span></NavigationLink></header>
      <AppointmentEditor staffCreation={viewOnly} readOnly={subscriptionReadOnly !== false} initialDay={day} post={post} onSaved={saved}
        onDirtyChange={onDirtyChange} onBusyChange={onBusyChange} onUnauthorized={onUnauthorized} onReload={() => {}} onCancel={cancel} /></>
      : id && <AppointmentRecord viewOnly={viewOnly} staffPermissions={staffPermissions} canChangeStatus={canChangeStatus} canReschedule={canReschedule} canReassign={canReassign} readOnly={subscriptionReadOnly !== false} key={id} id={id} moving={!!moving} initialDay={day} search={search} post={post} onSaved={saved} headingRef={heading}
        onDirtyChange={onDirtyChange} onBusyChange={onBusyChange} onUnauthorized={onUnauthorized} onCancel={cancel} />}
  </section>
  return <section className={styles.surface} aria-labelledby="appointments-title" aria-busy={loading}>
    <header className={styles.titleRow}><div><h1 id="appointments-title" ref={heading} tabIndex={-1}>Randevular</h1><p>{pending ? 'Tüm tarihlerde onay bekleyen talepleri görün.' : weekly ? 'Haftayı seçin; yalnız seçili günün randevularını görün.' : 'Günün akışını görün, randevu ayrıntılarına ulaşın.'}</p></div>
      {canCreate && <NavigationLink className={styles.linkButton} data-variant="primary" to={sectionPaths.appointments + '/yeni' + search} disabled={loading || subscriptionReadOnly !== false}><span className={styles.linkSurface}><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M12 5v14M5 12h14" /></svg><span>Yeni randevu</span></span></NavigationLink>}</header>
    {canCreate && <SubscriptionNotice canExport={!viewOnly} onChange={setSubscriptionReadOnly} onUnauthorized={onUnauthorized} loadingClassName={styles.srOnly} />}
    <div className={styles.toolbar} data-weekly={weekly || undefined} data-pending={pending || undefined}>
      {!pending && <div className={styles.dateControls}>{weekly ? <><div className={styles.weekActions} role="group" aria-labelledby="appointment-week-range">
        <IconButton aria-label="Önceki hafta" size="sm" disabled={loading || !!retryUntil || nextDay(day, -7) === day || weekDates(nextDay(day, -7)).length !== 7} onClick={() => filter(nextDay(day, -7))}><Arrow /></IconButton>
        <h2 id="appointment-week-range">{formatWeek(day)}</h2>
        <IconButton aria-label="Sonraki hafta" size="sm" disabled={loading || !!retryUntil || nextDay(day, 7) === day || weekDates(nextDay(day, 7)).length !== 7} onClick={() => filter(nextDay(day, 7))}><Arrow right /></IconButton>
      </div><Button size="sm" variant="ghost" disabled={loading || !!retryUntil} onClick={() => filter(businessDay())}>Bu hafta</Button></>
      : <><IconButton aria-label="Önceki gün" size="sm" disabled={loading || !!retryUntil || nextDay(day, -1) === day} onClick={() => filter(nextDay(day, -1))}><Arrow /></IconButton>
        <div className={styles.dateField}><label htmlFor="appointment-day" className={styles.srOnly}>Tarih</label><Input id="appointment-day" type="date" value={dateDraft ?? day} min="0001-01-02" max="9999-12-30" disabled={loading || !!retryUntil}
          title="Elle yazdıktan sonra Enter'a basın veya alandan çıkın."
          onPointerDown={() => { editingDate.current = false }}
          onKeyDown={event => {
            if (event.key === 'Enter') { event.preventDefault(); commitDate(event.currentTarget.value) }
            else if (event.key === 'F4' || (event.altKey && event.key === 'ArrowDown')) editingDate.current = false
            else if (!event.altKey && !event.ctrlKey && !event.metaKey && (/^\d$/u.test(event.key) || ['Backspace', 'Delete', 'ArrowUp', 'ArrowDown'].includes(event.key))) editingDate.current = true
          }}
          onChange={event => { if (editingDate.current) setDateDraft(event.target.value); else if (isDay(event.target.value)) filter(event.target.value) }}
          onBlur={event => commitDate(event.currentTarget.value)} /></div>
        <IconButton aria-label="Sonraki gün" size="sm" disabled={loading || !!retryUntil || nextDay(day, 1) === day} onClick={() => filter(nextDay(day, 1))}><Arrow right /></IconButton>
        <Button size="sm" variant="ghost" disabled={loading || !!retryUntil} onClick={() => filter(businessDay())}>Bugün</Button></>}
      </div>}
      <nav className={styles.views} aria-label="Randevu görünümü">
        <NavigationLink to={sectionPaths.appointments + appointmentSearch(day, staff)} aria-current={!weekly && !pending ? 'page' : undefined} disabled={loading || !!retryUntil}>Günlük</NavigationLink>
        <NavigationLink to={sectionPaths.appointments + appointmentSearch(day, staff, 1, 10, true)} aria-current={weekly ? 'page' : undefined} disabled={loading || !!retryUntil}>Haftalık</NavigationLink>
        <NavigationLink to={sectionPaths.appointments + pendingAppointmentSearch()} aria-current={pending ? 'page' : undefined} disabled={loading || !!retryUntil}>
          Bekleyenler{pendingCount === undefined ? '' : ` (${pendingCount})`}
        </NavigationLink>
      </nav>
      {!pending && <AppointmentChoices kind="staff" id="appointment-filter" agendaFilter={viewOnly} label="Çalışan" value={staff} includeInactive optional disabled={loading || !!retryUntil} onUnauthorized={onUnauthorized} onChange={item => filter(day, item?.id ?? '')} />}
    </div>
    <div className={styles.listHeading}>{!weekly && <h2>{pending ? 'Onay bekleyen randevular' : formatDay(day)}</h2>}<div className={styles.listTools}>
      {(weekly || pending || error || (data?.items.length ?? 0) > 0) && <Button size="sm" variant="ghost" disabled={loading || !!retryUntil} onClick={() => filter(day, staff, page)}>Listeyi yenile</Button>}
      {!viewOnly && !pending && <AppointmentExport key={day + staff} day={day} staff={staff} disabled={loading || !!retryUntil} onUnauthorized={onUnauthorized} onRateLimit={setRetryUntil} onDownloaded={() => setNotice('Excel dosyası indirmeye gönderildi.')} />}
    </div></div>
    {weekly ? <WeeklyAppointments day={day} data={!loading ? weekData : null} disabled={loading || !!retryUntil} search={search} onDayChange={next => filter(next)}>{listStatus}</WeeklyAppointments> : listStatus}
    {pending && !loading && data && (data.items.length === 0 ? <div className={styles.stateSurface}><p>Onay bekleyen randevu yok.</p></div> :
      <AppointmentAgenda items={data.items} search={search} partial={data.hasMore || page > 1} grouped={false} showDeadline />)}
    {!pending && !weekly && !loading && data && <>{data.items.length === 0 ? <div className={styles.stateSurface}><h2>Günün ajandası boş</h2><p>{staff ? 'Bu çalışan için seçili günde randevu yok.' : 'Seçili günde randevu yok.'}</p></div> : <>
      {(data.hasMore || page > 1) && <p className={styles.pageNotice}>Çalışan bölümleri yalnız bu sayfadaki kayıtları gösterir. Günün devamı için sayfalar arasında ilerleyin veya çalışan seçin.</p>}
      <AppointmentAgenda items={data.items} search={search} partial={data.hasMore || page > 1} />
    </>}</>}
    {data && <div className={styles.footer}><Pagination loading={loading} label="Randevu sayfaları" page={data.page} pageSize={pageSize} totalCount={data.totalCount} itemCount={data.items.length}
      hasNext={data.hasMore} disabled={loading || !!error || !!retryUntil} onPageChange={next => filter(day, staff, next)} onPageSizeChange={size => filter(day, staff, 1, size)} /></div>}
  </section>
}

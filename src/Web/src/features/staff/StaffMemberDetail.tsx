import { getApi, RequestVerificationError, requestErrorMessage } from '../../app/api'
import { useCallback, useEffect, useRef, useState, type Ref } from 'react'
import Button from '../../components/ui/Button'
import { Card, DetailList, PageHeader } from '../../components/ui/Layout'
import ErrorMessage from '../../components/ErrorMessage'
import StaffMemberEditor from './StaffMemberEditor'
import StaffServicesEditor from './StaffServicesEditor'
import StaffHoursEditor from './StaffHoursEditor'
import StaffLeave from './StaffLeave'
import StaffAssignedServices from './StaffAssignedServices'
import { MemberRequestError, memberFailure, readMember, type StaffMember, type StaffPost } from './staffMembersApi'
import styles from './StaffMembers.module.css'
import { pageSearch, personnelPath, readPage, readPageSize, type PersonnelTask } from '../../app/routes'
import NavigationLink from '../../app/NavigationLink'
import { useLocation } from 'react-router'

const tasks: { id: PersonnelTask; label: string }[] = [{ id: 'information', label: 'Bilgiler' }, { id: 'services', label: 'Hizmetler' }, { id: 'hours', label: 'Saatler' }]
type Props = { viewOnly?: boolean; onUnauthorized?: () => void; headingRef?: Ref<HTMLHeadingElement>; memberId: string; post: StaffPost; initialNotice: string; onBack: () => void; onDeleted: (name: string) => void;
  task: PersonnelTask; listPath: string; onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void }
export default function StaffMemberDetail({ headingRef, memberId, task, listPath, post, initialNotice, onBack, onDeleted, onDirtyChange, onBusyChange, viewOnly = false, onUnauthorized }: Props) {
  const [member, setMember] = useState<StaffMember | null>(null)
  const location = useLocation()
  const [revision, setRevision] = useState(0), [loading, setLoading] = useState(true)
  const [paneDirty, setPaneDirty] = useState(false), [paneBusy, setPaneBusy] = useState(false)
  const [confirmStatus, setConfirmStatus] = useState(false), [statusBusy, setStatusBusy] = useState(false), [stale, setStale] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [error, setError] = useState(''), [notice, setNotice] = useState(initialNotice)
  const sending = useRef(false), confirm = useRef<HTMLButtonElement>(null), statusButton = useRef<HTMLButtonElement | null>(null), restoreStatus = useRef(false)
  const deleteButton = useRef<HTMLButtonElement>(null)
  const reportDirty = useCallback((value: boolean) => { setPaneDirty(value); onDirtyChange(value) }, [onDirtyChange])
  const blocked = loading || paneBusy || statusBusy
  useEffect(() => { onBusyChange(blocked); return () => onBusyChange(false) }, [blocked, onBusyChange])
  useEffect(() => () => onDirtyChange(false), [onDirtyChange])
  useEffect(() => {
    const controller = new AbortController()
    void getApi(`/api/staff-members/${memberId}`, { cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(readMember).then(value => {
        if (value.id !== memberId) throw new MemberRequestError(500)
        if (!controller.signal.aborted) { setMember(value); setStale(false) }
      }).catch((problem: unknown) => {
        if (!controller.signal.aborted) {
          setMember(null); setError(problem instanceof MemberRequestError ? problem.message : requestErrorMessage(problem, memberFailure(500)))
          if (problem instanceof MemberRequestError && problem.status === 401) onUnauthorized?.()
        }
      }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [memberId, revision, onUnauthorized])
  useEffect(() => {
    if (loading || statusBusy) return
    if (confirmStatus && member) confirm.current?.focus()
    else if (restoreStatus.current) { restoreStatus.current = false; (deleting ? deleteButton : statusButton).current?.focus() }
  }, [confirmStatus, member, loading, statusBusy, deleting])
  function discard() {
    if (sending.current || blocked) return false
    if (paneDirty && !window.confirm('Kaydedilmemiş personel değişiklikleri silinsin mi?')) return false
    reportDirty(false); return true
  }
  function refresh() { setLoading(true); setError(''); setStale(false); setPaneBusy(false); setRevision(value => value + 1) }
  function reload() { if (discard()) { setConfirmStatus(false); setNotice(''); refresh() } }
  function saved(message: string) { reportDirty(false); setNotice(message); refresh() }
  function resetTask() { reportDirty(false); setNotice(''); refresh() }
  function back() { if (!confirmStatus && discard()) onBack() }
  async function changeStatus() {
    if (viewOnly || !member || sending.current || blocked || stale) return
    sending.current = true; setStatusBusy(true); setError(''); setNotice('')
    try {
      if (deleting) {
        const response = await post(`/api/staff-members/${memberId}/delete`, { version: member.version }, AbortSignal.timeout(15000))
        if (response.status !== 204) throw new MemberRequestError(response.ok ? 500 : response.status)
        onDeleted(member.name); return
      }
      const updated = await readMember(await post(`/api/staff-members/${memberId}/status`,
        { isActive: !member.isActive, version: member.version }, AbortSignal.timeout(15000)))
      if (updated.id !== memberId) throw new MemberRequestError(500)
      setConfirmStatus(false); saved(`${updated.name} ${updated.isActive ? 'aktifleştirildi' : 'pasifleştirildi'}. Giriş hesapları değişmedi.`)
    } catch (problem: unknown) { setError(problem instanceof MemberRequestError ? problem.message : requestErrorMessage(problem, memberFailure(500))); setStale(!(problem instanceof RequestVerificationError)) }
    finally { sending.current = false; setStatusBusy(false) }
  }
  return <>
    <NavigationLink className={styles.back} to={listPath} disabled={blocked || confirmStatus} onClick={event => {
      event.preventDefault(); back()
    }} aria-label="Personel listesine dön">
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M19 12H5m7-7-7 7 7 7" /></svg>
      <span>Personel listesi</span>
    </NavigationLink>
    <PageHeader headingRef={headingRef} title={member?.name ?? 'Personel profili'} description="Personel bilgileri, hizmet eşleştirmeleri ve haftalık çalışma planı." actions={member && <span className={styles.status} data-active={member.isActive}><span aria-hidden="true">{member.isActive ? '●' : '○'}</span> {member.isActive ? 'Aktif' : 'Pasif'}</span>} />
    {loading && <p role="status">Personel bilgileri yükleniyor…</p>}
    <ErrorMessage message={error} />
    {notice && <p className={styles.notice} role="status">{notice}</p>}
    {!loading && !member && <Button type="button" onClick={reload}>Güncel kaydı yükle</Button>}
    {member && <>
      <nav className={styles.tasks} data-with-leave={!viewOnly || undefined} aria-label="Personel görevleri">{(viewOnly ? tasks : [...tasks, { id: 'leave' as const, label: 'İzinler' }]).map(item => <NavigationLink key={item.id}
        to={personnelPath(memberId, item.id) + pageSearch(readPage(location.search), readPageSize(location.search))}
        aria-current={task === item.id ? 'page' : undefined} aria-controls="personnel-task" disabled={blocked || confirmStatus}
        onClick={event => { if (task !== item.id) { if (!discard()) event.preventDefault(); else { setNotice(''); refresh() } } }}>{item.label}</NavigationLink>)}</nav>
      <div id="personnel-task" className={styles.task} data-task={confirmStatus ? 'confirmation' : task}
        data-view-only={viewOnly || undefined} aria-busy={blocked}>
        {!loading && !confirmStatus && <>
          {viewOnly && task === 'information' && <Card><h2>Personel bilgileri</h2><DetailList>
            <dt>Ad soyad</dt><dd>{member.name}</dd>
            <dt>Durum</dt><dd>{member.isActive ? 'Aktif' : 'Pasif'}</dd>
          </DetailList></Card>}
          {!viewOnly && task === 'information' && <StaffMemberEditor key={revision} member={member} embedded post={post}
            onDirtyChange={reportDirty} onBusyChange={setPaneBusy} onMemberRead={setMember}
            onCancel={resetTask} onSaved={() => saved('Personel kaydedildi.')} />}
          {viewOnly && task === 'services' && <StaffAssignedServices memberId={memberId} onUnauthorized={onUnauthorized} />}
          {!viewOnly && task === 'services' && <StaffServicesEditor key={revision} memberId={memberId} embedded post={post}
            onDirtyChange={reportDirty} onBusyChange={setPaneBusy} onMemberRead={setMember}
            onCancel={resetTask} onSaved={() => saved('Personelin hizmet seçimleri kaydedildi.')} />}
          {task === 'hours' && <StaffHoursEditor viewOnly={viewOnly} onUnauthorized={onUnauthorized} key={revision} memberId={memberId} embedded post={post}
            onDirtyChange={reportDirty} onBusyChange={setPaneBusy} onMemberRead={setMember}
            onCancel={() => { reportDirty(false); onBack() }} onSaved={() => saved('Personelin çalışma saatleri kaydedildi.')} />}
          {!viewOnly && task === 'leave' && <StaffLeave member={member} post={post} onUnauthorized={onUnauthorized}
            onMemberRead={setMember} onDirtyChange={reportDirty} onBusyChange={setPaneBusy} />}
        </>}
        {!viewOnly && !loading && task === 'information' && <section className={styles.stateSection} aria-labelledby="member-state-title">
          <h2 id="member-state-title">Personel durumu</h2>
          <p>{member.isActive ? 'Pasif personele yeni randevu verilemez veya başka randevu taşınamaz. Mevcut randevular iptal edilmez; personel kaydı korunur.' : 'Aktifleştirme personel kaydını yeniden kullanılabilir yapar; randevu için hizmet ataması ve uygun mesai de gerekir.'} Giriş hesapları etkilenmez.</p>
          {!confirmStatus && <div className={styles.actions}><Button ref={statusButton} type="button" disabled={blocked} onClick={() => {
            if (discard()) { setDeleting(false); setConfirmStatus(true); setNotice(''); refresh() }
          }}>{member.isActive ? 'Pasifleştir' : 'Aktifleştir'}</Button>
            <Button ref={deleteButton} type="button" variant="destructive" disabled={blocked} onClick={() => {
              if (discard()) { setDeleting(true); setConfirmStatus(true); setNotice(''); refresh() }
            }}>Sil</Button></div>}
          {confirmStatus && <fieldset className={styles.confirmation} disabled={statusBusy} aria-label={deleting ? 'Personel silme onayı' : 'Personel durum değişikliği onayı'}>
            <legend>Personeli {deleting ? 'sil' : member.isActive ? 'pasifleştir' : 'aktifleştir'}</legend>
            {deleting ? <p><strong>{member.name}</strong> personel listesinden kaldırılacak ve yeniden kullanılamayacak. Hizmet ve saat bağlantıları ile değişiklik geçmişi korunur. Giriş hesabı ve açık oturumlar etkilenmez.</p>
              : <p><strong>{member.name}</strong> {member.isActive ? 'pasif' : 'aktif'} olarak işaretlenecek. {member.isActive ? 'Bu personele yeni randevu verilemeyecek veya başka randevu taşınamayacak. Mevcut randevular iptal edilmez.' : 'Hizmet ataması ve diğer rezervasyon koşulları da uygunsa bu personele yeniden randevu verilebilir.'} Kayıt silinmez. Giriş hesabı ve açık oturumlar etkilenmez.</p>}
            <div className={styles.actions}><Button ref={confirm} type="button" variant={deleting ? 'destructive' : 'primary'} disabled={stale} onClick={() => { void changeStatus() }}>{statusBusy ? 'İşlem sürüyor…' : deleting ? 'Personeli sil' : 'Durumu değiştir'}</Button>
              <Button type="button" onClick={() => { restoreStatus.current = true; setConfirmStatus(false); setError(''); refresh() }}>Vazgeç</Button>
              {stale && <Button type="button" onClick={reload}>Güncel kaydı yükle</Button>}</div>
          </fieldset>}
        </section>}
      </div>
    </>}
  </>
}

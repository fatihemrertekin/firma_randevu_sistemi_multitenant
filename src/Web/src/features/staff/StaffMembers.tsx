import { getApi } from '../../app/api'
import { useEffect, useRef, useState, type Ref } from 'react'
import Button from '../../components/ui/Button'
import { PageHeader } from '../../components/ui/Layout'
import ErrorMessage from '../../components/ErrorMessage'
import StaffMemberEditor from './StaffMemberEditor'
import StaffMemberDetail from './StaffMemberDetail'
import { MemberRequestError, readMemberPage, type StaffMemberPage, type StaffPost } from './staffMembersApi'
import styles from './StaffMembers.module.css'
import { useLocation, useNavigate } from 'react-router'
import { pageSearch, readPage, readPageSize, resolveRoute, sectionPaths, personnelPath } from '../../app/routes'
import Pagination from '../../components/Pagination'
import NavigationLink from '../../app/NavigationLink'
import { useCompletedNavigation } from '../../app/CompletedNavigation'
import { useNavigationChange } from '../../app/NavigationEvents'

type Props = { headingRef?: Ref<HTMLHeadingElement>; post: StaffPost; onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void; viewOnly?: boolean; onUnauthorized?: () => void }
type View = { kind: 'list' } | { kind: 'create' } | { kind: 'detail'; id: string }
export default function StaffMembers({ headingRef, post, onDirtyChange, onBusyChange, viewOnly = false, onUnauthorized }: Props) {
  const location = useLocation(), navigate = useNavigate(), completed = useCompletedNavigation()
  const route = resolveRoute(location.pathname)
  const view: View = route.kind === 'management' && route.create ? { kind: 'create' }
    : route.kind === 'management' && route.id ? { kind: 'detail', id: route.id } : { kind: 'list' }
  const page = readPage(location.search), pageSize = readPageSize(location.search), [revision, setRevision] = useState(0)
  const listPath = sectionPaths.personnel + pageSearch(page, pageSize)
  const [data, setData] = useState<StaffMemberPage | null>(null)
  const [loading, setLoading] = useState(true), [childBusy, setChildBusy] = useState(false)
  const [error, setError] = useState(''), [notice, setNotice] = useState('')
  const addButton = useRef<HTMLAnchorElement>(null), surface = useRef<HTMLElement>(null)
  const opener = useRef<string | null>(null), restoreFocus = useRef(false)
  useNavigationChange(next => {
    if (next.pathname === sectionPaths.personnel) { setLoading(true); setData(null); setError(''); restoreFocus.current = true }
  })
  useEffect(() => {
    onBusyChange((view.kind === 'list' && loading) || childBusy)
    return () => onBusyChange(false)
  }, [view.kind, loading, childBusy, onBusyChange])
  useEffect(() => () => onDirtyChange(false), [onDirtyChange])
  useEffect(() => {
    if (view.kind !== 'list') return
    const controller = new AbortController()
    void getApi(`/api/staff-members/?page=${page}${pageSize !== 20 ? `&pageSize=${pageSize}` : ''}`, { cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(readMemberPage).then(value => { if (!controller.signal.aborted) {
        setData(value)
        if (value.page !== page) completed(sectionPaths.personnel + pageSearch(value.page, pageSize), { replace: true })
      } })
      .catch((problem: unknown) => {
        if (!controller.signal.aborted) {
          setData(null); setError(problem instanceof MemberRequestError ? problem.message : 'Personel listesi alınamadı. Yeniden deneyin.')
          if (problem instanceof MemberRequestError && problem.status === 401) onUnauthorized?.()
        }
      }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [page, pageSize, revision, view.kind, completed, location.key, onUnauthorized])
  useEffect(() => {
    if (view.kind !== 'list' || loading || !restoreFocus.current) return
    restoreFocus.current = false
    const button = Array.from(surface.current?.querySelectorAll<HTMLAnchorElement>('[data-member-id]') ?? [])
      .find(item => item.dataset.memberId === opener.current)
    ;(button ?? addButton.current)?.focus()
  }, [view.kind, loading, data])
  function load(next = page, size = pageSize) {
    setData(null); setLoading(true); setError('')
    if (next !== page || size !== pageSize) void navigate(sectionPaths.personnel + pageSearch(next, size))
    else setRevision(value => value + 1)
  }
  function back() {
    onDirtyChange(false); setChildBusy(false); restoreFocus.current = true
    setData(null); setLoading(true); setError(''); void navigate(listPath)
  }
  return <section ref={surface} className={styles.surface} aria-label="Personel yönetimi">
    {view.kind === 'detail' && <StaffMemberDetail viewOnly={viewOnly} onUnauthorized={onUnauthorized} headingRef={headingRef} key={view.id} memberId={view.id} post={post} initialNotice={notice}
      task={route.kind === 'management' ? route.task ?? 'information' : 'information'} listPath={listPath}
      onBack={back} onDeleted={name => { setNotice(`${name} personel listesinden silindi.`); setData(null); setLoading(true); completed(sectionPaths.personnel, { replace: true }) }} onDirtyChange={onDirtyChange} onBusyChange={setChildBusy} />}
    {!viewOnly && view.kind === 'create' && <>
      <PageHeader headingRef={headingRef} title="Yeni personel" description="Personel kaydını oluşturun; hizmetlerini ve çalışma saatlerini ardından düzenleyin." />
      <div className={styles.formLayout}><div>
      <StaffMemberEditor member={null} embedded post={post} onDirtyChange={onDirtyChange} onBusyChange={setChildBusy}
        onCancel={back} onSaved={member => {
          onDirtyChange(false); setNotice('Personel kaydedildi.'); completed(personnelPath(member.id), { replace: true })
        }} /></div><aside className={styles.helper}><h2>Personel kaydı</h2><p>Bu kayıt sisteme giriş hesabı oluşturmaz.</p><p>Kaydettikten sonra hizmet eşleştirmelerini ve haftalık çalışma saatlerini profilinden yönetebilirsiniz.</p></aside></div>
    </>}
    {view.kind === 'list' && <>
      <PageHeader headingRef={headingRef} title="Personel" description={viewOnly ? 'Personel bilgilerini ve çalışma saatlerini görüntüleyin.' : 'Ekibinizi, sundukları hizmetleri ve çalışma saatlerini yönetin.'} actions={!viewOnly &&
        <NavigationLink aria-label="Yeni personel" ref={addButton} to={sectionPaths.personnel + '/yeni' + pageSearch(page, pageSize)} className={styles.linkButton} data-variant="primary" disabled={loading || childBusy} onClick={() => {
          opener.current = null; setError(''); setNotice('')
        }}><span className={styles.linkSurface}>Yeni personel</span></NavigationLink>} />
      <div className={styles.paper}><div className={styles.toolbar}><span>{data ? `${data.totalCount} personel` : 'Personel kayıtları'}</span><p>Personel kayıtları giriş hesabı oluşturmaz.</p></div>
      <ErrorMessage message={error} />
      {notice && <p role="status">{notice}</p>}
      {loading && <p className={styles.state} role="status">Personel yükleniyor…</p>}
      {!loading && data?.items.length === 0 && <p className={styles.state}>Bu sayfada personel yok.{!viewOnly && ' Yeni personel ekleyerek başlayın.'}</p>}
      {data && <>
        <div className={styles.columns} aria-hidden="true"><span>Ad soyad</span><span>Durum</span><span>İşlem</span></div>
        <ul className={styles.list} aria-label="Personel listesi">{data.items.map(member => <li key={member.id} className={styles.row}>
          <strong className={styles.identity}>{member.name}</strong>
          <span className={styles.status} data-active={member.isActive}><span aria-hidden="true">{member.isActive ? '●' : '○'}</span> {member.isActive ? 'Aktif' : 'Pasif'}</span>
          <NavigationLink to={personnelPath(member.id) + pageSearch(page, pageSize)} data-member-id={member.id} className={styles.linkButton} data-variant="outline" disabled={loading || childBusy} aria-label={`${member.name} için ayrıntılar`} onClick={() => {
            opener.current = member.id; setNotice('')
          }}><span className={styles.linkSurface}>Ayrıntılar</span></NavigationLink>
        </li>)}</ul>
      </>}
      <div className={styles.pagination}>
        {(error || (data?.items.length ?? 0) > 0) && <Button type="button" variant="ghost" disabled={loading || childBusy} onClick={() => { setNotice(''); load() }}>Listeyi yenile</Button>}
        <Pagination loading={loading} hasResult={data !== null && !error} label="Personel sayfaları" page={page} pageSize={pageSize} totalCount={data?.totalCount} itemCount={data?.items.length ?? 0}
          hasNext={data?.hasMore ?? false} disabled={loading || childBusy || !!error} onPageChange={next => { setNotice(''); load(next) }} onPageSizeChange={size => load(1, size)} />
      </div></div>
    </>}
  </section>
}

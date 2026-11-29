import { getApi } from '../../app/api'
import { useEffect, useRef, useState, type RefObject } from 'react'
import { useLocation, useNavigate } from 'react-router'
import ErrorMessage from '../../components/ErrorMessage'
import { formatTryPrice } from '../../app/money'
import { pageSearch, readPage, readPageSize, resolveRoute, sectionPaths } from '../../app/routes'
import Pagination from '../../components/Pagination'
import NavigationLink from '../../app/NavigationLink'
import { useCompletedNavigation } from '../../app/CompletedNavigation'
import { useNavigationChange } from '../../app/NavigationEvents'
import ServiceRouteEditor from './ServiceRouteEditor'
import { ServiceRequestError, readServicePage, type ServicePage, type ServicePost } from './servicesApi'
import styles from './Services.module.css'
import Button from '../../components/ui/Button'
import { Select } from '../../components/ui/Controls'

type Props = { post: ServicePost; onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void;
  headingRef?: RefObject<HTMLHeadingElement | null>; viewOnly?: boolean; onUnauthorized?: () => void }
export default function Services({ post, onDirtyChange, onBusyChange, headingRef, viewOnly = false, onUnauthorized }: Props) {
  const location = useLocation(), navigate = useNavigate(), completed = useCompletedNavigation()
  const route = resolveRoute(location.pathname), page = readPage(location.search), pageSize = readPageSize(location.search)
  const editing = route.kind === 'management' && route.section === 'services' && (route.create || !!route.id)
  const id = route.kind === 'management' ? route.id : undefined
  const [revision, setRevision] = useState(0), [data, setData] = useState<ServicePage | null>(null)
  const [loading, setLoading] = useState(true), [error, setError] = useState(''), [notice, setNotice] = useState('')
  const ownHeading = useRef<HTMLHeadingElement>(null), heading = headingRef ?? ownHeading
  useNavigationChange(next => {
    setError('')
    if (next.pathname === sectionPaths.services) setLoading(true)
    else setNotice('')
  })
  useEffect(() => {
    if (editing) return
    const controller = new AbortController()
    void getApi(`/api/services/?page=${page}${pageSize !== 20 ? `&pageSize=${pageSize}` : ''}`, { cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(readServicePage).then(value => { if (!controller.signal.aborted) {
        setData(value)
        if (value.page !== page) completed(sectionPaths.services + pageSearch(value.page, pageSize), { replace: true })
      } })
      .catch((problem: unknown) => {
        if (!controller.signal.aborted) {
          setData(null); setError(problem instanceof ServiceRequestError ? problem.message : 'Hizmet listesi alınamadı. Yeniden dene.')
          if (problem instanceof ServiceRequestError && problem.status === 401) onUnauthorized?.()
        }
      }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [page, pageSize, revision, editing, completed, location.key, onUnauthorized])
  function load(next = page, size = pageSize) {
    setLoading(true); setError(''); setNotice('')
    if (next !== page || size !== pageSize) void navigate(sectionPaths.services + pageSearch(next, size))
    else setRevision(value => value + 1)
  }
  function finish(message: string, next = page) {
    setNotice(message); setLoading(true)
    completed(sectionPaths.services + pageSearch(next, pageSize), { replace: true })
  }
  if (editing) return <ServiceRouteEditor key={id ?? 'new'} id={id} viewOnly={viewOnly || (route.kind === 'management' && !route.create && !route.edit)} onUnauthorized={onUnauthorized} post={post} headingRef={heading}
    onDirtyChange={onDirtyChange} onBusyChange={onBusyChange}
    onCancel={() => { void navigate(sectionPaths.services + pageSearch(page, pageSize)) }}
    onSaved={() => finish('Hizmet kaydedildi.', id ? page : 1)} onDeleted={message => finish(message, 1)} />
  return <section className={styles.surface} aria-labelledby="services-title" aria-busy={loading}>
    <div className={styles.titleRow}>
      <div><h1 id="services-title" ref={heading} tabIndex={-1}>Hizmetler</h1><p>{viewOnly ? 'Hizmetlerin sürelerini, ücretlerini ve durumlarını görüntüleyin.' : 'Hizmetlerinizi süre, ücret ve durumlarıyla tek yerden yönetin.'}</p></div>
      {!viewOnly && <NavigationLink to={sectionPaths.services + '/yeni' + pageSearch(page, pageSize)} className={styles.linkButton} data-size="md" data-variant="primary" aria-label="Yeni hizmet" disabled={loading}>
        <span className={styles.linkSurface}><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M12 5v14M5 12h14" /></svg><span className={styles.buttonLabel}>Yeni hizmet</span></span>
      </NavigationLink>}
    </div>
    {notice && <p role="status">{notice}</p>}
    <div className={styles.listSurface}>
    <div className={styles.toolbar}><div className={styles.toolbarMeta}><p>{data && !loading && !error ? `${data.totalCount} hizmet` : 'Hizmet listesi'}</p>
      {(error || (data?.items.length ?? 0) > 0) && <Button size="sm" variant="ghost" disabled={loading} aria-label="Listeyi yenile" onClick={() => load()}>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M20 7v5h-5M4 17v-5h5M19 12a7 7 0 0 0-12-5L4 10m16 4-3 3a7 7 0 0 1-12-5" /></svg><span className={styles.refreshLabel}>Listeyi yenile</span>
      </Button>}
    </div>
      <label htmlFor="services-page-size">Sayfa başına<Select id="services-page-size" aria-label="Sayfadaki kayıt sayısı" value={pageSize} disabled={loading || !!error} onChange={event => load(1, Number(event.target.value))}>
        {[10, 20, 50].map(size => <option key={size} value={size}>{size}</option>)}
      </Select></label>
    </div>
    <ErrorMessage message={error} />
    {loading && <div className={styles.state}><p role="status">Hizmetler yükleniyor…</p>{!data && <div aria-hidden="true" className={styles.skeleton} />}</div>}
    {!loading && data?.items.length === 0 && <div className={styles.state}><h2>{data.totalCount === 0 ? 'Henüz hizmet eklenmedi' : 'Bu sayfada hizmet yok'}</h2><p>Bu sayfada hizmet yok.{!viewOnly && ' Yeni hizmet ekleyerek başlayabilirsin.'}</p></div>}
    {data && data.items.length > 0 && <>
      <div className={styles.columnLabels} aria-hidden="true"><span>Hizmet adı</span><span>Süre</span><span>Ücret</span><span>Durum</span><span>İşlem</span></div>
      <ul className={styles.list}>{data.items.map(service => <li key={service.id} className={styles.row}>
        <strong>{service.name}</strong>
        <div className={styles.metrics}><span>{service.durationMinutes} dk</span><span className={styles.price}>{formatTryPrice(service.price)}</span></div>
        <span className={styles.status} data-active={service.isActive}>{service.isActive ? 'Aktif' : 'Pasif'}</span>
        <NavigationLink to={`${sectionPaths.services}/${encodeURIComponent(service.id)}${viewOnly ? '' : '/duzenle'}${pageSearch(page, pageSize)}`}
          className={styles.linkButton} data-size="sm" disabled={loading} aria-label={viewOnly ? `${service.name} hizmetinin ayrıntıları` : `${service.name} hizmetini düzenle`}><span className={styles.linkSurface}>{viewOnly ? 'Ayrıntılar' : 'Düzenle'}</span></NavigationLink>
      </li>)}</ul>
    </>}
    {data && !error && <div className={styles.footer}>
      {data && !error && <Pagination loading={loading} label="Hizmet sayfaları" page={page} pageSize={pageSize} totalCount={data.totalCount} itemCount={data.items.length}
        hasNext={data?.hasMore ?? false} hidePageSize disabled={loading || !!error} onPageChange={next => load(next)} onPageSizeChange={size => load(1, size)} />
      }
    </div>}
    </div>
  </section>
}

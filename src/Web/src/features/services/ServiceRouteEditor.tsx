import { getApi } from '../../app/api'
import { useCallback, useEffect, useRef, useState, type RefObject } from 'react'
import ServiceEditor from './ServiceEditor'
import ServiceActions from './ServiceActions'
import NavigationLink from '../../app/NavigationLink'
import { pageSearch, readPage, readPageSize, sectionPaths } from '../../app/routes'
import { useLocation } from 'react-router'
import ErrorMessage from '../../components/ErrorMessage'
import { readService, ServiceRequestError, serviceFailure, type Service, type ServicePost } from './servicesApi'
import styles from './Services.module.css'
import Button from '../../components/ui/Button'
import { Card, DetailList } from '../../components/ui/Layout'
import { formatTryPrice } from '../../app/money'

type Props = { id?: string; viewOnly?: boolean; onUnauthorized?: () => void; post: ServicePost; onSaved: () => void; onCancel: () => void; onDeleted: (message: string) => void;
  onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void; headingRef?: RefObject<HTMLHeadingElement | null> }
export default function ServiceRouteEditor({ id, viewOnly = false, onUnauthorized, post, onSaved, onCancel, onDeleted, onBusyChange, onDirtyChange, headingRef }: Props) {
  const location = useLocation(), ownHeading = useRef<HTMLHeadingElement>(null), heading = headingRef ?? ownHeading
  const [service, setService] = useState<Service | null>(null)
  const [loading, setLoading] = useState(!!id), [revision, setRevision] = useState(0), [editorRevision, setEditorRevision] = useState(0)
  const [error, setError] = useState(''), [notice, setNotice] = useState('')
  const [dirty, setDirty] = useState(false), [busy, setBusy] = useState(!!id)
  const [actionBusy, setActionBusy] = useState(false), [actionOpen, setActionOpen] = useState(false), [requiresReload, setRequiresReload] = useState(false)
  const reportBusy = useCallback((value: boolean) => { setBusy(value); onBusyChange(value) }, [onBusyChange])
  const reportActionBusy = useCallback((value: boolean) => { setActionBusy(value); reportBusy(value) }, [reportBusy])
  const reportDirty = useCallback((value: boolean) => { setDirty(value); onDirtyChange(value) }, [onDirtyChange])
  useEffect(() => () => onDirtyChange(false), [onDirtyChange])
  useEffect(() => {
    if (!id) return
    const controller = new AbortController()
    onBusyChange(true)
    void getApi(`/api/services/${id}`, { cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(readService).then(value => {
        if (value.id !== id) throw new ServiceRequestError(500)
        if (!controller.signal.aborted) setService(value)
      }).catch((problem: unknown) => {
        if (!controller.signal.aborted) {
          setService(null); setError(problem instanceof ServiceRequestError ? problem.message : serviceFailure(500))
          if (problem instanceof ServiceRequestError && problem.status === 401) onUnauthorized?.()
        }
      }).finally(() => { if (!controller.signal.aborted) { setLoading(false); reportBusy(false) } })
    return () => { controller.abort(); reportBusy(false) }
  }, [id, revision, reportBusy, onBusyChange, onUnauthorized])
  function reloaded(current: Service, message = '') {
    setService(current); setEditorRevision(value => value + 1); setRequiresReload(false); setActionOpen(false); setNotice(message)
  }
  return <section className={styles.surface} aria-labelledby="service-title" aria-busy={loading}>
    <header className={styles.titleRow}><div>
      <h1 id="service-title" ref={heading} tabIndex={-1}>{viewOnly ? service?.name ?? 'Hizmet ayrıntıları' : id ? 'Hizmeti düzenle' : 'Yeni hizmet'}</h1>
      <p>{viewOnly ? 'Hizmetin süresini, ücretini ve durumunu görüntüleyin.' : id ? service?.name ?? 'Hizmet bilgilerini görüntüleyin ve düzenleyin.' : 'Hizmetin adını, süresini ve ücretini belirleyin.'}</p>
    </div><NavigationLink to={sectionPaths.services + pageSearch(readPage(location.search), readPageSize(location.search))} className={styles.linkButton} data-variant="ghost" aria-label="Listeye dön" disabled={busy}>
      <span className={styles.linkSurface}><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="m15 5-7 7 7 7" /></svg><span className={styles.buttonLabel}>Listeye dön</span></span>
    </NavigationLink></header>
    {loading ? <div className={styles.stateSurface}><p role="status">Hizmet bilgileri yükleniyor…</p><div className={styles.skeleton} aria-hidden="true" /></div> : id && !service ? <div className={styles.stateSurface}>
      <ErrorMessage message={error} />
      <Button onClick={() => { setLoading(true); setService(null); setError(''); setRevision(value => value + 1) }}>Güncel hizmeti yükle</Button>
    </div> : viewOnly && service ? <Card className={styles.readOnlyDetail}><h2>Hizmet bilgileri</h2>
      <DetailList>
        <dt>Süre</dt><dd>{service.durationMinutes} dk</dd>
        <dt>Ücret</dt><dd>{formatTryPrice(service.price)}</dd>
        <dt>Durum</dt><dd>{service.isActive ? 'Aktif' : 'Pasif'}</dd>
      </DetailList></Card> : <>
      {notice && <p role="status">{notice}</p>}
      <div className={styles.formLayout}>
      <ServiceEditor key={`editor-${editorRevision}`} service={service} post={post} onSaved={onSaved} onCancel={onCancel}
        onDirtyChange={reportDirty} onBusyChange={reportBusy} disabled={actionBusy || actionOpen} requiresReload={requiresReload} onReloaded={reloaded} />
      {id && service && <ServiceActions key={`actions-${editorRevision}`} service={service} post={post}
        blocked={dirty || busy || requiresReload} dirty={dirty} onBusyChange={reportActionBusy}
        onConfirmChange={setActionOpen} onRequiresReload={() => setRequiresReload(true)}
        onChanged={reloaded} onDeleted={onDeleted} />}
      {!id && <aside className={styles.helper}><h2>Kaydetmeden önce</h2><p>Süre, uygun saatlerin hesaplanmasında kullanılır.</p><p>Ücret ve süre, randevu kayıtlarında geçmiş bilgisi olarak korunur.</p></aside>}
      </div>
    </>}
  </section>
}

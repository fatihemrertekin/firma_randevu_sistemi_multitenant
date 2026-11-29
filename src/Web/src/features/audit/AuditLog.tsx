import { getApi } from '../../app/api'
import { useEffect, useRef, useState, type Ref } from 'react'
import Button from '../../components/ui/Button'
import { Select } from '../../components/ui/Controls'
import { PageHeader } from '../../components/ui/Layout'
import ErrorMessage from '../../components/ErrorMessage'
import { formatBusinessDateTime } from '../../app/format'
import { auditEndpoint, AuditError, auditFailure, readAuditPage, type AuditPage, type Category } from './auditLogApi'
import styles from './AuditLog.module.css'
import Pagination from '../../components/Pagination'

export default function AuditLog({ headingRef }: { headingRef?: Ref<HTMLHeadingElement> }) {
  const [category, setCategory] = useState<Category>('all'), [history, setHistory] = useState<(string | null)[]>([null])
  const [revision, setRevision] = useState(0), [data, setData] = useState<(AuditPage & { page: number }) | null>(null)
  const [loading, setLoading] = useState(true), [error, setError] = useState(''), [retry, setRetry] = useState(0)
  const [locked, setLocked] = useState(false)
  const [pageSize, setPageSize] = useState(20)
  const heading = useRef<HTMLHeadingElement>(null), focusAfterPage = useRef(false)
  const cursor = history[history.length - 1]
  useEffect(() => {
    if (!retry) return
    const timer = setTimeout(() => setRetry(value => Math.max(0, value - 1)), 1000)
    return () => clearTimeout(timer)
  }, [retry])
  useEffect(() => {
    const controller = new AbortController()
    const query = new URLSearchParams({ category })
    if (pageSize !== 20) query.set('pageSize', String(pageSize))
    if (cursor) query.set('cursor', cursor)
    void getApi(`${auditEndpoint}?${query}`, { cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(response => readAuditPage(response, category, pageSize)).then(value => {
        if (!controller.signal.aborted) { setData({ ...value, page: history.length }); setError(''); setLocked(false) }
      }).catch((problem: unknown) => {
        if (controller.signal.aborted) return
        const status = problem instanceof AuditError ? problem.status : 500
        setError(auditFailure(status)); setLocked(true)
        if (problem instanceof AuditError) setRetry(problem.wait)
      }).finally(() => {
        if (controller.signal.aborted) return
        setLoading(false)
        if (focusAfterPage.current) { focusAfterPage.current = false; heading.current?.focus() }
      })
    return () => controller.abort()
  }, [category, cursor, pageSize, revision, history.length])
  function reload() {
    if (loading || retry) return
    setLoading(true); setError(''); setHistory([null]); setRevision(value => value + 1)
  }
  function filter(next: string) {
    if (next !== 'all' && next !== 'definitions' && next !== 'security') return
    setCategory(next); setHistory([null]); setData(null); setError(''); setLocked(false); setLoading(true)
    setRevision(value => value + 1)
  }
  function page(next: boolean) {
    if (loading || locked || retry || (next ? !data?.nextCursor : history.length === 1)) return
    focusAfterPage.current = true; setLoading(true); setData(null); setError('')
    setHistory(value => next ? [...value.slice(0, -1), data?.cursor ?? null, data?.nextCursor ?? null] : value.slice(0, -1))
  }
  function turnPage(next: number) {
    if (next > history.length) page(true)
    else if (next < history.length && !loading && !locked && !retry) {
      focusAfterPage.current = true; setLoading(true); setData(null); setError(''); setHistory(value => value.slice(0, next))
    }
  }
  return <section className={styles.surface} aria-labelledby="audit-title" aria-busy={loading}>
    <PageHeader headingRef={headingRef} title="Değişiklik kayıtları" description="Sistemdeki değişiklikleri kategori ve zaman sırasıyla inceleyin." />
    <div className={styles.paper}>
    <header className={styles.sectionHeader}><h2 id="audit-title" ref={heading} className={styles.heading} tabIndex={-1}>İşlem geçmişi</h2>
    <p>Tanım, çalışan erişimi ve kurtarma kayıtları. Adlar ve hesap adresleri güncel kayıtlardan gösterilir.</p>
    <p>Yeni işlemler, listeyi yenilediğinizde görünür.</p></header>
    <div className={styles.filters}>
      <div><label htmlFor="audit-category">Kayıt kategorisi</label>
        <Select id="audit-category" disabled={retry > 0 || locked} value={category} onChange={event => filter(event.target.value)}>
          <option value="all">Tümü</option><option value="definitions">Tanımlar</option><option value="security">Hesap ve güvenlik</option>
        </Select>
      </div>
      <Button type="button" disabled={loading || retry > 0} onClick={reload}>Listeyi yenile</Button>
    </div>
    {loading && <p role="status">Kayıtlar yükleniyor…</p>}
    <ErrorMessage message={error} />
    {error && data && <p>Önceki sonuçlar gösteriliyor; liste yenilenemedi.</p>}
    {retry > 0 && <p role="status">{retry} saniye sonra tekrar deneyebilirsin.</p>}
    {!loading && !error && data?.items.length === 0 && <p>Bu kategoride işlem kaydı yok.</p>}
    {data && data.items.length > 0 && <><div className={styles.columns} aria-hidden="true"><span>Tarih ve saat</span><span>İşlem</span><span>Yapan hesap</span><span>İlgili kayıt</span></div><ol className={styles.list} aria-label="Değişiklik kayıtları">
      {data.items.map(item => <li key={item.id} className={styles.row}>
        <time dateTime={item.occurredAt}>{formatBusinessDateTime(item.occurredAt)}</time>
        <div className={styles.event}><span>{item.module}</span><span className={styles.separator}> · </span><strong className={styles.badge} data-critical={/Silindi|Pasifleştirildi|Hesap pasifleştirildi|Davet iptal edildi/u.test(item.action)}>{item.action}</strong></div><dl className={styles.metadata}>
          <div><dt>Yapan hesap</dt><dd>{item.actor}</dd></div>
          <div><dt>İlgili kayıt</dt><dd>{item.target}</dd></div>
        </dl>
      </li>)}
    </ol></>}
    <div className={styles.footer}><Pagination loading={loading} hasResult={data !== null && !error} label="Kayıt sayfaları" page={data?.page ?? history.length} pageSize={pageSize} itemCount={data?.items.length ?? 0} knownPages={Math.max(history.length, data?.page ?? 1)}
      hasNext={!!data?.nextCursor} disabled={loading || locked || retry > 0} onPageChange={turnPage} onPageSizeChange={size => {
        setPageSize(size); setHistory([null]); setData(null); setError(''); setLoading(true); setRevision(value => value + 1)
      }} /></div>
    </div>
  </section>
}

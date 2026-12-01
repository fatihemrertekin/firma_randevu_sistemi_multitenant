import { useEffect, useState, type Ref } from 'react'
import { useLocation, useNavigate } from 'react-router'
import { readPage, sectionPaths } from '../../app/routes'
import { getApi } from '../../app/api'
import { formatTryPrice } from '../../app/money'
import Button from '../../components/ui/Button'
import { PageHeader } from '../../components/ui/Layout'
import ErrorMessage from '../../components/ErrorMessage'
import Pagination from '../../components/Pagination'
import { readSubscription, SubscriptionError, subscriptionFailure, type Period, type Subscription as SubscriptionData } from './subscriptionApi'
import styles from './Subscription.module.css'

const date = (value: string) => new Intl.DateTimeFormat('tr-TR', { dateStyle: 'long', timeZone: 'Europe/Istanbul' }).format(new Date(value + 'T12:00:00Z'))
function endDate(value: string) { const end = new Date(value + 'T12:00:00Z'); end.setUTCDate(end.getUTCDate() - 1); return date(end.toISOString().slice(0, 10)) }
const status = (period: Period) => `${period.paymentState === 'Paid' ? 'Ödendi' : period.paymentState === 'Partial' ? 'Kısmen ödendi' : 'Ödeme bekleniyor'}${period.overdue ? ' · Vadesi geçti' : ''}`
function Facts({ period }: { period: Period }) {
  return <dl className={styles.facts}>
    <div><dt>Dönem bedeli</dt><dd>{formatTryPrice(period.amountTry)}</dd></div>
    <div><dt>Son ödeme tarihi</dt><dd>{date(period.dueOn)}</dd></div>
    <div><dt>Doğrulanan ödeme</dt><dd>{formatTryPrice(period.paidTry)}</dd></div>
    <div><dt>Kalan borç</dt><dd>{formatTryPrice(period.outstandingTry)}</dd></div>
  </dl>
}
export default function Subscription({ onUnauthorized, headingRef }: { onUnauthorized: () => void; headingRef?: Ref<HTMLHeadingElement> }) {
  const location = useLocation(), navigate = useNavigate(), page = readPage(location.search)
  const [data, setData] = useState<SubscriptionData | null>(null), [loading, setLoading] = useState(true)
  const [error, setError] = useState(''), [retry, setRetry] = useState(0), [revision, setRevision] = useState(0), [forbidden, setForbidden] = useState(false)
  useEffect(() => {
    if (!retry) return
    const timer = setTimeout(() => setRetry(value => Math.max(0, value - 1)), 1000)
    return () => clearTimeout(timer)
  }, [retry])
  useEffect(() => {
    const controller = new AbortController()
    getApi(`/api/subscription?page=${page}&pageSize=12`, { signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(readSubscription).then(value => { if (!controller.signal.aborted) setData(value) })
      .catch((problem: unknown) => {
        if (controller.signal.aborted) return
        const status = problem instanceof SubscriptionError ? problem.status : 500
        setData(null); setError(subscriptionFailure(status)); setForbidden(status === 403)
        if (problem instanceof SubscriptionError) setRetry(problem.wait)
        if (status === 401) onUnauthorized()
      }).finally(() => {
        if (controller.signal.aborted) return
        setLoading(false)
      })
    return () => controller.abort()
  }, [page, revision, onUnauthorized])
  function load(next = page) {
    if (loading || retry) return
    setData(null); setError(''); setLoading(true); setForbidden(false)
    if (next !== page) { void navigate(sectionPaths.subscription + (next > 1 ? `?sayfa=${next}` : '')) }
    else setRevision(value => value + 1)
  }
  const current = data?.currentPeriod
  return <section className={styles.surface} aria-label="Abonelik bilgileri" aria-busy={loading}>
    <PageHeader headingRef={headingRef} title="Aboneliğiniz" description="Döneminizi ve doğrulanan ödeme bilgilerini inceleyin."
      actions={!forbidden && <Button disabled={loading || retry > 0} onClick={() => load(error ? 1 : page)}>{error ? 'Yeniden dene' : 'Bilgileri yenile'}</Button>} />
    {loading && <p className={styles.stateSurface} role="status">Abonelik bilgileri yükleniyor…</p>}
    <ErrorMessage message={error} />
    {retry > 0 && <p role="status">{retry} saniye sonra yeniden deneyebilirsiniz.</p>}
    {!loading && !error && data && <>
      <div className={styles.summaryLayout}>
        <section className={styles.paper} aria-labelledby="subscription-current-title">
          <header className={styles.summaryHeader}>
            <div><h2 id="subscription-current-title">{!data.recorded ? 'Henüz abonelik kaydı yok' : current ? 'Mevcut dönem' : 'Bugün için tanımlanmış dönem yok'}</h2>
              <p>{current ? `${date(current.startsOn)} – ${endDate(current.endsOn)}` : !data.recorded ? 'Abonelik bilgileriniz hizmet sağlayıcınız tarafından hazırlanıyor.' : 'Dönem kayıtlarını aşağıdan inceleyebilirsiniz. Güncel dönem için hizmet sağlayıcınızla iletişime geçin.'}</p></div>
            {current && <span className={styles.state} data-state={current.overdue ? 'overdue' : current.paymentState}>{status(current)}</span>}
          </header>
          {current && <Facts period={current} />}
        </section>
        <aside className={`${styles.paper} ${styles.helper}`} aria-labelledby="subscription-info-title">
          <h2 id="subscription-info-title">Abonelik bilgileri</h2>
          <p>Bu bilgiler yalnız görüntülenebilir. Ödeme kaydını hizmet sağlayıcınız doğrular.</p>
          <p className={styles.note}>{data.restrictionsApplied ? 'Abonelik nedeniyle kullanım salt okunur. Ödeme durumunuz için hizmet sağlayıcınızla iletişime geçin.' : 'Şu anda abonelik nedeniyle erişim kısıtlaması uygulanmıyor.'}</p>
        </aside>
      </div>
      {data.recorded && <details className={`${styles.paper} ${styles.history}`} open={page > 1}>
        <summary>Dönem kayıtları <span>{data.totalCount} dönem</span></summary>
        <h2 className={styles.historyTitle}>Kayıtlı dönemler</h2>
        <div className={styles.columns} aria-hidden="true"><span>Dönem</span><span>Son ödeme</span><span>Bedel</span><span>Ödenen</span><span>Kalan</span><span>Durum</span></div>
        <ul aria-label="Abonelik dönemleri">{data.periods.map(period => <li key={period.id} className={styles.row}>
          <h3>{date(period.startsOn)} – {endDate(period.endsOn)}</h3>
          <dl className={styles.cells}>
            <div><dt>Son ödeme</dt><dd>{date(period.dueOn)}</dd></div>
            <div><dt>Bedel</dt><dd className={styles.money}>{formatTryPrice(period.amountTry)}</dd></div>
            <div><dt>Ödenen</dt><dd className={styles.money}>{formatTryPrice(period.paidTry)}</dd></div>
            <div><dt>Kalan</dt><dd className={styles.money}>{formatTryPrice(period.outstandingTry)}</dd></div>
            <div><dt>Durum</dt><dd><span className={styles.state} data-state={period.overdue ? 'overdue' : period.paymentState}>{status(period)}</span></dd></div>
          </dl>
        </li>)}</ul>
        {data.totalCount > 12 && <div className={styles.footer}><Pagination loading={loading} label="Abonelik dönem sayfaları" page={data.page} pageSize={12} totalCount={data.totalCount}
          itemCount={data.periods.length} hasNext={data.hasMore} disabled={loading || retry > 0} hidePageSize
          onPageChange={next => load(next)} onPageSizeChange={() => load(1)} /></div>}
      </details>}
      <p className={styles.muted}>Bilgilerin tarihi: {date(data.asOf)} · Türkiye saati</p>
    </>}
  </section>
}

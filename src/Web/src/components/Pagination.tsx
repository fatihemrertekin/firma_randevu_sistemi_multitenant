import { useEffect, useId } from 'react'
import Button from './ui/Button'
import styles from './Pagination.module.css'

type Props = { page: number; pageSize: number; itemCount: number; totalCount?: number; knownPages?: number; hasResult?: boolean;
  hasNext: boolean; disabled: boolean; loading?: boolean; label: string; hidePageSize?: boolean; onPageChange: (page: number) => void; onPageSizeChange: (size: number) => void }
function Arrow({ right = false }: { right?: boolean }) {
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d={right ? 'm10 6 6 6-6 6' : 'm14 6-6 6 6 6'} />
  </svg>
}
export default function Pagination({ page, pageSize, itemCount, totalCount, knownPages = page, hasResult = true, hasNext, disabled, loading = false, label, hidePageSize = false, onPageChange, onPageSizeChange }: Props) {
  const blocked = disabled || loading
  const sizeId = useId(), last = totalCount === undefined ? knownPages : Math.min(10000, Math.max(1, Math.ceil(totalCount / pageSize)))
  const pages = last <= 5 ? Array.from({ length: last }, (_, i) => i + 1)
    : [...new Set([1, last, ...(page <= 2 ? [2, 3] : page >= last - 1 ? [last - 2, last - 1] : [page - 1, page, page + 1])])]
      .filter(value => value >= 1 && value <= last).sort((a, b) => a - b)
  const start = (page - 1) * pageSize + 1, end = start + itemCount - 1
  let range: string | undefined
  if (itemCount > 0) {
    range = totalCount === undefined ? `${start}–${end} kayıt · Sayfa ${page}` : `${totalCount} kayıttan ${start}–${end}`
  } else if (hasResult && !loading) {
    range = page === 1 && !hasNext && !totalCount ? 'Kayıt yok' : 'Bu sayfada kayıt yok'
  }
  const multiple = last > 1 || hasNext || page > 1
  useEffect(() => {
    if (!blocked && totalCount !== undefined && page > last) onPageChange(last)
  }, [blocked, totalCount, page, last, onPageChange])
  return <nav className={styles.pagination} aria-label={label} aria-busy={loading || undefined}>
    <div className={styles.meta}>
      <span className={styles.range} aria-hidden={range === undefined || undefined}>{range ?? '—'}</span>
      {totalCount !== undefined && multiple && <span className={styles.summary}>Sayfa {page} / {last}</span>}
    </div>
    {!hidePageSize && (multiple || (totalCount ?? itemCount) > 10) && <div className={styles.size}><label htmlFor={sizeId}>Sayfa başına</label>
      <select id={sizeId} aria-label="Sayfadaki kayıt sayısı" disabled={blocked} value={pageSize} onChange={event => onPageSizeChange(Number(event.target.value))}>
        {[10, 20, 50].map(size => <option key={size} value={size}>{size}</option>)}
      </select></div>}
    {multiple && <div className={styles.pages}>
      <Button className={styles.pageButton} size="sm" disabled={blocked || page === 1} aria-label="Önceki sayfa" onClick={() => onPageChange(page - 1)}><Arrow /></Button>
      {pages.map((value, index) => <span className={styles.numberGroup} data-edge={value === 1 || value === last} data-current={value === page} key={value}>
        {index > 0 && value > pages[index - 1] + 1 && <span className={styles.ellipsis} aria-hidden="true">…</span>}
        <Button className={styles.pageButton} size="sm" aria-label={`Sayfa ${value}`} title={value === 1 ? 'İlk sayfa' : totalCount !== undefined && value === last ? 'Son sayfa' : undefined}
          aria-current={value === page ? 'page' : undefined} disabled={blocked} onClick={() => { if (value !== page) onPageChange(value) }}>{value}</Button>
      </span>)}
      <Button className={styles.pageButton} size="sm" disabled={blocked || !hasNext || page >= 10000} aria-label="Sonraki sayfa" onClick={() => onPageChange(page + 1)}><Arrow right /></Button>
    </div>}

  </nav>
}

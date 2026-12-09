import { useEffect, useRef, useState, type FormEvent } from 'react'
import Button from '../../components/ui/Button'
import { changeLifecycle, InventoryError, readLifecycle, type Installation, type LifecycleChange, type LifecycleState } from './inventoryApi'
import styles from './OperatorInventory.module.css'

const dateTime = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'short', timeStyle: 'short', timeZone: 'Europe/Istanbul' })

export default function InstallationLifecycle({ row, onExpired }: { row: Installation; onExpired: () => void }) {
  const [open, setOpen] = useState(false)
  const [data, setData] = useState<LifecycleState>()
  const [refresh, reload] = useState(0)
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [pending, setPending] = useState<LifecycleChange>()
  const sending = useRef(false)

  useEffect(() => {
    if (!open) return
    const abort = new AbortController()
    void readLifecycle(row.id, AbortSignal.any([abort.signal, AbortSignal.timeout(15000)])).then(value => {
      if (!abort.signal.aborted) setData(value)
    }).catch((problem: unknown) => {
      if (abort.signal.aborted) return
      if (problem instanceof InventoryError && problem.kind === 'session') onExpired()
      else setError(problem instanceof Error ? problem.message : 'İşletme durumu alınamadı.')
    })
    return () => abort.abort()
  }, [row.id, onExpired, open, refresh])

  const [applied, setApplied] = useState<Installation['status']>()
  const state = data?.status ?? applied ?? row.status
  const action = state === 'Active' ? 'suspend' : state === 'Suspended' ? 'reactivate' : undefined

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (sending.current) return
    let change = pending
    if (!change) {
      if (!data || !action || !confirmed || !reason.trim()) return
      change = { action, operationId: crypto.randomUUID(), version: data.version, reason: reason.trim(), confirmed }
    }
    sending.current = true
    setBusy(true)
    setPending(change)
    setError('')
    setNotice('')
    try {
      await changeLifecycle(row.id, change)
      setApplied(change.action === 'suspend' ? 'Suspended' : 'Active')
      setNotice(change.action === 'suspend' ? 'İşletme askıya alındı.' : 'İşletme yeniden etkinleştirildi.')
      setPending(undefined)
      setReason('')
      setConfirmed(false)
      setData(undefined)
      reload(value => value + 1)
    } catch (problem) {
      if (problem instanceof InventoryError && problem.kind === 'session') onExpired()
      if (problem instanceof InventoryError && problem.kind !== 'uncertain') {
        setPending(undefined)
        if (problem.kind === 'conflict') {
          setData(undefined)
          setConfirmed(false)
          reload(value => value + 1)
        }
      }
      setError(problem instanceof Error ? problem.message : 'İşlem doğrulanamadı.')
    } finally {
      setBusy(false)
      sending.current = false
    }
  }

  return <>
    <span className={`${styles.inventoryPill} ${state === 'Active' ? styles.allowed : styles.draft}`}>
      {state === 'Active' ? 'Aktif' : state === 'Suspended' ? 'Askıda' : state === 'Maintenance' ? 'Bakımda' : state}
    </span>
    <details className={styles.onboarding} onToggle={event => setOpen(event.currentTarget.open)}>
      <summary>Erişim yönetimi</summary>
      {open && <div>
        <strong>{row.displayName}</strong>
        {notice && <p role="status">{notice}</p>}
        {error && <p role="alert">{error}</p>}
        {!data && !error && <p role="status">İşletme durumu yükleniyor…</p>}
        {!data && error && <Button variant="outline" onClick={() => { setError(''); reload(value => value + 1) }}>Durumu yenile</Button>}
        {data && action && <form onSubmit={event => void submit(event)} className={styles.lifecycleForm}>
          <p>{action === 'suspend' ? 'İşletme paneli ve rezervasyon kapanır. Operatör mali kayıtlara erişebilir.' :
            'Panel ve rezervasyon yeniden açılır. Önceki oturumlar kullanılamaz. Gecikmiş borç varsa salt okunur kullanım sürer.'}</p>
          <label>İşlem nedeni<textarea required maxLength={300} value={reason} disabled={!!pending} onChange={event => setReason(event.target.value)} /></label>
          <label><input type="checkbox" checked={confirmed} disabled={!!pending} onChange={event => setConfirmed(event.target.checked)} required /> Bu işletme için işlemi onaylıyorum</label>
          <Button type="submit" variant={action === 'suspend' ? 'destructive' : 'primary'} disabled={busy || !confirmed || !reason.trim()}>
            {busy ? 'İşleniyor…' : pending ? 'Aynı işlemi yeniden dene' : action === 'suspend' ? 'Askıya al' : 'Yeniden etkinleştir'}
          </Button>
        </form>}
        {data?.events.length ? <ul aria-label="Erişim denetim kayıtları">{data.events.map(entry => <li key={entry.operationId}>
          <strong>{entry.outcome === 'Suspended' ? 'Askıya alındı' : 'Yeniden etkinleştirildi'}</strong> · <time dateTime={entry.occurredAt}>{dateTime.format(new Date(entry.occurredAt))}</time>
          <p>{entry.reason}</p><small>Operatör {entry.operatorId} · İşlem {entry.operationId}</small>
        </li>)}</ul> : null}
      </div>}
    </details>
  </>
}

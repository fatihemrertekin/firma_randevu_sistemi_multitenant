import { useEffect, useRef, useState } from 'react'
import Button from '../../components/ui/Button'
import styles from './OperatorInventory.module.css'
import { InventoryError, readServerConnection, type ServerConnection as Connection } from './inventoryApi'

const labels = {
  Unconfigured: 'Bağlantı yapılandırılmamış.',
  Verified: 'Bağlantı doğrulandı.',
  TokenRejected: 'Coolify erişim anahtarını kabul etmedi.',
  Forbidden: 'Coolify bağlantı yetkisi yetersiz.',
  NotFound: 'Coolify sunucu kaydı bulunamadı.',
  RateLimited: 'Coolify istek sınırına ulaşıldı. Biraz sonra yeniden deneyin.',
  Busy: 'Bağlantı kontrolleri sürüyor. Biraz sonra yeniden deneyin.',
  Timeout: 'Coolify bağlantısı zaman aşımına uğradı.',
  Unavailable: 'Coolify şu anda erişilemiyor.',
  UpstreamError: 'Coolify geçici bir sunucu hatası döndürdü.',
  Incompatible: 'Coolify sürümü veya yanıtı doğrulanamadı.',
} satisfies Record<Connection['status'], string>

const checkedAt = new Intl.DateTimeFormat('tr-TR', { timeStyle: 'short', dateStyle: 'medium', timeZone: 'Europe/Istanbul' })

export default function ServerConnection({ serverId, serverName, onExpired }: { serverId: string; serverName: string; onExpired: () => void }) {
  const [value, setValue] = useState<Connection | null>(null)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const pending = useRef<AbortController | null>(null)

  useEffect(() => () => pending.current?.abort(), [])

  async function check() {
    if (pending.current) return
    const abort = new AbortController()
    pending.current = abort
    setBusy(true)
    setValue(null)
    setError('')
    try {
      const result = await readServerConnection(serverId, AbortSignal.any([abort.signal, AbortSignal.timeout(8000)]))
      if (!abort.signal.aborted) setValue(result)
    } catch (failure) {
      if (abort.signal.aborted) return
      if (failure instanceof InventoryError && failure.kind === 'session') onExpired()
      setError(failure instanceof InventoryError && failure.kind !== 'missing' ? failure.message : 'Sunucu bağlantısı doğrulanamadı.')
    } finally {
      pending.current = null
      if (!abort.signal.aborted) setBusy(false)
    }
  }

  return <div className={styles.serverConnection}>
    <Button size="sm" loading={busy} aria-label={`${busy ? 'Kontrol ediliyor' : 'Bağlantıyı kontrol et'} · ${serverName}`}
      onClick={() => void check()}>{busy ? 'Kontrol ediliyor…' : 'Bağlantıyı kontrol et'}</Button>
    <div role="status" aria-atomic="true">
      {busy && <span className={styles.connectionAnnouncement}>Coolify bağlantısı kontrol ediliyor.</span>}
      {error && <p>{error}</p>}
      {value && <p data-verified={value.status === 'Verified'}>
        <strong>{labels[value.status]}</strong>
        {value.coolifyVersion && <span>Coolify {value.coolifyVersion}</span>}
        <time dateTime={value.checkedAt}>{checkedAt.format(new Date(value.checkedAt))}</time>
      </p>}
    </div>
  </div>
}

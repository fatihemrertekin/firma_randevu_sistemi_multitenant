import { useEffect, useState } from 'react'
import Button from '../../components/ui/Button'
import { InventoryError, readOnboarding, requestOnboarding, type Installation, type OnboardingStatus } from './inventoryApi'
import styles from './OperatorInventory.module.css'

const labels = {
  Provision: 'Kurulum talep edildi', Started: 'Kurulum başladı', Prepared: 'Kurulum doğrulandı', NeedsReview: 'Kurulum inceleme gerektiriyor',
  OwnerIssued: 'Owner teslimi hazır', OwnerReady: 'Owner parolası ve MFA doğrulandı', Activate: 'Aktivasyon onaylandı', Activated: 'Erişim açıldı',
}
const when = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'short', timeStyle: 'short', timeZone: 'Europe/Istanbul' })

export default function InstallationOnboarding({ row, onExpired }: { row: Installation; onExpired: () => void }) {
  const [open, setOpen] = useState(false)
  const [generation, reload] = useState(0)
  const [data, setData] = useState<OnboardingStatus>()
  const [busy, setBusy] = useState(false)
  const [confirm, setConfirm] = useState(false)
  const [message, setMessage] = useState('')
  const [provisionId] = useState(() => crypto.randomUUID())
  useEffect(() => {
    if (!open) return
    const abort = new AbortController()
    readOnboarding(row.id, abort.signal).then(setData).catch((failure: unknown) => {
      if (abort.signal.aborted) return
      if (failure instanceof InventoryError && failure.kind === 'session') onExpired()
      else setMessage(failure instanceof Error ? failure.message : 'Kurulum kaydı alınamadı.')
    })
    return () => abort.abort()
  }, [row.id, open, generation, onExpired])
  const refresh = () => { setMessage(''); setData(undefined); setConfirm(false); reload(value => value + 1) }
  const send = async (action: 'provision' | 'activate', operationId: string) => {
    if (!data || busy) return
    setBusy(true)
    setMessage('')
    try {
      await requestOnboarding(row.id, action, operationId, data.version)
      refresh()
      setMessage(action === 'activate' ? 'Aktivasyon onayı kaydedildi.' : 'Kurulum talebi kaydedildi.')
    } catch (failure) {
      if (failure instanceof InventoryError && failure.kind === 'session') onExpired()
      else setMessage(failure instanceof Error ? failure.message : 'İşlem sonucu doğrulanamadı.')
    } finally { setBusy(false) }
  }
  const operation = data?.events.find(item => item.outcome === 'Provision')?.correlationId
  const ownerReady = data?.events.some(item => item.outcome === 'OwnerReady')
  const activation = data?.events.some(item => item.outcome === 'Activate')
  return <details className={styles.onboarding} onToggle={event => setOpen(event.currentTarget.open)}>
    <summary>Kurulum ve denetim</summary>
    {open && <div>
      {message && <p role="status">{message}</p>}
      {!data && !message && <p role="status">Kurulum kaydı yükleniyor…</p>}
      <Button onClick={refresh} disabled={busy} variant="outline">Durumu yenile</Button>
      {data?.status === 'Draft' && !operation && row.domain === null && row.subscriptionTargetId === null &&
        <Button onClick={() => void send('provision', provisionId)} disabled={busy}>Kurulum talep et</Button>}
      {data?.status === 'Provisioning' && <p>Doğrulama bekleniyor. İşlem yarıda kaldıysa aynı işlem kimliğiyle devam edin.</p>}
      {data?.status === 'ReadyForActivation' && !ownerReady && <p>Owner teslimi ve MFA doğrulaması bekleniyor.</p>}
      {data?.status === 'ReadyForActivation' && activation && <p>Aktivasyonun yönetim ortamında uygulanması bekleniyor.</p>}
      {data?.status === 'ReadyForActivation' && operation && ownerReady && !activation && (confirm
        ? <><p>Onay uygulandığında işletme paneli ve rezervasyon erişime açılır.</p>
          <Button onClick={() => void send('activate', operation)} disabled={busy}>Aktivasyon onayını kaydet</Button>
          <Button variant="outline" onClick={() => setConfirm(false)} disabled={busy}>Vazgeç</Button></>
        : <Button onClick={() => setConfirm(true)} disabled={busy}>Aktivasyonu değerlendir</Button>)}
      {operation && <p>İşlem <code>{operation}</code></p>}
      {data?.events.length ? <ul aria-label="Kurulum denetim kayıtları">{data.events.map(item => <li key={`${item.outcome}/${item.occurredAt}`}>
        {labels[item.outcome]} · <time dateTime={item.occurredAt}>{when.format(new Date(item.occurredAt))}</time>
      </li>)}</ul> : null}
    </div>}
  </details>
}

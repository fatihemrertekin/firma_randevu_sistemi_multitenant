import { useCallback, useEffect, useRef, useState } from 'react'
import { getApi } from '../../app/api'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import ErrorMessage from '../../components/ErrorMessage'
import { prepareSignup, signup, type SignupStart } from './embeddedSignup'
import { dateTime, endpoint, isHistory, isSettings, read, statusLabels, success, WhatsAppRateLimitError, type History, type Settings } from './whatsappApi'
import styles from './WhatsAppSettings.module.css'

type Props = { post: (path: string, body: object, signal?: AbortSignal) => Promise<Response>; onDirtyChange?: (dirty: boolean) => void; onBusyChange?: (busy: boolean) => void; onUnauthorized?: () => void }
type SettingsSection = 'connection' | 'reminders'
type Feedback = { section: SettingsSection | 'screen'; message: string }
const schedules = [
  ['Day', 'Randevudan 24 saat önce'],
  ['TwoHours', 'Randevudan 2 saat önce'],
  ['Both', 'Her iki zamanda da'],
]
const eventLabels = { Confirmation: 'Randevu onayı', Cancellation: 'Randevu iptali', Pending: 'Randevu talebi', Rescheduled: 'Randevu değişikliği' }

export default function WhatsAppSettings({ post, onDirtyChange, onBusyChange, onUnauthorized }: Props) {
  const [settings, setSettings] = useState<Settings | null>(null), [draft, setDraft] = useState<Settings | null>(null)
  const [history, setHistory] = useState<History | null>(null), [page, setPage] = useState(1), [revision, setRevision] = useState(0)
  const [loading, setLoading] = useState(true), [busy, setBusy] = useState(false), [dirty, setDirty] = useState(false)
  const [error, setError] = useState<Feedback | null>(null), [notice, setNotice] = useState<Feedback | null>(null)
  const [historyError, setHistoryError] = useState(''), [confirm, setConfirm] = useState(false), [costAccepted, setCostAccepted] = useState(false)
  const [retryAt, setRetryAt] = useState(0)
  const [signupStart, setSignupStart] = useState<SignupStart | null>(null)
  useEffect(() => { if (!retryAt) return; const timer = setTimeout(() => setRetryAt(0), Math.max(0, retryAt - Date.now())); return () => clearTimeout(timer) }, [retryAt])
  const pending = useRef(false), reloadRequired = useRef(false), disconnectButton = useRef<HTMLButtonElement>(null), confirmation = useRef<HTMLDivElement>(null)
  useEffect(() => { onDirtyChange?.(dirty) }, [dirty, onDirtyChange])
  useEffect(() => { onBusyChange?.(busy || loading); return () => onBusyChange?.(false) }, [busy, loading, onBusyChange])
  useEffect(() => { if (confirm) confirmation.current?.focus() }, [confirm])
  useEffect(() => {
    if (!dirty) return
    const protect = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', protect); return () => window.removeEventListener('beforeunload', protect)
  }, [dirty])
  useEffect(() => {
    const controller = new AbortController()
    void getApi(endpoint + '/', { cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) }).then(response => {
      if (response.status === 401) onUnauthorized?.()
      return read(response, isSettings)
    }).then(value => { if (!controller.signal.aborted) { setSettings(value); setDraft(value); setDirty(false); setCostAccepted(false); reloadRequired.current = false } })
      .catch((failure: unknown) => { if (!controller.signal.aborted) { if (failure instanceof WhatsAppRateLimitError) setRetryAt(failure.retryAt); setError({ section: 'screen', message: failure instanceof Error ? failure.message : 'Ayarlar yüklenemedi.' }) } })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [revision, onUnauthorized])
  useEffect(() => {
    const controller = new AbortController()
    void getApi(`${endpoint}/history?page=${page}`, { cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(response => read(response, isHistory)).then(value => { if (!controller.signal.aborted) { setHistory(value); setHistoryError('') } })
      .catch((failure: unknown) => { if (!controller.signal.aborted) { if (failure instanceof WhatsAppRateLimitError) setRetryAt(failure.retryAt); setHistory(null); setHistoryError(failure instanceof Error ? failure.message : 'Geçmiş yüklenemedi.') } })
    return () => controller.abort()
  }, [page, revision])
  const reload = useCallback(() => { setLoading(true); setError(null); setRevision(v => v + 1) }, [])
  function change<K extends keyof Settings>(key: K, value: Settings[K]) { setDraft(current => current && ({ ...current, [key]: value })); setDirty(true); setNotice(null) }
  async function run(section: SettingsSection, action: () => Promise<void>) {
    if (pending.current || reloadRequired.current || retryAt > Date.now()) return
    pending.current = true; setBusy(true); setError(null); setNotice(null)
    try { await action(); setDirty(false); reload() }
    catch (failure) { if (failure instanceof WhatsAppRateLimitError) setRetryAt(failure.retryAt); reloadRequired.current = true
      setError({ section, message: failure instanceof Error ? failure.message : 'İşlem sonucu doğrulanamadı. Güncel durumu yeniden yükleyin.' }) }
    finally { pending.current = false; setBusy(false) }
  }
  const locked = busy || loading || retryAt > 0
  const historyLoading = !history || history.page !== page
  const failure = error && <div className={styles.feedback}>
    <ErrorMessage message={error.message} />
    <Button disabled={locked} onClick={() => {
      if (!dirty || window.confirm('Kaydedilmemiş değişiklikler bırakılsın mı?')) reload()
    }}>Güncel durumu yeniden yükle</Button>
  </div>
  return <div className={styles.root}>
    {loading && <p className={styles.loadStatus} role="status">WhatsApp ayarları yükleniyor…</p>}
    {error?.section === 'screen' && failure}
    {retryAt > 0 && <p className={styles.notice} role="status">Yeniden denemeden önce bekleyin. En erken: {new Date(retryAt).toLocaleTimeString('tr-TR')}.</p>}
    {settings && draft && <><div className={styles.layout} aria-busy={locked}>
      <div className={styles.stack}>
      <section className={styles.paper} aria-labelledby="whatsapp-connection-title">
        <header className={styles.heading}>
          <h2 id="whatsapp-connection-title">WhatsApp bağlantısı</h2>
          <span className={styles.status}>{settings.synthetic && settings.status === 'Connected' ? 'Sentetik bağlantı hazır' : statusLabels[settings.status] ?? 'Durum doğrulanamadı'}</span>
        </header>
        {settings.maskedPhone && <p>{settings.status === 'Connected' ? 'Bağlı numara' : 'Son bağlı numara'}: <strong>{settings.maskedPhone}</strong></p>}
        {settings.synthetic && <p className={styles.notice}>Sentetik bağlantı. Gönderimler yerel test sağlayıcısında işlenir.</p>}
        {!settings.synthetic && !settings.configured && <p className={styles.notice}>Meta uygulaması henüz yapılandırılmadı. Bağlantı ve gönderim kapalıdır.</p>}
        {settings.configured && (settings.status === 'ConnectionFailed' || settings.status === 'ReauthorizationRequired') &&
          <p className={styles.notice}>Bağlantı durumunu yeniden doğrulayın. Hatırlatma gönderimi için doğrulamanın tamamlanması gerekir.</p>}
        {settings.status === 'CoexistenceUnsupported' && <p className={styles.notice}>Bu numara için birlikte kullanım doğrulanamadı. Ayrı uygun Business Platform numarası kurulabilir. Mevcut numaranız otomatik taşınmaz.</p>}
        <div className={styles.actions}>
          {!settings.synthetic && !settings.enabled && <Button disabled={locked || !settings.configured} variant="primary" onClick={() => void run('connection', async () => {
            if (!signupStart) {
              setSignupStart(await prepareSignup(await post(endpoint + '/connect/start', { version: settings.version }, AbortSignal.timeout(15000))))
              setNotice({ section: 'connection', message: 'Bağlantı aracı hazır. Devam etmek için Meta penceresini açın.' }); return
            }
            setSignupStart(null)
            const body = await signup(signupStart)
            await success(await post(endpoint + '/connect/complete', body, AbortSignal.timeout(15000)))
            setNotice({ section: 'connection', message: 'Bağlantı sonucu güncellendi. Hatırlatmalar ayrıca etkinleştirilene kadar kapalıdır.' })
          })}>{signupStart ? 'Meta penceresini aç' : settings.maskedPhone ? 'Bağlantıyı yeniden doğrula' : 'WhatsApp hesabını bağla'}</Button>}
          {settings.maskedPhone && <Button ref={disconnectButton} disabled={locked} variant="outline" onClick={() => setConfirm(true)}>Bağlantıyı kaldır</Button>}
        </div>
        {confirm && <div className={styles.confirm} tabIndex={-1} ref={confirmation}><p>WhatsApp bağlantısı kaldırılsın mı? Bekleyen gönderimler durur; işletmenizin telefonundaki uygulama ve randevularınız korunur. Başlamış mesaj geri alınamayabilir.</p>
          <div className={styles.actions}><Button disabled={locked} onClick={() => { setConfirm(false); disconnectButton.current?.focus() }}>Vazgeç</Button><Button disabled={locked} variant="destructive" onClick={() => void run('connection', async () => {
            const response = await post(endpoint + '/disconnect', { version: settings.version }, AbortSignal.timeout(15000)); await success(response)
            const result: unknown = await response.json(); setConfirm(false)
            setNotice({ section: 'connection', message: typeof result === 'object' && result !== null && 'remoteDisconnected' in result && result.remoteDisconnected === true ? 'Bağlantı kaldırıldı. Gönderimler durduruldu.' :
              'Yerel bağlantı ve gönderimler kapatıldı. Meta aboneliğinin kaldırılması doğrulanamadı; Meta İşletme Entegrasyonları bölümünü kontrol edin.' })
          })}>Evet, bağlantıyı kaldır</Button></div></div>}
        {error?.section === 'connection' && failure}
        {notice?.section === 'connection' && <p role="status">{notice.message}</p>}
      </section>
      <section className={styles.paper} aria-labelledby="whatsapp-reminders-title">
        <header className={styles.heading}>
          <h2 id="whatsapp-reminders-title">Otomatik WhatsApp bildirimleri</h2>
          <span className={styles.status}>{settings.enabled ? 'Kayıtlı: Etkin' : 'Kayıtlı: Kapalı'}</span>
        </header>
        {dirty && <p className={styles.help} role="status">Kaydedilmemiş değişiklikler var.</p>}
        <p className={styles.help} id="whatsapp-permission">Rezervasyon WhatsApp bağlantısı olmadan da çalışır. Yalnız müşterinin WhatsApp üzerinden doğrulanmış izninin kapsadığı bildirimler gönderilir. Talep, onay, değişiklik ve iptal bildirimleri de gönderim ve maliyet sınırlarına dahildir.</p>
        <form onSubmit={event => { event.preventDefault(); void run('reminders', async () => { await success(await post(endpoint + '/settings', { version: settings.version, enabled: draft.enabled, schedule: draft.schedule,
          dailyLimit: draft.dailyLimit, monthlyLimit: draft.monthlyLimit, monthlyCostLimit: draft.monthlyCostLimit, acceptCosts: costAccepted, rateVersion: settings.rateVersion ?? null }, AbortSignal.timeout(15000))); setNotice({ section: 'reminders', message: 'Hatırlatma ayarları kaydedildi.' }) }) }}>
          <label className={styles.check}><input type="checkbox" aria-describedby={settings.ready ? 'whatsapp-permission' : 'whatsapp-permission whatsapp-readiness'}
            disabled={locked || !settings.ready && !settings.enabled} checked={draft.enabled} onChange={event => change('enabled', event.target.checked)} />WhatsApp bildirimlerini etkinleştir</label>
          {!settings.ready && <p className={styles.notice} id="whatsapp-readiness">
            {settings.enabled ? 'Gönderim koşullarını yeniden doğrulayın. Hatırlatmaları kapatabilirsiniz. ' : ''}
            Gönderim için bağlantı, birlikte kullanım, onaylı Utility şablonu, ödeme hesabı ve güncel tarife doğrulanmalıdır.
          </p>}
          <p className={styles.help}>Kapatma bağlantıyı korur ve başlamamış gönderimleri iptal eder. Başlamış mesaj geri alınamayabilir.</p>
          <fieldset className={styles.choices} disabled={locked} aria-describedby="whatsapp-saved-schedule">
            <legend>Ne zaman gönderilsin?</legend>
            <p id="whatsapp-saved-schedule" className={styles.help}>Kayıtlı zamanlama: {schedules.find(([value]) => value === settings.schedule)?.[1]}</p>
            {schedules.map(([value, label]) => <label key={value}><input type="radio" name="whatsapp-schedule" checked={draft.schedule === value} onChange={() => change('schedule', value)} />{label}</label>)}
          </fieldset>
          <div className={styles.fields}><FormField id="whatsapp-daily" label="Günlük gönderim tavanı"><Input type="number" min="1" max="10000" step="1" required disabled={locked} value={draft.dailyLimit} onChange={e => change('dailyLimit', Number(e.target.value))} /></FormField>
          <FormField id="whatsapp-monthly" label="Aylık gönderim tavanı"><Input type="number" min="1" max="100000" step="1" required disabled={locked} value={draft.monthlyLimit} onChange={e => change('monthlyLimit', Number(e.target.value))} /></FormField>
          <FormField id="whatsapp-cost" label={`Aylık harcama tavanı${settings.currency ? ` (${settings.currency})` : ''}`} hint="Tarife ve para birimi doğrulanmadan ücretli gönderim açılmaz."><Input inputMode="decimal" required pattern="[0-9]+([.,][0-9]{1,4})?" disabled={locked} value={draft.monthlyCostLimit} onChange={e => change('monthlyCostLimit', e.target.value.replace(',', '.'))} /></FormField></div>
          <p className={styles.help}>Saat bölgesi: {settings.timeZone}</p>
          <div className={styles.saveArea}>
            <p className={styles.help} id="whatsapp-cost-summary">Mesaj başına üst tahmin: <strong>{settings.unitCost && settings.currency ? `${settings.unitCost} ${settings.currency}` : 'Hesaplanamıyor'}</strong>.
              {settings.synthetic ? ' Bu tutarlar yerel test bütçesidir.' : ' Ücretler işletmenizin Meta hesabına aittir. Tahminler fatura tutarı değildir.'}</p>
            {draft.enabled && <label className={styles.check}><input type="checkbox" aria-describedby="whatsapp-cost-summary" required checked={costAccepted} disabled={locked} onChange={e => setCostAccepted(e.target.checked)} />{settings.synthetic ? 'Sentetik gönderim bütçesini onaylıyorum.' : 'Mesaj ücretlerinin işletmemin Meta hesabına ait olduğunu ve gösterilen tavanları kabul ediyorum.'}</label>}
            <div className={styles.actions}><Button type="submit" variant="primary" disabled={locked || !dirty} loading={busy}>Ayarları kaydet</Button></div>
            {notice?.section === 'reminders' && <p role="status">{notice.message}</p>}
          </div>
          {error?.section === 'reminders' && failure}
        </form></section></div>
      <aside className={styles.paper} aria-labelledby="whatsapp-usage-title">
        <h2 id="whatsapp-usage-title">Kullanım ve maliyet</h2><dl className={styles.facts}>
        {settings.usage && <><div><dt>Bu ay deneme</dt><dd>{settings.usage.attempts}</dd></div><div><dt>{settings.synthetic ? 'Test sağlayıcısı kabulü' : 'Meta kabulü'}</dt><dd>{settings.usage.accepted}</dd></div><div><dt>Teslim edilen</dt><dd>{settings.usage.delivered}</dd></div></>}
        <div><dt>Ödeme doğrulaması</dt><dd>{settings.paymentVerified ? 'Geçerli' : 'Eksik'}</dd></div></dl>
        <p className={styles.help}>Sonucu belirsiz gönderimler otomatik tekrarlanmaz.</p>
        <details className={styles.details}>
          <summary>Şablon ve tarife ayrıntıları</summary>
          <p className={styles.help}>{settings.templateApproved ? 'Onaylı Utility' : 'Şablon onayı doğrulanmadı'}</p>
          <p className={styles.template}>Merhaba {'{{müşteri_adı}}'}, {'{{firma_adı}}'} işletmesindeki randevunuz {'{{tarih}}'} tarihinde saat {'{{saat}}'} için planlanmıştır.</p>
          <p className={styles.help}>Randevuyu görüntüle · Türkçe · {settings.templateName}. Meta şablonun kategorisini ve onayını belirler.</p>
          <p className={styles.help}>Uygun hesaplarda birlikte kullanım özelliğiyle WhatsApp Business uygulamanızı kullanmaya devam edebilirsiniz.</p>
          {settings.rateVerifiedAt && <p className={styles.help}>Tarife kontrolü: {dateTime(settings.rateVerifiedAt, settings.timeZone)}. {settings.rateExpiresAt && `Son geçerlilik: ${dateTime(settings.rateExpiresAt, settings.timeZone)}`}</p>}
          <p className={styles.help}>Kesin teslimler webhook ile doğrulanır.</p>
        </details>
      </aside>
    </div><section className={`${styles.paper} ${styles.history}`} aria-labelledby="whatsapp-history-title" aria-busy={historyLoading && !historyError}><h2 id="whatsapp-history-title">Gönderim geçmişi</h2><ErrorMessage message={historyError} />
      {historyLoading && !historyError && <p role="status">Geçmiş yükleniyor…</p>}
      {history && <><p className={styles.help}>{history.total} kayıt · yalnız bu işletmenin gönderimleri</p>{history.items.length === 0 ? <p>Henüz gönderim yok. Hesap bağlamak hatırlatmaları kendiliğinden açmaz.</p> : <ul>{history.items.map(item => <li key={item.id}><div><strong>{dateTime(item.startsAt, settings.timeZone)}</strong><small>{item.kind && item.kind !== 'Reminder' ? eventLabels[item.kind] : item.leadMinutes === 1440 ? '24 saat önce' : '2 saat önce'}</small></div><div>{(settings.synthetic && item.status === 'Accepted' ? 'Test sağlayıcısı kabul etti' : statusLabels[item.status]) ?? 'Durum doğrulanamadı'}<small>{item.attempts} deneme</small></div><div>{item.currency ? `${item.estimatedMaximumCost} ${item.currency}` : 'Maliyet bilinmiyor'}</div></li>)}</ul>}
      <div className={styles.actions}><Button disabled={locked || historyLoading || page <= 1} onClick={() => setPage(v => v - 1)}>Önceki sayfa</Button><span>Sayfa {history.page}</span><Button disabled={locked || historyLoading || page * history.pageSize >= history.total} onClick={() => setPage(v => v + 1)}>Sonraki sayfa</Button></div></>}
      <div className={styles.actions}><Button disabled={locked} onClick={() => { if (!dirty || window.confirm('Kaydedilmemiş değişiklikler bırakılsın mı?')) reload() }}>Yeniden yükle</Button></div>
    </section></>}
  </div>
}

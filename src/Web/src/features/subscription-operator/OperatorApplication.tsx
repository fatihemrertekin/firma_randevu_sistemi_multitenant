import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { postWithCsrf, requestErrorMessage } from '../../app/api'
import { Card, PageContainer, PageHeader } from '../../components/ui/Layout'
import OperatorFirms from './OperatorFirms'
import OperatorInventory from './OperatorInventory'
import InstallationDraft from './InstallationDraft'
import OperatorShell, { OperatorBrand, type OperatorView } from './OperatorShell'
import styles from './SubscriptionOperator.module.css'
import inventoryStyles from './OperatorInventory.module.css'

type Account = { email: string; mfaEnabled: boolean; operatorAccess: boolean }
async function readAccount(): Promise<Account | null> {
  const response = await fetch('/api/auth/me', { cache: 'no-store', signal: AbortSignal.timeout(15000) })
  if (response.status === 401) return null
  if (!response.ok) throw new Error('Oturum bilgisi alınamadı. Yeniden deneyin.')
  const value: unknown = await response.json()
  if (!value || typeof value !== 'object' || !('email' in value) || typeof value.email !== 'string' ||
    !('mfaEnabled' in value) || typeof value.mfaEnabled !== 'boolean' || !('operatorAccess' in value) || typeof value.operatorAccess !== 'boolean') throw new Error('Oturum bilgisi doğrulanamadı.')
  return { email: value.email, mfaEnabled: value.mfaEnabled, operatorAccess: value.operatorAccess }
}
export default function OperatorApplication() {
  const [account, setAccount] = useState<Account | null>(null), [loading, setLoading] = useState(true)
  const [email, setEmail] = useState(''), [password, setPassword] = useState(''), [code, setCode] = useState('')
  const [mfa, setMfa] = useState(false), [recovery, setRecovery] = useState(false), [key, setKey] = useState('')
  const [codes, setCodes] = useState<string[]>([]), [busy, setBusy] = useState(false), [error, setError] = useState('')
  const [unsaved, setUnsaved] = useState(false), [ledgerLocked, setLedgerLocked] = useState(false)
  const [view, setView] = useState<OperatorView>('firms')
  const [ledgerOpen, setLedgerOpen] = useState(false), [draftOpen, setDraftOpen] = useState(false)
  const [draftDirty, setDraftDirty] = useState(false), [draftBusy, setDraftBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const pending = useRef(false)
  const sessionEmail = useRef('')
  const authorized = !!(account?.operatorAccess && account.mfaEnabled)
  const blocked = busy || ledgerLocked || draftBusy
  const expired = useCallback(() => {
    setAccount(null); setMfa(false); setRecovery(false); setCode('')
    setError('Oturumunuz sona erdi. Devam etmek için yeniden giriş yapın.')
  }, [])
  function resetWorkspace() {
    setView('firms'); setLedgerOpen(false); setDraftOpen(false); setUnsaved(false); setLedgerLocked(false)
    setDraftDirty(false); setDraftBusy(false); setNotice('')
  }
  async function load() {
    const next = await readAccount()
    if (next?.operatorAccess && next.mfaEnabled) {
      if (sessionEmail.current && next.email !== sessionEmail.current) resetWorkspace()
      sessionEmail.current = next.email
    }
    setAccount(next)
  }
  useEffect(() => {
    let active = true
    void readAccount().then(value => {
      if (!active) return
      if (value?.operatorAccess && value.mfaEnabled) sessionEmail.current = value.email
      setAccount(value)
    }).catch(() => { if (active) setError('Oturum bilgisi alınamadı. Yeniden deneyin.') })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false }
  }, [])
  useEffect(() => {
    if (!draftDirty && !draftBusy) return
    const unload = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', unload)
    return () => window.removeEventListener('beforeunload', unload)
  }, [draftDirty, draftBusy])
  function go(next: OperatorView) {
    if (pending.current || blocked) return false
    if (next === view) return true
    const dirty = (view === 'billing' && unsaved) || (view === 'draft' && draftDirty)
    if (dirty && !window.confirm('Kaydedilmemiş bilgiler var. Bu ekrandan ayrılmak istiyor musunuz?')) return false
    if (next === 'billing') setLedgerOpen(true)
    if (next === 'draft') { setDraftOpen(true); setNotice('') }
    setView(next)
    return true
  }
  function finishDraft(message?: string) {
    if (!message && draftDirty && !window.confirm('Kaydedilmemiş taslak bilgileri silinsin mi?')) return
    setDraftOpen(false); setDraftDirty(false); setDraftBusy(false); setView('firms')
    if (message) setNotice(message)
  }
  async function submit(event: FormEvent) {
    event.preventDefault(); if (pending.current) return
    pending.current = true; setBusy(true); setError('')
    try {
      const path = account ? (key ? '/api/auth/mfa/enable' : '/api/auth/mfa/setup') : mfa ? '/api/auth/mfa/login' : '/api/auth/login'
      const response = await postWithCsrf(path, account ? { password, value: code } : mfa ? { value: code, recovery } : { email, password })
      setPassword(''); setCode('')
      if (!response.ok) {
        if (response.status === 429) throw new Error('Çok fazla deneme. Belirtilen bekleme süresinden sonra yeniden deneyin.')
        throw new Error(response.status === 401 ? 'Giriş bilgileri doğrulanamadı. Bilgilerinizi kontrol edin.' : 'İşlem tamamlanamadı. Bilgilerinizi kontrol edip yeniden deneyin.')
      }
      if (response.status === 202) { setMfa(true); return }
      if (path.endsWith('/setup')) {
        const value: unknown = await response.json()
        if (!value || typeof value !== 'object' || !('key' in value) || typeof value.key !== 'string') throw new Error('Kurulum anahtarı alınamadı.')
        setKey(value.key); return
      }
      if (path.endsWith('/enable')) {
        const value: unknown = await response.json()
        if (!value || typeof value !== 'object' || !('recoveryCodes' in value) || !Array.isArray(value.recoveryCodes) || value.recoveryCodes.length !== 8 || value.recoveryCodes.some(c => typeof c !== 'string')) throw new Error('Kurtarma kodları doğrulanamadı. Yeniden giriş yapın.')
        setCodes(value.recoveryCodes as string[]); setKey(''); setAccount(null); setMfa(false); return
      }
      await load(); setMfa(false)
    } catch (problem) { setError(requestErrorMessage(problem, problem instanceof Error && !(problem instanceof TypeError) ? problem.message : 'Giriş sonucu doğrulanamadı. Bağlantıyı kontrol edip yeniden deneyin.')) }
    finally { pending.current = false; setBusy(false) }
  }
  async function logout() {
    if (pending.current || blocked) return
    if ((unsaved || draftDirty) && !window.confirm('Kaydedilmemiş bilgiler silinip çıkış yapılsın mı?')) return
    pending.current = true; setBusy(true); setError('')
    try {
      const response = await postWithCsrf('/api/auth/logout', {})
      if (!response.ok) throw new Error('Çıkış yapılamadı. Yeniden deneyin.')
      setAccount(null); setPassword(''); setCode(''); setKey(''); setMfa(false); setRecovery(false); setCodes([])
      sessionEmail.current = ''; resetWorkspace()
    } catch { setError('Çıkış yapılamadı. Yeniden deneyin.') }
    finally { pending.current = false; setBusy(false) }
  }
  return <div className="management-theme">
    {(authorized || ledgerOpen || draftOpen) && <div hidden={!authorized}>
      <OperatorShell active={authorized} view={view} email={account?.email ?? ''} blocked={blocked} onView={go} onLogout={() => void logout()}>
        {authorized && error && <p role="alert" className={styles.error}>{error}</p>}
        {authorized && (view === 'firms' || view === 'servers') && <OperatorInventory key={view} view={view} onExpired={expired}
          onCreate={() => go('draft')} onBilling={() => go('billing')} notice={notice} retainedDraft={draftOpen} />}
        {authorized && view === 'security' && <main><PageContainer className={inventoryStyles.inventoryPage}>
          <PageHeader title="Hesap güvenliği" />
          <Card className={inventoryStyles.operatorAccountCard}><dl><div><dt>Operatör hesabı</dt><dd>{account.email}</dd></div>
            <div><dt>İki aşamalı giriş</dt><dd>Etkin</dd></div></dl></Card>
        </PageContainer></main>}
        {ledgerOpen && <div className={`${inventoryStyles.operatorLedger} ${styles.page}`} hidden={!authorized || view !== 'billing'}>
          <OperatorFirms active={authorized && view === 'billing'} onExpired={expired} onUnsaved={setUnsaved} onBusy={setLedgerLocked} />
        </div>}
        {draftOpen && <div hidden={!authorized || view !== 'draft'}>
          <InstallationDraft active={authorized && view === 'draft'} onExpired={expired} onBusy={setDraftBusy} onDirty={setDraftDirty}
            onCancel={() => finishDraft()} onList={() => go('firms')} onSaved={finishDraft} />
        </div>}
      </OperatorShell>
    </div>}
    {!authorized && <div className={styles.page}>
    <header className={inventoryStyles.operatorAuthBrand}><OperatorBrand /></header>
    {error && <p className={styles.error} role="alert">{error}</p>}
    {loading ? <main className={styles.main}><h1>Oturum kontrol ediliyor…</h1></main> : codes.length ? <main className={styles.auth}>
      <h1>Kurtarma kodlarını saklayın</h1><p>Bu kodlar bir kez gösterilir. Her biri yalnız bir kez kullanılabilir.</p><ul>{codes.map(c => <li key={c}><code>{c}</code></li>)}</ul>
      <button onClick={() => setCodes([])}>Kodları kaydettim</button>
    </main> : <main className={styles.auth}>
      <h1>{account ? 'İki aşamalı girişi kurun' : mfa ? 'İkinci adımı tamamlayın' : 'Operatör paneline giriş'}</h1>
      {error && !account && !mfa && <button disabled={busy} onClick={() => { setLoading(true); void load().catch(() => setError('Oturum bilgisi alınamadı.')).finally(() => setLoading(false)) }}>Oturumu yeniden kontrol et</button>}
      <p>{account ? 'Doğrulayıcı uygulamanıza operatör hesabınızı ekleyin. Kurulum tamamlanmadan firma kayıtları açılamaz.' : mfa ? (recovery ? 'Sakladığınız kurtarma kodlarından birini girin.' : 'Doğrulayıcı uygulamanızdaki altı haneli kodu girin.') : 'Bu alan yalnızca yetkili Firma Randevu operatörlerinin kullanımına açıktır.'}</p>
      {key && <p>Uygulamada “anahtar gir” seçeneğini kullanın: <code className={styles.secret}>{key}</code></p>}
      <form onSubmit={e => void submit(e)}>
        {!account && !mfa && <><label htmlFor="operator-email">E-posta</label><input id="operator-email" type="email" autoComplete="username" maxLength={254} required disabled={busy} value={email} onChange={e => setEmail(e.target.value)} /></>}
        {(!mfa || account) && <><label htmlFor="operator-password">Parola</label><input id="operator-password" type="password" autoComplete="current-password" required maxLength={1024} disabled={busy} value={password} onChange={e => setPassword(e.target.value)} /></>}
        {(mfa || key) && <><label htmlFor="operator-code">{recovery ? 'Kurtarma kodu' : 'Doğrulayıcı uygulama kodu'}</label><input id="operator-code" autoComplete="one-time-code" inputMode={recovery ? 'text' : 'numeric'} required maxLength={recovery ? 32 : 6} pattern={recovery ? undefined : '[0-9]{6}'} disabled={busy} value={code} onChange={e => setCode(e.target.value)} /></>}
        <button disabled={busy} type="submit">{busy ? 'Doğrulanıyor…' : account ? key ? 'İki aşamalı girişi aç' : 'Kuruluma başla' : mfa ? 'Doğrula' : 'Giriş yap'}</button>
      </form>
      {mfa && <button disabled={busy} onClick={() => { setRecovery(!recovery); setCode('') }}>{recovery ? 'Uygulama kodu kullan' : 'Kurtarma kodu kullan'}</button>}
      {account && <button disabled={busy || ledgerLocked} onClick={() => void logout()}>Çıkış yap</button>}
    </main>}
    </div>}
  </div>
}

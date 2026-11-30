import { getApi, requestErrorMessage } from '../../app/api'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import ErrorMessage from '../../components/ErrorMessage'
import { useEffect, useEffectEvent, useRef, useState, type FormEvent, type ReactNode } from 'react'
import ManualDeliveryCode from '../../components/ManualDeliveryCode'
import { formatBusinessDateTime } from '../../app/format'
import { isManualDeliveryCode } from '../../app/manualDeliveryCode'
import styles from './StaffAccounts.module.css'

import StaffPermissionFields from './StaffPermissionFields'
import { readPermissions, type StaffPermission } from './staffPermissions'

type Invitation = { id: string; email: string; expiresAt: string; permissions?: unknown }
type Issued = { id: string; token: string; expiresAt: string }
type Props = { post: (path: string, body: object) => Promise<Response>; disabled: boolean; onBusyChange: (busy: boolean) => void; onDirtyChange?: (dirty: boolean) => void; onListSettled?: (ready: boolean) => void; returnAction?: ReactNode }

function parseInvitations(value: unknown): Invitation[] {
  if (!Array.isArray(value) || value.length > 20 || !value.every(item =>
    typeof item === 'object' && item !== null && typeof item.id === 'string' && item.id.length > 0 &&
    typeof item.email === 'string' && item.email.length > 0 && typeof item.expiresAt === 'string' &&
    Number.isFinite(Date.parse(item.expiresAt)))) throw new Error('Davet listesi doğrulanamadı. Yeniden deneyin.')
  return value
}
async function fetchInvitations(signal: AbortSignal) {
  const response = await getApi('/api/staff-invitations/', { cache: 'no-store', signal })
  if (!response.ok) throw new Error('Davet listesi alınamadı. Oturumunuzu kontrol edip yeniden deneyin.')
  return parseInvitations(await response.json())
}

export default function StaffInvitations({ post, disabled, onBusyChange, onDirtyChange, onListSettled, returnAction }: Props) {
  const [email, setEmail] = useState('')
  const [permissions, setPermissions] = useState<StaffPermission[]>([])
  const [fieldError, setFieldError] = useState('')
  const [verified, setVerified] = useState(false)
  const dirty = !!email.trim() || verified || permissions.length > 0
  useEffect(() => { onDirtyChange?.(dirty) }, [dirty, onDirtyChange])
  const [issued, setIssued] = useState<Issued | null>(null)
  const [list, setList] = useState<Invitation[]>([])
  const [listLoaded, setListLoaded] = useState(false)
  const [busy, setBusy] = useState(false)
  const [loading, setLoading] = useState(true)
  useEffect(() => { if (!loading) onListSettled?.(true) }, [loading, onListSettled])
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const pending = useRef(false)
  const lastAutomaticRefresh = useRef(0)
  const refreshOnReturn = useEffectEvent(() => {
    if (document.visibilityState !== 'visible' || disabled || busy || loading || error ||
      Date.now() - lastAutomaticRefresh.current < 15000) return
    lastAutomaticRefresh.current = Date.now(); void reload()
  })
  useEffect(() => {
    const refresh = () => refreshOnReturn()
    window.addEventListener('focus', refresh); document.addEventListener('visibilitychange', refresh)
    return () => { window.removeEventListener('focus', refresh); document.removeEventListener('visibilitychange', refresh) }
  }, [])
  useEffect(() => { if (busy) { onBusyChange(true); return () => onBusyChange(false) } }, [busy, onBusyChange])

  async function load(signal = AbortSignal.timeout(15000)) {
    const items = await fetchInvitations(signal)
    if (!signal.aborted) { setList(items); setListLoaded(true) }
  }
  async function reload() {
    setLoading(true); setError('')
    try { await load() } catch (failure) { setError(failure instanceof Error ? failure.message : 'Davet listesi alınamadı.') }
    finally { setLoading(false) }
  }
  useEffect(() => {
    const controller = new AbortController()
    void fetchInvitations(AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]))
      .then(items => { if (!controller.signal.aborted) { setList(items); setListLoaded(true) } })
      .catch((failure: unknown) => { if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : 'Davet listesi alınamadı.') })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [])

  async function issue(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current || disabled || !verified) return
    pending.current = true
    setBusy(true)
    setError('')
    setNotice('')
    setIssued(null)
    try {
      const response = await post('/api/staff-invitations/', { email, verifiedRecipient: verified, ...(permissions.length ? { permissions } : {}) })
      if (response.ok) {
        const body: unknown = await response.json()
        if (!isManualDeliveryCode(body) || !('id' in body) || typeof body.id !== 'string' || !body.id) throw new Error('code')
        setIssued({ id: body.id, token: body.token, expiresAt: body.expiresAt })
        setEmail('')
        setVerified(false)
        setPermissions([])
        try { await load() } catch (problem: unknown) { setError(requestErrorMessage(problem, 'Kod oluşturuldu; davet listesi yenilenemedi.')) }
      } else if ([400, 409].includes(response.status)) {
        const problem = (await response.json()) as { title?: string }
        setError(problem.title ?? 'Davet bilgilerini kontrol edin.')
      } else if (response.status === 429) {
        setError('Çok fazla deneme. Daha sonra tekrar deneyin.')
      } else {
        setError('Davet sonucu doğrulanamadı. Listeyi yenileyin; gerekirse daveti iptal edip yeniden üretin. Otomatik tekrar yapılmadı.')
      }
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Davet sonucu doğrulanamadı. Listeyi yenileyin; gerekirse daveti iptal edip yeniden üretin. Otomatik tekrar yapılmadı.'))
    } finally { pending.current = false; setBusy(false) }
  }
  async function revoke(id: string) {
    if (pending.current || disabled) return
    pending.current = true
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const response = await post(`/api/staff-invitations/${id}/revoke`, {})
      if (!response.ok) throw new Error('Davet iptali doğrulanamadı. Listeyi yenileyip kontrol edin.')
      if (issued?.id === id) setIssued(null)
      setNotice('Davet iptal edildi. Bu işlem kullanılmış bir davetten açılan hesabı kapatmaz.')
      await load()
    } catch (failure) { setError(failure instanceof Error ? failure.message : 'Davet iptali doğrulanamadı.') }
    finally { pending.current = false; setBusy(false) }
  }

  return <section className={styles.inviteLayout} aria-label="Çalışan davet yönetimi"><div className={styles.paper}><header className={styles.sectionHeader}>
    <h2 id="staff-invitation-title" tabIndex={-1}>Çalışan daveti</h2>
    <p>Çalışan kendi parolasını belirler. Kod 24 saat geçerli; yalnız doğruladığınız çalışana özel kanaldan teslim edin.</p></header>
    <form className={styles.form} onSubmit={issue} aria-label="Çalışan daveti oluştur" aria-busy={busy}>
      <div className={styles.field}><label htmlFor="invite-email">Çalışanın e-postası</label>
      <Input id="invite-email" type="email" required maxLength={256} autoComplete="off" disabled={disabled || busy}
        value={email} aria-invalid={!!fieldError || undefined} aria-describedby={fieldError ? 'invite-email-error' : undefined} onInvalid={() => setFieldError('Geçerli bir e-posta adresi girin.')} onChange={event => { setEmail(event.target.value); setFieldError('') }} />
      {fieldError && <p id="invite-email-error" className={styles.fieldError}>{fieldError}</p>}</div>
      <label className={styles.recipientConfirmation}><input type="checkbox" checked={verified} disabled={disabled || busy}
        onChange={event => setVerified(event.target.checked)} /><span>E-postanın çalışana ait olduğunu doğruladım; kodu yalnız kendisine teslim edeceğim.</span></label>
      <details className={styles.permissionDisclosure}>
        <summary>İzinleri seç{permissions.length ? ` · ${permissions.length} izin` : ''}</summary>
        <StaffPermissionFields value={permissions} onChange={setPermissions} disabled={disabled || busy} />
      </details>
      <div className={styles.actions}><Button variant="primary" type="submit" disabled={disabled || busy || !verified}>{busy ? 'İşlem sürüyor…' : 'Davet oluştur'}</Button></div>
    </form>
    {issued && <div className={styles.deliveryArea}><ManualDeliveryCode key={issued.token} inputId="issued-invitation"
      label="Davet kodu — yalnız bu ekranda gösterilir" token={issued.token}
      expiresAt={issued.expiresAt} busy={disabled || busy} onClear={() => setIssued(null)} /></div>}
    <ErrorMessage message={error} />{notice && <p className={styles.notice} role="status">{notice}</p>}
    {returnAction}
    </div><section className={styles.paper} aria-labelledby="pending-invitations-title"><header className={styles.sectionHeader}><h2 id="pending-invitations-title" tabIndex={-1}>Bekleyen davetler</h2><p>Yalnız geçerli bekleyen davetler listelenir; en fazla 20 kayıt gösterilir.</p></header>
    {loading ? <p className={styles.state} role="status">Davetler yükleniyor…</p> : listLoaded && list.length === 0 ? <p className={styles.state}>Geçerli bekleyen davet yok.</p> : list.length > 0 && <ul className={styles.invitationList} aria-label="Bekleyen davetler">
      {list.map(item => <li key={item.id} className={styles.invitationRow}><div className={styles.account}><strong>{item.email}</strong><span className={styles.expiry}>Son kullanım: {formatBusinessDateTime(item.expiresAt)}</span></div><span className={styles.badge}>Bekliyor · {readPermissions(item.permissions).length} izin</span>
        <Button type="button" disabled={disabled || busy} onClick={() => revoke(item.id)} aria-label={`${item.email} davetini iptal et`}>Daveti iptal et</Button>
      </li>)}
    </ul>}
    {error && <Button type="button" disabled={disabled || busy || loading} onClick={() => { void reload() }}>Davetleri yenile</Button>}
    {returnAction}
    </section>
  </section>
}

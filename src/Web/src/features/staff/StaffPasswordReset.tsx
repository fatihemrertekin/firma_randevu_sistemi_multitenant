import { requestErrorMessage } from '../../app/api'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import ErrorMessage from '../../components/ErrorMessage'
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import ManualDeliveryCode from '../../components/ManualDeliveryCode'
import { isManualDeliveryCode } from '../../app/manualDeliveryCode'
import styles from './StaffAccounts.module.css'

type Issued = { token: string; expiresAt: string }
type Props = { post: (path: string, body: object) => Promise<Response>; disabled: boolean; onBusyChange: (busy: boolean) => void; returnAction?: ReactNode }

export default function StaffPasswordReset({ post, disabled, onBusyChange, returnAction }: Props) {
  const [email, setEmail] = useState('')
  const [fieldError, setFieldError] = useState('')
  const [verified, setVerified] = useState(false)
  const [issued, setIssued] = useState<Issued | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const pending = useRef(false)
  useEffect(() => { if (busy) { onBusyChange(true); return () => onBusyChange(false) } }, [busy, onBusyChange])

  async function issue(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current || disabled || !verified) return
    pending.current = true
    setBusy(true)
    setError('')
    setIssued(null)
    try {
      const response = await post('/api/staff-password-resets/', { email: email.trim(), verifiedRecipient: verified })
      if (response.status === 200) {
        const body: unknown = await response.json()
        if (!isManualDeliveryCode(body)) throw new Error('code')
        setIssued(body)
      } else if (response.status === 400) {
        const problem = await response.json() as { title?: string }
        setError(problem.title ?? 'Hesabı ve alıcı onayını kontrol edin.')
      } else if (response.status === 401) {
        setError('Oturumunuz sona erdi. Yeniden giriş yapın.')
      } else if (response.status === 403) {
        setError('Çalışan sıfırlama kodunu yalnız işletme sahibi üretebilir.')
      } else if (response.status === 429) {
        setError('Çok fazla deneme. Daha sonra tekrar deneyin.')
      } else {
        setError('Kod üretimi doğrulanamadı; otomatik tekrar yapılmadı. Çalışana kod teslim etmeyin.')
      }
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Kod üretimi doğrulanamadı; otomatik tekrar yapılmadı. Çalışana kod teslim etmeyin.'))
    } finally {
      setEmail('')
      setVerified(false)
      pending.current = false
      setBusy(false)
    }
  }

  return <section className={styles.paper} aria-labelledby="staff-reset-title"><header className={styles.sectionHeader}>
    <h2 id="staff-reset-title" tabIndex={-1}>Çalışan parola sıfırlama kodu</h2>
    <p>Parolasını unutan mevcut çalışan için 30 dakikalık kod üretin. Çalışan yeni parolasını kendisi belirler.
      Kodu yalnız kimliğini ve e-postasını doğruladığınız çalışana özel kanaldan teslim edin.</p></header>
    <form className={styles.form} onSubmit={issue} aria-label="Çalışan sıfırlama kodu üret" aria-busy={busy}>
      <div className={styles.field}><label htmlFor="staff-reset-email">Parolasını unutan çalışanın e-postası</label>
      <Input id="staff-reset-email" type="email" required maxLength={256} autoComplete="off" disabled={disabled || busy}
        value={email} aria-invalid={!!fieldError || undefined} aria-describedby={fieldError ? 'staff-reset-email-error' : undefined} onInvalid={() => setFieldError('Geçerli bir e-posta adresi girin.')} onChange={event => { setEmail(event.target.value); setFieldError('') }} />
      {fieldError && <p id="staff-reset-email-error" className={styles.fieldError}>{fieldError}</p>}</div>
      <label className={styles.recipientConfirmation}><input type="checkbox" checked={verified} disabled={disabled || busy} onChange={event => setVerified(event.target.checked)} />
        <span>Çalışanın kimliğini ve e-postasını doğruladım; sıfırlama kodunu yalnız kendisine teslim edeceğim.</span></label>
      <div className={styles.actions}><Button variant="primary" type="submit" disabled={disabled || busy || !verified}>{busy ? 'Kod üretiliyor…' : 'Sıfırlama kodu üret'}</Button></div>
    </form>
    {issued && <div className={styles.deliveryArea}><ManualDeliveryCode key={issued.token} inputId="issued-staff-reset"
      label="Çalışan sıfırlama kodu — yalnız bu ekranda gösterilir" token={issued.token}
      expiresAt={issued.expiresAt} busy={disabled || busy} onClear={() => setIssued(null)} /></div>}
    <ErrorMessage message={error} />
    {returnAction}
  </section>
}

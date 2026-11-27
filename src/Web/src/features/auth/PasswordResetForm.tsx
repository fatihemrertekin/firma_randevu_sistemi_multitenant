import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import { requestErrorMessage } from '../../app/api'
import ErrorMessage from '../../components/ErrorMessage'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import styles from './AuthenticationScreens.module.css'

type ResetBody = { token: string; newPassword: string; confirmPassword: string }
type Props = { onRequest: (body: ResetBody) => Promise<Response>; onDone: () => void; onCancel: () => void; staff?: boolean; linkToken?: string; onBusyChange?: (busy: boolean) => void }

export default function PasswordResetForm({ onRequest, onDone, onCancel, staff = false, linkToken, onBusyChange }: Props) {
  const [token, setToken] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const mismatch = error === 'Yeni parola ve tekrarı aynı olmalı.'
  const pending = useRef(false)
  useEffect(() => { onBusyChange?.(busy); return () => onBusyChange?.(false) }, [busy, onBusyChange])

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current) return
    setError('')
    if (newPassword !== confirmPassword) {
      setNewPassword('')
      setConfirmPassword('')
      setError('Yeni parola ve tekrarı aynı olmalı.')
      return
    }
    pending.current = true
    setBusy(true)
    try {
      const response = await onRequest({ token: linkToken ?? token.trim(), newPassword, confirmPassword })
      if (response.status === 204) {
        onDone()
      } else if (response.status === 400 || response.status === 409) {
        const problem = (await response.json()) as { title?: string }
        setError(problem.title ?? 'Sıfırlama kodunu ve parola alanlarını kontrol edin.')
      } else if (response.status === 403) {
        setError('Bu işlem için yetkiniz yok.')
      } else if (response.status === 429) {
        setError('Çok fazla deneme. Daha sonra tekrar deneyin.')
      } else {
        setError('Sonuç doğrulanamadı. Yeni parolanızla giriş yapmayı deneyin; otomatik tekrar yapılmadı.')
      }
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Sonuç doğrulanamadı. Yeni parolanızla giriş yapmayı deneyin; otomatik tekrar yapılmadı.'))
    } finally {
      setToken('')
      setNewPassword('')
      setConfirmPassword('')
      pending.current = false
      setBusy(false)
    }
  }

  return (
    <>
      <h1 id="page-title" tabIndex={-1}>{staff ? 'Çalışan parola sıfırlama' : 'İşletme sahibi parola sıfırlama'}</h1>
      <p>{staff
        ? 'İşletme sahibinden, kimliğiniz doğrulandıktan sonra aldığınız 30 dakika geçerli kodu kullanın.'
        : linkToken !== undefined ? 'E-posta bağlantınızla yeni parolanızı belirleyin. Sonraki girişte mevcut ikinci adımınızı kullanın.'
        : 'E-postaya erişemediğinizde, kimliğiniz ayrıca doğrulandıktan sonra size teslim edilen 30 dakika geçerli parola sıfırlama kodunu kullanın. MFA kurtarma kodları burada kullanılmaz; ikinci adımınız korunur.'}</p>
      <form onSubmit={handleSubmit} aria-label="Parola sıfırlama" aria-busy={busy}>
        {linkToken === undefined && <><label htmlFor="reset-token">Sıfırlama kodu</label>
        <Input id="reset-token" type="password" autoComplete="off" required maxLength={8192}
          disabled={busy} value={token} onChange={event => setToken(event.target.value)} /></>}
        <p id="reset-rules">Yeni parola en az 12 karakter; büyük/küçük harf, rakam ve özel karakter içermeli.</p>
        <label htmlFor="reset-password">Yeni parola</label>
        <Input id="reset-password" type="password" autoComplete="new-password" required minLength={12} maxLength={1024}
          aria-describedby="reset-rules" disabled={busy} value={newPassword}
          onChange={event => { setNewPassword(event.target.value); if (mismatch) setError('') }} />
        <label htmlFor="reset-confirm">Yeni parola tekrarı</label>
        <Input id="reset-confirm" type="password" autoComplete="new-password" required maxLength={1024}
          aria-invalid={mismatch || undefined} aria-describedby={mismatch ? 'reset-mismatch' : undefined}
          disabled={busy} value={confirmPassword} onChange={event => { setConfirmPassword(event.target.value); if (mismatch) setError('') }} />
        {mismatch && <ErrorMessage id="reset-mismatch" message={error} />}
        <div className={styles.confirmationActions}>
          <Button variant="primary" type="submit" disabled={busy}>{busy ? 'Parola sıfırlanıyor…' : 'Parolayı sıfırla'}</Button>
          <Button type="button" onClick={onCancel} disabled={busy}>Girişe dön</Button>
        </div>
      </form>
      <ErrorMessage message={mismatch ? '' : error} />
    </>
  )
}

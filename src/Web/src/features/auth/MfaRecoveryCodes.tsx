import { identityApiUrl, identitySignal } from './tenantIdentityScope'
import { requestErrorMessage } from '../../app/api'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import security from './AccountSecurity.module.css'
import styles from './MfaRecoveryCodes.module.css'

type Props = {
  post: (path: string, body: object, signal?: AbortSignal) => Promise<Response>
  disabled: boolean
  onReplaced: (codes: string[]) => void
  onBusyChange: (busy: boolean) => void
  onCountChange?: (remaining: number | null | undefined) => void
}

export default function MfaRecoveryCodes({ post, disabled, onReplaced, onBusyChange, onCountChange }: Props) {
  const [remaining, setRemaining] = useState<number | null>(null)
  const [loading, setLoading] = useState(true)
  const [revision, setRevision] = useState(0)
  const [countError, setCountError] = useState('')
  const [password, setPassword] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const pending = useRef(false)
  useEffect(() => { onBusyChange(busy); return () => onBusyChange(false) }, [busy, onBusyChange])
  useEffect(() => { onCountChange?.(loading ? undefined : countError ? null : remaining) }, [loading, remaining, countError, onCountChange])
  useEffect(() => {
    const controller = new AbortController()
    fetch(identityApiUrl('/api/auth/mfa/recovery-codes'), { cache: 'no-store', signal: identitySignal(AbortSignal.any([controller.signal, AbortSignal.timeout(15000)])) })
      .then(async response => {
        if (!response.ok) { if (!controller.signal.aborted) setCountError(response.status === 401 ? 'Oturumunuz sona erdi. Yeniden giriş yapın.' : response.status === 403 ? 'Bu işlem için yetkiniz yok.' : 'Kod sayısı alınamadı. Yeniden deneyin.'); return }
        const body: unknown = await response.json()
        if (typeof body !== 'object' || body === null || !('remaining' in body) ||
          typeof body.remaining !== 'number' || !Number.isInteger(body.remaining) || body.remaining < 0) throw new Error('count')
        if (!controller.signal.aborted) setRemaining(body.remaining)
      }).catch(() => { if (!controller.signal.aborted) setCountError('Kod sayısı alınamadı. Yeniden deneyin.') })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [revision])
  async function replace(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current || disabled || !confirmed) return
    pending.current = true; setBusy(true); setError('')
    try {
      const response = await post('/api/auth/mfa/recovery-codes', { currentPassword: password })
      if (!response.ok) {
        setError(response.status === 429 ? 'Çok fazla deneme. Daha sonra tekrar deneyin.'
          : response.status === 400 ? 'Mevcut parola doğrulanamadı veya hesap geçici olarak kilitli.'
          : response.status === 403 ? 'Bu işlem için yetkiniz yok.' : response.status === 401 || response.status === 409 ? 'Oturum geçersiz. Yeniden giriş yapın.'
          : 'Sonuç doğrulanamadı. Yeniden giriş yaptıktan sonra kod sayısını kontrol edin.')
        return
      }
      const body: unknown = await response.json()
      if (typeof body !== 'object' || body === null || !('recoveryCodes' in body) ||
        !Array.isArray(body.recoveryCodes) || body.recoveryCodes.length !== 8 ||
        !body.recoveryCodes.every((code: unknown): code is string => typeof code === 'string' && code.length > 0)) throw new Error('codes')
      onReplaced(body.recoveryCodes)
    } catch (problem: unknown) { setError(requestErrorMessage(problem, 'Sonuç doğrulanamadı. Yeniden giriş yapıp kodları tekrar oluşturun; eski kodlar yenilenmiş olabilir.')) }
    finally { setPassword(''); pending.current = false; setBusy(false) }
  }
  return <section aria-labelledby="recovery-title">
    <h2 id="recovery-title">MFA kurtarma kodları</h2>
    <p className={security.intro}>Telefonunuza erişemediğinizde girişin ikinci adımında kullanılır.</p>
    <p className={security.status} role="status">{loading ? 'Kod sayısı kontrol ediliyor…' : countError || remaining === null ? 'Kod sayısı şu anda bilinmiyor.' : `Kalan kullanılmamış kod: ${remaining}`}</p>
    <ErrorMessage message={countError} />
    {countError && <Button disabled={loading || busy || disabled} onClick={() => {
      setLoading(true); setCountError(''); setRevision(current => current + 1)
    }}>Kod sayısını yeniden yükle</Button>}
    <p id="recovery-warning" className={security.warning}><strong>Eski kodlar geçersiz olur.</strong>
      Bütün oturumlar kapanır. Yeni kodlar yalnız bir kez gösterilir.</p>
    <form onSubmit={replace} aria-label="MFA kurtarma kodlarını yenile" aria-busy={busy}>
      <FormField id="recovery-password" label="Mevcut parola">
        <Input type="password" autoComplete="current-password" required maxLength={1024}
          aria-invalid={error.startsWith('Mevcut parola') || undefined}
          aria-describedby={error.startsWith('Mevcut parola') ? 'recovery-error' : undefined}
          disabled={busy || disabled} value={password} onChange={event => setPassword(event.target.value)} />
      </FormField>
      <ErrorMessage id="recovery-error" message={error} />
      <label className={styles.confirmation} htmlFor="recovery-confirm">
      <input id="recovery-confirm" type="checkbox" required checked={confirmed} aria-describedby="recovery-warning"
        disabled={busy || disabled} onChange={event => setConfirmed(event.target.checked)} />
        Eski kodların geçersiz olacağını anladım</label>
      <Button variant="primary" type="submit" disabled={busy || disabled || !confirmed}>{busy ? 'Yenileniyor…' : 'Yeni MFA kurtarma kodları oluştur'}</Button>
    </form>
  </section>
}

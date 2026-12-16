import { useRef, useState, type FormEvent } from 'react'
import { requestErrorMessage, type postWithCsrf } from '../../app/api'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import styles from '../business/BusinessSettings.module.css'

export default function CustomerBookingBlock({ post }: { post: typeof postWithCsrf }) {
  const [phone, setPhone] = useState('')
  const [blocked, setBlocked] = useState<boolean | null>(null)
  const [busy, setBusy] = useState(false)
  const [fieldError, setFieldError] = useState('')
  const [error, setError] = useState('')
  const sending = useRef(false)

  async function request(next?: boolean) {
    if (sending.current) return
    sending.current = true
    setBusy(true)
    setError('')
    setFieldError('')
    try {
      const response = await post('/api/booking-policy/customer-block', { phone, blocked: next }, AbortSignal.timeout(15000))
      if (response.status === 400) {
        setBlocked(null)
        setFieldError('Geçerli bir Türkiye cep telefonu numarası girin.')
        return
      }
      if (response.status === 401 || response.status === 403) {
        setBlocked(null)
        setError('Bu işlem için işletme sahibi yetkisi ve yazma erişimi gerekli.')
        return
      }
      if (!response.ok) throw new Error('customer-block-request')
      const result: unknown = await response.json()
      if (!result || typeof result !== 'object' || !('blocked' in result) || typeof result.blocked !== 'boolean')
        throw new Error('customer-block-response')
      setBlocked(result.blocked)
    } catch (problem: unknown) {
      setBlocked(null)
      setError(requestErrorMessage(problem, 'Sonuç doğrulanamadı. Telefonun durumunu yeniden kontrol edin.'))
    } finally {
      sending.current = false
      setBusy(false)
    }
  }

  function check(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void request()
  }

  return <section className={styles.paper} aria-labelledby="customer-booking-block-title">
    <form className={styles.section} aria-busy={busy} onSubmit={check}>
      <header className={styles.sectionHeader}>
        <h2 id="customer-booking-block-title">Çevrim içi rezervasyon engeli</h2>
        <p>Bir telefon numarasının yeni çevrim içi rezervasyonlarını yönetin. Mevcut randevular korunur.</p>
      </header>
      <div className={styles.setting}>
        <label htmlFor="customer-block-phone">Cep telefonu numarası</label>
        <div>
          <Input id="customer-block-phone" type="tel" inputMode="tel" required maxLength={32}
            value={phone} readOnly={busy} aria-invalid={!!fieldError || undefined}
            aria-describedby={fieldError ? 'customer-block-phone-error' : undefined}
            onChange={event => { setPhone(event.target.value); setBlocked(null); setError(''); setFieldError('') }} />
          {fieldError && <p className={styles.fieldError} id="customer-block-phone-error" role="alert">{fieldError}</p>}
        </div>
      </div>
      <ErrorMessage message={error} />
      {blocked !== null && <p role="status">{blocked ? 'Bu numara çevrim içi rezervasyona kapalı.' : 'Bu numarada rezervasyon engeli yok.'}</p>}
      <div className={styles.actions}>
        <Button type="submit" disabled={busy}>{busy ? 'İşleniyor…' : 'Durumu kontrol et'}</Button>
        {blocked !== null && <Button type="button" disabled={busy} onClick={() => {
          if (window.confirm(blocked ? 'Bu numaranın rezervasyon engeli kaldırılsın mı?' : 'Bu numaranın yeni çevrim içi rezervasyonları engellensin mi?'))
            void request(!blocked)
        }}>{blocked ? 'Engeli kaldır' : 'Rezervasyonu engelle'}</Button>}
      </div>
    </form>
  </section>
}

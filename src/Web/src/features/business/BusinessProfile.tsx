import { getApi, RequestVerificationError, requestErrorMessage } from '../../app/api'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Input, Textarea } from '../../components/ui/Controls'
import styles from './BusinessSettings.module.css'

type Profile = { name: string; phone: string | null; email: string | null; address: string | null; version: string }
type Props = {
  post: (path: string, body: object, signal?: AbortSignal) => Promise<Response>
  disabled?: boolean
  onDirtyChange?: (dirty: boolean) => void
  onBusyChange?: (busy: boolean) => void
  onConfirmedNameChange?: (name: string) => void
}

async function readProfile(response: Response): Promise<Profile> {
  const value: unknown = await response.json()
  if (typeof value !== 'object' || value === null || !('name' in value) || typeof value.name !== 'string' ||
    !('version' in value) || typeof value.version !== 'string' ||
    !('phone' in value) || (value.phone !== null && typeof value.phone !== 'string') ||
    !('email' in value) || (value.email !== null && typeof value.email !== 'string') ||
    !('address' in value) || (value.address !== null && typeof value.address !== 'string')) {
    throw new Error('Profil yanıtı doğrulanamadı.')
  }
  return { name: value.name, phone: value.phone, email: value.email, address: value.address, version: value.version }
}

export default function BusinessProfile({ post, disabled = false, onDirtyChange, onBusyChange, onConfirmedNameChange }: Props) {
  const [profile, setProfile] = useState<Profile | null>(null)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [reloadRequired, setReloadRequired] = useState(false)
  const [reload, setReload] = useState(0)
  const [dirty, setDirty] = useState(false)
  const [confirmReload, setConfirmReload] = useState(false)
  const [invalidField, setInvalidField] = useState('')
  const [fieldError, setFieldError] = useState('')
  const pending = useRef(false), form = useRef<HTMLFormElement>(null), reloadTrigger = useRef<HTMLButtonElement>(null)
  useEffect(() => { if (invalidField) form.current?.querySelector<HTMLInputElement | HTMLTextAreaElement>('#' + invalidField)?.focus() }, [invalidField])

  useEffect(() => { onDirtyChange?.(dirty) }, [dirty, onDirtyChange])
  useEffect(() => { onBusyChange?.(loading || busy) }, [loading, busy, onBusyChange])
  useEffect(() => {
    if (!dirty) return
    function protectDraft(event: BeforeUnloadEvent) { event.preventDefault(); event.returnValue = '' }
    window.addEventListener('beforeunload', protectDraft)
    return () => window.removeEventListener('beforeunload', protectDraft)
  }, [dirty])

  useEffect(() => {
    const controller = new AbortController()
    let active = true
    const timer = setTimeout(() => controller.abort(), 15000)
    getApi('/api/business-profile/', { cache: 'no-store', signal: controller.signal })
      .then(async response => {
        if (!response.ok) throw new Error(response.status === 401 ? 'Oturumunuz sona erdi. Yeniden giriş yapın.' : response.status === 403
          ? 'İşletme profilini görüntülemek için işletme sahibi yetkisi gerekir.' : 'Profil yüklenemedi. Yeniden yüklemeyi deneyin.')
        const loaded = await readProfile(response)
        if (active) { setProfile(loaded); setReloadRequired(false); setDirty(false); onConfirmedNameChange?.(loaded.name) }
      })
      .catch((failure: unknown) => {
        if (active) {
          setReloadRequired(true)
          setError(failure instanceof Error && failure.name !== 'AbortError'
            ? failure.message : 'Profil yüklenemedi. Yeniden yüklemeyi deneyin.')
        }
      })
      .finally(() => { clearTimeout(timer); if (active) setLoading(false) })
    return () => { active = false; clearTimeout(timer); controller.abort() }
  }, [reload, onConfirmedNameChange])

  function change(field: 'name' | 'phone' | 'email' | 'address', value: string) {
    setNotice('')
    setDirty(true)
    if (invalidField === `business-${field}`) { setInvalidField(''); setFieldError('') }
    setProfile(current => current && ({ ...current, [field]: value }))
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!profile || disabled || loading || reloadRequired || pending.current) return
    pending.current = true
    setBusy(true)
    setConfirmReload(false)
    setError('')
    setNotice('')
    try {
      const response = await post('/api/business-profile/', profile, AbortSignal.timeout(20000))
      if (response.status === 200) {
        const saved = await readProfile(response)
        setProfile(saved)
        onConfirmedNameChange?.(saved.name)
        setDirty(false)
        setNotice('İşletme profili kaydedildi.')
      } else if (response.status === 400) {
        const problem: unknown = await response.json().catch(() => null)
        const errors = typeof problem === 'object' && problem !== null && 'errors' in problem && typeof problem.errors === 'object' && problem.errors !== null ? problem.errors : {}
        const field = Object.entries(errors).find(([key, messages]) => ['name', 'phone', 'email', 'address'].includes(key) && Array.isArray(messages) && typeof messages[0] === 'string')
        if (field && Array.isArray(field[1]) && typeof field[1][0] === 'string') { setInvalidField('business-' + field[0]); setFieldError(field[1][0]) }
        else setError('İstek doğrulanamadı. Profil bilgileriniz korundu; yeniden deneyin.')
      } else if (response.status === 429) {
        setError('Çok fazla istek. Daha sonra tekrar deneyin.')
      } else {
        setReloadRequired(true)
        setError(response.status === 409
          ? 'Profil başka bir işlemde değişti. Güncel bilgileri yükleyip yeniden düzenleyin.'
          : response.status === 401 ? 'Oturumunuz sona erdi. Yeniden giriş yapın.' : response.status === 403
            ? 'İşletme profilini değiştirmek için işletme sahibi yetkisi gerekir.'
            : 'Kayıt sonucu doğrulanamadı; otomatik tekrar yapılmadı. Güncel bilgileri yükleyin.')
      }
    } catch (problem: unknown) {
      setReloadRequired(!(problem instanceof RequestVerificationError))
      setError(requestErrorMessage(problem, 'Kayıt sonucu doğrulanamadı; otomatik tekrar yapılmadı. Güncel bilgileri yükleyin.'))
    } finally { pending.current = false; setBusy(false) }
  }

  function reloadProfile() {
    setConfirmReload(false)
    setInvalidField(''); setFieldError('')
    setLoading(true); setError(''); setNotice(''); setReload(current => current + 1)
  }

  const fieldErrorFor = (id: string) => invalidField === id && fieldError && <p id="business-field-error" role="alert">{fieldError}</p>
  return <section className={styles.layout} aria-labelledby="business-profile-title">
    <h2 className={styles.screenReaderOnly} id="business-profile-title">İşletme profili</h2>
    <div className={`${styles.editor} ${styles.paper}`}>
    {loading ? <><p role="status">Profil yükleniyor…</p><div className={styles.skeleton} aria-hidden="true"><span /><span /><span /><span /></div></> : profile && <>
      {!profile.name && <p>İşletme profili henüz doldurulmadı.</p>}
      <form ref={form} id="business-profile-form" aria-label="İşletme profilini düzenle" aria-busy={busy} onSubmit={save}
        onInvalid={event => {
          const input = event.target
          if (input instanceof HTMLInputElement || input instanceof HTMLTextAreaElement) {
            setInvalidField(input.id); setFieldError(input.validationMessage)
          }
        }}>
        <section className={styles.section} aria-labelledby="business-identity-title">
        <header className={styles.sectionHeader}><h2 id="business-identity-title">İşletme kimliği</h2><p>İşletmenizin adını ve iletişim bilgilerini güncel tutun. Yıldızlı alan zorunludur.</p></header>
        <div className={styles.field}>
        <label htmlFor="business-name">İşletme adı <span className={styles.required} aria-hidden="true">*</span></label>
        <Input id="business-name" required minLength={2} maxLength={150} autoComplete="organization"
          aria-invalid={invalidField === 'business-name' || undefined} aria-describedby={invalidField === 'business-name' ? 'business-field-error' : undefined}
          disabled={disabled || busy || reloadRequired} value={profile.name} onChange={event => change('name', event.target.value)} />
        {fieldErrorFor('business-name')}
        </div>
        </section>
        <section className={styles.section} aria-labelledby="business-contact-title">
        <header className={styles.sectionHeader}><h2 id="business-contact-title">İletişim</h2><p>Telefon ve e-posta alanları isteğe bağlıdır.</p></header>
        <div className={styles.twoColumns}>
        <div className={styles.field}>
        <label htmlFor="business-phone">İletişim telefonu (isteğe bağlı)</label>
        <Input id="business-phone" type="tel" maxLength={32} autoComplete="tel" placeholder="Telefon numarası"
          aria-invalid={invalidField === 'business-phone' || undefined} aria-describedby={invalidField === 'business-phone' ? 'business-field-error' : undefined}
          disabled={disabled || busy || reloadRequired} value={profile.phone ?? ''} onChange={event => change('phone', event.target.value)} />
        {fieldErrorFor('business-phone')}
        </div>
        <div className={styles.field}>
        <label htmlFor="business-email">İletişim e-postası (isteğe bağlı)</label>
        <Input id="business-email" type="email" maxLength={254} autoComplete="email"
          aria-invalid={invalidField === 'business-email' || undefined} aria-describedby={invalidField === 'business-email' ? 'business-field-error' : undefined}
          disabled={disabled || busy || reloadRequired} value={profile.email ?? ''} onChange={event => change('email', event.target.value)} />
        {fieldErrorFor('business-email')}
        </div>
        </div>
        </section>
        <section className={styles.section} aria-labelledby="business-location-title">
        <header className={styles.sectionHeader}><h2 id="business-location-title">Konum</h2><p>İşletmenizin açık adresi. Bu alan isteğe bağlıdır.</p></header>
        <div className={styles.field}>
        <label htmlFor="business-address">Açık adres (isteğe bağlı)</label>
        <Textarea id="business-address" maxLength={500} rows={3} autoComplete="street-address"
          aria-invalid={invalidField === 'business-address' || undefined} aria-describedby={invalidField === 'business-address' ? 'business-field-error' : undefined}
          disabled={disabled || busy || reloadRequired} value={profile.address ?? ''} onChange={event => change('address', event.target.value)} />
        {fieldErrorFor('business-address')}
        </div>
        </section>
      </form>
    </>}
    {dirty && !error && <p className={styles.draft} role="status">Değişiklikler henüz kaydedilmedi.</p>}
    <ErrorMessage message={error} />
    {notice && <p className={styles.notice} role="status">{notice}</p>}
    <div className={styles.footer}>
      <p>Değişiklikler kaydettikten sonra geçerli olur.</p>
      <div className={styles.actions}>
      {profile && !loading && <Button variant="primary" type="submit" form="business-profile-form" disabled={disabled || busy || reloadRequired}>{busy ? 'Profil kaydediliyor…' : 'Profili kaydet'}</Button>}
      {(error || reloadRequired) && <Button ref={reloadTrigger} disabled={disabled || busy || loading} onClick={() => dirty ? setConfirmReload(true) : reloadProfile()}>Güncel bilgileri yükle</Button>}
      </div>
    </div>
    {confirmReload && <div className={styles.confirm} role="group" aria-label="Kaydedilmemiş değişiklikler">
      <p>Kaydedilmemiş değişiklikleriniz var. Güncel bilgileri yüklemek bu değişiklikleri siler.</p>
      <div className={styles.actions}>
      <Button variant="destructive" disabled={disabled || busy || loading} onClick={reloadProfile}>Değişiklikleri sil ve yükle</Button>
      <Button disabled={disabled || busy || loading} onClick={() => { setConfirmReload(false); reloadTrigger.current?.focus() }}>Değişiklikleri koru</Button>
      </div>
    </div>}
    </div>
    {profile && !loading && <aside className={styles.summary} aria-label="İşletme bilgilerinin özeti">
      <h2>{reloadRequired ? 'Doğrulanmamış bilgiler' : dirty ? 'Taslak özeti' : 'Profil özeti'}</h2>
      <p className={styles.name}>{profile.name.trim() || 'İşletme adı eklenmedi'}</p>
      <dl>
        <div><dt>Telefon</dt><dd>{profile.phone?.trim() || 'Eklenmedi'}</dd></div>
        <div><dt>E-posta</dt><dd>{profile.email?.trim() || 'Eklenmedi'}</dd></div>
        <div><dt>Adres</dt><dd>{profile.address?.trim() || 'Eklenmedi'}</dd></div>
      </dl>
      <p>{reloadRequired ? 'Güncel bilgileri yükleyerek kayıt durumunu doğrulayın.' : dirty ? 'Kaydetmeden önce kontrol edin.' : 'Sunucudan yüklenen işletme bilgileri.'}</p>
    </aside>}
  </section>
}

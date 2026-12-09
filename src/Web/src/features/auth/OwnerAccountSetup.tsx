import { useEffect, useRef, useState, type FormEvent } from 'react'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import ErrorMessage from '../../components/ErrorMessage'
import AuthenticationLayout from './AuthenticationLayout'
import { tenantPrefix } from './tenantIdentityScope'
import styles from './AuthenticationScreens.module.css'

type Setup = { authenticator: string; challenge: string; recovery: boolean }
type Receipt = { recoveryCodes: string[]; recovery: boolean }
type Proof = { verifier: string; digest: string }

const unavailable = 'Hesap kurulumu şu anda kullanılamıyor. Destekle iletişime geçin.'
const invalid = 'Onay henüz verilmemiş olabilir. Süresi dolan, kullanılan veya iptal edilen kod için destekten yeni onay isteyin.'
const limited = 'Çok fazla deneme yapıldı. Birkaç dakika sonra yeniden deneyin.'
const toHex = (bytes: Uint8Array) => Array.from(bytes, value => value.toString(16).padStart(2, '0')).join('').toUpperCase()

async function submit(base: string, operation: 'check' | 'complete', body: object, signal: AbortSignal) {
  const options = { cache: 'no-store', credentials: 'same-origin', mode: 'same-origin', redirect: 'error',
    referrerPolicy: 'no-referrer', signal: AbortSignal.any([signal, AbortSignal.timeout(15000)]) } as const
  const csrf = await fetch(base + '/csrf', options)
  if (!csrf.ok) return csrf
  const result: unknown = await csrf.json()
  if (!result || typeof result !== 'object' || !('token' in result) || typeof result.token !== 'string' || !result.token)
    throw new Error('CSRF')
  return fetch(base + '/' + operation, { ...options, method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': result.token }, body: JSON.stringify(body) })
}

export default function OwnerAccountSetup({ slug }: { slug: string }) {
  const prefix = tenantPrefix(slug)
  const base = prefix + '/api/owner-access'
  const proof = useRef<Proof>(null)
  const request = useRef(new AbortController())
  const pending = useRef(false)
  const heading = useRef<HTMLHeadingElement>(null)
  const [digest, setDigest] = useState('')
  const [setup, setSetup] = useState<Setup | null>(null)
  const [receipt, setReceipt] = useState<Receipt | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    const controller = request.current
    const root = document.getElementById('root')
    const hide = () => { proof.current = null; controller.abort(); if (root) root.hidden = true }
    const restore = (event: PageTransitionEvent) => { if (event.persisted) window.location.reload() }
    window.addEventListener('pagehide', hide)
    window.addEventListener('pageshow', restore)
    return () => {
      controller.abort()
      window.removeEventListener('pagehide', hide)
      window.removeEventListener('pageshow', restore)
    }
  }, [])

  useEffect(() => {
    if (setup || receipt || error) heading.current?.focus()
  }, [setup, receipt, error])

  async function run(work: (signal: AbortSignal) => Promise<void>) {
    if (pending.current) return
    pending.current = true
    setBusy(true)
    setError('')
    try { await work(request.current.signal) }
    catch {
      if (!request.current.signal.aborted) setError(unavailable)
    }
    finally {
      pending.current = false
      if (!request.current.signal.aborted) setBusy(false)
    }
  }

  async function generate() {
    await run(async signal => {
      const verifier = toHex(crypto.getRandomValues(new Uint8Array(32)))
      const computed = toHex(new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(`${slug}:${verifier}`))))
      if (signal.aborted) return
      proof.current = { verifier, digest: computed }
      setDigest(computed)
    })
  }

  async function check() {
    const permit = proof.current
    if (!permit) return
    await run(async signal => {
      const response = await submit(base, 'check', { verifier: permit.verifier }, signal)
      if (!response.ok) {
        setError(response.status === 429 ? limited : response.status === 400 ? invalid : unavailable)
        return
      }
      const next: Setup = await response.json()
      if (!/^[A-Z2-7]{32}$/.test(next.authenticator) || typeof next.challenge !== 'string' ||
        next.challenge.length === 0 || next.challenge.length > 512 || typeof next.recovery !== 'boolean') throw new Error('Setup')
      setSetup(next)
      setDigest('')
    })
  }

  async function complete(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const permit = proof.current
    if (!permit || !setup || pending.current) return
    const form = event.currentTarget
    const data = new FormData(form)
    const password = data.get('password')
    const code = data.get('code')
    if (typeof password !== 'string' || typeof code !== 'string') return
    form.reset()
    await run(async signal => {
      const response = await submit(base, 'complete', { verifier: permit.verifier, challenge: setup.challenge, password, code }, signal)
      if (response.ok) {
        const result: Receipt = await response.json()
        if (result.recovery !== setup.recovery || !Array.isArray(result.recoveryCodes) ||
          result.recoveryCodes.length !== 8 || !result.recoveryCodes.every(value => typeof value === 'string' && value.length > 0 && value.length <= 32))
          throw new Error('Receipt')
        proof.current = null
        setSetup(null)
        setReceipt(result)
        return
      }
      const info: { code?: string; title?: string } | null = response.status === 400 ? await response.json().catch(() => null) : null
      if (info?.code === 'owner_mfa_code_invalid') setError('Doğrulama kodu hatalı. Uygulamadaki güncel kodu girin.')
      else if (info?.title === 'Yeni parola parola kurallarını karşılamıyor.' || info?.title === 'Önceki paroladan farklı bir parola belirleyin.')
        setError(info.title)
      else if (info?.code === 'csrf_invalid') setError('Güvenlik doğrulaması yenilenemedi. İşlemi yeniden deneyin.')
      else if (response.status === 400 || response.status === 404 || response.status === 403) {
        setSetup(null)
        setDigest(permit.digest)
        setError(response.status === 400 ? invalid : unavailable)
      } else setError(response.status === 429 ? limited : 'İşlem sonucu doğrulanamadı. Yeniden denemeden önce destekle iletişime geçin.')
    })
  }

  return <AuthenticationLayout>
    <h1 id="page-title" ref={heading} tabIndex={-1}>
      {receipt ? (receipt.recovery ? 'Hesabınız kurtarıldı' : 'Hesap kurulumu tamamlandı')
        : setup ? 'Parola ve iki aşamalı giriş' : 'Hesabınızı kurun'}
    </h1>
    {receipt ? <>
      <p id="owner-codes-description">Kurtarma kodlarınızı güvenli bir yerde saklayın. Bu kodlar bir kez gösterilir.</p>
      <ul className={styles.codes} aria-label="Kurtarma kodları" aria-describedby="owner-codes-description" translate="no">
        {receipt.recoveryCodes.map(code => <li key={code}><code>{code}</code></li>)}
      </ul>
      {receipt.recovery ? <p><a className={styles.textAction} href={prefix + '/giris'}>Yeni bilgilerle giriş yap</a></p>
        : <p>İşletmenizin erişime açılması için destek ekibinin aktivasyonunu bekleyin.</p>}
    </> : setup ? <>
      {setup.recovery && <p>Kurtarma tamamlandığında önceki parola, doğrulama bilgileri ve oturumlar geçersiz olur.</p>}
      <form onSubmit={complete} autoComplete="off" className={styles.loginForm} aria-busy={busy}>
        <FormField id="owner-password" label="Yeni parola" hint="En az 12 karakter. Büyük ve küçük harf, rakam ve özel karakter kullanın.">
          <Input name="password" type="password" required minLength={12} maxLength={1024} autoComplete="off" disabled={busy} />
        </FormField>
        <FormField id="owner-authenticator" label="Doğrulama uygulaması anahtarı"
          hint="Bu anahtarı doğrulama uygulamanızda zamana dayalı hesap olarak ekleyin.">
          <Input type="text" value={setup.authenticator} readOnly autoComplete="off" spellCheck={false} translate="no" />
        </FormField>
        <FormField id="owner-code" label="6 haneli kod">
          <Input name="code" type="text" inputMode="numeric" required maxLength={6} pattern="[0-9]{6}" autoComplete="off" disabled={busy} />
        </FormField>
        <Button type="submit" variant="primary" loading={busy}>{setup.recovery ? 'Hesabı kurtar' : 'Hesap kurulumunu tamamla'}</Button>
      </form>
    </> : <>
      <p>Kurulum veya kurtarma için doğrulama kodunu destek görevlisine iletin. Onay verildiğinde bu sekmede devam edin.</p>
      {digest ? <div className={styles.ownerVerification}>
        <FormField id="owner-verification" label="Doğrulama kodu" hint="Süresi dolarsa yeniden kod oluşturup destekle paylaşın.">
          <Input type="text" value={digest} readOnly onFocus={event => event.currentTarget.select()} spellCheck={false} autoComplete="off" translate="no" />
        </FormField>
        <Button variant="primary" loading={busy} onClick={() => void check()}>Onayı kontrol et</Button>
        <Button disabled={busy} onClick={() => void generate()}>Yeni doğrulama kodu oluştur</Button>
      </div> : <Button variant="primary" loading={busy} onClick={() => void generate()}>Doğrulama kodu oluştur</Button>}
    </>}
    <ErrorMessage message={error} />
  </AuthenticationLayout>
}

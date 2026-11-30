import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { createBrowserRouter, useNavigate } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { postWithCsrf, requestErrorMessage } from '../../app/api'
import Application from '../../app/Application'
import { authPaths } from '../../app/routes'
import { NavigationEvents, type SubscribeNavigation } from '../../app/NavigationEvents'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import ErrorMessage from '../../components/ErrorMessage'
import AuthenticationLayout from './AuthenticationLayout'
import AuthenticationScreens from './AuthenticationScreens'
import LinkPasswordReset from './LinkPasswordReset'
import OwnerEmailConfirmation from './OwnerEmailConfirmation'
import useAuthentication from './useAuthentication'
import useLinkProof, { readLinkProof, type LinkProof } from './useLinkProof'
import { isTenantManagement, isTenantSlug, observeTenantSession, tenantPrefix, tenantSlugFromPath } from './tenantIdentityScope'
import styles from './AuthenticationScreens.module.css'

function CommonLogin() {
  const [slug, setSlug] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const pending = useRef(false)
  async function login(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending.current) return
    const form = event.currentTarget
    const data = new FormData(form)
    const code = slug.trim().toLowerCase()
    if (!isTenantSlug(code)) { setError('Geçerli bir işletme kodu girin.'); return }
    pending.current = true
    setBusy(true)
    setError('')
    try {
      const result = await postWithCsrf('/api/auth/login', {
        email: data.get('email'), password: data.get('password'), rememberMe: data.get('remember') === 'on',
      }, undefined, undefined, code)
      if (result.ok) window.location.assign(tenantPrefix(code) + authPaths.login)
      else setError(result.status === 401 ? 'E-posta veya parola hatalı.' : 'İşletme kodunu ve giriş bilgilerinizi kontrol edin.')
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Giriş yapılamadı.'))
    } finally {
      const password = form.elements.namedItem('password')
      if (password instanceof HTMLInputElement) password.value = ''
      pending.current = false
      setBusy(false)
    }
  }
  const valid = isTenantSlug(slug.trim().toLowerCase())
  const reset = valid ? tenantPrefix(slug.trim().toLowerCase()) + authPaths.reset : undefined
  return <AuthenticationLayout>
    <div className={styles.login}>
      <h1 id="page-title">İşletme girişi</h1>
      <form className={styles.loginForm} onSubmit={login}>
        <label htmlFor="tenant-code">İşletme kodu</label>
        <Input id="tenant-code" required maxLength={63} autoCapitalize="none" disabled={busy}
          value={slug} onChange={event => setSlug(event.target.value)} />
        <label htmlFor="tenant-email">E-posta</label>
        <Input id="tenant-email" name="email" type="email" required maxLength={254} autoComplete="username" disabled={busy} />
        <label htmlFor="tenant-password">Parola</label>
        <Input id="tenant-password" name="password" type="password" required maxLength={1024} autoComplete="current-password" disabled={busy} />
        <label className={styles.rememberMe}><input type="checkbox" name="remember" disabled={busy} />Beni hatırla</label>
        <Button variant="primary" type="submit" disabled={busy}>{busy ? 'Giriş yapılıyor…' : 'Giriş yap'}</Button>
      </form>
      {reset && <a className={styles.textAction} href={reset}>Parolamı unuttum</a>}
      <ErrorMessage message={error} />
    </div>
  </AuthenticationLayout>
}

function TenantScreen({ slug, initialProof }: { slug: string; initialProof: LinkProof }) {
  const auth = useAuthentication()
  const { proof, clearProof } = useLinkProof(() => initialProof, tenantPrefix(slug))
  const navigate = useNavigate()
  function closeProof() { clearProof(); void navigate(authPaths.login, { replace: true }) }
  if (proof?.kind === 'verify') return <OwnerEmailConfirmation token={proof.token} onClose={closeProof} />
  if (proof?.kind === 'reset') return <LinkPasswordReset linkToken={proof.token}
    onRequest={body => postWithCsrf('/api/auth/reset-password', body)} onDone={closeProof} onCancel={closeProof} />
  return <AuthenticationScreens auth={auth} tenantSlug={slug} />
}

export default function TenantIdentityApp() {
  const slug = tenantSlugFromPath(window.location.pathname)
  const [router] = useState(() => {
    if (!slug) return null
    const prefix = tenantPrefix(slug)
    const proof = readLinkProof(prefix)
    return createBrowserRouter([{ path: '*', element: isTenantManagement()
      ? <Application initialProof={() => proof} tenantSlug={slug} />
      : <TenantScreen slug={slug} initialProof={proof} /> }], { basename: prefix })
  })
  const subscribe = useCallback<SubscribeNavigation>(listener => {
    if (!router || !slug) return () => {}
    let key = router.state.location.key
    return router.subscribe(({ location }) => {
      if (location.key === key) return
      key = location.key
      listener({ ...location, pathname: location.pathname.slice(tenantPrefix(slug).length) || '/' })
    })
  }, [router, slug])
  useEffect(() => observeTenantSession(), [])
  useEffect(() => () => router?.dispose(), [router])
  return router ? <NavigationEvents value={subscribe}><RouterProvider router={router} /></NavigationEvents> : <CommonLogin />
}

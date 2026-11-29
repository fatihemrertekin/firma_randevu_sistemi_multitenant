import { Navigate, useLocation, useNavigate } from 'react-router'
import useAuthentication from '../features/auth/useAuthentication'
import AuthenticationScreens from '../features/auth/AuthenticationScreens'
import ManagementLayout from './ManagementLayout'
import { authPaths, canOpenManagementRoute, managementHome, resolveRoute, safeReturnPath, sectionPaths } from './routes'
import useLinkProof, { type LinkProof } from '../features/auth/useLinkProof'
import { tenantPrefix } from '../features/auth/tenantIdentityScope'
import OwnerEmailConfirmation from '../features/auth/OwnerEmailConfirmation'
import LinkPasswordReset from '../features/auth/LinkPasswordReset'
import AuthenticationLayout from '../features/auth/AuthenticationLayout'
import { postWithCsrf } from './api'
import NavigationLink from './NavigationLink'
import { useCallback, useState } from 'react'

export default function Application({ initialProof, tenantSlug }: { initialProof: () => LinkProof; tenantSlug?: string }) {
  const auth = useAuthentication(), location = useLocation(), navigate = useNavigate()
  const { proof, clearProof } = useLinkProof(initialProof, tenantSlug ? tenantPrefix(tenantSlug) : undefined)
  const route = resolveRoute(location.pathname)
  const focusUnavailablePage = useCallback((heading: HTMLHeadingElement | null) => {
    if (!heading) return
    document.title = `${heading.textContent} · Randevu`
    if (document.activeElement?.getAttribute('role') !== 'alert') heading.focus()
  }, [])
  const [staffSetupEmail, setStaffSetupEmail] = useState<string | null>(null)
  const account = auth.account
  function closeStaffSetup() {
    setStaffSetupEmail(null)
    auth.setSetupInfo(null); auth.setSetupPassword(''); auth.setCode(''); auth.setError('')
  }
  const ready = !auth.loading && !auth.recoveryCodes && account &&
    (account.staffAccess || (account.mfaEnabled && account.ownerAccess))
  const home = managementHome(account)
  if (proof?.kind === 'reset') return <LinkPasswordReset key={proof.token} linkToken={proof.token} onRequest={body => postWithCsrf('/api/auth/reset-password', body,
      AbortSignal.timeout(15000))} onCancel={() => { clearProof(); void navigate(authPaths.login, { replace: true }) }} onDone={() => {
      clearProof(); auth.setAccount(null); auth.setMfaRequired(false); auth.setUseRecoveryCode(false)
      auth.setPassword(''); auth.setCode(''); auth.clearPasswordFields()
      auth.setNotice('Parolanız sıfırlandı. Yeni parolanız ve ikinci adımla yeniden giriş yapın.')
      void navigate(authPaths.login, { replace: true })
    }} />
  if (proof?.kind === 'verify') return <OwnerEmailConfirmation key={proof.token} token={proof.token}
    onClose={() => { clearProof(); void navigate(authPaths.login, { replace: true }) }} />
  if (auth.loading) return <AuthenticationScreens auth={auth} tenantSlug={tenantSlug} />
  if (account?.staffAccess && account.email === staffSetupEmail && !account.mfaEnabled)
    return <AuthenticationScreens auth={auth} tenantSlug={tenantSlug} onCancelStaffSetup={closeStaffSetup} />
  if (route.kind === 'home') return <Navigate replace to={ready ? home : authPaths.login} />
  if (route.kind === 'management' && !ready) return <Navigate replace
    to={authPaths.login + '?donus=' + encodeURIComponent(safeReturnPath(location.pathname + location.search) ?? sectionPaths.security)} />
  if (route.kind === 'auth' && ready) {
    const requested = safeReturnPath(new URLSearchParams(location.search).get('donus'))
    const returnRoute = requested ? resolveRoute(requested.split('?')[0]) : null
    return <Navigate replace to={returnRoute?.kind === 'management' && canOpenManagementRoute(account, returnRoute) && requested ? requested : home} />
  }
  if (ready && account) return <ManagementLayout auth={auth} account={account} onStaffMfaSetup={() => setStaffSetupEmail(account.email)} />
  if (route.kind === 'missing' || (route.kind === 'auth' && route.page === 'verify')) return <AuthenticationLayout>
    <h1 key={location.pathname} id="page-title" tabIndex={-1} ref={focusUnavailablePage}>{route.kind === 'missing' ? 'Sayfa bulunamadı' : 'Doğrulama bağlantısı gerekli'}</h1>
    <p>{route.kind === 'missing' ? 'Bu adres uygulamada bulunmuyor.' : 'E-postanızdaki doğrulama bağlantısını yeniden açın.'}</p>
    <NavigationLink to={authPaths.login}>Girişe dön</NavigationLink>
  </AuthenticationLayout>
  return <AuthenticationScreens auth={auth} tenantSlug={tenantSlug} />
}

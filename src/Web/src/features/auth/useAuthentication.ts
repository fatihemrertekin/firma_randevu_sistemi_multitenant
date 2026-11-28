import { requestErrorMessage } from '../../app/api'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { getAccount, postWithCsrf, type Account } from '../../app/api'
import { identityApiUrl, identitySignal, isTenantIdentityHost } from './tenantIdentityScope'

type SetupInfo = { key: string; uri: string }

export default function useAuthentication() {
  const [account, setAccount] = useState<Account | null>(null)
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [rememberMe, setRememberMe] = useState(false)
  const [mfaRequired, setMfaRequired] = useState(false)
  const [useRecoveryCode, setUseRecoveryCode] = useState(false)
  const [code, setCode] = useState('')
  const [setupInfo, setSetupInfo] = useState<SetupInfo | null>(null)
  const [setupPassword, setSetupPassword] = useState('')
  const [recoveryCodes, setRecoveryCodes] = useState<string[] | null>(null)
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [notice, setNotice] = useState('')
  const requestPending = useRef(false)

  function clearPasswordFields() {
    setCurrentPassword('')
    setNewPassword('')
    setConfirmPassword('')
  }

  async function handlePasswordChange(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || requestPending.current) return
    setError('')
    setNotice('')
    if (newPassword !== confirmPassword) {
      setError('Yeni parola ve tekrarı aynı olmalı.')
      return
    }
    requestPending.current = true
    setBusy(true)
    try {
      const response = await postWithCsrf('/api/auth/change-password', {
        currentPassword, newPassword, confirmPassword,
      })
      clearPasswordFields()
      if (response.status === 403) { setError('Bu işlem için yetkiniz yok.'); return }
      if (response.status === 401 || response.status === 409) {
        setAccount(null)
        setMfaRequired(false)
        setCode('')
        setError('Oturum geçersiz. Yeniden giriş yapın.')
        return
      }
      if (!response.ok) {
        if (response.status === 429) {
          setError('Çok fazla deneme. Daha sonra tekrar deneyin.')
        } else if (response.status === 400) {
          const problem = (await response.json()) as { title?: string }
          setError(problem.title ?? 'Parola alanlarını kontrol edin.')
        } else {
          setError('Sonuç doğrulanamadı. Yeniden giriş yapmayı deneyin.')
        }
        return
      }
      setAccount(null)
      setMfaRequired(false)
      setUseRecoveryCode(false)
      setSetupInfo(null)
      setRecoveryCodes(null)
      setSetupPassword('')
      setPassword('')
      setCode('')
      setNotice(account?.staffAccess && !account.ownerAccess
        ? 'Parolanız değişti ve bütün oturumlar kapatıldı. Yeni parolanızla yeniden giriş yapın.'
        : 'Parolanız değişti ve bütün oturumlar kapatıldı. Yeni parolanız ve ikinci adımla yeniden giriş yapın.')
    } catch (problem: unknown) {
      clearPasswordFields()
      setError(requestErrorMessage(problem, 'Sonuç doğrulanamadı. Yeniden giriş yapmayı deneyin.'))
    } finally {
      requestPending.current = false
      setBusy(false)
    }
  }

  useEffect(() => {
    const controller = new AbortController()
    let active = true
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(15000)])
    getAccount(signal)
      .then(async value => {
        if (!active) return
        setAccount(value)
        if (!value && isTenantIdentityHost()) {
          const response = await fetch(identityApiUrl('/api/auth/mfa/status'), { cache: 'no-store', signal: identitySignal(signal) })
          if (response.ok) {
            const status = await response.json() as { pending?: boolean }
            if (active) setMfaRequired(status.pending === true)
          }
        }
      })
      .catch(() => { if (active) setError('Oturum durumu alınamadı. Sayfayı yenileyin.') })
      .finally(() => { if (active) setLoading(false) })
    return () => { active = false; controller.abort() }
  }, [])

  async function handleLogin(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || requestPending.current) return
    requestPending.current = true
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const response = await postWithCsrf('/api/auth/login', { email, password, rememberMe })
      setPassword('')
      if (response.status === 202) {
        setMfaRequired(true)
        return
      }
      if (!response.ok) {
        setError(response.status === 403 ? 'Bu işlem için yetkiniz yok.' : response.status === 429 ? 'Çok fazla deneme. Daha sonra tekrar deneyin.'
          : response.status === 401 ? 'E-posta veya parola hatalı.' : 'Giriş yapılamadı.')
        return
      }
      setAccount(await getAccount())
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Giriş yapılamadı. Lütfen yeniden deneyin.'))
    } finally {
      setPassword('')
      requestPending.current = false
      setBusy(false)
    }
  }

  async function handleMfaLogin(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || requestPending.current) return
    requestPending.current = true
    setBusy(true)
    setError('')
    try {
      const path = useRecoveryCode ? '/api/auth/mfa/recovery-login' : '/api/auth/mfa/login'
      const response = await postWithCsrf(path, { code, rememberMe })
      if (!response.ok) {
        setError(response.status === 403 ? 'Bu işlem için yetkiniz yok.' : response.status === 429 ? 'Çok fazla deneme. Daha sonra tekrar deneyin.'
          : 'Kod doğrulanamadı. Güncel veya kullanılmamış kodu deneyin. Süre dolduysa girişe dönün.')
        return
      }
      setCode('')
      setMfaRequired(false)
      setUseRecoveryCode(false)
      setAccount(await getAccount())
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Kod doğrulanamadı. Lütfen yeniden deneyin.'))
    } finally {
      requestPending.current = false
      setBusy(false)
    }
  }

  async function handleSetup(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || requestPending.current) return
    requestPending.current = true
    setBusy(true)
    setError('')
    try {
      const response = await postWithCsrf('/api/auth/mfa/setup', { password: setupPassword })
      if (!response.ok) {
        setError(response.status === 403 ? 'Bu işlem için yetkiniz yok.' : response.status === 429 ? 'Çok fazla deneme. Daha sonra tekrar deneyin.'
          : response.status === 401 ? 'Parola doğrulanamadı.' : 'Kurulum başlatılamadı.')
        return
      }
      setSetupInfo((await response.json()) as SetupInfo)
      setSetupPassword('')
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Kurulum başlatılamadı. Lütfen yeniden deneyin.'))
    } finally {
      setSetupPassword('')
      requestPending.current = false
      setBusy(false)
    }
  }

  async function handleEnable(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || requestPending.current) return
    requestPending.current = true
    setBusy(true)
    setError('')
    try {
      const response = await postWithCsrf('/api/auth/mfa/enable', {
        password: setupPassword,
        code,
      })
      if (!response.ok) {
        setError(response.status === 403 ? 'Bu işlem için yetkiniz yok.' : response.status === 429 ? 'Çok fazla deneme. Daha sonra tekrar deneyin.'
          : 'Parola veya doğrulama kodu hatalı.')
        return
      }
      const body = (await response.json()) as { recoveryCodes: string[] }
      setRecoveryCodes(body.recoveryCodes)
      setSetupInfo(null)
      setSetupPassword('')
      setCode('')
      setAccount(null)
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'İki aşamalı giriş açılamadı. Lütfen yeniden deneyin.'))
    } finally {
      setSetupPassword('')
      requestPending.current = false
      setBusy(false)
    }
  }

  async function handleLogout() {
    if (busy || requestPending.current) return
    requestPending.current = true
    setBusy(true)
    setError('')
    try {
      const response = await postWithCsrf('/api/auth/logout', {})
      if (!response.ok) throw new Error('Çıkış başarısız.')
      setAccount(null)
      setSetupInfo(null)
      setSetupPassword('')
      clearPasswordFields()
      setMfaRequired(false)
      setUseRecoveryCode(false)
      setCode('')
      setPassword('')
      setRecoveryCodes(null)
      setNotice('')
      setRememberMe(false)
      return true
    } catch (problem: unknown) {
      setError(requestErrorMessage(problem, 'Çıkış yapılamadı. Lütfen yeniden deneyin.'))
      return false
    } finally {
      requestPending.current = false
      setBusy(false)
    }
  }

  return {
    account, setAccount, loading, busy, error, setError, notice, setNotice,
    email, setEmail, password, setPassword, rememberMe, setRememberMe, mfaRequired, setMfaRequired,
    useRecoveryCode, setUseRecoveryCode, code, setCode, setupInfo, setSetupInfo,
    setupPassword, setSetupPassword, recoveryCodes, setRecoveryCodes,
    currentPassword, setCurrentPassword, newPassword, setNewPassword,
    confirmPassword, setConfirmPassword,
    clearPasswordFields, handlePasswordChange, handleLogin, handleMfaLogin,
    handleSetup, handleEnable, handleLogout,
  }
}

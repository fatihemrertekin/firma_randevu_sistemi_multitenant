import { useState, type Ref } from 'react'
import Button from '../../components/ui/Button'
import type { Account } from '../../app/api'
import { Card, PageHeader } from '../../components/ui/Layout'
import MfaRecoveryCodes from './MfaRecoveryCodes'
import OwnerRecoveryEmail from './OwnerRecoveryEmail'
import PasswordChangeForm from './PasswordChangeForm'
import type useAuthentication from './useAuthentication'
import styles from './AccountSecurity.module.css'

type Props = {
  account: Account
  auth: ReturnType<typeof useAuthentication>
  owner: boolean
  onStaffMfaSetup?: () => void
  disabled: boolean
  headingRef: Ref<HTMLHeadingElement>
  post: (path: string, body: object, signal?: AbortSignal) => Promise<Response>
  onBusyChange: (busy: boolean) => void
}

export default function AccountSecurity({ account, auth, owner, onStaffMfaSetup, disabled, headingRef, post, onBusyChange }: Props) {
  const [remaining, setRemaining] = useState<number | null | undefined>()
  const recoveryAvailable = owner || (account.staffAccess && account.mfaEnabled)
  const mismatch = auth.error === 'Yeni parola ve tekrarı aynı olmalı.'

  function showNewCodes(codes: string[]) {
    auth.setAccount(null); auth.setRecoveryCodes(codes); auth.setPassword(''); auth.setCode('')
    auth.setMfaRequired(false); auth.setUseRecoveryCode(false); auth.clearPasswordFields()
    auth.setError('')
    auth.setNotice('Eski MFA kurtarma kodları geçersiz. Yeni kodları saklayıp yeniden giriş yapın.')
  }

  return <div className={styles.page} data-staff={account.staffAccess || undefined}
    data-staff-mfa={account.staffAccess && account.mfaEnabled || undefined}>
    <PageHeader title="Hesap ve Güvenlik" description="Hesabınızı ve giriş güvenliğinizi yönetin." headingRef={headingRef} />
    <Card aria-label="Güvenlik durumu" className={styles.summary}>
      {owner && <OwnerRecoveryEmail post={post} disabled={disabled} />}
      <section aria-labelledby="mfa-status-title">
        <h2 id="mfa-status-title">İki aşamalı giriş</h2>
        <div className={styles.mfaStatus}>
          <span className={styles.badge} data-tone={account.mfaEnabled ? 'success' : 'neutral'}>
            {account.mfaEnabled ? 'MFA açık' : 'MFA kapalı'}
          </span>
          {account.staffAccess && !account.mfaEnabled && onStaffMfaSetup &&
            <Button type="button" disabled={disabled} onClick={onStaffMfaSetup}>İki aşamalı girişi kur</Button>}
        </div>
      </section>
      {owner && <section aria-labelledby="recovery-count-title">
        <h2 id="recovery-count-title">Kurtarma kodları</h2>
        <span className={styles.badge} role="status">
          {remaining === undefined ? 'Kontrol ediliyor…' : remaining === null ? 'Sayı alınamadı' : `${remaining} kullanılmamış kod`}
        </span>
      </section>}
    </Card>
    <div className={styles.tasks} data-owner={owner || undefined}>
      <Card aria-labelledby="password-change-title">
        <PasswordChangeForm requiresSecondFactor={account.mfaEnabled || account.ownerAccess}
          mismatch={mismatch} error={mismatch ? '' : auth.error} notice={auth.notice}
          currentPassword={auth.currentPassword} newPassword={auth.newPassword} confirmPassword={auth.confirmPassword}
          busy={auth.busy} disabled={disabled} onCurrentPassword={auth.setCurrentPassword}
          onNewPassword={value => { auth.setNewPassword(value); if (mismatch) auth.setError('') }}
          onConfirmPassword={value => { auth.setConfirmPassword(value); if (mismatch) auth.setError('') }}
          onSubmit={auth.handlePasswordChange} />
      </Card>
      {recoveryAvailable && <Card aria-labelledby="recovery-title">
        <MfaRecoveryCodes post={post} disabled={disabled} onBusyChange={onBusyChange}
          onCountChange={setRemaining} onReplaced={showNewCodes} />
      </Card>}
    </div>
  </div>
}

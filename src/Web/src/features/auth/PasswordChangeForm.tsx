import type { FormEvent } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import styles from './AccountSecurity.module.css'

type Props = {
  requiresSecondFactor?: boolean
  currentPassword: string
  newPassword: string
  confirmPassword: string
  busy: boolean
  disabled: boolean
  mismatch?: boolean
  error: string
  notice: string
  onCurrentPassword: (value: string) => void
  onNewPassword: (value: string) => void
  onConfirmPassword: (value: string) => void
  onSubmit: (event: FormEvent<HTMLFormElement>) => void
}

export default function PasswordChangeForm(props: Props) {
  const currentError = props.error === 'Mevcut parola doğrulanamadı.'
  const newError = props.error === 'Yeni parola parola kurallarını karşılamıyor.'
  return (
    <>
      <h2 id="password-change-title">Parola değiştir</h2>
      <p className={styles.intro}>Değişiklik sonrası bütün oturumlar kapanır. {props.requiresSecondFactor === false
        ? 'Yeni parolanızla yeniden giriş yapın.'
        : 'Yeni parolanız ve ikinci adımla yeniden giriş yapın.'}</p>
      <form onSubmit={props.onSubmit} aria-label="Parola değiştirme" aria-busy={props.busy}>
        <FormField id="current-password" label="Mevcut parola">
          <Input type="password" autoComplete="current-password" required maxLength={1024} disabled={props.disabled}
            aria-invalid={currentError || undefined} aria-describedby={currentError ? 'password-change-error' : undefined}
            value={props.currentPassword} onChange={event => props.onCurrentPassword(event.target.value)} />
        </FormField>
        {currentError && <ErrorMessage id="password-change-error" message={props.error} />}
        <FormField id="new-password" label="Yeni parola"
          hint="En az 12 karakter. Büyük ve küçük harf, rakam ve özel karakter kullanın.">
          <Input type="password" autoComplete="new-password" required minLength={12} maxLength={1024} disabled={props.disabled}
            aria-invalid={newError || undefined} aria-describedby={newError ? 'password-change-error' : undefined}
            value={props.newPassword} onChange={event => props.onNewPassword(event.target.value)} />
        </FormField>
        {newError && <ErrorMessage id="password-change-error" message={props.error} />}
        <FormField id="confirm-password" label="Yeni parola tekrarı">
          <Input type="password" autoComplete="new-password" required maxLength={1024} disabled={props.disabled}
            aria-invalid={props.mismatch || undefined} aria-describedby={props.mismatch ? 'password-mismatch' : undefined}
            value={props.confirmPassword} onChange={event => props.onConfirmPassword(event.target.value)} />
        </FormField>
        {props.mismatch && <ErrorMessage id="password-mismatch" message="Yeni parola ve tekrarı aynı olmalı." />}
        {!currentError && !newError && <ErrorMessage message={props.error} />}
        <Button type="submit" variant="primary" disabled={props.disabled}>
          {props.busy ? 'İşlem sürüyor…' : 'Parolayı değiştir'}
        </Button>
        {props.notice && <p role="status">{props.notice}</p>}
      </form>
    </>
  )
}

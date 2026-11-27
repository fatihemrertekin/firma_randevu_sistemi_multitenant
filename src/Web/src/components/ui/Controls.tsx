import type { ComponentProps, ReactNode } from 'react'
import styles from './Foundation.module.css'

type Adornments = { compact?: boolean; leadingIcon?: ReactNode; trailingAction?: ReactNode }
type FrameProps = Adornments & { children: ReactNode; invalid?: ComponentProps<'input'>['aria-invalid']; disabled?: boolean }

function ControlFrame({ compact, leadingIcon, trailingAction, invalid, disabled, children }: FrameProps) {
  return <span className={styles.controlFrame} data-ui-control data-compact={compact || undefined}
    data-invalid={invalid === true || invalid === 'true' || undefined} data-disabled={disabled || undefined}>
    {leadingIcon && <span className={styles.controlIcon} aria-hidden="true">{leadingIcon}</span>}
    {children}{trailingAction}
  </span>
}

export function Input({ compact, leadingIcon, trailingAction, className = '', ...props }: ComponentProps<'input'> & Adornments) {
  return <ControlFrame compact={compact} leadingIcon={leadingIcon} trailingAction={trailingAction} invalid={props['aria-invalid']} disabled={props.disabled}>
    <input {...props} className={`${styles.input} ${className}`} />
  </ControlFrame>
}

export function Select({ compact, className = '', children, ...props }: ComponentProps<'select'> & Pick<Adornments, 'compact'>) {
  return <ControlFrame compact={compact} invalid={props['aria-invalid']} disabled={props.disabled}>
    <select {...props} className={`${styles.input} ${className}`}>{children}</select>
  </ControlFrame>
}

export function Textarea({ className = '', ...props }: ComponentProps<'textarea'>) {
  return <textarea {...props} className={`${styles.textarea} ${className}`} />
}

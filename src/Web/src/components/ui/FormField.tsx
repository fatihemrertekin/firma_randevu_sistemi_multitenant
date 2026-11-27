import { cloneElement, type AriaAttributes, type ReactElement, type ReactNode } from 'react'
import styles from './Foundation.module.css'

type ControlProps = Pick<AriaAttributes, 'aria-describedby' | 'aria-invalid'> & { id?: string }
type Props = { id: string; label: ReactNode; hint?: ReactNode; error?: ReactNode; children: ReactElement<ControlProps>; className?: string }

export default function FormField({ id, label, hint, error, children, className = '' }: Props) {
  const describedBy = [children.props['aria-describedby'], hint && `${id}-help`, error && `${id}-error`].filter(Boolean).join(' ') || undefined
  return <div className={`${styles.field} ${className}`} data-ui-field>
    <label htmlFor={id}>{label}</label>
    {cloneElement(children, { id, 'aria-invalid': error ? true : children.props['aria-invalid'], 'aria-describedby': describedBy })}
    <div className={styles.fieldFeedback}>
      {hint && <p id={`${id}-help`}>{hint}</p>}
      {error && <p id={`${id}-error`} className={styles.fieldError}>{error}</p>}
    </div>
  </div>
}

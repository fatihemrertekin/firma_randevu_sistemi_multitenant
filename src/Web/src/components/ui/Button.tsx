import type { ComponentProps, ReactNode } from 'react'
import styles from './Foundation.module.css'

export type ButtonProps = ComponentProps<'button'> & {
  size?: 'xs' | 'sm' | 'md' | 'lg'
  variant?: 'primary' | 'secondary' | 'outline' | 'ghost' | 'destructive'
  loading?: boolean
}

export default function Button({ size = 'md', variant = 'secondary', loading = false, disabled, type = 'button', className = '', children, ...props }: ButtonProps) {
  return <button {...props} type={type} className={`${styles.button} ${className}`} data-size={size} data-variant={variant}
    disabled={disabled || loading} aria-busy={loading || undefined}>
    <span className={styles.buttonSurface}>{children}{loading && <span className={styles.loadingMark} aria-hidden="true" />}</span>
  </button>
}

export function IconButton({ children, ...props }: Omit<ButtonProps, 'children'> & { 'aria-label': string; children: ReactNode }) {
  return <Button {...props} className={`${styles.iconButton} ${props.className ?? ''}`}>{children}</Button>
}

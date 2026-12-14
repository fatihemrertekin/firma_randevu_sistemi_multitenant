import type { ComponentProps, ReactNode, Ref } from 'react'
import styles from './Foundation.module.css'

export function PageContainer({ className = '', ...props }: ComponentProps<'div'>) {
  return <div {...props} className={`${styles.pageContainer} ${className}`} />
}

export function PageHeader({ title, description, actions, headingRef }: { title: string; description?: string; actions?: ReactNode; headingRef?: Ref<HTMLHeadingElement> }) {
  return <header className={styles.pageHeader}>
    <div><h1 ref={headingRef} tabIndex={-1}>{title}</h1>{description && <p>{description}</p>}</div>
    {actions && <div className={styles.buttonGroup}>{actions}</div>}
  </header>
}

export function Card({ className = '', ...props }: ComponentProps<'section'>) {
  return <section {...props} className={`${styles.card} ${className}`} data-ui-card />
}

export function DetailList({ children }: { children: ReactNode }) {
  return <dl className={styles.detailList}>{children}</dl>
}

export function ContentSection({ className = '', ...props }: ComponentProps<'section'>) {
  return <section {...props} className={`${styles.section} ${className}`} />
}

type GridProps = ComponentProps<'div'> & { columns?: 2 | 3 }
export function ResponsiveGrid({ columns = 2, className = '', ...props }: GridProps) {
  return <div {...props} className={`${styles.grid} ${className}`} data-columns={columns} data-ui-grid />
}

export function FormGrid({ columns = 2, className = '', ...props }: GridProps) {
  return <div {...props} className={`${styles.grid} ${styles.formGrid} ${className}`} data-columns={columns} data-ui-grid data-ui-form-grid />
}

export function ButtonGroup({ className = '', ...props }: ComponentProps<'div'>) {
  return <div {...props} className={`${styles.buttonGroup} ${className}`} />
}

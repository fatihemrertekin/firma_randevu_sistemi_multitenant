import type { ReactNode } from 'react'
import brandMark from '../../assets/firma-randevu-brand-mark.png'
import styles from './AuthenticationScreens.module.css'

export default function AuthenticationLayout({ children }: { children: ReactNode }) {
  return <main className={`auth-theme ${styles.page}`}>
    <div className={styles.shell}>
      <aside className={styles.branding} aria-label="FirmaRandevu hakkında">
        <div className={styles.brandHeader}>
          <strong className={styles.wordmark}><img src={brandMark} width={1065} height={852} alt="" />FirmaRandevu</strong>
          <span className={styles.brandContext}>İşletme paneli</span>
        </div>
        <div className={styles.artwork} data-auth-artwork aria-hidden="true">
          <svg viewBox="0 0 560 460" focusable="false">
            <path className={styles.artOrbit} d="M32 230a248 190 0 1 1 496 0 248 190 0 1 1-496 0" />
            <rect className={styles.artCalendar} x="64" y="112" width="352" height="288" rx="20" />
            <path className={styles.artRule} d="M64 184h352M136 96v40M344 96v40" />
            {Array.from({ length: 28 }, (_, index) => <rect key={index}
              className={index === 9 || index === 17 || index === 23 ? styles.artDaySelected : styles.artDay}
              x={92 + index % 7 * 42} y={212 + Math.floor(index / 7) * 42} width="22" height="22" rx="6" />)}
            <circle className={styles.artClock} cx="424" cy="132" r="76" />
            <path className={styles.artClockHand} d="M424 88v44l30 20" />
            <circle className={styles.artClockCenter} cx="424" cy="132" r="5" />
            <path className={styles.artAccent} d="M112 432h64m16 0h16" />
          </svg>
        </div>
        <div className={styles.story}>
          <h2>İşinize zaman<br />ayırın.</h2>
          <p>Randevularınızı ve ekibinizi tek bir çalışma alanından yönetin.</p>
        </div>
      </aside>
      <section className={styles.card} aria-labelledby="page-title"><div className={styles.formContent}>{children}</div></section>
    </div>
  </main>
}

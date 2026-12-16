import { useEffect, useState } from 'react'
import { getApi } from '../../app/api'
import NavigationLink from '../../app/NavigationLink'
import { sectionPaths } from '../../app/routes'
import { appointmentEndpoint, AppointmentError, pendingAppointmentSearch, readPendingAppointmentSummary } from './appointmentsApi'
import styles from './Appointments.module.css'

const refreshInterval = 60_000

export default function AppointmentPendingNotice({ disabled }: { disabled: boolean }) {
  const [notice, setNotice] = useState({ count: 0, newRequest: false })

  useEffect(() => {
    const controller = new AbortController()
    let previousTime: number | undefined
    let previousCount = 0
    let nextRead = 0
    let requestInFlight = false
    async function refresh() {
      if (document.visibilityState !== 'visible' || requestInFlight || Date.now() < nextRead) return
      nextRead = Date.now() + refreshInterval
      requestInFlight = true
      try {
        const summary = await readPendingAppointmentSummary(await getApi(appointmentEndpoint + 'pending-summary',
          { signal: AbortSignal.any([controller.signal, AbortSignal.timeout(10000)]) }))
        if (controller.signal.aborted) return
        const latest = summary.latestPublicRequestAt ? Date.parse(summary.latestPublicRequestAt) : 0
        const newRequest = previousTime !== undefined && latest > 0 &&
          (latest > previousTime || latest === previousTime && summary.totalCount > previousCount)
        previousTime = Math.max(previousTime ?? 0, latest)
        previousCount = summary.totalCount
        setNotice(current => ({ count: summary.totalCount, newRequest: summary.totalCount > 0 && (newRequest || current.newRequest) }))
      } catch (problem) {
        if (controller.signal.aborted) return
        if (problem instanceof AppointmentError && problem.status === 429) nextRead = Math.max(nextRead, problem.retryAfter)
        if (problem instanceof AppointmentError && (problem.status === 401 || problem.status === 403)) setNotice({ count: 0, newRequest: false })
      } finally { requestInFlight = false }
    }
    function refreshVisible() { void refresh() }
    refreshVisible()
    const timer = setInterval(refreshVisible, refreshInterval)
    document.addEventListener('visibilitychange', refreshVisible)
    return () => { controller.abort(); clearInterval(timer); document.removeEventListener('visibilitychange', refreshVisible) }
  }, [])

  return <div className={notice.count > 0 ? styles.pendingNotice : undefined}>
    <span role="status">{notice.count > 0 && (notice.newRequest ? `Yeni randevu talebi var. ${notice.count} randevu onay bekliyor.` : `${notice.count} randevu onay bekliyor.`)}</span>
    {notice.count > 0 && <NavigationLink to={sectionPaths.appointments + pendingAppointmentSearch()} className={styles.linkButton}
      data-size="sm" data-variant="ghost" disabled={disabled} onClick={() => setNotice(current => ({ ...current, newRequest: false }))}>
      <span className={styles.linkSurface}>Bekleyen randevuları aç</span>
    </NavigationLink>}
  </div>
}

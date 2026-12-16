import NavigationLink from '../../app/NavigationLink'
import { formatBusinessDateTime } from '../../app/format'
import { sectionPaths } from '../../app/routes'
import { businessDay, formatDay, formatTime, type AppointmentRow } from './appointmentsApi'
import AppointmentStatusBadge from './AppointmentStatusBadge'
import styles from './Appointments.module.css'
export default function AppointmentAgenda({ items, search, partial, grouped = true, showDeadline = false }: {
  items: AppointmentRow[]; search: string; partial: boolean; grouped?: boolean; showDeadline?: boolean
}) {
  const row = (item: AppointmentRow) => {
    const service = <span title={grouped ? item.serviceName : undefined}>{item.serviceName}<small className={styles.duration}> · {Math.round((Date.parse(item.endsAt) - Date.parse(item.startsAt)) / 60000)} dk</small></span>
    return <li key={item.id} className={styles.appointment}>
      <div className={styles.time}><strong><time dateTime={item.startsAt}>{formatTime(item.startsAt)}</time></strong><time dateTime={item.endsAt}>{formatTime(item.endsAt)}</time></div>
      <div className={styles.identity}>
        <strong title={item.customerName}>{item.customerName}</strong>
        {grouped ? service : <div className={styles.weekNames}>
          {service}
          <span><span className={styles.srOnly}>Çalışan: </span>{item.staffName}</span>
        </div>}
        {showDeadline && <div className={styles.pendingDates}>
          <span><time dateTime={item.startsAt}>{formatDay(businessDay(new Date(item.startsAt)))}</time></span>
          {item.pendingExpiresAt && <span>Son onay: <time dateTime={item.pendingExpiresAt}>{formatBusinessDateTime(item.pendingExpiresAt)}</time></span>}
        </div>}
      </div>
      <AppointmentStatusBadge status={item.status} />
      <NavigationLink to={`${sectionPaths.appointments}/${item.id}${search}`} className={styles.linkButton} data-size="sm" data-variant="ghost" aria-label={`${item.customerName}, ${formatTime(item.startsAt)} randevusunun ayrıntıları`}><span className={styles.linkSurface}>Ayrıntılar</span></NavigationLink>
    </li>
  }
  if (!grouped) return <div className={styles.weekList}><ol className={styles.appointments}>{items.map(row)}</ol></div>
  const groups = new Map<string, AppointmentRow[]>()
  for (const item of items) groups.set(item.staffMemberId, [...(groups.get(item.staffMemberId) ?? []), item])
  return <div className={styles.groups}>{[...groups].sort(([leftId, left], [rightId, right]) => left[0].staffName.localeCompare(right[0].staffName, 'tr') || leftId.localeCompare(rightId)).map(([memberId, rows]) => <section className={styles.staff} key={memberId} aria-labelledby={`staff-${memberId}`}>
    <header className={styles.staffHeader}><h3 id={`staff-${memberId}`}>{rows[0].staffName}</h3><p>{partial ? 'Bu sayfadaki randevular' : `${rows.length} randevu`}</p></header>
    <ol className={styles.appointments}>{rows.map(row)}</ol>
  </section>)}</div>
}

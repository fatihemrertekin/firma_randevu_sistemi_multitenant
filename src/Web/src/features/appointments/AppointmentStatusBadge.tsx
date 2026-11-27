import { statusLabels, type AppointmentStatus } from './appointmentsApi'
import styles from './Appointments.module.css'
export default function AppointmentStatusBadge({ status }: { status: AppointmentStatus }) {
  return <span className={styles.status} data-status={status}>{statusLabels[status]}</span>
}

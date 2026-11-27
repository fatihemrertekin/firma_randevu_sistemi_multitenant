import WeeklyHoursEditor from '../../components/WeeklyHoursEditor'
import type { HoursPost } from '../../app/weeklyHoursApi'

type Props = { post: HoursPost; onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void }
export default function BusinessHours(props: Props) {
  return <WeeklyHoursEditor {...props} compactLayout endpoint="/api/business-hours/" heading="Haftalık çalışma planı" formLabel="İşletme saatlerini düzenle"
    subject="İşletme saatleri" closedLabel="Kapalı" startLabel="Açılış" endLabel="Kapanış" />
}

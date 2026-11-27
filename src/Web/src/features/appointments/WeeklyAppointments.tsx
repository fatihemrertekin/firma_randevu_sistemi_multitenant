import { useEffect, useRef, type ReactNode } from 'react'
import { formatDay, weekDates, type AppointmentWeekPage } from './appointmentsApi'
import styles from './WeeklyAppointments.module.css'
import AppointmentAgenda from './AppointmentAgenda'
import common from './Appointments.module.css'

type Props = { day: string; data: AppointmentWeekPage | null; disabled: boolean; search: string; onDayChange: (day: string) => void; children?: ReactNode }
const weekday = new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', weekday: 'long' })
const shortDays = ['Pzt', 'Sal', 'Çrş', 'Prş', 'Cum', 'Cmt', 'Paz']

export default function WeeklyAppointments({ day, data, disabled, search, onDayChange, children }: Props) {
  const selected = useRef<HTMLButtonElement>(null), restoreFocus = useRef(false)
  useEffect(() => {
    if (!disabled && data?.date === day && restoreFocus.current) {
      restoreFocus.current = false
      selected.current?.focus({ preventScroll: true })
    }
  }, [disabled, data, day])
  return <div className={styles.week}>
    <div className={styles.days} role="group" aria-label="Haftanın günleri">
      {weekDates(day).map((date, index) => {
        const count = data?.days[index].totalCount, value = new Date(date + 'T12:00:00Z')
        return <button key={date} type="button" ref={date === day ? selected : undefined} aria-pressed={date === day} disabled={disabled}
          aria-label={formatDay(date) + (count === undefined ? '' : `, ${count} randevu`)}
          onClick={() => { restoreFocus.current = true; onDayChange(date) }}>
          <span className={styles.longDay}>{weekday.format(value)}</span><span className={styles.shortDay}>{shortDays[index]}</span>
          <strong>{value.getUTCDate()}</strong><span className={styles.count}>{count === undefined ? '\u00a0' : `${count} kayıt`}</span>
        </button>
      })}
    </div>
    <div className={styles.heading}><h2>{formatDay(day)}</h2>{data && <p>{data.totalCount} randevu · İstanbul saati</p>}</div>
    {children}
    {data && (data.items.length === 0 ? <div className={common.stateSurface}><h2>Seçili günün ajandası boş</h2><p>Seçili günde randevu yok. Uygun saatler yeni randevu formunda kontrol edilir.</p></div>
      : <section aria-label="Seçili günün randevuları"><AppointmentAgenda grouped={false} items={data.items} search={search} partial={data.hasMore || data.page > 1} /></section>)}
  </div>
}

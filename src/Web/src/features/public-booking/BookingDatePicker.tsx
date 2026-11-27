import { useState } from 'react'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { isDay } from '../appointments/appointmentsApi'
import { formatDay, nextDay } from './publicBookingApi'
import styles from './PublicBooking.module.css'

const shortDay = new Intl.DateTimeFormat('tr-TR', { weekday: 'short', timeZone: 'Europe/Istanbul' })

export default function BookingDatePicker({ day, min, max, error, onChange }: {
  day: string
  min: string
  max?: string
  error?: string
  onChange: (day: string) => void
}) {
  const [first, setFirst] = useState(() => isDay(day) && day >= min && (!max || day <= max) ? day : min)
  const days = Array.from({ length: 7 }, (_, index) => nextDay(first, index))
  const previous = nextDay(first, -7)
  const following = nextDay(first, 7)

  return <div className={styles.calendar}>
    <FormField id="booking-date" label="Tarih seçin" error={error}>
      <Input type="date" value={day} min={min} max={max} onChange={event => {
        const value = event.target.value
        if (isDay(value) && value >= min && (!max || value <= max)) setFirst(value)
        onChange(value)
      }} />
    </FormField>
    <div className={styles.dateNav}>
      <Button variant="ghost" disabled={first <= min} onClick={() => setFirst(previous < min ? min : previous)}>Önceki 7 gün</Button>
      <Button variant="ghost" disabled={!max || following > max} onClick={() => setFirst(following)}>Sonraki 7 gün</Button>
    </div>
    <div className={styles.dateGrid} role="group" aria-label="Gün seçimi">
      {days.map(date => <button key={date} type="button" aria-label={formatDay(date)} aria-current={date === min ? 'date' : undefined} aria-pressed={day === date}
        disabled={date < min || (!!max && date > max)} onClick={() => onChange(date)}>
        <span>{date === min ? 'Bugün' : shortDay.format(new Date(`${date}T12:00:00Z`))}</span><strong>{Number(date.slice(-2))}</strong>
      </button>)}
    </div>
  </div>
}

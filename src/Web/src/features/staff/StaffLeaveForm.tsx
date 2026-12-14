import { useEffect, useState } from 'react'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { leaveRange, type LeaveDraft } from './staffLeaveApi'
import styles from './StaffLeave.module.css'

type Props = {
  draft: LeaveDraft; editing: boolean; busy: boolean; readOnly: boolean; requiresReload: boolean; uncertain: boolean; retry: boolean
  onChange: (draft: LeaveDraft) => void; onSave: (range: { startsAt: string; endsAt: string }) => void
  onRetry: () => void; onCancel: () => void
}

export default function StaffLeaveForm({ draft, editing, busy, readOnly, requiresReload, uncertain, retry, onChange, onSave, onRetry, onCancel }: Props) {
  const [invalid, setInvalid] = useState<{ field: Exclude<keyof LeaveDraft, 'mode'>; message: string } | null>(null)
  useEffect(() => {
    if (invalid) document.getElementById('leave-' + invalid.field)?.focus()
  }, [invalid])
  const full = draft.mode === 'full'
  const locked = busy || uncertain || readOnly
  function field(key: Exclude<keyof LeaveDraft, 'mode'>, label: string, type: 'date' | 'time') {
    return <FormField id={'leave-' + key} label={label} error={invalid?.field === key ? invalid.message : undefined}>
      <Input type={type} required value={draft[key]} onChange={event => {
        setInvalid(null)
        onChange({ ...draft, [key]: event.target.value })
      }} />
    </FormField>
  }
  return <form className={styles.form} noValidate aria-label={editing ? 'İzni düzenle' : 'İzin ekle'} onSubmit={event => {
    event.preventDefault()
    if (locked || requiresReload || retry) return
    const range = leaveRange(draft)
    if ('field' in range) { setInvalid(range); return }
    onSave(range)
  }}>
    <fieldset className={styles.fields} disabled={locked}>
      <legend>İzin türü</legend>
      <div className={styles.actions}>
        <label className={styles.choice}><input name="leave-mode" type="radio" checked={full} onChange={() => {
          setInvalid(null); onChange({ ...draft, mode: 'full' })
        }} /> Tam gün</label>
        <label className={styles.choice}><input name="leave-mode" type="radio" checked={!full} onChange={() => {
          setInvalid(null); onChange({ ...draft, mode: 'hours' })
        }} /> Saat aralığı</label>
      </div>
      <div className={styles.dateGrid}>
        {field('startDate', 'Başlangıç tarihi', 'date')}
        {!full && field('startTime', 'Başlangıç saati', 'time')}
        {field('endDate', full ? 'Son izin günü' : 'Bitiş tarihi', 'date')}
        {!full && field('endTime', 'Bitiş saati', 'time')}
      </div>
      <p className={styles.hint}>{full ? 'Son izin günü dahildir. Tek gün için iki tarihte de aynı günü seçin.' : 'Bitiş, başlangıçtan sonra olmalı.'}</p>
    </fieldset>
    <div className={styles.formActions}>
      <Button disabled={busy} onClick={onCancel}>Vazgeç</Button>
      {uncertain ? <Button variant="primary" loading={busy} disabled={retry || readOnly} onClick={onRetry}>Aynı isteği yeniden dene</Button>
        : <Button type="submit" variant="primary" loading={busy} disabled={locked || requiresReload || retry}>{editing ? 'Değişiklikleri kaydet' : 'İzni kaydet'}</Button>}
    </div>
  </form>
}

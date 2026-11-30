import { getApi, newRequestId, RequestVerificationError, requestErrorMessage } from '../../app/api'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import useUnsavedChanges from '../../app/useUnsavedChanges'
import { MemberRequestError, memberFailure, readMember, type StaffMember, type StaffPost } from './staffMembersApi'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import personnel from './StaffMembers.module.css'

type Props = {
  member: StaffMember | null; post: StaffPost; onSaved: (member: StaffMember) => void; onCancel: () => void
  embedded?: boolean; onMemberRead?: (member: StaffMember) => void
  onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void
}
export default function StaffMemberEditor({ member, post, onSaved, onCancel, onDirtyChange, onBusyChange, embedded, onMemberRead }: Props) {
  const [original, setOriginal] = useState(member)
  const [id] = useState(() => member?.id ?? newRequestId())
  const [name, setName] = useState(member?.name ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [fieldError, setFieldError] = useState('')
  const [reloadRequired, setReloadRequired] = useState(false)
  const input = useRef<HTMLInputElement>(null)
  const sending = useRef(false)
  const dirty = name !== (original?.name ?? '')
  useEffect(() => { onBusyChange(busy); return () => onBusyChange(false) }, [busy, onBusyChange])
  useUnsavedChanges(dirty, onDirtyChange)
  function pending(value: boolean) { sending.current = value; setBusy(value) }
  function cancel() {
    if (dirty && !window.confirm('Kaydedilmemiş personel değişiklikleri silinsin mi?')) return
    onDirtyChange(false); onCancel()
  }
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (sending.current || reloadRequired) return
    const trimmed = name.trim()
    if (!trimmed || trimmed.length > 100 || /\p{Cc}/u.test(trimmed)) {
      setFieldError('Ad soyad 1–100 karakter olmalı ve kontrol karakteri içermemeli.'); input.current?.focus(); return
    }
    pending(true); setError(''); setFieldError('')
    try {
      const response = await post(original ? `/api/staff-members/${id}` : '/api/staff-members/',
        original ? { name: trimmed, version: original.version } : { id, name: trimmed }, AbortSignal.timeout(15000))
      if (response.status === 400) {
        const problem: unknown = await response.json().catch(() => null)
        if (typeof problem === 'object' && problem !== null && 'errors' in problem && typeof problem.errors === 'object' && problem.errors !== null && 'name' in problem.errors && Array.isArray(problem.errors.name) && typeof problem.errors.name[0] === 'string') {
          setFieldError(problem.errors.name[0]); input.current?.focus()
        } else setError(memberFailure(400))
        return
      }
      const saved = await readMember(response)
      onDirtyChange(false); onSaved(saved)
    } catch (problem: unknown) {
      const status = problem instanceof MemberRequestError ? problem.status : problem instanceof RequestVerificationError ? 400 : 500
      setError(problem instanceof MemberRequestError ? problem.message : requestErrorMessage(problem, memberFailure(500)))
      // Yeni kaydın aynı istek kimliğiyle tekrarı çift kayıt yaratmaz. Düzenlemede önce güncel sürüm gerekir.
      setReloadRequired(status === 409 || (original !== null && status >= 500))
    } finally { pending(false) }
  }
  async function reload() {
    if (sending.current || (dirty && !window.confirm('Güncel kayıt yüklensin ve kaydedilmemiş değişiklikler silinsin mi?'))) return
    pending(true); setError(''); setFieldError('')
    try {
      const current = await readMember(await getApi(`/api/staff-members/${id}`, { cache: 'no-store', signal: AbortSignal.timeout(15000) }))
      setOriginal(current); setName(current.name); setReloadRequired(false); onDirtyChange(false)
      onMemberRead?.(current)
      input.current?.focus()
    } catch (problem: unknown) { setError(problem instanceof MemberRequestError ? problem.message : requestErrorMessage(problem, memberFailure(500))) }
    finally { pending(false) }
  }
  return <form className={personnel.taskForm} aria-label={original ? 'Personel adını düzenle' : 'Personel ekle'} aria-busy={busy} onSubmit={event => { void save(event) }} noValidate>
    <div className={personnel.formSection}><h2>{embedded ? 'Personel bilgileri' : original ? 'Personel adını düzenle' : 'Yeni personel'}</h2><p className={personnel.description}>Randevu ve hizmet listelerinde görünecek adı girin.</p>
    <label htmlFor="member-name">Ad soyad (zorunlu)</label>
    <Input id="member-name" ref={input} value={name} required maxLength={100} autoComplete="off" disabled={busy || reloadRequired}
      aria-invalid={!!fieldError || undefined} aria-describedby={fieldError ? 'member-field-error' : undefined}
      onChange={event => { setName(event.target.value); setFieldError('') }} />
    {fieldError && <p id="member-field-error" className={personnel.fieldError}>{fieldError}</p>}
    <ErrorMessage message={error} />
    {dirty && <p className={personnel.draft} role="status">Değişiklikler henüz kaydedilmedi.</p>}
    </div><div className={`${personnel.actions} ${personnel.actionBar}`}>
      <Button type="submit" variant="primary" disabled={busy || reloadRequired || (!dirty && original !== null)}>{busy ? 'İşlem sürüyor…' : original ? 'Adı kaydet' : 'Personeli ekle'}</Button>
      <Button type="button" disabled={busy} onClick={cancel}>Vazgeç</Button>
      {(reloadRequired || error) && <Button type="button" disabled={busy} onClick={() => { void reload() }}>Güncel kaydı yükle</Button>}
    </div>
  </form>
}

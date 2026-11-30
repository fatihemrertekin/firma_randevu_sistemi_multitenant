import { getApi } from '../../app/api'
import { useEffect, useState } from 'react'
import { readServicePage, type Service } from '../services/servicesApi'
import { readMemberPage, readStaffFilterPage, type StaffChoice } from '../staff/staffMembersApi'
import ErrorMessage from '../../components/ErrorMessage'
import NavigationLink from '../../app/NavigationLink'
import { sectionPaths } from '../../app/routes'
import { formatTryPrice } from '../../app/money'
import { signal } from './appointmentsApi'
import styles from './Appointments.module.css'
import Button from '../../components/ui/Button'
import { Select } from '../../components/ui/Controls'

type Props = { kind: 'services' | 'staff'; id: string; value: string; label: string; disabled: boolean;
  staffCreation?: boolean; serviceId?: string; moveId?: string; selectedName?: string;
  includeInactive?: boolean; optional?: boolean; agendaFilter?: boolean; visuallyHiddenLoading?: boolean; fieldName?: string; invalid?: boolean; onChange: (item: Service | StaffChoice | null) => void; onUnauthorized: () => void }
export default function AppointmentChoices({ kind, id, value, label, disabled, includeInactive = false, optional = false, agendaFilter = false, visuallyHiddenLoading = false, staffCreation = false, serviceId, moveId, selectedName, fieldName, invalid, onChange, onUnauthorized }: Props) {
  const awaitingService = staffCreation && kind === 'staff' && !serviceId
  const [items, setItems] = useState<(Service | StaffChoice)[]>([]), [page, setPage] = useState(1), [more, setMore] = useState(false)
  const [loading, setLoading] = useState(!awaitingService), [error, setError] = useState(''), [revision, setRevision] = useState(0)
  useEffect(() => {
    if (awaitingService) return
    const controller = new AbortController()
    const endpoint = moveId ? `/api/appointments/${moveId}/move-staff`
      : agendaFilter ? '/api/appointments/staff-filter'
      : staffCreation ? kind === 'staff' ? '/api/appointments/creation-staff' : '/api/appointments/creation-services'
      : kind === 'staff' ? '/api/staff-members/' : '/api/services/'
    const query = new URLSearchParams({ page: String(page), pageSize: '50' })
    if (serviceId) query.set('serviceId', serviceId)
    void getApi(`${endpoint}?${query}`, { cache: 'no-store', signal: signal(controller) })
      .then(async response => {
        if (response.status === 401 && !controller.signal.aborted) onUnauthorized()
        return kind === 'staff' ? agendaFilter || staffCreation || moveId ? readStaffFilterPage(response) : readMemberPage(response) : readServicePage(response)
      })
      .then(data => { if (!controller.signal.aborted) { setItems(current => page === 1 ? data.items : [...current.filter(item => !data.items.some(next => next.id === item.id)), ...data.items]); setMore(data.hasMore) } })
      .catch((problem: unknown) => { if (!controller.signal.aborted) setError(problem instanceof Error ? problem.message : 'Seçimler yüklenemedi.') })
      .finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [kind, agendaFilter, staffCreation, awaitingService, serviceId, moveId, page, revision, onUnauthorized])
  const choices = items.filter(item => includeInactive || item.isActive)
  const empty = !awaitingService && !loading && !error && (!value || !!moveId) && choices.length === 0
  const subject = kind === 'staff' ? 'çalışan' : 'hizmet'
  const descriptionId = id + '-choices-status'
  return <div className={styles.field}>
    <label htmlFor={id}>{label}</label>
    <Select id={id} name={fieldName} value={value} aria-invalid={invalid || undefined} aria-describedby={[invalid ? id + '-error' : '', loading || empty ? descriptionId : ''].filter(Boolean).join(' ') || undefined}
      disabled={disabled || loading || !!error} onChange={event => onChange(items.find(item => item.id === event.target.value) ?? null)}>
      <option value="">{optional ? 'Tümü' : 'Seçin'}</option>
      {value && !choices.some(item => item.id === value) && <option value={value}>{loading && visuallyHiddenLoading ? 'Çalışanlar yükleniyor…' : selectedName || 'Seçili çalışan'}</option>}
      {choices.map(item => <option key={item.id} value={item.id}>
        {item.name}{'durationMinutes' in item ? ` · ${item.durationMinutes} dk · ${formatTryPrice(item.price)}` : ''}{!item.isActive ? ' (Pasif)' : ''}
      </option>)}
    </Select>
    {loading && <span id={descriptionId} className={optional || visuallyHiddenLoading ? styles.srOnly : undefined} role="status">{kind === 'staff' ? 'Çalışanlar' : 'Hizmetler'} yükleniyor…</span>}
    {empty && <div id={descriptionId} role="status">
      {more ? <p>Yüklenen kayıtlarda {includeInactive ? '' : 'aktif '}{subject} bulunmuyor. Diğer {kind === 'staff' ? 'çalışanları' : 'hizmetleri'} yükleyerek devam edin.</p> : <>
        <p>{(staffCreation || moveId) && kind === 'staff' ? 'Seçilen hizmeti veren aktif personel bulunmuyor.' : items.length === 0 ? `Henüz ${subject} kaydı yok.` : `Aktif ${subject} bulunmuyor.`} {optional ? 'Tümü seçiliyken randevular listelenebilir.' : `Devam etmek için aktif bir ${subject} seçilmelidir.`}</p>
        {!agendaFilter && !staffCreation && !moveId && <NavigationLink to={kind === 'staff' ? sectionPaths.personnel : sectionPaths.services}>{kind === 'staff' ? 'Personel' : 'Hizmetler'} sayfasında {items.length === 0 ? 'kayıt ekleyin' : 'kayıt ekleyin veya mevcut kaydı aktifleştirin'}</NavigationLink>}
      </>}
    </div>}
    <ErrorMessage message={error} />
    {error && <Button size="sm" variant="ghost" disabled={disabled || loading} onClick={() => { setLoading(true); setError(''); setRevision(current => current + 1) }}>Seçimleri yeniden yükle</Button>}
    {!error && more && <Button size="sm" variant="ghost" disabled={disabled || loading} onClick={() => { setLoading(true); setPage(current => current + 1) }}>Diğer {kind === 'staff' ? 'çalışanları' : 'hizmetleri'} yükle</Button>}
  </div>
}

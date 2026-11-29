import { getApi, newRequestId, RequestVerificationError, requestErrorMessage } from '../../app/api'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import ErrorMessage from '../../components/ErrorMessage'
import useUnsavedChanges from '../../app/useUnsavedChanges'
import { parseTryPrice } from '../../app/money'
import { ServiceRequestError, readFieldErrors, readService, serviceFailure, type Service, type ServicePost } from './servicesApi'
import styles from './Services.module.css'
import Button from '../../components/ui/Button'
import { Input } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { ButtonGroup, FormGrid } from '../../components/ui/Layout'

type Props = {
  service: Service | null; post: ServicePost; onSaved: () => void; onCancel: () => void
  onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void
  disabled?: boolean; requiresReload?: boolean; onReloaded: (service: Service) => void
}
export default function ServiceEditor({ service, post, onSaved, onCancel, onDirtyChange, onBusyChange, disabled = false, requiresReload = false, onReloaded }: Props) {
  const [original, setOriginal] = useState(service)
  const [id] = useState(() => service?.id ?? newRequestId())
  const [name, setName] = useState(service?.name ?? '')
  const [duration, setDuration] = useState(service ? String(service.durationMinutes) : '')
  const [price, setPrice] = useState(service?.price.replace('.', ',') ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const [reloadRequired, setReloadRequired] = useState(false)
  const form = useRef<HTMLFormElement>(null)
  const sending = useRef(false)
  const dirty = name !== (original?.name ?? '') || duration !== (original ? String(original.durationMinutes) : '') || price !== (original?.price.replace('.', ',') ?? '')
  const mustReload = reloadRequired || requiresReload
  useUnsavedChanges(dirty, onDirtyChange)
  useEffect(() => {
    if (busy) return
    const first = ['name', 'durationMinutes', 'price'].find(field => fieldErrors[field])
    if (first) form.current?.querySelector<HTMLInputElement>(`[name="${first}"]`)?.focus()
  }, [fieldErrors, busy])
  function pending(value: boolean) { sending.current = value; setBusy(value); onBusyChange(value) }
  function showFieldErrors(errors: Record<string, string>) {
    setFieldErrors(errors)
    const first = ['name', 'durationMinutes', 'price'].find(field => errors[field])
    if (first) form.current?.querySelector<HTMLInputElement>(`[name="${first}"]`)?.focus()
  }
  function cancel() {
    if (dirty && !window.confirm('Kaydedilmemiş hizmet değişiklikleri silinsin mi?')) return
    onDirtyChange(false); onCancel()
  }
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (sending.current || mustReload || disabled) return
    const trimmed = name.trim(), amount = parseTryPrice(price), errors: Record<string, string> = {}
    if (!trimmed || trimmed.length > 100 || /\p{Cc}/u.test(trimmed)) errors.name = 'Hizmet adı 1–100 karakter olmalı ve kontrol karakteri içermemeli.'
    if (!/^[0-9]{1,4}$/u.test(duration) || Number(duration) < 1 || Number(duration) > 1440) errors.durationMinutes = 'Süre 1–1440 arasında tam dakika olmalı.'
    if (amount === null) errors.price = 'Fiyat 0–999999,99 TL arasında, en fazla iki ondalık basamaklı olmalı.'
    if (Object.keys(errors).length) { showFieldErrors(errors); return }
    pending(true); setError(''); setFieldErrors({})
    try {
      const definition = { name: trimmed, durationMinutes: Number(duration), price: amount }
      const response = await post(original ? `/api/services/${id}` : '/api/services/',
        original ? { ...definition, version: original.version } : { ...definition, id }, AbortSignal.timeout(15000))
      if (response.status === 400) {
        const fields = await readFieldErrors(response)
        if (Object.keys(fields).length) showFieldErrors(fields)
        else setError(serviceFailure(400))
        return
      }
      await readService(response); onDirtyChange(false); onSaved()
    } catch (problem: unknown) {
      const status = problem instanceof ServiceRequestError ? problem.status : problem instanceof RequestVerificationError ? 400 : 500
      setError(problem instanceof ServiceRequestError ? problem.message : requestErrorMessage(problem, serviceFailure(500)))
      setReloadRequired(status === 409 || (original !== null && status >= 500))
    } finally { pending(false) }
  }
  async function reload() {
    if (sending.current || (dirty && !window.confirm('Güncel hizmet yüklensin ve kaydedilmemiş değişiklikler silinsin mi?'))) return
    pending(true); setError(''); setFieldErrors({})
    try {
      const current = await readService(await getApi(`/api/services/${id}`, { cache: 'no-store', signal: AbortSignal.timeout(15000) }))
      if (current.id !== id) throw new ServiceRequestError(500)
      setOriginal(current); setName(current.name); setDuration(String(current.durationMinutes)); setPrice(current.price.replace('.', ','))
      setReloadRequired(false); onDirtyChange(false)
      onReloaded(current)
    } catch (problem: unknown) { setError(problem instanceof ServiceRequestError ? problem.message : requestErrorMessage(problem, serviceFailure(500))) }
    finally { pending(false) }
  }
  function changed(field: string) { setFieldErrors(current => { const next = { ...current }; delete next[field]; return next }) }
  return <form ref={form} className={styles.editor} aria-label={original ? 'Hizmeti düzenle' : 'Hizmet ekle'} aria-busy={busy} onSubmit={event => { void save(event) }} noValidate>
    <section className={styles.formSection}><h2>Hizmet bilgileri</h2>
    <fieldset className={styles.fields} disabled={busy || mustReload || disabled}>
      <FormGrid className={styles.formGrid}>
      <FormField id="service-name" label="Hizmet adı (zorunlu)" error={fieldErrors.name} className={styles.nameField}>
      <Input name="name" value={name} required maxLength={100} autoComplete="off"
        onChange={event => { setName(event.target.value); changed('name') }} />
      </FormField>
      <FormField id="service-duration" label="Süre (dakika, zorunlu)" error={fieldErrors.durationMinutes}>
      <Input name="durationMinutes" inputMode="numeric" value={duration} required maxLength={4}
        onChange={event => { setDuration(event.target.value); changed('durationMinutes') }} />
      </FormField>
      <FormField id="service-price" label="Fiyat (TL, zorunlu)" error={fieldErrors.price}
        hint="Ücretsiz hizmet için 0 yazın. En fazla iki ondalık basamak kullanın.">
      <Input name="price" inputMode="decimal" value={price} required maxLength={9} placeholder="Örn. 350,00"
        onChange={event => { setPrice(event.target.value); changed('price') }} />
      </FormField>
      </FormGrid>
    </fieldset>
    <ErrorMessage message={error} />
    {(mustReload || error) && <Button disabled={busy || disabled} onClick={() => { void reload() }}>Güncel kaydı yükle</Button>}
    </section>
    <ButtonGroup className={styles.actionBar}>
      <Button disabled={busy || disabled} onClick={cancel}>Vazgeç</Button>
      <Button type="submit" variant="primary" loading={busy} disabled={mustReload || disabled || (!dirty && original !== null)}>{busy ? 'İşlem sürüyor…' : 'Kaydet'}</Button>
    </ButtonGroup>
  </form>
}

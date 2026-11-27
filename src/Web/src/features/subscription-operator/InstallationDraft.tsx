import { useRef, useState, type FormEvent } from 'react'
import Button from '../../components/ui/Button'
import { Input, Select } from '../../components/ui/Controls'
import FormField from '../../components/ui/FormField'
import { ButtonGroup, Card, PageContainer, PageHeader } from '../../components/ui/Layout'
import {
  codePattern, createDraft, domainPattern, InventoryError, readServerCatalog, readTargetCatalog,
  uncertainDraftMessage, verifyDraft, type DraftField, type DraftInput,
} from './inventoryApi'
import { useCatalog } from './inventoryQueries'
import inventoryStyles from './OperatorInventory.module.css'

type Fields = Record<DraftField, string>
type Errors = Partial<Fields>
const empty: Fields = { displayName: '', code: '', serverId: '', domain: '', subscriptionTargetId: '' }

function suggestCode(name: string) {
  return name.toLocaleLowerCase('tr-TR').replaceAll('ı', 'i').normalize('NFKD').replace(/\p{Mark}/gu, '')
    .replace(/[^a-z0-9]+/g, '-').replace(/^-+/, '').slice(0, 63).replace(/-+$/, '')
}

function normalize(fields: Fields): DraftInput {
  const domain = fields.domain.trim()
  return { displayName: fields.displayName.trim(), code: fields.code.trim().toLowerCase(), serverId: fields.serverId,
    domain: domain ? domain.toLowerCase().replace(/\.$/, '') : null, subscriptionTargetId: fields.subscriptionTargetId || null }
}

function CatalogControls({ catalog, label, optional }: {
  catalog: ReturnType<typeof useCatalog>; label: string; optional?: boolean
}) {
  if (catalog.loading) return <p role="status">{label} yükleniyor…</p>
  if (catalog.error) return <div role="alert" className={inventoryStyles.catalogError}>
    <p>{label} yüklenemedi. {catalog.error.message}{optional && ' Abonelik hedefi eşlemeden devam edebilirsiniz.'}</p>
    <Button size="sm" onClick={catalog.retry}>Yeniden dene</Button>
  </div>
  if (!catalog.items.length) return <p role="status">{optional ? 'Kayıtlı abonelik hedefi yok.' : 'Kayıtlı sunucu yok.'}</p>
  return catalog.hasMore ? <Button size="sm" onClick={catalog.more} aria-label={optional ? 'Daha fazla abonelik hedefi yükle' : 'Daha fazla sunucu yükle'}>Daha fazla yükle</Button> : null
}

export default function InstallationDraft({ active, onExpired, onBusy, onDirty, onCancel, onList, onSaved }: {
  active: boolean
  onExpired: () => void
  onBusy: (value: boolean) => void
  onDirty: (value: boolean) => void
  onCancel: () => void
  onList: () => void
  onSaved: (message: string) => void
}) {
  const servers = useCatalog(readServerCatalog, active, onExpired)
  const targets = useCatalog(readTargetCatalog, active, onExpired)
  const [fields, setFields] = useState(empty)
  const [errors, setErrors] = useState<Errors>({})
  const [message, setMessage] = useState('')
  const [uncertain, setUncertain] = useState<DraftInput | null>(null)
  const [busy, setBusy] = useState<'save' | 'verify' | null>(null)
  const pending = useRef(false)
  const manualCode = useRef(false)
  const feedback = useRef<HTMLDivElement>(null)

  function edit(field: DraftField, value: string) {
    if (field === 'code') manualCode.current = true
    const next = { ...fields, [field]: value }
    if (field === 'displayName' && !manualCode.current) next.code = suggestCode(value)
    setFields(next)
    setErrors(current => ({ ...current, [field]: undefined, ...(field === 'displayName' && !manualCode.current ? { code: undefined } : {}) }))
    onDirty(Object.values(next).some(Boolean))
  }

  function explain(title: string) {
    setMessage(title)
    requestAnimationFrame(() => feedback.current?.focus())
  }

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!active || pending.current || uncertain || !servers.items.length) return
    const input = normalize(fields)
    const invalid: Errors = {}
    if (!input.displayName || input.displayName.length > 160 || /\p{Cc}/u.test(input.displayName)) invalid.displayName = '1–160 karakterlik bir işletme adı girin.'
    if (!codePattern.test(input.code)) invalid.code = 'Tireyi yalnızca karakterlerin arasında kullanabilirsiniz. Geçerli bir işletme kodu girin.'
    if (!servers.items.some(item => item.id === input.serverId)) invalid.serverId = 'Kayıtlı bir sunucu seçin.'
    if (input.domain !== null && (input.domain.length > 253 || !domainPattern.test(input.domain))) invalid.domain = 'Yalnız alan adını girin. Örnek: salon.firmarandevu.com.'
    setErrors(invalid)
    if (Object.keys(invalid).length) { explain('İşaretli alanları kontrol edin.'); return }

    pending.current = true
    onBusy(true)
    setBusy('save')
    setMessage('')
    try {
      await createDraft(input)
      onSaved('İşletme taslağı oluşturuldu.')
    } catch (error) {
      const problem = error instanceof InventoryError ? error : new InventoryError('uncertain')
      if (problem.kind === 'uncertain') setUncertain(input)
      if (problem.field) setErrors({ [problem.field]: problem.message })
      explain(problem.field ? 'İşaretli alanı kontrol edin.' : problem.message)
      if (problem.kind === 'session') onExpired()
    } finally {
      pending.current = false
      onBusy(false)
      setBusy(null)
    }
  }

  async function verify() {
    if (!active || !uncertain || pending.current) return
    pending.current = true
    onBusy(true)
    setBusy('verify')
    try {
      const result = await verifyDraft(uncertain, AbortSignal.timeout(15000))
      if (result === 'match') onSaved('Aynı kod ve bilgilerle eşleşen işletme kaydı doğrulandı.')
      else explain(result === 'different' ? 'Bu kodla farklı bilgiler içeren bir kayıt bulundu. Önceki işlemin sonucu belirsiz.'
        : 'Kontrol edilen sayfalarda kayıt bulunamadı. İşlemin sonucu hâlâ belirsiz.')
    } catch (error) {
      explain(error instanceof InventoryError ? error.message : uncertainDraftMessage)
      if (error instanceof InventoryError && error.kind === 'session') onExpired()
    } finally {
      pending.current = false
      onBusy(false)
      setBusy(null)
    }
  }

  return <main>
    <PageContainer className={inventoryStyles.inventoryFormPage}>
      <Button variant="ghost" className={inventoryStyles.inventoryBack} disabled={!!busy} onClick={onList}>İşletmelere dön</Button>
      <PageHeader title="Yeni işletme taslağı" description="İşletmenin temel bilgilerini girip kayıtlı bir sunucu seçin." />
      <Card className={inventoryStyles.inventoryFormCard} aria-label="İşletme taslağı bilgileri">
        <form noValidate onSubmit={event => void submit(event)} aria-busy={!!busy || undefined}>
          {(message || uncertain) && <div className={`${inventoryStyles.inventoryMessage} ${inventoryStyles.error}`} role="alert" tabIndex={-1} ref={feedback}>
            <strong>{uncertain ? uncertainDraftMessage : message}</strong>
            {uncertain && message !== uncertainDraftMessage && <p>{message}</p>}
            {Object.values(errors).some(Boolean) && <ul>{Object.entries(errors).map(([field, problem]) => problem && <li key={field}>
              <button type="button" className={inventoryStyles.inventoryTextAction} onClick={() => document.getElementById(`draft-${field}`)?.focus()}>{problem}</button>
            </li>)}</ul>}
          </div>}
          <fieldset disabled={!!busy || !!uncertain}>
            <legend>İşletme bilgileri</legend>
            <p className={inventoryStyles.inventoryFieldNote}>İsteğe bağlı olarak belirtilenler dışındaki alanlar zorunludur.</p>
            <div className={inventoryStyles.inventoryFormGrid}>
              <FormField id="draft-displayName" label="İşletme adı" error={errors.displayName}>
                <Input required maxLength={160} value={fields.displayName} onChange={event => edit('displayName', event.target.value)} />
              </FormField>
              <FormField id="draft-code" label="İşletme kodu" hint="En fazla 63 karakter. İngilizce harf, rakam ve tire kullanabilirsiniz." error={errors.code}>
                <Input required maxLength={63} spellCheck={false} autoCapitalize="none" value={fields.code} onChange={event => edit('code', event.target.value)} />
              </FormField>
              <FormField id="draft-domain" label={<>Alan adı <span className={inventoryStyles.inventoryOptional}>İsteğe bağlı</span></>}
                hint="Örnek: salon.firmarandevu.com" error={errors.domain}>
                <Input maxLength={254} spellCheck={false} autoCapitalize="none" value={fields.domain} onChange={event => edit('domain', event.target.value)} />
              </FormField>
            </div>
          </fieldset>
          <fieldset disabled={!!busy || !!uncertain}>
            <legend>Sunucu ve abonelik</legend>
            <div className={inventoryStyles.inventoryFormGrid}>
              <div>
                <FormField id="draft-serverId" label="Sunucu" error={errors.serverId}>
                  <Select required disabled={!servers.items.length} value={fields.serverId} onChange={event => edit('serverId', event.target.value)}>
                    <option value="">Sunucu seçin</option>
                    {servers.items.map(server => <option key={server.id} value={server.id}>{server.name}</option>)}
                  </Select>
                </FormField>
                <CatalogControls catalog={servers} label="Sunucu kataloğu" />
              </div>
              <div>
                <FormField id="draft-subscriptionTargetId" label={<>Mevcut abonelik hedefi <span className={inventoryStyles.inventoryOptional}>İsteğe bağlı</span></>} error={errors.subscriptionTargetId}>
                  <Select value={fields.subscriptionTargetId} onChange={event => edit('subscriptionTargetId', event.target.value)}>
                    <option value="">Eşleme yapma</option>
                    {targets.items.map(target => <option key={target.id} value={target.id}>{target.name} · {target.id}</option>)}
                  </Select>
                </FormField>
                <CatalogControls catalog={targets} label="Abonelik hedefleri" optional />
              </div>
            </div>
          </fieldset>
          <footer className={inventoryStyles.inventoryFormFooter}>
            <p>Bu işlem yalnızca merkezi işletme kaydını oluşturur. Sunucu kurulumu henüz başlatılmaz.</p>
            <ButtonGroup>
              {uncertain ? <>
                <Button variant="primary" loading={busy === 'verify'} onClick={() => void verify()}>İşletme kodunu kontrol et</Button>
                <Button disabled={!!busy} onClick={onList}>Listeyi aç</Button>
                <Button disabled={!!busy} onClick={onCancel}>Belirsiz işlemi kapat</Button>
              </> : <>
                <Button type="submit" variant="primary" loading={busy === 'save'} disabled={!servers.items.length}>
                  {busy === 'save' ? 'Taslak oluşturuluyor…' : 'Taslak oluştur'}
                </Button>
                <Button disabled={!!busy} onClick={onCancel}>Vazgeç</Button>
              </>}
            </ButtonGroup>
          </footer>
        </form>
      </Card>
    </PageContainer>
  </main>
}

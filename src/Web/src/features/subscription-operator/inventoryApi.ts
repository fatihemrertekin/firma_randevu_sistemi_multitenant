import { postWithCsrf, RequestVerificationError } from '../../app/api'

export type CatalogItem = { id: string; name: string }
type RecordDto = { id: string; code: string; displayName: string; version: string; createdAt: string; updatedAt: string }
export type Server = RecordDto & { coolifyServerUuid: string | null; enabledForProvisioning: boolean }
export type DraftInput = { code: string; displayName: string; serverId: string; domain: string | null; subscriptionTargetId: string | null }
const installationStatuses = ['Draft', 'Provisioning', 'ReadyForActivation', 'Active', 'Maintenance', 'Suspended', 'Archived', 'Failed'] as const
export type Installation = RecordDto & DraftInput & { status: typeof installationStatuses[number]; routingMode?: 'Domain' | 'CentralPath'; onboardingAvailable?: boolean; lifecycleAvailable?: boolean }
type OnboardingEvent = { operatorId: string; outcome: 'Provision' | 'Started' | 'Prepared' | 'NeedsReview' | 'OwnerIssued' | 'OwnerReady' | 'Activate' | 'Activated'; occurredAt: string; correlationId: string }
export type OnboardingStatus = { status: Installation['status']; version: string; routingRevision: number; events: OnboardingEvent[] }
export type LifecycleChange = { action: 'suspend' | 'reactivate'; operationId: string; version: string; reason: string; confirmed: boolean }
type LifecycleEvent = { operationId: string; operatorId: string; outcome: 'Suspended' | 'Reactivated'; reason: string; occurredAt: string }
export type LifecycleState = { status: Installation['status']; version: string; events: LifecycleEvent[] }
export type InventoryPage<T> = { page: number; pageSize: number; hasMore: boolean; items: T[] }
export type DraftField = keyof DraftInput

const connectionStatuses = ['Unconfigured', 'Verified', 'TokenRejected', 'Forbidden', 'NotFound', 'RateLimited',
  'Busy', 'Timeout', 'Unavailable', 'UpstreamError', 'Incompatible'] as const
type ConnectionStatus = typeof connectionStatuses[number]
export type ServerConnection = { serverId: string; status: ConnectionStatus; checkedAt: string; coolifyVersion: string | null }

function isConnectionStatus(value: unknown): value is ConnectionStatus {
  return connectionStatuses.some(status => status === value)
}

export const uncertainDraftMessage = 'İşlemin sonucu doğrulanamadı. Yeniden göndermeden önce işletme kayıtlarını kontrol edin.'
export const codePattern = /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/
export const domainPattern = /^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z](?:[a-z0-9-]{0,61}[a-z0-9])?$/
const targetPattern = /^[a-z0-9][a-z0-9._-]{0,79}$/i
const uuid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null
const text = (value: unknown, max: number): value is string => typeof value === 'string' && value.length > 0 && value.length <= max
const matches = (value: unknown, pattern: RegExp): value is string => typeof value === 'string' && pattern.test(value)
const instant = (value: unknown): value is string => matches(value, /^\d{4}-\d{2}-\d{2}T.*(?:Z|[+-]\d\d:\d\d)$/) && Number.isFinite(Date.parse(value))

function base(value: unknown): value is RecordDto & Record<string, unknown> {
  return object(value) && matches(value.id, uuid) && matches(value.code, codePattern) && text(value.displayName, 160) &&
    matches(value.version, uuid) && instant(value.createdAt) && instant(value.updatedAt)
}
const isServer = (value: unknown): value is Server => base(value) &&
  (value.coolifyServerUuid === null || matches(value.coolifyServerUuid, /^[a-z0-9][a-z0-9-]{0,79}$/i)) &&
  typeof value.enabledForProvisioning === 'boolean'
const isInstallation = (value: unknown): value is Installation => base(value) && installationStatuses.some(status => status === value.status) &&
  matches(value.serverId, uuid) && (value.domain === null || text(value.domain, 253) && domainPattern.test(value.domain)) &&
  (value.routingMode === undefined || value.routingMode === 'Domain' || value.routingMode === 'CentralPath') &&
  (value.status !== 'Active' || value.domain !== null || value.routingMode === 'CentralPath') &&
  (value.subscriptionTargetId === null || matches(value.subscriptionTargetId, targetPattern)) &&
  (value.onboardingAvailable === undefined || typeof value.onboardingAvailable === 'boolean') &&
  (value.lifecycleAvailable === undefined || typeof value.lifecycleAvailable === 'boolean')
const isTarget = (value: unknown): value is CatalogItem => object(value) && matches(value.id, targetPattern) && text(value.name, 160)

type Failure = 'validation' | 'session' | 'forbidden' | 'missing' | 'conflict' | 'limited' | 'unavailable' | 'network' | 'invalid' | 'uncertain'
const messages: Record<Failure, string> = {
  validation: 'Bilgiler doğrulanamadı. Alanları kontrol edin.',
  session: 'Oturumunuz sona erdi. Yeniden giriş yapın.',
  forbidden: 'Bu işlem için operatör yetkiniz doğrulanamadı.',
  missing: 'Envanter bu kurulumda erişilebilir değil. Abonelik ve ödemeleri kullanmaya devam edebilirsiniz.',
  conflict: 'Kayıt mevcut bir işletmeyle çakışıyor.',
  limited: 'Çok fazla istek gönderildi. Biraz bekleyip tekrar deneyin.',
  unavailable: 'Envantere şu anda erişilemiyor. Biraz sonra yeniden deneyin.',
  network: 'Envanter bağlantısı kurulamadı. Bağlantıyı kontrol edin.',
  invalid: 'Sunucu yanıtı doğrulanamadı. Yeniden deneyin.',
  uncertain: uncertainDraftMessage,
}

export class InventoryError extends Error {
  constructor(readonly kind: Failure, message = messages[kind], readonly field?: DraftField, readonly retryAt?: number) { super(message) }
}

async function responseError(response: Response) {
  switch (response.status) {
    case 400:
    case 409: {
      const body: unknown = await response.json().catch(() => null)
      const title = object(body) ? body.title : undefined
      if (response.status === 409) {
        if (title === 'İşletme kodu zaten kayıtlı.') return new InventoryError('conflict', title, 'code')
        if (title === 'Alan adı zaten kayıtlı.') return new InventoryError('conflict', title, 'domain')
        if (title === 'Abonelik hedefi zaten eşlenmiş.') return new InventoryError('conflict', title, 'subscriptionTargetId')
        return new InventoryError('conflict')
      }
      if (title === 'Güvenlik doğrulaması başarısız.') return new InventoryError('validation', 'Güvenlik doğrulaması başarısız. Kayıt gönderimini yeniden başlatın.')
      if (title === 'Kayıtlı bir sunucu seçin.') return new InventoryError('validation', title, 'serverId')
      if (title === 'Abonelik hedefi yapılandırılmış olmalıdır.') return new InventoryError('validation', 'Kayıtlı bir abonelik hedefi seçin.', 'subscriptionTargetId')
      return new InventoryError('validation')
    }
    case 401: return new InventoryError('session')
    case 403: return new InventoryError('forbidden')
    case 404: return new InventoryError('missing')
    case 429: {
      const retry = response.headers.get('Retry-After')
      const at = retry && /^\d+$/.test(retry) ? Date.now() + Number(retry) * 1000 : retry ? Date.parse(retry) : NaN
      const retryAt = Number.isFinite(new Date(at).getTime()) ? at : undefined
      return new InventoryError('limited', retryAt && retryAt > Date.now()
        ? `İstek sınırına ulaşıldı. ${new Intl.DateTimeFormat('tr-TR', { timeStyle: 'medium', timeZone: 'Europe/Istanbul' }).format(retryAt)} sonrasında yeniden deneyin.`
        : undefined, undefined, retryAt)
    }
    default: return new InventoryError('unavailable')
  }
}

async function read(path: string, signal: AbortSignal): Promise<unknown> {
  let response: Response
  try { response = await fetch(path, { cache: 'no-store', signal }) }
  catch { throw new InventoryError('network') }
  if (!response.ok) throw await responseError(response)
  return response.json().catch(() => { throw new InventoryError('invalid') })
}

async function inventoryPage<T extends { id: string }>(path: string, isItem: (value: unknown) => value is T,
  page: number, pageSize: number, signal: AbortSignal): Promise<InventoryPage<T>> {
  const value = await read(`/api/control/${path}?page=${page}&pageSize=${pageSize}`, signal)
  if (!object(value) || value.page !== page || value.pageSize !== pageSize || typeof value.hasMore !== 'boolean' ||
    !Array.isArray(value.items) || value.items.length > pageSize || value.hasMore && value.items.length !== pageSize ||
    !value.items.every(isItem) || new Set(value.items.map(row => row.id)).size !== value.items.length) throw new InventoryError('invalid')
  return { page, pageSize, hasMore: value.hasMore, items: value.items }
}

export const readServers = (page: number, pageSize: number, signal: AbortSignal) => inventoryPage('servers', isServer, page, pageSize, signal)
export const readInstallations = (page: number, pageSize: number, signal: AbortSignal) => inventoryPage('installations', isInstallation, page, pageSize, signal)

const onboardingEvents = ['Provision', 'Started', 'Prepared', 'NeedsReview', 'OwnerIssued', 'OwnerReady', 'Activate', 'Activated']
const isOnboardingEvent = (value: unknown): value is OnboardingEvent => object(value) && matches(value.operatorId, uuid) &&
  typeof value.outcome === 'string' && onboardingEvents.includes(value.outcome) && instant(value.occurredAt) && matches(value.correlationId, uuid)

export async function readOnboarding(id: string, signal: AbortSignal): Promise<OnboardingStatus> {
  const value = await read(`/api/control/installations/${id}/onboarding`, signal)
  if (!object(value) || !installationStatuses.some(status => status === value.status) || !matches(value.version, uuid) ||
    typeof value.routingRevision !== 'number' || !Number.isSafeInteger(value.routingRevision) || value.routingRevision < 0 ||
    !Array.isArray(value.events) || !value.events.every(isOnboardingEvent)) throw new InventoryError('invalid')
  return value as OnboardingStatus
}

export async function requestOnboarding(id: string, action: 'provision' | 'activate', operationId: string, version: string) {
  let response: Response
  try { response = await postWithCsrf(`/api/control/installations/${id}/onboarding/${action}`, { operationId, version }) }
  catch { throw new InventoryError('uncertain', 'İşlem sonucu alınamadı. Yeniden göndermeden önce kurulum kaydını yenileyin.') }
  if (!response.ok) throw await responseError(response)
  if (response.status !== 202) throw new InventoryError('invalid')
}

export async function readLifecycle(id: string, signal: AbortSignal): Promise<LifecycleState> {
  const value = await read(`/api/control/installations/${id}/lifecycle`, signal)
  if (!object(value) || !installationStatuses.some(status => status === value.status) || !matches(value.version, uuid) ||
    !Array.isArray(value.events) || value.events.length > 20 || !value.events.every(event => object(event) &&
      matches(event.operationId, uuid) && matches(event.operatorId, uuid) && instant(event.occurredAt) &&
      (event.outcome === 'Suspended' || event.outcome === 'Reactivated') && text(event.reason, 300))) throw new InventoryError('invalid')
  return value as LifecycleState
}

export async function changeLifecycle(id: string, change: LifecycleChange) {
  const { action, ...input } = change
  let response: Response
  try { response = await postWithCsrf(`/api/control/installations/${id}/lifecycle/${action}`, input) }
  catch (error) {
    if (error instanceof RequestVerificationError) throw new InventoryError('validation', error.message)
    throw new InventoryError('uncertain', 'İşlem sonucu alınamadı. Aynı işlem kimliğiyle yeniden deneyin.')
  }
  if (response.status === 409) throw new InventoryError('conflict', 'İşletme durumu değişti. Kaydı yenileyin.')
  if (response.status >= 500) throw new InventoryError('uncertain', 'İşlem doğrulanamadı. Kaydı kontrol edin veya aynı işlemle yeniden deneyin.')
  if (!response.ok) throw await responseError(response)
  if (response.status !== 204) throw new InventoryError('uncertain')
}

export async function readServerConnection(serverId: string, signal: AbortSignal): Promise<ServerConnection> {
  if (!uuid.test(serverId)) throw new InventoryError('invalid')
  const value = await read(`/api/control/servers/${serverId}/connection`, signal)
  if (!object(value) || value.serverId !== serverId || !isConnectionStatus(value.status) || !instant(value.checkedAt) ||
    (value.status === 'Verified' ? !matches(value.coolifyVersion, /^\d{1,3}\.\d{1,3}\.\d{1,3}$/) : value.coolifyVersion !== null)) {
    throw new InventoryError('invalid')
  }
  return { serverId, status: value.status, checkedAt: value.checkedAt, coolifyVersion: value.coolifyVersion as string | null }
}

export async function readTargetCatalog(page: number, signal: AbortSignal): Promise<InventoryPage<CatalogItem>> {
  const pageSize = 12
  const value = await read(`/api/targets?includeSummary=false&page=${page}`, signal)
  if (!object(value) || value.page !== page || typeof value.total !== 'number' || !Number.isSafeInteger(value.total) ||
    value.total < 0 || !Array.isArray(value.items) || value.items.length !== Math.max(0, Math.min(pageSize, value.total - (page - 1) * pageSize)) ||
    !value.items.every(isTarget) || new Set(value.items.map(row => row.id)).size !== value.items.length) throw new InventoryError('invalid')
  return { page, pageSize, hasMore: page * pageSize < value.total, items: value.items.map(row => ({ id: row.id, name: row.name })) }
}

export const readServerCatalog = (page: number, signal: AbortSignal) => readServers(page, 50, signal).then(result => ({
  ...result, items: result.items.map(server => ({ id: server.id, name: server.displayName })),
}))

export function sameDraft(row: Installation, input: DraftInput) {
  return row.code === input.code && row.displayName === input.displayName && row.serverId === input.serverId &&
    row.domain === input.domain && row.subscriptionTargetId === input.subscriptionTargetId
}

export async function createDraft(input: DraftInput) {
  let response: Response
  try { response = await postWithCsrf('/api/control/installations', input) }
  catch (error) {
    if (error instanceof RequestVerificationError) throw new InventoryError('validation', error.message)
    throw new InventoryError('uncertain')
  }
  if ([400, 401, 403, 404, 409, 429].includes(response.status)) throw await responseError(response)
  if (response.status !== 201) throw new InventoryError('uncertain')
  const value: unknown = await response.json().catch(() => null)
  if (!isInstallation(value) || value.status !== 'Draft' || value.routingMode === 'CentralPath' || !sameDraft(value, input)) throw new InventoryError('uncertain')
  return value
}

export async function verifyDraft(input: DraftInput, signal: AbortSignal): Promise<'match' | 'different' | 'unknown'> {
  for (let page = 1; page <= 8; page++) {
    const result = await readInstallations(page, 50, signal)
    const row = result.items.find(installation => installation.code === input.code)
    if (row) return sameDraft(row, input) ? 'match' : 'different'
    if (!result.hasMore) break
  }
  return 'unknown'
}

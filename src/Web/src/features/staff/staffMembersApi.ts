export type StaffChoice = { id: string; name: string; isActive: boolean }
export type StaffMember = StaffChoice & { version: string }
import { isPageMetadata, type PageMetadata } from '../../app/pageMetadata'
export type StaffMemberPage = PageMetadata & { items: StaffMember[] }
export type StaffPost = (path: string, body: object, signal?: AbortSignal) => Promise<Response>

export class MemberRequestError extends Error {
  constructor(public status: number, message = memberFailure(status)) { super(message) }
}
export function memberFailure(status: number) {
  if (status === 400) return 'İstek doğrulanamadı. Bilgilerinizi koruyarak yeniden deneyin.'
  if (status === 401) return 'Oturumunuz sona erdi. Yeniden giriş yapın.'
  if (status === 403) return 'Bu işlem için yetkiniz yok.'
  if (status === 404) return 'Personel kaydı bulunamadı. Listeyi yenileyin.'
  if (status === 409) return 'Personel kaydı değişti. Güncel kaydı yükleyip yeniden düzenleyin.'
  if (status === 429) return 'Çok sık denendi. Bir süre bekleyip yeniden deneyin.'
  return 'Sonuç doğrulanamadı. Güncel kaydı veya listeyi yükleyerek kontrol edin.'
}
export function isStaffChoice(value: unknown): value is StaffChoice {
  return typeof value === 'object' && value !== null &&
    'id' in value && typeof value.id === 'string' && 'name' in value && typeof value.name === 'string' &&
    'isActive' in value && typeof value.isActive === 'boolean'
}
export function isMember(value: unknown): value is StaffMember {
  return isStaffChoice(value) && 'version' in value && typeof value.version === 'string'
}
export async function readStaffFilterPage(response: Response): Promise<PageMetadata & { items: StaffChoice[] }> {
  if (!response.ok) throw new MemberRequestError(response.status)
  const value: unknown = await response.json()
  if (!isPageMetadata(value) || !('items' in value) || !Array.isArray(value.items) ||
      !value.items.every(isStaffChoice) || value.items.length > value.pageSize) throw new MemberRequestError(500)
  return { ...value, items: value.items }
}
export async function readMember(response: Response): Promise<StaffMember> {
  if (!response.ok) throw new MemberRequestError(response.status)
  const value: unknown = await response.json()
  if (!isMember(value)) throw new MemberRequestError(500)
  return value
}
export async function readMemberPage(response: Response): Promise<StaffMemberPage> {
  if (!response.ok) throw new MemberRequestError(response.status)
  const value: unknown = await response.json()
  if (typeof value !== 'object' || value === null || !('items' in value) || !Array.isArray(value.items) ||
    !value.items.every(isMember) ||
    !isPageMetadata(value) || value.items.length > value.pageSize) throw new MemberRequestError(500, 'Liste yanıtı doğrulanamadı. Yeniden yükleyin.')
  return { items: value.items, page: value.page, hasMore: value.hasMore, pageSize: value.pageSize, totalCount: value.totalCount }
}

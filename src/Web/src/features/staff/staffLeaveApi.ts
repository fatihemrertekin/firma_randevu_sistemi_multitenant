import { retrySeconds, validHour } from '../../app/weeklyHoursApi'
import { businessDay, formatTime, isDay, isId, nextDay } from '../appointments/appointmentsApi'

export const leavePageSize = 20
const timeZone = 'Europe/Istanbul'
const offset = new Intl.DateTimeFormat('en', { timeZone, timeZoneName: 'longOffset' })
const monthLabel = new Intl.DateTimeFormat('tr-TR', { timeZone, month: 'long', year: 'numeric' })
const dayLabel = new Intl.DateTimeFormat('tr-TR', { timeZone, dateStyle: 'long' })
const minute = new Intl.DateTimeFormat('en-GB', { timeZone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
const dayMs = 86_400_000

export type StaffLeaveRecord = { id: string; startsAt: string; endsAt: string; isRemoved: boolean }
export type LeaveDraft = { mode: 'full' | 'hours'; startDate: string; endDate: string; startTime: string; endTime: string }
type Field = Exclude<keyof LeaveDraft, 'mode'>
type Range = { startsAt: string; endsAt: string }
type LeavePage = { version: string; items: StaffLeaveRecord[]; hasNextPage: boolean }

function localInstant(day: string, time: string) {
  const wall = Date.parse(`${day}T${time}:00Z`)
  // Offsets on both sides also detect ambiguous or missing historical local times.
  const offsets = new Set([-dayMs, 0, dayMs].map(delta =>
    offset.formatToParts(wall + delta).find(part => part.type === 'timeZoneName')?.value))
  const matches = [...offsets].map(value => {
    const fix = value === 'GMT' ? '+00:00' : value?.slice(3)
    return new Date(`${day}T${time}:00${fix ?? ''}`)
  }).filter(value => Number.isFinite(value.getTime()) && businessDay(value) === day && minute.format(value) === time)
  return matches.length === 1 ? matches[0].toISOString() : null
}

export function leaveRange(draft: LeaveDraft): Range | { field: Field; message: string } {
  const full = draft.mode === 'full'
  if (!isDay(draft.startDate)) return { field: 'startDate', message: 'Geçerli bir başlangıç tarihi seçin.' }
  if (!isDay(draft.endDate)) return { field: 'endDate', message: 'Geçerli bir bitiş tarihi seçin.' }
  if (draft.endDate < draft.startDate) return { field: 'endDate', message: 'Bitiş tarihi başlangıçtan önce olamaz.' }
  if (!full && !validHour(draft.startTime)) return { field: 'startTime', message: 'Geçerli bir başlangıç saati girin.' }
  if (!full && !validHour(draft.endTime)) return { field: 'endTime', message: 'Geçerli bir bitiş saati girin.' }
  const endDay = full ? nextDay(draft.endDate, 1) : draft.endDate
  if (full && endDay === draft.endDate) return { field: 'endDate', message: 'Daha erken bir son izin günü seçin.' }
  const startsAt = localInstant(draft.startDate, full ? '00:00' : draft.startTime)
  const endsAt = localInstant(endDay, full ? '00:00' : draft.endTime)
  if (!startsAt) return { field: full ? 'startDate' : 'startTime', message: 'Başlangıç Türkiye saatine göre geçerli ve tek bir zamanı göstermeli.' }
  if (!endsAt) return { field: full ? 'endDate' : 'endTime', message: 'Bitiş Türkiye saatine göre geçerli ve tek bir zamanı göstermeli.' }
  if (endsAt <= startsAt) return { field: full ? 'endDate' : 'endTime', message: 'Bitiş, başlangıçtan sonra olmalı.' }
  if (Date.parse(endsAt) - Date.parse(startsAt) > 366 * dayMs) return { field: 'endDate', message: 'İzin en fazla 366 gün sürebilir.' }
  return { startsAt, endsAt }
}

export function shiftLeaveMonth(month: string, steps: number) {
  const shifted = new Date(month + 'T12:00:00Z')
  shifted.setUTCMonth(shifted.getUTCMonth() + steps)
  const day = shifted.toISOString().slice(0, 10)
  return isDay(day) && day < '9999-12-01' && day > '0001-01-01' ? day : month
}

export function leaveMonthLabel(month: string) {
  return monthLabel.format(new Date(month + 'T12:00:00Z'))
}

export function leavePagePath(path: string, month: string, page: number) {
  const from = localInstant(month, '00:00')
  const to = localInstant(month === '9999-11-01' ? '9999-12-01' : shiftLeaveMonth(month, 1), '00:00')
  if (!from || !to) throw new Error('leave-month')
  return path + '?' + new URLSearchParams({ from, to, page: String(page), pageSize: String(leavePageSize) })
}

export function draftFromLeave(record: StaffLeaveRecord): LeaveDraft {
  const startDate = businessDay(new Date(record.startsAt)), endDate = businessDay(new Date(record.endsAt))
  const startTime = minute.format(new Date(record.startsAt)), endTime = minute.format(new Date(record.endsAt))
  const full = startTime === '00:00' && endTime === '00:00' && endDate > startDate
  return { mode: full ? 'full' : 'hours', startDate, endDate: full ? nextDay(endDate, -1) : endDate, startTime, endTime }
}

export function describeLeave(record: StaffLeaveRecord) {
  const draft = draftFromLeave(record)
  const start = dayLabel.format(new Date(draft.startDate + 'T12:00:00Z'))
  const end = dayLabel.format(new Date(draft.endDate + 'T12:00:00Z'))
  const dates = start === end ? start : `${start} – ${end}`
  const hours = `${formatTime(record.startsAt)}–${formatTime(record.endsAt)}`
  return { dates, hours: draft.mode === 'full' ? 'Tam gün' : hours }
}

const object = (value: unknown): value is Record<string, unknown> => value !== null && typeof value === 'object'
const timestamp = (value: unknown): value is string => typeof value === 'string' &&
  /(?:Z|[+-]\d{2}:\d{2})$/u.test(value) && Number.isFinite(Date.parse(value))
function isLeave(value: unknown): value is StaffLeaveRecord {
  return object(value) && isId(value.id) && timestamp(value.startsAt) && timestamp(value.endsAt) &&
    Date.parse(value.startsAt) < Date.parse(value.endsAt) && typeof value.isRemoved === 'boolean'
}

export class LeaveRequestError extends Error {
  constructor(public status: number, public code = '', public retryAfter = 0) { super('leave-request') }
}

async function readBody(response: Response) {
  if (!response.ok) {
    const body: unknown = await response.json().catch(() => null)
    const code = object(body) && typeof body.code === 'string' ? body.code
      : object(body) && body.title === 'İzin başka bir izinle kesişiyor.' ? 'leave_overlap' : ''
    throw new LeaveRequestError(response.status, code, response.status === 429 ? retrySeconds(response) : 0)
  }
  const body: unknown = await response.json()
  if (!object(body) || body.timeZone !== timeZone || !isId(body.version)) throw new Error('leave-response')
  return { data: body, version: body.version }
}

export async function readLeavePage(response: Response): Promise<LeavePage> {
  const { data, version } = await readBody(response)
  if (!Array.isArray(data.items) || data.items.length > leavePageSize || !data.items.every(isLeave) ||
    data.items.some(item => item.isRemoved) || typeof data.hasNextPage !== 'boolean') throw new Error('leave-page')
  return { version, items: data.items, hasNextPage: data.hasNextPage }
}

export async function readSavedLeave(response: Response, id: string, remove: boolean) {
  const { data } = await readBody(response)
  if (!isLeave(data.leave) || data.leave.id !== id || data.leave.isRemoved !== remove) throw new Error('leave-result')
  return data.leave
}

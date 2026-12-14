import { matchPath } from 'react-router'
import type { Account } from './api'
import type { StaffPermission } from '../features/staff/staffPermissions'

export const sectionPaths = {
  appointments: '/yonetim/randevular',
  business: '/yonetim/isletme', hours: '/yonetim/isletme/saatler',
  bookingPolicy: '/yonetim/rezervasyon-ayarlari',
  whatsapp: '/yonetim/isletme/whatsapp-hatirlatmalari',
  personnel: '/yonetim/personel', services: '/yonetim/hizmetler',
  subscription: '/yonetim/abonelik',
  access: '/yonetim/calisan-erisimleri', security: '/yonetim/hesap', audit: '/yonetim/degisiklik-kayitlari',
} as const
export type Section = keyof typeof sectionPaths
const personnelTasks = { hizmetler: 'services', saatler: 'hours', izinler: 'leave' } as const
export type PersonnelTask = 'information' | (typeof personnelTasks)[keyof typeof personnelTasks]
export const authPaths = {
  login: '/giris', reset: '/parola-yenile', resetCode: '/parola-yenile/kod',
  staffReset: '/calisan/parola-yenile', invitation: '/calisan/davet-kabul', verify: '/eposta-dogrula',
} as const
export type AuthPage = keyof typeof authPaths
export type ManagementRoute = { kind: 'management'; section: Section; create?: boolean; id?: string; task?: PersonnelTask; move?: boolean; edit?: boolean }
export type AppRoute = ManagementRoute | { kind: 'auth'; page: AuthPage } | { kind: 'home' } | { kind: 'missing' }

export function resolveRoute(pathname: string): AppRoute {
  const path = pathname.replace(/\/$/, '') || '/'
  if (path === '/' || path === '/yonetim') return { kind: 'home' }
  for (const [page, value] of Object.entries(authPaths)) {
    if (path === value) return { kind: 'auth', page: page as AuthPage }
  }
  for (const [section, value] of Object.entries(sectionPaths)) {
    if (path === value) return { kind: 'management', section: section as Section }
  }
  if (path === sectionPaths.personnel + '/yeni') return { kind: 'management', section: 'personnel', create: true }
  if (path === sectionPaths.services + '/yeni') return { kind: 'management', section: 'services', create: true }
  if (path === sectionPaths.appointments + '/yeni') return { kind: 'management', section: 'appointments', create: true }
  const appointment = matchPath('/yonetim/randevular/:id/:action?', path)
  if (appointment?.params.id && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/iu.test(appointment.params.id) &&
      (!appointment.params.action || appointment.params.action === 'tasi')) return {
    kind: 'management', section: 'appointments', id: appointment.params.id, move: appointment.params.action === 'tasi',
  }
  const personnel = matchPath('/yonetim/personel/:id/:task?', path)
  if (personnel?.params.id && /^[a-zA-Z0-9-]+$/.test(personnel.params.id)) {
    const task = personnel.params.task
    if (task === undefined || task === 'hizmetler' || task === 'saatler' || task === 'izinler') return {
      kind: 'management', section: 'personnel', id: personnel.params.id,
      task: task === undefined ? 'information' : personnelTasks[task],
    }
  }
  const service = matchPath('/yonetim/hizmetler/:id/:action?', path)
  if (service?.params.id && /^[a-zA-Z0-9-]+$/.test(service.params.id) &&
      (!service.params.action || service.params.action === 'duzenle')) {
    return { kind: 'management', section: 'services', id: service.params.id, edit: service.params.action === 'duzenle' }
  }
  return { kind: 'missing' }
}

const staffReads: Partial<Record<Section, StaffPermission>> = {
  appointments: 'AppointmentRead', personnel: 'PersonnelRead', services: 'ServiceRead',
}

export function canViewManagementSection(account: Account, section: Section) {
  if (section === 'security') return true
  if (!account.mfaEnabled) return false
  if (account.ownerAccess && !account.staffAccess) return true
  const permission = staffReads[section]
  return account.staffAccess && !account.ownerAccess && !!permission && account.staffPermissions?.includes(permission) === true
}

export function canOpenManagementRoute(account: Account, route: ManagementRoute) {
  if (!canViewManagementSection(account, route.section)) return false
  if (!account.staffAccess) return true
  if (route.section === 'personnel' && route.task === 'leave') return false
  if (route.section === 'appointments' && route.create) return canCreateAppointment(account)
  if (route.section === 'appointments' && route.move) return account.staffPermissions?.some(permission =>
    permission === 'AppointmentReschedule' || permission === 'AppointmentReassign') === true
  return !(route.create || route.move || route.edit)
}

export function canCreateAppointment(account: Account) {
  return canViewManagementSection(account, 'appointments') &&
    (!account.staffAccess || account.staffPermissions?.includes('AppointmentCreate') === true)
}

export function managementHome(account: Account | null) {
  if (account?.mfaEnabled && account.ownerAccess && !account.staffAccess) return sectionPaths.business
  const section = account && (['appointments', 'personnel', 'services'] as const)
    .find(item => canViewManagementSection(account, item))
  return section ? sectionPaths[section] : sectionPaths.security
}

export function personnelPath(id: string, task: PersonnelTask = 'information') {
  const suffix = Object.entries(personnelTasks).find(([, value]) => value === task)?.[0]
  return `${sectionPaths.personnel}/${encodeURIComponent(id)}${suffix ? '/' + suffix : ''}`
}
export function readPage(search: string, key = 'sayfa') {
  const value = new URLSearchParams(search).get(key)
  return value && /^[1-9]\d{0,4}$/.test(value) && Number(value) <= 10000 ? Number(value) : 1
}
export function readPageSize(search: string, fallback = 20, key = 'boyut') {
  const value = Number(new URLSearchParams(search).get(key))
  return [10, 20, 50].includes(value) ? value : fallback
}
export function pageSearch(page: number, pageSize = 20) {
  const query = new URLSearchParams()
  if (page > 1) query.set('sayfa', String(page))
  if (pageSize !== 20) query.set('boyut', String(pageSize))
  return query.size ? `?${query}` : ''
}
export function safeReturnPath(value: string | null) {
  if (!value || !value.startsWith('/') || value.startsWith('//') || value.includes('\\')) return null
  const [pathname, search = ''] = value.split('?')
  const route = resolveRoute(pathname)
  if (route.kind !== 'management') return null
  const query = new URLSearchParams(pageSearch(readPage('?' + search), readPageSize('?' + search)))
  if (route.task === 'services') {
    const page = readPage('?' + search, 'hizmetSayfa'), size = readPageSize('?' + search, 10, 'hizmetBoyut')
    if (page > 1) query.set('hizmetSayfa', String(page))
    if (size !== 10) query.set('hizmetBoyut', String(size))
  }
  if (route.section === 'appointments') {
    const source = new URLSearchParams(search), day = source.get('tarih'), staff = source.get('calisan')
    if (source.get('gorunum') === 'hafta') {
      query.set('gorunum', 'hafta')
      query.delete('boyut')
      const size = readPageSize('?' + search, 10)
      if (size !== 10) query.set('boyut', String(size))
    }
    if (day && /^\d{4}-\d{2}-\d{2}$/u.test(day)) query.set('tarih', day)
    if (staff && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/iu.test(staff)) query.set('calisan', staff)
  }
  return pathname + (query.size ? `?${query}` : '')
}

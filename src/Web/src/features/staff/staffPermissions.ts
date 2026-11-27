export const permissionGroups = [
  { title: 'Randevular', permissions: [
    ['AppointmentRead', 'Ajanda ve randevu ayrıntıları'],
    ['AppointmentCreate', 'Yeni randevu oluşturma'],
    ['AppointmentConfirm', 'Bekleyen randevuyu onaylama'],
    ['AppointmentCancel', 'Randevuyu iptal etme veya talebi reddetme'],
    ['AppointmentReschedule', 'Tarih ve saat değiştirme'],
    ['AppointmentReassign', 'Başka personele taşıma'],
    ['AppointmentComplete', 'Tamamlandı olarak işaretleme'],
    ['AppointmentNoShow', 'Gelmedi olarak işaretleme'],
  ] },
  { title: 'Personel', permissions: [['PersonnelRead', 'Personel, hizmetleri ve çalışma programı']] },
  { title: 'Hizmetler', permissions: [['ServiceRead', 'Hizmetler, süreler ve fiyatlar']] },
  { title: 'Müşteri bilgileri', permissions: [['CustomerPhoneRead', 'Randevudaki tam telefon numarası']] },
] as const

export type StaffPermission = (typeof permissionGroups)[number]['permissions'][number][0]
export const appointmentStatusPermissions = {
  Confirmed: 'AppointmentConfirm', Cancelled: 'AppointmentCancel', Completed: 'AppointmentComplete', NoShow: 'AppointmentNoShow',
} as const satisfies Record<string, StaffPermission>
const knownPermissions = new Set<string>(permissionGroups.flatMap(group => group.permissions.map(option => option[0])))

export function readPermissions(value: unknown): StaffPermission[] {
  if (!Array.isArray(value)) return []
  return value.filter((name): name is StaffPermission => typeof name === 'string' && knownPermissions.has(name))
}

const dependent = new Set<StaffPermission>([
  'AppointmentCreate', 'AppointmentConfirm', 'AppointmentCancel', 'AppointmentReschedule',
  'AppointmentReassign', 'AppointmentComplete', 'AppointmentNoShow', 'CustomerPhoneRead',
])
export function changePermission(current: StaffPermission[], permission: StaffPermission, checked: boolean): StaffPermission[] {
  if (checked) return [...new Set([...current, ...(dependent.has(permission) ? ['AppointmentRead' as const] : []), permission])]
  return current.filter(item => item !== permission && !(permission === 'AppointmentRead' && dependent.has(item)))
}

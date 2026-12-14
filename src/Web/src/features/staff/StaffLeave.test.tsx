import { expect, it } from 'vitest'
import { canOpenManagementRoute, personnelPath, resolveRoute } from '../../app/routes'
import { draftFromLeave, leavePagePath, leaveRange, shiftLeaveMonth } from './staffLeaveApi'

const fullDay = { mode: 'full' as const, startDate: '2026-12-31', endDate: '2027-01-02', startTime: '09:00', endTime: '18:00' }

it('son izin gününü dahil eder ve İstanbul gece yarısından UTC’ye dönüştürür', () => {
  const range = leaveRange(fullDay)
  expect(range).toEqual({ startsAt: '2026-12-30T21:00:00.000Z', endsAt: '2027-01-02T21:00:00.000Z' })
  if ('field' in range) throw new Error(range.message)
  expect(draftFromLeave({ id: 'example', ...range, isRemoved: false })).toMatchObject({
    mode: 'full', startDate: fullDay.startDate, endDate: fullDay.endDate,
  })
})

it('takvim ayının iki sınırını ve sayfa numarasını API’ye taşır', () => {
  const month = shiftLeaveMonth('2026-12-01', 1)
  expect(month).toBe('2027-01-01')
  const request = new URL(leavePagePath('/leave', month, 2), 'http://localhost')
  expect(Object.fromEntries(request.searchParams)).toEqual({
    from: '2026-12-31T21:00:00.000Z', to: '2027-01-31T21:00:00.000Z', page: '2', pageSize: '20',
  })
})

it('saatli aralığı, bozuk günü, ters saati ve 366 günü aşan izni doğrular', () => {
  const timed = { ...fullDay, mode: 'hours' as const, endDate: fullDay.startDate }
  expect(leaveRange(timed)).toEqual({ startsAt: '2026-12-31T06:00:00.000Z', endsAt: '2026-12-31T15:00:00.000Z' })
  expect(leaveRange({ ...timed, endTime: timed.startTime })).toMatchObject({ field: 'endTime' })
  expect(leaveRange({ ...fullDay, startDate: '2026-02-29' })).toMatchObject({ field: 'startDate' })
  expect(leaveRange({ ...fullDay, endDate: '2028-01-01' })).toMatchObject({ field: 'endDate' })
})

it('doğrudan izin adresini yalnız MFA kullanan Owner’a açar', () => {
  const owner = { email: 'owner@example.test', ownerAccess: true, staffAccess: false, mfaEnabled: true }
  const route = resolveRoute(personnelPath('personel-id', 'leave'))
  if (route.kind !== 'management') throw new Error('İzin rotası yok.')
  expect(route).toMatchObject({ section: 'personnel', task: 'leave' })
  expect(canOpenManagementRoute(owner, route)).toBe(true)
  expect(canOpenManagementRoute({ ...owner, mfaEnabled: false }, route)).toBe(false)
  expect(canOpenManagementRoute({ ...owner, ownerAccess: false, staffAccess: true, staffPermissions: ['PersonnelRead'] }, route)).toBe(false)
})

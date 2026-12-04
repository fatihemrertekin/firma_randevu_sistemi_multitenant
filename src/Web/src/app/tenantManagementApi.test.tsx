// @vitest-environment jsdom
import { afterEach, expect, it, vi } from 'vitest'

afterEach(() => {
  document.querySelector('#root')?.remove()
  vi.unstubAllGlobals()
  vi.resetModules()
})

it('scopes reads and CSRF writes to the original management document', async () => {
  const address = new URL('http://panel.firma.test/isletme/test-a/yonetim/hizmetler')
  vi.stubGlobal('window', { location: address })
  const root = document.createElement('div')
  root.id = 'root'
  root.setAttribute('data-mt-management', '')
  document.body.append(root)
  const request = vi.fn().mockResolvedValueOnce(new Response())
    .mockResolvedValueOnce(Response.json({ token: 'unit-test-proof' }))
    .mockResolvedValueOnce(new Response(null, { status: 201 }))
  vi.stubGlobal('fetch', request)
  const { getApi, postWithCsrf } = await import('./api')
  const { identityApiUrl } = await import('../features/auth/tenantIdentityScope')

  address.pathname = '/isletme/test-b/yonetim/hizmetler'
  await getApi('/api/services/?page=2&q=sa%C3%A7')
  await postWithCsrf('/api/staff-members/', { name: 'Sentetik' })
  expect(request.mock.calls.map(call => call[0])).toEqual([
    '/isletme/test-a/api/services/?page=2&q=sa%C3%A7',
    '/isletme/test-a/api/auth/csrf',
    '/isletme/test-a/api/staff-members/',
  ])
  expect(request.mock.calls.every(call => call[1].cache === 'no-store')).toBe(true)
  expect(request.mock.calls[2][1].headers['X-CSRF-TOKEN']).toBe('unit-test-proof')
  for (const path of ['/api/subscription', '/api/public-booking/catalog', '/api/appointments/../auth/me',
    '/api/services/%2fapi', '//another.test/api/services', '/api/services/#elsewhere'])
    expect(() => identityApiUrl(path)).toThrow()
  expect(() => identityApiUrl('/api/services/', 'test-b')).toThrow()
})

it('allows an explicitly selected tenant for common login and denies unscoped product reads', async () => {
  vi.stubGlobal('window', { location: new URL('http://panel.firma.test/giris') })
  const { identityApiUrl } = await import('../features/auth/tenantIdentityScope')
  expect(identityApiUrl('/api/auth/login', 'test-b')).toBe('/isletme/test-b/api/auth/login')
  expect(() => identityApiUrl('/api/auth/login', 'operator')).toThrow()
  expect(() => identityApiUrl('/api/appointments/')).toThrow()
})

it.each(['panel-staging.firma.test', 'panel-staging.firmarandevu.com'])('uses scoped login on %s', async host => {
  vi.stubGlobal('window', { location: new URL('https://' + host + '/giris') })
  const { identityApiUrl } = await import('../features/auth/tenantIdentityScope')
  expect(identityApiUrl('/api/auth/login', 'test-a')).toBe('/isletme/test-a/api/auth/login')
  expect(() => identityApiUrl('/api/services/', 'test-a')).toThrow()
})

it.each(['randevu-staging.firma.test', 'randevu-staging.firmarandevu.com'])('uses the tenant booking path on %s', async host => {
  vi.stubGlobal('window', { location: new URL('https://' + host + '/test-a') })
  const { bookingApiUrl } = await import('../features/public-booking/bookingScope')
  expect(bookingApiUrl('/api/public-booking/catalog')).toBe('/test-a/api/public-booking/catalog')
})

it('allows the subscription path only from the opted-in panel document', async () => {
  vi.stubGlobal('window', { location: new URL('http://panel.firma.test/isletme/test-a/yonetim/abonelik') })
  const root = document.createElement('div')
  root.id = 'root'
  root.setAttribute('data-mt-management', '')
  document.body.append(root)
  const { identityApiUrl } = await import('../features/auth/tenantIdentityScope')
  expect(() => identityApiUrl('/api/subscription?page=2')).toThrow()
  root.setAttribute('data-mt05b', '')
  expect(identityApiUrl('/api/subscription?page=2')).toBe('/isletme/test-a/api/subscription?page=2')
  expect(() => identityApiUrl('/api/subscription?page=2', 'test-b')).toThrow()
  expect(() => identityApiUrl('/api/public-booking/catalog')).toThrow()
})

it('keeps booking reads, bearer and CSRF writes on the current document slug', async () => {
  const address = new URL('http://randevu.firma.test/test-a')
  vi.stubGlobal('window', { location: address })
  const csrf = crypto.randomUUID(), bearer = crypto.randomUUID()
  const request = vi.fn().mockResolvedValueOnce(new Response())
    .mockResolvedValueOnce(Response.json({ token: csrf }))
    .mockResolvedValueOnce(new Response(null, { status: 201 }))
  vi.stubGlobal('fetch', request)
  const { getApi, postWithCsrf } = await import('./api')
  await getApi('/api/public-booking/catalog?page=2')
  await postWithCsrf('/api/public-booking/appointments', {}, undefined, bearer)
  expect(request.mock.calls.map(call => call[0])).toEqual([
    '/test-a/api/public-booking/catalog?page=2',
    '/test-a/api/public-booking/csrf',
    '/test-a/api/public-booking/appointments',
  ])
  expect(request.mock.calls[2][1].headers).toMatchObject({ 'X-CSRF-TOKEN': csrf, Authorization: 'Bearer ' + bearer })
  expect(request.mock.calls.every(call => call[1].redirect === 'error')).toBe(true)
  for (const path of ['/api/auth/csrf', '/api/subscription', '/test-a/api/public-booking/catalog',
    '//example.test/api/public-booking/catalog', '/api/public-booking/catalog#fragment']) {
    expect(() => getApi(path)).toThrow()
  }
  address.pathname = '/test-b'
  expect(() => getApi('/api/public-booking/catalog')).toThrow()
  await expect(postWithCsrf('/api/public-booking/appointments', {}, undefined, bearer)).rejects.toThrow()
  expect(request).toHaveBeenCalledTimes(3)
})

it('keeps opted-in WhatsApp management on the original panel tenant and excludes provider routes', async () => {
  const address = new URL('http://panel.firma.test/isletme/test-a/yonetim/isletme/whatsapp-hatirlatmalari')
  vi.stubGlobal('window', { location: address })
  const root = document.createElement('div')
  root.id = 'root'
  root.setAttribute('data-mt-management', '')
  document.body.append(root)
  const { identityApiUrl } = await import('../features/auth/tenantIdentityScope')
  const endpoint = '/api/whatsapp-reminders/'
  expect(() => identityApiUrl(endpoint)).toThrow()
  root.setAttribute('data-mt05c', '')
  address.pathname = '/isletme/test-b/yonetim/isletme/whatsapp-hatirlatmalari'
  expect(identityApiUrl(endpoint + 'history?page=2')).toBe('/isletme/test-a' + endpoint + 'history?page=2')
  expect(identityApiUrl(endpoint + 'disconnect')).toBe('/isletme/test-a' + endpoint + 'disconnect')
  for (const path of ['webhook', 'connect/start', 'connect/complete', 'view/123'])
    expect(() => identityApiUrl(endpoint + path)).toThrow()
  expect(() => identityApiUrl(endpoint + 'settings', 'test-b')).toThrow()
})

it('allows only scoped consent and reminder capabilities on the opted-in booking document', async () => {
  const id = crypto.randomUUID()
  const address = new URL('http://randevu.firma.test/test-a/hatirlatma/' + id)
  vi.stubGlobal('window', { location: address })
  const root = document.createElement('div')
  root.id = 'root'
  document.body.append(root)
  const { bookingApiUrl } = await import('../features/public-booking/bookingScope')
  const consent = `/api/public-booking/appointments/${id}/whatsapp-consent/start`
  const revoke = `/api/whatsapp-reminders/view/${id}/revoke`
  expect(() => bookingApiUrl(consent)).toThrow()
  expect(() => bookingApiUrl(revoke)).toThrow()
  root.setAttribute('data-mt05c', '')
  expect(bookingApiUrl(consent)).toBe('/test-a' + consent)
  expect(bookingApiUrl(revoke)).toBe('/test-a' + revoke)
  for (const path of ['/api/whatsapp-reminders/webhook', '/api/whatsapp-reminders/settings', '/api/auth/recovery-email/request'])
    expect(() => bookingApiUrl(path)).toThrow()
  address.pathname = '/test-b/hatirlatma/' + id
  expect(() => bookingApiUrl(revoke)).toThrow()
})

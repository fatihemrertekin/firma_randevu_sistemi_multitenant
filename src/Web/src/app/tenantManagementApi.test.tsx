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

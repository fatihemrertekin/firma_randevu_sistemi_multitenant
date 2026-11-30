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

// @vitest-environment jsdom
import { act } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from '../../App'

let container: HTMLDivElement
let root: Root
const owner = { email: 'owner@example.test', mfaEnabled: true, ownerAccess: true, staffAccess: false }
const staff = { email: 'staff@example.test', mfaEnabled: false, ownerAccess: false, staffAccess: true }

beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  container = document.createElement('div')
  document.body.append(container)
  root = createRoot(container)
})

afterEach(async () => {
  await act(async () => root.unmount())
  container.remove()
  vi.unstubAllGlobals()
})

function mockRequests(change: () => Promise<Response>, account = owner) {
  const requests = vi.fn(async (path: string) => {
    if (path === '/api/auth/me') return Response.json(account)
    if (path === '/api/auth/mfa/recovery-codes') return Response.json({ remaining: 8 })
    if (path === '/api/auth/recovery-email/') return Response.json({ email: account.email, verifiedAt: null, deliveryAvailable: false })
    if (path === '/api/auth/csrf') return Response.json({ token: 'synthetic-csrf' })
    if (path === '/api/staff-invitations/') return Response.json([])
    if (path === '/api/business-profile/') return Response.json({ name: '', phone: null, email: null, address: null, version: 'synthetic-version' })
    if (path === '/api/auth/change-password') return change()
    throw new Error('Beklenmeyen test isteği')
  })
  vi.stubGlobal('fetch', requests)
  return requests
}

async function renderApp() {
  await act(async () => root.render(<App />))
  const security = Array.from(container.querySelectorAll('nav button, nav a[data-navigation]')).find(button => button.textContent === 'Hesap ve güvenlik')
  if (security) await act(async () => (security as HTMLButtonElement).click())
}

async function fillPassword(id: string, value: string) {
  const input = container.querySelector<HTMLInputElement>(`#${id}`)
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set
  if (!input || !setter) throw new Error('Parola alanı bulunamadı')
  await act(async () => {
    setter.call(input, value)
    input.dispatchEvent(new Event('input', { bubbles: true }))
  })
}

async function fillForm(confirm = 'Synthetic!New456') {
  await fillPassword('current-password', 'Synthetic!Old123')
  await fillPassword('new-password', 'Synthetic!New456')
  await fillPassword('confirm-password', confirm)
}

async function submit() {
  const form = container.querySelector('form[aria-label="Parola değiştirme"]')
  if (!form) throw new Error('Parola formu bulunamadı')
  await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
}

describe.each([['Owner', owner], ['Staff', staff]] as const)('%s parola değişikliği', (_, account) => {
  it('güvenlik özetinde yalnız rolün okuyabildiği gerçek durumları gösterir', async () => {
    const requests = mockRequests(async () => new Response(null, { status: 204 }), account)
    await renderApp()
    const summary = container.querySelector('[aria-label="Güvenlik durumu"]')
    expect(summary?.textContent).toContain(account.mfaEnabled ? 'MFA açık' : 'MFA kapalı')
    if (account.ownerAccess) {
      expect(summary?.textContent).toContain('Henüz doğrulanmadı')
      expect(summary?.textContent).toContain('8 kullanılmamış kod')
    } else {
      expect(summary?.textContent).not.toContain('Kurtarma e-postası')
      expect(summary?.textContent).not.toContain('kullanılmamış kod')
    }
    expect(requests.mock.calls.filter(([path]) => path === '/api/auth/mfa/recovery-codes')).toHaveLength(account.ownerAccess ? 1 : 0)
  })

  it('gönderim sürerken alanları kilitler, ikinci isteği engeller ve başarıda girişe döner', async () => {
    let finish: ((response: Response) => void) | undefined
    const response = new Promise<Response>(resolve => { finish = resolve })
    const requests = mockRequests(() => response, account)
    await renderApp()
    if (account.staffAccess) {
      expect(container.textContent).not.toContain('ikinci adımla')
      expect(container.querySelector('form[aria-label="Çalışan daveti oluştur"]')).toBeNull()
    }
    await fillForm()
    await submit()
    expect(container.textContent).toContain('İşlem sürüyor…')
    const inputs = Array.from(container.querySelectorAll<HTMLInputElement>('form[aria-label="Parola değiştirme"] input'))
    expect(inputs.every(input => input.disabled)).toBe(true)
    expect(inputs.map(input => input.autocomplete)).toEqual(['current-password', 'new-password', 'new-password'])
    await submit()
    expect(requests.mock.calls.filter(([path]) => path === '/api/auth/change-password')).toHaveLength(1)
    if (!finish) throw new Error('Test yanıtı hazırlanamadı')
    await act(async () => finish?.(new Response(null, { status: 204 })))
    expect(container.textContent).toContain('İşletme girişi')
    expect(container.querySelector('[role="status"]')?.textContent).toContain('bütün oturumlar kapatıldı')
    if (account.staffAccess) expect(container.querySelector('[role="status"]')?.textContent).not.toContain('ikinci adımla')
    expect(container.querySelector<HTMLInputElement>('#password')?.value).toBe('')
    expect(container.querySelector('#current-password')).toBeNull()
    expect(container.textContent).not.toContain('Synthetic!New456')
  })

  it('tekrar uyuşmazlığında istek göndermez; sunucu hatasında parola alanlarını temizler', async () => {
    const requests = mockRequests(async () => Response.json({ title: 'Mevcut parola doğrulanamadı.' }, { status: 400 }), account)
    await renderApp()
    await fillForm('different')
    await submit()
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('aynı olmalı')
    expect(container.querySelectorAll('[role="alert"]')).toHaveLength(1)
    const confirm = container.querySelector<HTMLInputElement>('#confirm-password')
    expect(confirm?.getAttribute('aria-invalid')).toBe('true')
    expect(confirm?.getAttribute('aria-describedby')).toBe('password-mismatch')
    expect(document.activeElement).toBe(container.querySelector('#password-mismatch'))
    expect(requests.mock.calls.some(([path]) => path === '/api/auth/change-password')).toBe(false)
    await fillPassword('confirm-password', 'Synthetic!New456')
    expect(container.querySelector('[role="alert"]')).toBeNull()
    expect(confirm?.hasAttribute('aria-invalid')).toBe(false)
    await submit()
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('Mevcut parola doğrulanamadı')
    expect(container.querySelector('#current-password')?.getAttribute('aria-describedby')).toBe('password-change-error')
    expect(container.querySelector('#recovery-password')?.hasAttribute('aria-invalid')).not.toBe(true)
    expect(Array.from(container.querySelectorAll<HTMLInputElement>('form[aria-label="Parola değiştirme"] input')).every(input => input.value === '')).toBe(true)
    expect(container.querySelector<HTMLButtonElement>('form[aria-label="Parola değiştirme"] button[type="submit"]')?.disabled).toBe(false)
  })

  it.each([401, 409])('geçersiz oturum yanıtında (%i) yeniden giriş ister', async status => {
    mockRequests(async () => new Response(null, { status }), account)
    await renderApp()
    await fillForm()
    await submit()
    expect(container.textContent).toContain('İşletme girişi')
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('Yeniden giriş yapın')
  })

  it('403 yanıtında oturumu ve ekranı korur; tekrar giriş istemez', async () => {
    mockRequests(async () => new Response(null, { status: 403 }), account)
    await renderApp(); await fillForm(); await submit()
    expect(container.textContent).not.toContain('İşletme girişi')
    expect(container.querySelector('[role="alert"]')?.textContent).toBe('Bu işlem için yetkiniz yok.')
  })

  it.each([429, 500])('limit/hata yanıtında (%i) başarı göstermez ve tekrar göndermeyi açar', async status => {
    mockRequests(async () => new Response(null, { status }), account)
    await renderApp()
    await fillForm()
    await submit()
    expect(container.querySelector('[role="alert"]')).not.toBeNull()
    expect(container.querySelector('form[aria-label="Parola değiştirme"]')?.parentElement?.querySelector('[role="status"]')).toBeNull()
    expect(container.querySelector<HTMLButtonElement>('form[aria-label="Parola değiştirme"] button[type="submit"]')?.disabled).toBe(false)
  })

  it('bağlantı kesildiğinde başarı göstermez ve parola alanlarını temizler', async () => {
    mockRequests(async () => { throw new Error('synthetic connection failure') }, account)
    await renderApp()
    await fillForm()
    await submit()
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('Sonuç doğrulanamadı')
    expect(container.querySelector('form[aria-label="Parola değiştirme"]')?.parentElement?.querySelector('[role="status"]')).toBeNull()
    expect(Array.from(container.querySelectorAll<HTMLInputElement>('form[aria-label="Parola değiştirme"] input'))
      .every(input => input.value === '' && !input.disabled)).toBe(true)
  })

  it('rol/MFA yetkisi olmadığında parola formunu göstermez', async () => {
    mockRequests(async () => new Response(null, { status: 204 }), { ...owner, ownerAccess: false })
    await renderApp()
    expect(container.querySelector('form[aria-label="Parola değiştirme"]')).toBeNull()
    expect(container.textContent).toContain('Yeniden giriş yapın')
  })
})

// @vitest-environment jsdom
import { act } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import WhatsAppSettings from './WhatsAppSettings'
import WhatsAppConsent from './WhatsAppConsent'
import { isHistory, isSettings, type Settings } from './whatsappApi'
import { readReminderAccess } from './WhatsAppAppointmentView'
import { prepareSignup, signup } from './embeddedSignup'

let node: HTMLDivElement, root: Root, value: Settings
const post = vi.fn(), unauthorized = vi.fn()
beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  value = { version: '10000000-0000-0000-0000-000000000001', available: false, configured: false, enabled: false, schedule: 'Both', status: 'Disconnected', maskedPhone: null,
    coexistence: false, templateApproved: false, paymentVerified: false, ready: false, dailyLimit: 100, monthlyLimit: 2000, monthlyCostLimit: '0', timeZone: 'Europe/Istanbul',
    templateName: 'firma_randevu_hatirlatma', unitCost: null, currency: null, rateSource: null, rateVerifiedAt: null, rateExpiresAt: null }
  vi.stubGlobal('fetch', vi.fn(async (url: string) => Response.json(url.includes('/history') ? { page: 1, pageSize: 20, total: 0, items: [] } : value)))
  post.mockReset(); unauthorized.mockReset()
  node = document.createElement('div'); document.body.append(node); root = createRoot(node)
})
afterEach(async () => { await act(async () => root.unmount()); node.remove(); delete window.FB; vi.unstubAllGlobals(); vi.restoreAllMocks() })
async function render() { await act(async () => root.render(<WhatsAppSettings post={post} onUnauthorized={unauthorized} />)) }
function button(text: string) { const result = [...node.querySelectorAll('button')].find(x => x.textContent === text); if (!result) throw new Error(text); return result }
async function click(text: string) { await act(async () => button(text).click()) }

it('kapalı varsayılan, bilinmeyen maliyet ve gerçek UI içinde sentetik sekme yok', async () => {
  await render()
  expect(node.textContent).toContain('Hesaplanamıyor')
  expect(node.textContent).toContain('Henüz gönderim yok')
  expect(node.querySelector<HTMLInputElement>('input[type=checkbox]')?.checked).toBe(false)
  expect(node.querySelector<HTMLInputElement>('input[type=checkbox]')?.disabled).toBe(true)
  expect(button('WhatsApp hesabını bağla').disabled).toBe(true)
  expect(node.querySelector('[data-state]')).toBeNull()
  expect(post).not.toHaveBeenCalled()
})

it('kayıtlı zamanlama ve etkinlik taslaktan ayrılır, maliyet onayı kaydetmeden önce zorunludur', async () => {
  value = { ...value, available: true, configured: true, ready: true, status: 'Connected', maskedPhone: '+90 ••• •• 42',
    unitCost: '0.20', currency: 'TRY', monthlyCostLimit: '25.00' }
  post.mockImplementation(async (_path, body: { enabled: boolean; schedule: string }) => {
    value = { ...value, enabled: body.enabled, schedule: body.schedule }
    return new Response(null, { status: 204 })
  })
  await render()
  const form = node.querySelector('form')
  if (!form) throw new Error('Ayar formu bulunamadı')
  const enabled = form.querySelector<HTMLInputElement>('input[type=checkbox]:not([required])')
  const day = form.querySelector<HTMLInputElement>('input[type=radio]')
  await act(async () => { enabled?.click(); day?.click() })
  expect(form.parentElement?.textContent).toContain('Kayıtlı: Kapalı')
  expect(form.textContent).toContain('Kayıtlı zamanlama: Her iki zamanda da')
  expect(form.parentElement?.textContent).toContain('Kaydedilmemiş değişiklikler var.')
  expect(form.textContent).toContain('0.20 TRY')
  expect(node.querySelector('details')?.open).toBe(false)
  await click('Ayarları kaydet')
  expect(post).not.toHaveBeenCalled()
  await act(async () => form.querySelector<HTMLInputElement>('input[type=checkbox][required]')?.click())
  await click('Ayarları kaydet')
  expect(post).toHaveBeenCalledExactlyOnceWith('/api/whatsapp-reminders/settings', expect.objectContaining({
    enabled: true, schedule: 'Day', acceptCosts: true, monthlyCostLimit: '25.00',
  }), expect.any(AbortSignal))
  expect(node.textContent).toContain('Kayıtlı: Etkin')
  expect(node.textContent).toContain('Kayıtlı zamanlama: Randevudan 24 saat önce')
  expect(node.textContent).toContain('Hatırlatma ayarları kaydedildi.')
  expect(node.textContent).not.toContain('Kaydedilmemiş değişiklikler var.')
})
it('SDK hazırlığı popup açmaz; ikinci tıklama eşzamanlı login başlatır ve Coexistence olayını işler', async () => {
  let callback: ((value: { authResponse?: { code?: string } }) => void) | undefined
  const login = vi.fn((received: NonNullable<typeof callback>) => { callback = received })
  window.FB = { init: vi.fn(), login }
  const start = { version: value.version, state: 's'.repeat(43), appId: '100', configurationId: '101', graphVersion: 'v25.0' }
  await prepareSignup(Response.json(start)); expect(login).not.toHaveBeenCalled()
  const result = signup(start); expect(login).toHaveBeenCalledOnce()
  callback?.({ authResponse: { code: 'synthetic-code' } })
  const frame = document.createElement('iframe'); document.body.append(frame)
  const data = { type: 'WA_EMBEDDED_SIGNUP', event: 'FINISH_WHATSAPP_BUSINESS_APP_ONBOARDING', data: { waba_id: '200' } }
  window.dispatchEvent(new MessageEvent('message', { origin: 'https://facebook.com.foreign.example', source: frame.contentWindow, data: JSON.stringify({ ...data, data: { waba_id: '999' } }) }))
  window.dispatchEvent(new MessageEvent('message', { origin: 'https://www.facebook.com', source: frame.contentWindow, data: JSON.stringify(data) }))
  await expect(result).resolves.toEqual({ version: start.version, state: start.state, code: 'synthetic-code', wabaId: '200', phoneId: '' })
  frame.remove()
})
it('bağlantı önce SDK hazırlayıp sonra doğrudan kullanıcı tıklamasıyla Meta penceresi açar', async () => {
  value = { ...value, available: true, configured: true }
  const login = vi.fn(); window.FB = { init: vi.fn(), login }
  post.mockResolvedValue(Response.json({ version: value.version, state: 's'.repeat(43), appId: '100', configurationId: '101', graphVersion: 'v25.0' }))
  await render(); await click('WhatsApp hesabını bağla')
  expect(login).not.toHaveBeenCalled(); expect(button('Meta penceresini aç').disabled).toBe(false)
  expect(node.textContent).toContain('Bağlantı aracı hazır')
})
it('bağlı hesabı koruyarak yalnız hatırlatmaları kapatır', async () => {
  value = { ...value, available: true, configured: true, ready: true, enabled: true, status: 'Connected', maskedPhone: '+90 ••• •• 42' }
  post.mockImplementation(async () => { value = { ...value, enabled: false }; return new Response(null, { status: 204 }) })
  await render()
  await act(async () => node.querySelector<HTMLInputElement>('input[type=checkbox]')?.click())
  await act(async () => node.querySelector('form')?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
  expect(post.mock.calls[0][0]).toBe('/api/whatsapp-reminders/settings')
  expect(post.mock.calls[0][1].enabled).toBe(false)
  expect(node.textContent).toContain('+90 ••• •• 42')
  expect(post.mock.calls.some(([path]) => String(path).endsWith('/disconnect'))).toBe(false)
})
it('bağlantıyı kaldırmak ayrı açık onay gerektirir', async () => {
  value = { ...value, status: 'Connected', maskedPhone: '+90 ••• •• 42' }
  post.mockImplementation(async () => { value = { ...value, status: 'Disconnected', maskedPhone: null }; return Response.json({ remoteDisconnected: false }) })
  await render(); await click('Bağlantıyı kaldır'); expect(post).not.toHaveBeenCalled()
  await click('Evet, bağlantıyı kaldır')
  expect(post.mock.calls[0][0]).toBe('/api/whatsapp-reminders/disconnect')
  expect(node.textContent).toContain('Meta aboneliğinin kaldırılması doğrulanamadı')
})
it('409 sonrası başarı göstermez ve önce güncel GET ister', async () => {
  post.mockResolvedValue(new Response(null, { status: 409 }))
  await render()
  await act(async () => node.querySelector<HTMLInputElement>('input[value="Day"]')?.click())
  // Native radio value yerine etiketle seç: payload semantiği için form gönderilir.
  await act(async () => node.querySelectorAll<HTMLInputElement>('input[type=radio]')[0].click())
  await act(async () => node.querySelector('form')?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
  expect(node.textContent).toContain('Güncel durumu yeniden yükleyin')
  expect(node.textContent).not.toContain('ayarları kaydedildi')
  await act(async () => node.querySelector('form')?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
  expect(post).toHaveBeenCalledTimes(1)
})
it('oturum 401 callback ve görünür hata üretir', async () => {
  vi.mocked(fetch).mockResolvedValue(new Response(null, { status: 401 }))
  await render(); expect(unauthorized).toHaveBeenCalledOnce(); expect(node.textContent).toContain('Oturumunuz sona erdi')
})
it('429 Retry-After süresince yeniden yüklemeyi kilitler', async () => {
  vi.mocked(fetch).mockResolvedValue(new Response(null, { status: 429, headers: { 'Retry-After': '60' } }))
  await render(); expect(node.textContent).toContain('Yeniden denemeden önce bekleyin')
  expect(button('Güncel durumu yeniden yükle').disabled).toBe(true)
})
it('DTO okuyucuları hatalı şemayı reddeder', () => {
  expect(isSettings(value)).toBe(true)
  expect(isSettings({ ...value, dailyLimit: '100' })).toBe(false)
  expect(isHistory({ page: 1, pageSize: 20, total: 0, items: [{ id: 'bad' }] })).toBe(false)
})
it('durum bildirimi geçmişi kendi türüyle gösterilir', async () => {
  const item = { id: value.version, appointmentId: value.version, startsAt: '2026-12-18T12:00:00Z', dueAt: '2026-12-18T10:00:00Z',
    kind: 'Confirmation', leadMinutes: 0, status: 'Accepted', attempts: 1, estimatedMaximumCost: '0.02', currency: 'USD' }
  const history = { page: 1, pageSize: 20, total: 4, items: [item,
    { ...item, id: '10000000-0000-0000-0000-000000000002', kind: 'Cancellation' },
    { ...item, id: '10000000-0000-0000-0000-000000000003', kind: 'Pending' },
    { ...item, id: '10000000-0000-0000-0000-000000000004', kind: 'Rescheduled' }] }
  expect(isHistory(history)).toBe(true)
  expect(isHistory({ ...history, items: [{ ...item, leadMinutes: 120 }] })).toBe(false)
  vi.mocked(fetch).mockImplementation(async url => Response.json(String(url).includes('/history') ? history : value))
  await render()
  expect(node.textContent).toContain('Randevu onayı')
  expect(node.textContent).toContain('Randevu iptali')
  expect(node.textContent).toContain('Randevu talebi')
  expect(node.textContent).toContain('Randevu değişikliği')
})
it('hatırlatma tokenını router başlamadan URL ve history üzerinden çıkarır', () => {
  const token = 'a'.repeat(43)
  window.history.replaceState(null, '', `/hatirlatma/${value.version}#${token}`)
  expect(readReminderAccess()).toEqual({ id: value.version, token })
  expect(location.hash).toBe(''); expect(JSON.stringify(history.state)).not.toContain(token)
  window.history.replaceState(null, '', '/')
})
it('müşteri onayı önceden seçilmez ve bearer kalıcı depolamaya yazılmaz', async () => {
  vi.mocked(fetch).mockResolvedValue(Response.json({ available: true, accepted: false, revoked: false }))
  await act(async () => root.render(<WhatsAppConsent id={value.version} token={'a'.repeat(43)} />))
  expect(node.querySelector('input')).toBeNull()
  expect(button('WhatsApp izin kodunu hazırla').disabled).toBe(false)
  expect(node.textContent).toContain('Bağlantıyı açmak veya kodu hazırlamak izin sayılmaz')
  expect(sessionStorage.length).toBe(0); expect(localStorage.length).toBe(0)
  expect(vi.mocked(fetch).mock.calls[0][1]).toMatchObject({ headers: { Authorization: `Bearer ${'a'.repeat(43)}` } })
})
it('özellik kapalıyken mevcut iznin geri alınmasına erişilebilir', async () => {
  vi.mocked(fetch).mockResolvedValue(Response.json({ available: false, accepted: true, revoked: false }))
  await act(async () => root.render(<WhatsAppConsent id={value.version} token={'a'.repeat(43)} />))
  expect(button('WhatsApp iznimi geri al').disabled).toBe(false)
  expect(node.textContent).toContain('gelen mesajla doğrulandı')
})
it('sabit Business numarasına mesaj bağlantısı hazırlanır ama izin verilmiş sayılmaz', async () => {
  const message = 'RANDEVU IZIN ' + 'a'.repeat(43), url = 'https://wa.me/902120000001?text=' + encodeURIComponent(message)
  vi.mocked(fetch).mockImplementation(async (path, options) => Response.json(path === '/api/auth/csrf' ? { token: 'synthetic-csrf' }
    : options?.method === 'POST' ? { message, url, expiresAt: '2026-11-10T12:00:00Z' } : { available: true, accepted: false, revoked: false }))
  await act(async () => root.render(<WhatsAppConsent id={value.version} token={'b'.repeat(43)} />))
  await click('WhatsApp izin kodunu hazırla')
  expect(node.querySelector('a')?.getAttribute('href')).toBe(url)
  expect(node.textContent).not.toContain('izniniz gelen mesajla doğrulandı')
  expect(sessionStorage.length).toBe(0); expect(localStorage.length).toBe(0)
})

it('merkezi izin metninin sürümünü gönderir ve önceki izni genişletmez', async () => {
  const utility = 'whatsapp-appointment-v3'
  const reminder = 'whatsapp-appointment-v2'
  const marker = document.createElement('div')
  marker.id = 'root'
  marker.setAttribute('data-mt05c', '')
  document.body.append(marker)
  try {
    const message = `RANDEVU IZIN ${'1'.repeat(32)}.${'a'.repeat(43)}.${'b'.repeat(43)}`
    const requested: unknown[] = []
    let accepted = false
    vi.mocked(fetch).mockImplementation(async (path, options) => {
      if (path === '/api/auth/csrf') return Response.json({ token: 'synthetic-csrf' })
      if (options?.method === 'POST') {
        requested.push(JSON.parse(String(options.body)))
        return Response.json({ message, url: null, expiresAt: '2026-12-18T12:00:00Z' })
      }
      return Response.json({ available: true, accepted, revoked: false, textVersion: utility, acceptedTextVersion: accepted ? reminder : null })
    })
    await act(async () => root.render(<WhatsAppConsent id={value.version} token={'a'.repeat(43)} />))
    expect(node.textContent).toContain('talep, onay, iptal, değişiklik ve hatırlatma')
    expect(node.textContent).not.toContain('Mesaj yalnız bu randevu için hatırlatma izni verir')
    await click('WhatsApp izin kodunu hazırla')
    expect(requested).toEqual([{ textVersion: utility }])
    expect(node.querySelector('code')?.textContent).toBe(message)
    expect(node.textContent).not.toContain('izniniz gelen mesajla doğrulandı')
    accepted = true
    await click('İzin durumunu yenile')
    expect(node.textContent).toContain('WhatsApp hatırlatma tercihi')
    expect(node.textContent).not.toContain('talep, onay, iptal, değişiklik ve hatırlatma')
  } finally { marker.remove() }
})

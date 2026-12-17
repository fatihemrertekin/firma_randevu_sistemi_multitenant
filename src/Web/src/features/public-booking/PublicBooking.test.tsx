// @vitest-environment jsdom
import { act } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { createMemoryRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import BookingWizard from './BookingWizard'
import BookingResult from './BookingResult'
import MyAppointments from './MyAppointments'
import App from '../../App'
import * as bookingScope from './bookingScope'
import { BookingError, businessDay, formatDay, nextDay, readAccess, readResponse, isResult, isCatalog, isAccess, isAvailability, type Result } from './publicBookingApi'
const id = (n: number) => `00000000-0000-0000-0000-${String(n).padStart(12, '0')}`
const start = new Date(Date.now() + 86400000).toISOString(), end = new Date(Date.parse(start) + 1800000).toISOString()
const service = { id: id(1), version: id(2), name: 'Sentetik hizmet', price: '500.00', currency: 'TRY', durationMinutes: 30 }
const member = { id: id(3), name: 'Sentetik çalışan' }
const policy = { version: id(4), leadMinutes: 60, horizonDays: 30, slotMinutes: 15, timeZone: 'Europe/Istanbul', customerCancellationLeadMinutes: 120, requiresBusinessApproval: true }
const catalog = { business: { name: 'Sentetik işletme', phone: null, address: null }, policy, items: [service], page: 1, pageSize: 20, hasMore: false, totalCount: 1 }
const result: Result = { id: id(5), version: id(6), serviceName: service.name, staffName: member.name, startsAt: start, endsAt: end, price: '500.00', currency: 'TRY', status: 'Pending', pendingExpiresAt: new Date(Date.now() + 1800000).toISOString(), policyVersion: policy.version, customerCancellationLeadMinutes: 120, requiresBusinessApproval: true, cancellationDeadline: new Date(Date.parse(start) - 7200000).toISOString() }
const challenge = { challengeId: id(7), challengeSecret: 'a'.repeat(43), maskedPhone: '+90******0001', expiresAt: new Date(Date.now() + 300000).toISOString(), resendAt: new Date(Date.now() + 60000).toISOString() }
const access = { token: 'b'.repeat(43), version: id(8), expiresAt: new Date(Date.now() + 86400000).toISOString() }
let container: HTMLDivElement, root: Root, router: ReturnType<typeof createMemoryRouter> | undefined
type Call = { url: string; body: Record<string, unknown>; init?: RequestInit }
let calls: Call[], override: ((call: Call) => Response | Promise<Response> | undefined) | undefined
beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true); calls = []; override = undefined
  vi.stubGlobal('fetch', vi.fn(async (input: string, init?: RequestInit) => {
    const call = { url: input, body: init?.body ? JSON.parse(String(init.body)) as Record<string, unknown> : {}, init }; calls.push(call)
    const special = override?.(call); if (special) return special
    const url = new URL(input, 'http://localhost').pathname
    return Response.json(url.endsWith('/csrf') ? { token: 'csrf' } : url.endsWith('/catalog') ? catalog : url.endsWith('/staff') ? { ...catalog, items: [member] } : url.endsWith('/availability') ? { timeZone: 'Europe/Istanbul', serviceVersion: service.version, policyVersion: policy.version, startsAt: [start] } : url.endsWith('/request') ? challenge : url.endsWith('/verify') ? { verified: true, verifiedUntil: challenge.expiresAt } : url.endsWith('/access') ? access : url.endsWith('/cancel') ? { ...result, status: 'Cancelled', version: id(9) } : result)
  }))
  container = document.createElement('div'); document.body.append(container); root = createRoot(container)
})
afterEach(async () => { await act(async () => root.unmount()); router?.dispose(); router = undefined; container.remove(); vi.unstubAllGlobals(); vi.restoreAllMocks() })
async function mount(element: React.ReactNode) { router = createMemoryRouter([{ path: '*', element }]); await act(async () => root.render(<RouterProvider router={router!}/>)) }
async function click(text: string) { const button = [...container.querySelectorAll('button')].find(item => (item.getAttribute('aria-label') ?? item.textContent) === text); if (!button) throw new Error('Düğme yok: ' + text); await act(async () => button.click()) }
async function radio(name: string) { const input = container.querySelector<HTMLInputElement>(`input[name="${name}"]`); if (!input) throw new Error(name); await act(async () => input.click()) }
async function input(id: string, value: string) { const el = container.querySelector<HTMLInputElement>('#' + id)!; await act(async () => { Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set?.call(el, value); el.dispatchEvent(new Event('input', { bubbles: true })) }) }
async function submit() { await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))) }
async function openContact(onCreated: () => void) {
  await mount(<BookingWizard onCreated={onCreated} onBusiness={() => {}}/>); await radio('service'); await click('Devam et'); await radio('member'); await click('Devam et'); await radio('time'); await click('Devam et')
  await input('booking-customerName', 'Sentetik müşteri')
}
async function throughContact(onCreated = vi.fn()) {
  await openContact(onCreated)
  await input('booking-customerPhone', '05000000001'); await submit(); return onCreated
}
async function verified(onCreated = vi.fn()) { return throughContact(onCreated) }

function useOtpFixture() {
  let verifies = 0
  override = call => {
    if (call.url.includes('/catalog?')) return Response.json({
      ...catalog, phoneVerificationRequired: true, business: { ...catalog.business, phone: '+902120000000' },
    })
    if (call.url.endsWith('/csrf?intent=true')) return Response.json({
      requestKey: id(7), accessSecret: 's'.repeat(43), accessGrant: 'synthetic-grant',
    })
    if (call.url.endsWith('/otp/send')) return Response.json({
      expiresAt: new Date(Date.now() + 300000).toISOString(), resendAt: new Date(Date.now() + 60000).toISOString(),
    }, { status: 202 })
    if (call.url.endsWith('/otp/verify')) return ++verifies === 1
      ? Response.json({ code: 'booking_phone_verification_required' }, { status: 403 })
      : new Response(null, { status: 204 })
  }
}

it('Randevularım kod bekleme süresini ve genel boş durumu gösterir', async () => {
  let verified = false
  override = call => {
    if (call.url.includes('/my-appointments?page=')) return verified
      ? Response.json({ items: [], page: 1, hasMore: false, expiresAt: new Date(Date.now() + 900000).toISOString() })
      : Response.json({}, { status: 403 })
    if (call.url.endsWith('/csrf?intent=true')) return Response.json({
      requestKey: id(7), accessSecret: 's'.repeat(43), accessGrant: 'synthetic-grant',
    })
    if (call.url.endsWith('/my-appointments/otp/send')) return Response.json({
      expiresAt: new Date(Date.now() + 300000).toISOString(), resendAt: new Date(Date.now() + 60000).toISOString(),
    }, { status: 202 })
    if (call.url.endsWith('/my-appointments/otp/verify')) {
      verified = true
      return new Response(null, { status: 204 })
    }
  }
  await mount(<MyAppointments enabled loading={false} phoneLink="+905000000080"/>)
  await input('lookup-phone', '05000000001')
  await click('WhatsApp kodu gönder')
  const resend = [...container.querySelectorAll('button')].find(button => /Yeni kod için \d+:[0-5]\d bekleyin/u.test(button.textContent ?? ''))
  expect(resend?.disabled).toBe(true)
  await input('lookup-code', '123456')
  await click('Kodu doğrula')
  expect(container.textContent).toContain('Burada görüntülenebilen bir randevu yok.')
  expect(container.textContent).not.toContain('05000000001')
  expect(container.querySelector('a[href="tel:+905000000080"]')).not.toBeNull()
})

it('WhatsApp kodunu, yapıştırmayı, hata durumunu ve telefon değişiminde sıfırlamayı yönetir', async () => {
  useOtpFixture()
  const created = vi.fn()
  await openContact(created)
  await input('booking-customerPhone', '05000000001')
  await submit()
  expect(container.querySelector('#booking-step')?.textContent).toBe('İletişim bilgileriniz')
  expect(container.querySelector('a[href="tel:+902120000000"]')).not.toBeNull()
  await click('WhatsApp kodu gönder')
  expect(container.querySelector('#booking-otp')?.getAttribute('autocomplete')).toBe('one-time-code')
  expect([...container.querySelectorAll('button')].find(x => x.textContent?.startsWith('Yeniden gönder'))?.disabled).toBe(true)
  await act(async () => {
    window.dispatchEvent(new Event('blur'))
    document.dispatchEvent(new Event('visibilitychange'))
    window.dispatchEvent(new Event('focus'))
  })
  expect(container.querySelector<HTMLInputElement>('#booking-customerName')?.value).toBe('Sentetik müşteri')
  await input('booking-otp', '12 34 56')
  await click('Kodu doğrula')
  expect(container.textContent).toContain('Kod geçersiz veya süresi dolmuş')
  await click('Kodu doğrula')
  expect(container.textContent).toContain('Telefon numaranız doğrulandı')
  await input('booking-customerPhone', '05000000002')
  expect(container.textContent).not.toContain('Telefon numaranız doğrulandı')
  await submit()
  expect(container.querySelector('#booking-step')?.textContent).toBe('İletişim bilgileriniz')
  expect(calls.filter(call => call.url.endsWith('/appointments'))).toHaveLength(0)
  expect(calls.filter(call => call.url.endsWith('/otp/verify')).every(call => call.body.code === '123456')).toBe(true)
})

it('kod süresi dolunca yeni gönderim kimliği kullanır ve randevu aynı doğrulanmış isteği taşır', async () => {
  useOtpFixture()
  const created = vi.fn()
  await openContact(created)
  await input('booking-customerPhone', '05000000001')
  await click('WhatsApp kodu gönder')
  const clock = vi.spyOn(Date, 'now').mockReturnValue(Date.now() + 300001)
  await act(async () => { await new Promise(resolve => setTimeout(resolve, 1050)) })
  expect(container.textContent).toContain('Kodun süresi doldu')
  await click('Yeni kod gönder')
  await input('booking-otp', '123456')
  await click('Kodu doğrula')
  await click('Kodu doğrula')
  await submit()
  expect(container.querySelector('#booking-step')?.textContent).toBe('Son kontrol')
  await click('Randevu talebi gönder')
  const messages = calls.filter(call => call.url.endsWith('/otp/send'))
  const booking = calls.find(call => call.url.endsWith('/appointments'))
  expect(messages).toHaveLength(2)
  expect(messages[0].body.sendId).not.toBe(messages[1].body.sendId)
  expect(booking?.body.requestKey).toBe(messages[1].body.requestKey)
  expect(booking?.body.code).toBeUndefined()
  expect(created).toHaveBeenCalledTimes(1)
  clock.mockRestore()
})

it.each(['', '123', '0212 555 00 01', '+44 500 000 00 01', '+05000000001', '0500.000.00.01'])(
  'geçersiz cep telefonu (%s) için iletişim adımında kalır ve alanı odaklar', async value => {
    await openContact(vi.fn())
    await input('booking-customerPhone', value)
    await click('Devam et')
    const field = container.querySelector<HTMLInputElement>('#booking-customerPhone')!
    expect(document.activeElement).toBe(field)
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(field.getAttribute('aria-describedby')).toContain('booking-customerPhone-error')
    expect(container.querySelector('#booking-customerPhone-error')?.textContent).toBe('Geçerli bir Türkiye cep telefonu numarası girin.')
    expect(container.querySelector('#booking-step')?.textContent).toBe('İletişim bilgileriniz')
    expect(container.querySelector<HTMLInputElement>('#booking-customerName')?.value).toBe('Sentetik müşteri')
    expect(field.value).toBe(value)
    expect(calls.some(call => call.url.endsWith('/appointments'))).toBe(false)

    await input('booking-customerPhone', '+90 (500) 000-00-01')
    expect(container.querySelector('#booking-customerPhone-error')).toBeNull()
    await click('Devam et')
    expect(container.querySelector('#booking-step')?.textContent).toBe('Son kontrol')
    expect(container.textContent).toContain('Sentetik müşteri')
    expect(container.textContent).toContain('+90 (500) 000-00-01')
  },
)

it.each(['5000000001', '(0500) 000-00-01', '90 500 000 00 01', ' +90 (500) 000-00-01 '])(
  'sunucuyla uyumlu cep telefonu (%s) yazımını kabul eder', async value => {
    await openContact(vi.fn())
    await input('booking-customerPhone', value)
    await click('Devam et')
    expect(container.querySelector('#booking-step')?.textContent).toBe('Son kontrol')
  },
)

it.each([
  ['randevu.firmarandevu.com', true, true],
  ['randevu.firmarandevu.com', false, false],
  ['randevu.firmarandevu.com.invalid', true, false],
  ['panel.firmarandevu.com', true, false],
  ['randevu.firma.test', false, true],
  ['randevu-staging.firma.test', false, true],
  ['randevu-staging.firmarandevu.com', false, true],
  ['localhost', false, false],
] as const)('rezervasyon host kapsamı %s (MT işareti: %s)', (hostname, marker, expected) => {
  container.id = 'root'
  container.toggleAttribute('data-mt-management', marker)
  const browserWindow = window
  vi.stubGlobal('window', { location: { hostname } })
  try {
    expect(bookingScope.isTenantBookingHost()).toBe(expected)
  } finally {
    vi.stubGlobal('window', browserWindow)
  }
})

it('kamu rotası Owner oturumu sorgulamadan katalog açar', async () => {
  window.history.replaceState(null, '', '/randevu'); await act(async () => root.render(<App/>))
  expect(container.textContent).toContain('Sentetik işletme'); expect(container.textContent).toContain('Randevu alın'); expect(calls.some(c => c.url === '/api/auth/me')).toBe(false)
})
it('sonuç yetkisini router ve ilk API çağrısından önce URL ve history state içinden temizler', async () => {
  window.history.replaceState({ secret: access.token }, '', `/randevu/sonuc/${result.id}#erisim=${access.token}`)
  await act(async () => root.render(<App/>))
  expect(window.location.hash).toBe(''); expect(window.history.state).not.toHaveProperty('secret')
  expect(calls.filter(c => c.url.endsWith(result.id))[0]?.init?.headers).toEqual({ Authorization: `Bearer ${access.token}` })
  expect(container.textContent).toContain('İşletme onayı bekleniyor'); expect(container.textContent).not.toContain(access.token)
})
it.each(['short', 'x'.repeat(44), 'a'.repeat(42) + '!', ''])('bozuk fragment %s temizlenir ve yetki sayılmaz', value => {
  window.history.replaceState(null, '', `/randevu/sonuc/${result.id}#erisim=${value}`); expect(readAccess()).toBeNull(); expect(window.location.hash).toBe('')
})
it('iletişim sonrası ayrı son kontrol gerekir; SMS ve WhatsApp rezervasyon koşulu değildir', async () => {
  const created = await verified(); expect(container.textContent).toContain('SMS veya WhatsApp zorunlu değildir'); expect(calls.filter(c => c.url.endsWith('/appointments'))).toHaveLength(0)
  expect(container.textContent).toContain('Son onay tarihi ve saati sonuç ekranında gösterilir.')
  expect(container.querySelector('#booking-code')).toBeNull()
  await click('Randevu talebi gönder'); expect(created).toHaveBeenCalledTimes(1)
  const write = calls.find(c => c.url.endsWith('/appointments'))!
  expect(write.body.accessSecret).toMatch(/^[A-Za-z0-9_-]{43}$/)
  expect(calls.some(c => c.url.includes('/verification/') || c.url.includes('/whatsapp'))).toBe(false)
})
it('yanıtı kaybolan yazımı aynı anahtar ve içerikle tekrarlar; yeni OTP veya kayıt açmaz', async () => {
  let writes = 0; override = c => c.url.endsWith('/appointments') && ++writes === 1 ? Promise.reject(new TypeError('lost')) : undefined
  const created = await verified(); await click('Randevu talebi gönder'); expect(container.textContent).toContain('Talebin sonucu doğrulanamadı')
  await click('Aynı talebi yeniden dene'); const sent = calls.filter(c => c.url.endsWith('/appointments'))
  expect(sent[0].body).toEqual(sent[1].body); expect(created).toHaveBeenCalledTimes(1); expect(calls.filter(c => c.url.endsWith('/request'))).toHaveLength(0)
})
it('seçim değiştirmek önceki doğrulamayı temizler', async () => {
  await verified(); await click('Hizmeti değiştir'); expect(container.querySelector('#booking-code')).toBeNull(); await click('Devam et')
  expect(calls.filter(c => c.url.endsWith('/appointments'))).toHaveLength(0)
})
it('yanıt kaybında yeni anahtar üretmez ve seçim değişikliğini kilitler', async () => {
  override = c => c.url.endsWith('/appointments') ? Promise.reject(new TypeError('lost')) : undefined
  await verified(); await click('Randevu talebi gönder')
  expect(container.querySelector<HTMLButtonElement>('[aria-label="Hizmeti değiştir"]')?.disabled).toBe(true)
  await click('Aynı talebi yeniden dene')
  const writes = calls.filter(c => c.url.endsWith('/appointments')); expect(writes).toHaveLength(2); expect(writes[0].body).toEqual(writes[1].body)
})
function useTenantGrantFixture(respond: (attempt: number) => Response | Promise<Response>) {
  vi.spyOn(bookingScope, 'isTenantBookingHost').mockReturnValue(true)
  vi.spyOn(bookingScope, 'bookingApiUrl').mockImplementation(path => '/test-a' + path)
  let attempts = 0
  override = call => {
    if (call.url.endsWith('/csrf?intent=true')) return Response.json({
      requestKey: crypto.randomUUID(),
      accessSecret: btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(32))))
        .replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', ''),
      accessGrant: crypto.randomUUID(),
    })
    if (call.url.endsWith('/appointments')) return respond(++attempts)
  }
}
it('ilk AccessGrant reddinde yeni kanıtı yalnız müşteri yeniden onaylayınca alır', async () => {
  useTenantGrantFixture(attempt => attempt === 1 ? Response.json({}, { status: 403 }) : Response.json(result))
  const created = await verified()
  await click('Randevu talebi gönder')
  expect(container.textContent).toContain('Bilgileri gözden geçir')
  expect(container.textContent).not.toContain('Aynı talebi yeniden dene')
  expect(calls.filter(call => call.url.endsWith('/csrf?intent=true'))).toHaveLength(1)
  expect(created).not.toHaveBeenCalled()
  await click('Bilgileri gözden geçir')
  await submit()
  await click('Randevu talebi gönder')
  const writes = calls.filter(call => call.url.endsWith('/appointments'))
  expect(writes).toHaveLength(2)
  for (const field of ['requestKey', 'accessSecret', 'accessGrant'])
    expect(writes[0].body[field] === writes[1].body[field]).toBe(false)
  expect(calls.filter(call => call.url.endsWith('/csrf?intent=true'))).toHaveLength(2)
  expect(created).toHaveBeenCalledTimes(1)
})
it('belirsiz yazımdan sonraki AccessGrant reddi aynı isteği ve kanıtı korur', async () => {
  useTenantGrantFixture(attempt => attempt === 1 ? Promise.reject(new TypeError('lost'))
    : attempt === 2 ? Response.json({}, { status: 403 }) : Response.json(result))
  const created = await verified()
  await click('Randevu talebi gönder')
  await click('Aynı talebi yeniden dene')
  expect(container.textContent).toContain('Yeni talep başlatmayın')
  expect(container.textContent).not.toContain('Bilgileri gözden geçir')
  expect(container.querySelector<HTMLButtonElement>('[aria-label="Hizmeti değiştir"]')?.disabled).toBe(true)
  expect(created).not.toHaveBeenCalled()
  await click('Aynı talebi yeniden dene')
  const writes = calls.filter(call => call.url.endsWith('/appointments'))
  expect(writes).toHaveLength(3)
  expect(writes.every(call => JSON.stringify(call.body) === JSON.stringify(writes[0].body))).toBe(true)
  expect(calls.filter(call => call.url.endsWith('/csrf?intent=true'))).toHaveLength(1)
  expect(created).toHaveBeenCalledTimes(1)
})
it.each([400,403,409,429,503])('rezervasyon %i reddi başarı üretmez', async status => {
  override = c => c.url.endsWith('/appointments') ? Response.json({}, { status }) : undefined
  await throughContact(); await click('Randevu talebi gönder'); expect(container.querySelector('[role="alert"]')).not.toBeNull(); expect(container.textContent).not.toContain('Kod isteğiniz alındı'); expect(calls.filter(c => c.url.endsWith('/appointments'))).toHaveLength(1)
})
it('telefon numarası doğrulanmış olarak gösterilmez', async () => {
  await throughContact(); expect(container.textContent).toContain('Telefon numaranız doğrulanmış sayılmaz')
  expect(container.querySelector('[autocomplete="one-time-code"]')).toBeNull(); expect(calls.some(c => c.url.includes('/verification/'))).toBe(false)
})
it('kaydedilmiş randevunun tarayıcı kanıtı ek bir mesaj veya erişim isteği olmadan kullanılabilir', async () => {
  await mount(<BookingResult id={result.id} initialResult={result} receipt={{ token: access.token }}/>)
  expect(container.textContent).toContain('İşletme onayı bekleniyor'); expect(calls.some(c => c.url.endsWith('/access'))).toBe(false)
  expect(container.textContent).toContain('İşletme bu zamana kadar onay vermezse talebiniz iptal edilir.')
  const deadline = container.querySelector('time')
  expect(deadline?.dateTime).toBe(result.pendingExpiresAt)
  expect(deadline?.parentElement?.textContent).toContain('İstanbul saati')
  expect(calls.find(c => c.url.endsWith(result.id))?.init?.headers).toEqual({ Authorization: `Bearer ${access.token}` })
})
it('erişim kaybında otomatik token döndürmez ve gizli tokenı metne yazmaz', async () => {
  override = c => c.url.endsWith(result.id) ? Response.json({}, {status:403}) : undefined
  await mount(<BookingResult id={result.id} initialResult={result} receipt={{ token: access.token }}/>)
  expect(container.textContent).toContain('Bağlantı geçersiz veya süresi dolmuş'); expect(calls.some(c => c.url.endsWith('/access'))).toBe(false)
  expect(container.textContent).not.toContain(access.token)
})
it('iptalden Vazgeç odağı iptal düğmesine döndürür ve iptal isteği göndermez', async () => {
  await mount(<BookingResult id={result.id} initialToken={access.token}/>);
  await click('Randevuyu iptal et')
  const dismiss = [...container.querySelectorAll('button')].find(b => b.textContent === 'Vazgeç')
  if (!dismiss) throw new Error('Vazgeç düğmesi bulunamadı')
  dismiss.focus(); expect(document.activeElement).toBe(dismiss)
  await click('Vazgeç')
  const trigger = [...container.querySelectorAll('button')].find(b => b.textContent === 'Randevuyu iptal et')
  expect(document.activeElement).toBe(trigger)
  expect(calls.filter(c => c.url.endsWith('/cancel'))).toHaveLength(0)
  await click('Randevuyu iptal et')
  expect(container.textContent).toContain('Evet, randevuyu iptal et')
})
it('iptal açık onay gerektirir ve kayıp yanıtta aynı version/requestKey kullanır', async () => {
  let requests = 0; override = c => c.url.endsWith('/cancel') && ++requests === 1 ? Promise.reject(new TypeError('lost')) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>); expect(calls.filter(c => c.url.endsWith('/cancel'))).toHaveLength(0)
  await click('Randevuyu iptal et'); expect(calls.filter(c => c.url.endsWith('/cancel'))).toHaveLength(0)
  await click('Evet, randevuyu iptal et'); await click('Aynı iptali yeniden dene')
  const sent = calls.filter(c => c.url.endsWith('/cancel')); expect(sent[0].body).toEqual(sent[1].body)
  expect(sent[0].init?.headers).toMatchObject({ Authorization: `Bearer ${access.token}`, 'X-CSRF-TOKEN': 'csrf' }); expect(container.textContent).toContain('Randevu iptal edildi')
})
it('token, iletişim ve kodu tarayıcı deposuna yazmaz; kopyalama hatasında başarı söylemez', async () => {
  const storage = vi.spyOn(Storage.prototype, 'setItem'); vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn().mockRejectedValue(new Error('denied')) } })
  await mount(<BookingResult id={result.id} initialToken={access.token}/>); await click('Sonuç bağlantısını kopyala')
  expect(container.textContent).toContain('Bağlantı kopyalanamadı'); expect(container.querySelector<HTMLInputElement>('#result-link')?.value).toContain('#erisim='); expect(storage).not.toHaveBeenCalled()
})
it('geçersiz bağlantı işletme girişine veya kişi aramasına yönlenmez', async () => {
  override = c => c.url.endsWith(result.id) ? Response.json({}, { status: 403 }) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>); expect(container.textContent).toContain('Bağlantı geçersiz veya süresi dolmuş'); expect(container.querySelector('input[type="tel"]')).toBeNull(); expect(calls.some(c => c.url === '/api/auth/me')).toBe(false)
})
it('MT sonucunu yenileme durumunda yalnız tarayıcı oturumuyla açar ve CSRF yoluyla iptal eder', async () => {
  vi.spyOn(bookingScope, 'isTenantBookingHost').mockReturnValue(true)
  vi.spyOn(bookingScope, 'bookingApiUrl').mockImplementation(path => '/test-a' + path)
  await mount(<BookingResult id={result.id}/>)
  expect(container.textContent).toContain('İşletme onayı bekleniyor')
  expect(container.textContent).not.toContain('Bu bağlantıyı kaydedin')
  expect(calls.find(call => call.url.endsWith(result.id))?.init?.headers).toEqual({})
  await click('Randevuyu iptal et')
  await click('Evet, randevuyu iptal et')
  const cancel = calls.find(call => call.url.endsWith('/cancel'))
  expect(cancel?.init?.headers).toEqual({ 'Content-Type': 'application/json', 'X-CSRF-TOKEN': 'csrf' })
  expect(container.textContent).toContain('Randevu iptal edildi')
})
it('MT eski bağlantısını bir kez oturuma çevirir ve sonraki okuma yetkisizse önceki sonucu kaldırır', async () => {
  vi.spyOn(bookingScope, 'isTenantBookingHost').mockReturnValue(true)
  vi.spyOn(bookingScope, 'bookingApiUrl').mockImplementation(path => '/test-a' + path)
  override = call => call.url.endsWith(result.id) ? Response.json({}, { status: 403 }) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>)
  const exchange = calls.find(call => call.url.endsWith('/session'))
  expect(exchange?.init?.headers).toEqual({ 'Content-Type': 'application/json', 'X-CSRF-TOKEN': 'csrf', Authorization: 'Bearer ' + access.token })
  expect(container.textContent).toContain('İşletme onayı bekleniyor')
  await click('Durumu güncelle')
  expect(calls.filter(call => call.url.endsWith('/session'))).toHaveLength(1)
  expect(container.textContent).toContain('Bu tarayıcıda geçerli randevu erişimi yok')
  expect(container.textContent).not.toContain(service.name)
})
it('onay için yeterli mesai yoksa belirgin hata gösterir ve saat seçimi açık kalır', async () => {
  useTenantGrantFixture(() => Response.json({ code: 'appointment_approval_unavailable' }, { status: 409 }))
  const created = await verified()
  await click('Randevu talebi gönder')
  expect(container.textContent).toContain('İşletmenin bu talebi onaylaması için yeterli süre yok')
  expect(created).not.toHaveBeenCalled()
  await click('Zamanı değiştir')
  expect(container.querySelector('#booking-step')?.textContent).toBe('Tarih ve saat seçin')
})
it('Pending süre dolması sunucu Cancelled demeden iptal başarısı sayılmaz', async () => {
  const expired = { ...result, pendingExpiresAt: new Date(Date.now() - 1000).toISOString() }; override = c => c.url.endsWith(result.id) ? Response.json(expired) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>); expect(container.textContent).toContain('Onay süresi doldu'); expect(container.textContent).not.toContain('Randevu iptal edildi'); expect([...container.querySelectorAll('button')].some(b => b.textContent === 'Randevuyu iptal et')).toBe(false)
  expect(container.querySelector('time')?.dateTime).toBe(expired.pendingExpiresAt)
})
it.each([
  ['ApprovalExpired', 'İşletme onayı süresi dolduğu için bu randevu iptal edildi.'],
  ['BusinessCancelled', 'Bu randevu işletme tarafından iptal edildi.'],
  ['CustomerCancelled', 'Bu randevu müşteri tarafından iptal edildi.'],
] as const)('müşteri sonucu sunucunun bildirdiği %s nedenini gösterir', async (cancellationReason, message) => {
  const cancelled = { ...result, status: 'Cancelled', pendingExpiresAt: null, cancellationReason }
  override = c => c.url.endsWith(result.id) ? Response.json(cancelled) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>)
  expect(container.textContent).toContain(message)
})
it.each([null, {}, { ...result, version: 'bad' }, { ...result, price: 1 }, { ...result, status: 'Admin' }])('sonuç DTO bozuksa sahte başarı göstermez: %j', value => { expect(isResult(value)).toBe(false) })
it('katalog ve uygunluk DTOları doğrulanır; string fiyat korunur', () => { expect(isCatalog(catalog)).toBe(true); expect(isCatalog({ ...catalog, items: [{ ...service, price: 1 }] })).toBe(false); expect(isAvailability({ startsAt: [start], timeZone: 'UTC', serviceVersion: id(1), policyVersion: id(2) })).toBe(false); expect(isAccess({ ...access, token: 'bad' })).toBe(false) })
it('429 başlığı yoksa uydurma saniye sayacı oluşturmaz', async () => { await expect(readResponse(Response.json({}, { status: 429 }), isResult)).rejects.toMatchObject({ status: 429, retryAt: 0 }); expect(new BookingError(409).message).not.toContain('Saat doldu') })
it('geçersiz rezervasyon yanıtında başarı veya doğrulanmış telefon göstermez', async () => {
  override = c => c.url.endsWith('/appointments') ? Response.json({}, {status:400}) : undefined
  await verified(); await click('Randevu talebi gönder')
  expect(container.textContent).toContain('İstek doğrulanamadı'); expect(container.textContent).not.toContain('Telefon doğrulandı')
})

it('henüz okunmamış hizmet sayfalarını boş katalog saymaz', async () => {
  override = c => c.url.includes('/catalog') ? Response.json({ ...catalog, totalCount: 21, hasMore: true }) : undefined
  await mount(<BookingWizard onCreated={() => {}} onBusiness={() => {}}/>); expect(container.textContent).toContain('21 kayıttan'); expect(container.textContent).not.toContain('hizmet bulunmuyor')
})
it('sıfır hizmet ve boş işletme adı gerçek boş durumu gösterir', async () => {
  override = c => c.url.includes('/catalog') ? Response.json({ ...catalog, business: { ...catalog.business, name: '' }, totalCount: 0, items: [] }) : undefined
  await mount(<BookingWizard onCreated={() => {}} onBusiness={() => {}}/>); expect(container.textContent).toContain('Çevrim içi seçilebilecek hizmet bulunmuyor')
})
it('iptal 409 sonrası güncel sonucu okur ve yeni onay olmadan tekrar iptal etmez', async () => {
  let reads = 0; override = c => c.url.endsWith('/cancel') ? Response.json({}, { status: 409 }) : c.url.endsWith(result.id) ? Response.json({ ...result, version: ++reads > 1 ? id(10) : result.version }) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>); await click('Randevuyu iptal et'); await click('Evet, randevuyu iptal et')
  expect(reads).toBe(2); expect(calls.filter(c => c.url.endsWith('/cancel'))).toHaveLength(1)
  expect(container.textContent).not.toContain('Evet, randevuyu iptal et')
})
it('iptal CSRF reddini belirsiz iptal saymaz', async () => {
  override = c => c.url.endsWith('/cancel') ? Response.json({ code: 'csrf_invalid' }, { status: 400 }) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>); await click('Randevuyu iptal et'); await click('Evet, randevuyu iptal et')
  expect(container.textContent).toContain('işlem uygulanmadı'); expect(container.textContent).not.toContain('İptal sonucu doğrulanamadı')
})
it('eski uygunluk yanıtı yeni tarih seçimini ezmez', async () => {
  let release: ((response: Response) => void) | undefined, requested = 0
  const stale = new Date(Date.parse(start) + 3600000).toISOString()
  override = c => c.url.includes('/availability') && ++requested === 1 ? new Promise<Response>(resolve => { release = resolve }) : undefined
  await mount(<BookingWizard onCreated={() => {}} onBusiness={() => {}}/>); await radio('service'); await click('Devam et'); await radio('member'); await click('Devam et')
  const next = new Date(Date.now() + 172800000).toISOString().slice(0,10); await input('booking-date', next)
  await act(async () => release?.(Response.json({ timeZone: 'Europe/Istanbul', serviceVersion: service.version, policyVersion: policy.version, startsAt: [stale] })))
  expect(container.querySelector<HTMLInputElement>('input[name="time"]')?.closest('label')?.textContent).not.toContain(new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', hour: '2-digit', minute: '2-digit' }).format(new Date(stale)).replace(':','.'))
  expect(container.querySelectorAll('input[name="time"]')).toHaveLength(1)
})
it.each(['rate', 'csrf'])('kayıp yazım sonrası %s reddi önceki belirsizliği ve anahtarı temizlemez', async kind => {
  let attempts = 0
  override = c => c.url.endsWith('/appointments') ? (++attempts === 1 ? Promise.reject(new TypeError('lost')) : attempts === 2 ? Response.json(kind === 'csrf' ? { code: 'csrf_invalid' } : {}, { status: kind === 'csrf' ? 400 : 429 }) : undefined) : undefined
  const created = await verified(); await click('Randevu talebi gönder'); await click('Aynı talebi yeniden dene')
  expect(container.querySelector<HTMLButtonElement>('[aria-label="Hizmeti değiştir"]')?.disabled).toBe(true)
  await click('Aynı talebi yeniden dene'); const writes = calls.filter(c => c.url.endsWith('/appointments'))
  expect(writes).toHaveLength(3); expect(writes[0].body).toEqual(writes[1].body); expect(writes[1].body).toEqual(writes[2].body); expect(created).toHaveBeenCalledTimes(1)
})
it.each(['rate', 'csrf'])('kayıp iptal sonrası %s reddinde aynı sürüm/anahtarla devam eder', async kind => {
  let attempts = 0
  override = c => c.url.endsWith('/cancel') ? (++attempts === 1 ? Promise.reject(new TypeError('lost')) : attempts === 2 ? Response.json(kind === 'csrf' ? { code: 'csrf_invalid' } : {}, { status: kind === 'csrf' ? 400 : 429 }) : undefined) : undefined
  await mount(<BookingResult id={result.id} initialToken={access.token}/>); await click('Randevuyu iptal et'); await click('Evet, randevuyu iptal et'); await click('Aynı iptali yeniden dene'); await click('Aynı iptali yeniden dene')
  const writes = calls.filter(c => c.url.endsWith('/cancel')); expect(writes).toHaveLength(3); expect(writes[0].body).toEqual(writes[1].body); expect(writes[1].body).toEqual(writes[2].body)
  expect(container.textContent).toContain('Randevu iptal edildi')
})
it.each([
  ['customerName', 'Ad 2–100 karakter olmalı.'],
  ['customerPhone', 'Geçerli bir Türkiye cep numarası girin.'],
])('rezervasyondaki %s alan hatasını açıklar, odaklar ve düzeltmede temizler', async (name, message) => {
  const description = 'booking-' + name + '-error'
  override = c => c.url.endsWith('/appointments') ? Response.json({ errors: { [name]: [message] } }, { status: 400 }) : undefined
  await throughContact(); await click('Randevu talebi gönder')
  const field = container.querySelector<HTMLInputElement>('#booking-' + name)!
  expect(field.getAttribute('aria-invalid')).toBe('true'); expect(document.activeElement).toBe(field)
  expect(field.getAttribute('aria-describedby')?.split(' ')).toContain(description); expect(container.querySelector('#' + description)?.textContent).toContain(message)
  expect(calls.some(c => c.url.endsWith('/verification/verify'))).toBe(false)
  override = undefined; await input('booking-' + name, name === 'customerName' ? 'Düzeltilen ad' : '05000000002')
  expect(field.hasAttribute('aria-invalid')).toBe(false); expect(container.querySelector('#' + description)).toBeNull()
  await submit(); await click('Randevu talebi gönder'); expect(container.querySelector('#booking-code')).toBeNull()
})
it('tarih şeridinde gezinmek sorgu yapmaz, gün seçmek saati temizler ve uygunluğu yeniden ister', async () => {
  await mount(<BookingWizard onCreated={() => {}} onBusiness={() => {}}/>)
  await radio('service'); await click('Devam et'); await radio('member'); await click('Devam et'); await radio('time')
  const before = calls.filter(call => call.url.includes('/availability')).length
  const today = container.querySelector('button[aria-current="date"]')
  expect(today?.textContent).toContain('Bugün')
  expect(today?.getAttribute('aria-pressed')).toBe('true')
  await act(async () => today?.dispatchEvent(new MouseEvent('click', { bubbles: true })))
  expect(container.querySelector<HTMLInputElement>('input[name=time]')?.checked).toBe(true)
  await click('Sonraki 7 gün')
  expect(calls.filter(call => call.url.includes('/availability'))).toHaveLength(before)
  const date = nextDay(businessDay(), 7)
  await click(formatDay(date))
  expect(calls.filter(call => call.url.includes('/availability')).at(-1)?.url).toContain(`date=${date}`)
  expect(container.querySelector<HTMLInputElement>('input[name=time]')?.checked).toBe(false)
  expect(container.querySelector<HTMLInputElement>('#booking-date')?.value).toBe(date)
})
it('gerçek uygunluk sözleşmesindeki tarih alan hatasını alanla bağlar ve odaklar', async () => {
  override = c => c.url.includes('/availability') ? Response.json({ errors: { date: ['Bugünden başlayarak geçerli aralıkta bir tarih seçin.'] } }, { status: 400 }) : undefined
  await mount(<BookingWizard onCreated={() => {}} onBusiness={() => {}}/>); await radio('service'); await click('Devam et'); await radio('member'); await click('Devam et')
  const field = container.querySelector<HTMLInputElement>('#booking-date')!
  expect(field.getAttribute('aria-invalid')).toBe('true'); expect(document.activeElement).toBe(field); expect(container.querySelector('#' + field.getAttribute('aria-describedby'))?.textContent).toContain('geçerli aralıkta')
})

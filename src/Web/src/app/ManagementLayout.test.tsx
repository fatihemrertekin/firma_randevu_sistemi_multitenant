// @vitest-environment jsdom
import { act } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from '../App'

// jsdom has no native dialog implementation; browser acceptance verifies focus trapping/Escape.
HTMLDialogElement.prototype.showModal = function () { this.open = true }
HTMLDialogElement.prototype.close = function () { if (this.open) { this.open = false; this.dispatchEvent(new Event('close')) } }

let container: HTMLDivElement
let root: Root
const owner = { email: 'owner@example.test', mfaEnabled: true, ownerAccess: true, staffAccess: false }
const profile = { name: 'Örnek Kuaför', phone: null, email: null, address: null, version: 'synthetic-version' }
const scroll = vi.fn()
const originalScroll = Object.getOwnPropertyDescriptor(Element.prototype, 'scrollIntoView')

beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  Object.defineProperty(Element.prototype, 'scrollIntoView', { configurable: true, value: scroll })
  scroll.mockClear()
  vi.stubGlobal('fetch', vi.fn(async (path: string) => {
    if (path === '/api/auth/mfa/recovery-codes') return Response.json({ remaining: 8 })
    if (path === '/api/subscription/access') return Response.json({ restrictionsApplied: false })
    if (path === '/api/auth/me') return Response.json(owner)
    if (path === '/api/auth/recovery-email/') return Response.json({ email: owner.email, verifiedAt: null, deliveryAvailable: false })
    if (path === '/api/business-profile/') return Response.json(profile)
    if (path === '/api/business-hours/') return Response.json({ isConfigured: false, timeZone: 'Europe/Istanbul', version: 'd317d899-8208-41f1-9b8e-c6fbde437cde', days: [] })
    if (path === '/api/staff-invitations/') return Response.json([])
    if (path.startsWith('/api/staff-accounts/')) return Response.json({ items: [], page: 1, hasMore: false, pageSize: 20, totalCount: 0 })
    if (path.startsWith('/api/staff-members/')) return Response.json({ items: [], page: 1, hasMore: false, pageSize: 20, totalCount: 0 })
    if (path.startsWith('/api/services/')) return Response.json({ items: [], page: 1, hasMore: false, pageSize: 20, totalCount: 0 })
    if (path.startsWith('/api/appointments/?')) return Response.json({ items: [], page: 1, hasMore: false, pageSize: 20, totalCount: 0, date: new URL(path, 'http://test.local').searchParams.get('date'), timeZone: 'Europe/Istanbul' })
    if (path === '/api/auth/csrf') return Response.json({ token: 'synthetic-csrf' })
    if (path === '/api/staff-password-resets/') return Response.json({ token: 'synthetic-delivery-code', expiresAt: '2026-10-01T23:00:00Z' })
    if (path === '/api/auth/logout') return new Response(null, { status: 204 })
    throw new Error('Beklenmeyen test isteği')
  }))
  container = document.createElement('div')
  document.body.append(container)
  root = createRoot(container)
})
afterEach(async () => {
  await act(async () => root.unmount()); container.remove(); vi.unstubAllGlobals()
  if (originalScroll) Object.defineProperty(Element.prototype, 'scrollIntoView', originalScroll)
  else Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
})
async function render() { await act(async () => root.render(<App />)) }
async function click(text: string) {
  const button = Array.from(container.querySelectorAll<HTMLButtonElement>('button, a[data-navigation]')).find(item => (item.textContent === text || item.getAttribute('aria-label') === text))
  if (!button) throw new Error('Düğme yok: ' + text)
  await act(async () => button.click())
}
async function fill(id: string, value: string) {
  const input = container.querySelector<HTMLInputElement>('#' + id)
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set
  if (!input || !setter) throw new Error('Alan yok')
  await act(async () => { setter.call(input, value); input.dispatchEvent(new Event('input', { bubbles: true })) })
}
async function submit(label: string) {
  const form = container.querySelector(`form[aria-label="${label}"]`)
  if (!form) throw new Error('Form yok')
  await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
}

describe('Yönetim gezinmesi', () => {
  it('dar menüde her sayfa adını ve bağlantısını korur; Escape odağı daraltma düğmesine döndürür', async () => {
    window.history.replaceState(null, '', '/yonetim/isletme')
    await render(); await click('Menüyü daralt')
    expect(container.querySelector('[data-navigation-collapsed="true"]')).not.toBeNull()
    expect(container.querySelector('#management-navigation img')?.getAttribute('alt')).toBe('FirmaRandevu')
    expect(container.querySelector('#management-navigation img')?.getAttribute('width')).toBe('1065')
    const link = container.querySelector<HTMLAnchorElement>('a[aria-label="İşletme bilgileri"]')
    expect(link?.getAttribute('href')).toBe('/yonetim/isletme')
    expect(link?.getAttribute('aria-current')).toBe('page')
    await act(async () => link?.focus())
    await act(async () => container.querySelector('#management-navigation')?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })))
    expect(document.activeElement?.getAttribute('aria-label')).toBe('Menüyü genişlet')
    await click('Çalışan erişimleri')
    expect(container.querySelector('h1')?.textContent).toBe('Çalışan erişimleri')
    await act(async () => container.querySelector('h1')?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })))
    expect(document.activeElement).toBe(container.querySelector('h1'))
    await click('Menüyü genişlet')
    expect(container.querySelector('[data-navigation-collapsed="false"]')).not.toBeNull()
    expect(container.querySelector('a[aria-label="Çalışan erişimleri"]')?.getAttribute('aria-current')).toBe('page')
  })
  it.each(['İşletme bilgileri', 'Personel', 'Hesap ve güvenlik'])('kayıtlardan %s sayfasına doğrudan gider', async title => {
    await render(); await click('Değişiklik kayıtları')
    await click(title)
    expect(container.querySelector('h1')?.textContent).toBe(title === 'Hesap ve güvenlik' ? 'Hesap ve Güvenlik' : title)
    expect(container.querySelector('#management-navigation a[aria-current="page"]')?.textContent).toBe(title)
    expect(container.querySelectorAll('#management-navigation a[data-navigation]')).toHaveLength(11)
    expect(container.querySelector('#management-navigation a[aria-label="Randevular"]')?.getAttribute('href')).toBe('/yonetim/randevular')
  })
  it('başlıkta sunucudan gelen işletme adını gösterir; taslak ve başarısız kayıt başlığı değiştirmez', async () => {
    await render()
    const header = container.querySelector('header')
    expect(header?.textContent).toContain('Örnek Kuaför●İşletme Sahibi')
    await fill('business-name', 'Kaydedilmemiş ad')
    expect(header?.textContent).not.toContain('Kaydedilmemiş ad')
    const original = vi.mocked(fetch).getMockImplementation()
    let succeeded = true
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (input === '/api/business-profile/' && options?.method === 'POST') return succeeded
        ? Response.json({ ...profile, name: 'Sunucunun onayladığı ad' }) : new Response(null, { status: 409 })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    await submit('İşletme profilini düzenle')
    expect(header?.textContent).toContain('Sunucunun onayladığı ad●İşletme Sahibi')
    succeeded = false
    await fill('business-name', 'Reddedilen ad'); await submit('İşletme profilini düzenle')
    expect(header?.textContent).toContain('Sunucunun onayladığı ad●İşletme Sahibi')
    expect(header?.textContent).not.toContain('Reddedilen ad')
  })
  it('grup başlıkları altındaki bütün sayfaları açık tutar ve seçili sayfayı işaretler', async () => {
    await render()
    expect(Array.from(container.querySelectorAll('#management-navigation h2')).map(node => node.textContent)).toEqual(['Günlük iş', 'İşletme', 'Erişim ve hesap'])
    await click('Personel')
    expect(container.querySelector('h1')?.textContent).toBe('Personel')
    await click('Çalışan erişimleri')
    expect(container.querySelector('h1')?.textContent).toBe('Çalışan erişimleri')
    expect(container.querySelectorAll('#management-navigation a[aria-current="page"]')).toHaveLength(1)
    expect(container.querySelectorAll('#management-navigation a[aria-expanded]')).toHaveLength(0)
    await click('Hesap ve güvenlik')
    expect(container.querySelector('h1')?.textContent).toBe('Hesap ve Güvenlik')
  })
  it('mobil native drawer kapanınca odağı ve sayfa kaydırmasını geri verir', async () => {
    vi.stubGlobal('innerWidth', 390)
    await render(); await click('Menü')
    expect(container.querySelector('[aria-controls="management-navigation"]')?.getAttribute('aria-expanded')).toBe('true')
    expect(container.querySelector('dialog')?.open).toBe(true)
    expect(document.body.style.overflow).toBe('hidden')
    await act(async () => container.querySelector('dialog')?.close())
    expect(container.querySelector('dialog')?.open).toBe(false)
    expect(document.body.style.overflow).not.toBe('hidden')
    expect(container.querySelector('[aria-controls="management-navigation"]')?.getAttribute('aria-expanded')).toBe('false')
    expect(document.activeElement).toBe(container.querySelector('[aria-controls="management-navigation"]'))
  })
  it('korunan profil taslağı için çıkışı onaylatır; reddedilince taslağı ve oturumu tutar', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await render(); await fill('business-name', 'Taslak salon')
    await click('Hesap ve güvenlik'); await click('Çıkış yap')
    expect(confirm).toHaveBeenCalledOnce()
    expect(vi.mocked(fetch).mock.calls.some(([path]) => path === '/api/auth/logout')).toBe(false)
    await click('İşletme bilgileri')
    expect(container.querySelector<HTMLInputElement>('#business-name')?.value).toBe('Taslak salon')
    confirm.mockRestore()
  })
  it('logo bölümü, görüntüsü ve API isteği içermez', async () => {
    await render()
    expect(container.textContent).not.toContain('İşletme logosu')
    expect(container.querySelector('img[alt="İşletme logosu"]')).toBeNull()
    expect(vi.mocked(fetch).mock.calls.some(([path]) => String(path).startsWith('/api/business-logo'))).toBe(false)
  })
  it('işletme saatleri taslağında gezinme ve çıkışı korur', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await render(); await click('İşletme saatleri')
    await act(async () => container.querySelector<HTMLInputElement>('[aria-label="Pazartesi kapalı"]')?.click())
    await click('Personel'); await click('Çıkış yap'); expect(confirm).toHaveBeenCalledTimes(2)
    expect(container.querySelector<HTMLInputElement>('[aria-label="Pazartesi kapalı"]')?.checked).toBe(false)
    confirm.mockReturnValue(true); await click('Personel'); expect(container.querySelector('[aria-label="Pazartesi kapalı"]')).toBeNull(); confirm.mockRestore()
  })
  it('personel hizmet taslağında gezinme/çıkışı korur; bekleyen kayıt sırasında ikisini de kapatır', async () => {
    const member = { id: 'member-1', name: 'Deneme Personel', isActive: true, version: 'member-version' }
    const service = { id: 'service-1', name: 'Kesim', durationMinutes: 30, price: '350.00', currency: 'TRY', isActive: true, version: 'service-version' }
    let finish: ((response: Response) => void) | undefined
    const original = vi.mocked(fetch).getMockImplementation()
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (String(input).startsWith('/api/staff-members/') && String(input).includes('/services')) {
        if (options?.method === 'POST') return new Promise<Response>(resolve => { finish = resolve })
        return Response.json({ member, selected: [], items: [service], page: 1, hasMore: false, pageSize: 10, totalCount: 1 })
      }
      if (String(input) === '/api/staff-members/member-1') return Response.json(member)
      if (String(input).startsWith('/api/staff-members/')) return Response.json({ items: [member], page: 1, hasMore: false, pageSize: 20, totalCount: 1 })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await render(); await click('Personel'); await click('Ayrıntılar')
    await act(async () => container.querySelector<HTMLButtonElement>('nav[aria-label="Personel görevleri"] a:not([aria-current])')?.click())
    await act(async () => container.querySelector<HTMLInputElement>('[aria-label="Kesim hizmetini seç"]')?.click())
    await click('İşletme bilgileri'); await click('Çıkış yap'); expect(confirm).toHaveBeenCalledTimes(2)
    expect(container.querySelector<HTMLInputElement>('[aria-label="Kesim hizmetini seç"]')?.checked).toBe(true)
    await submit('Personelin hizmet seçimleri')
    expect(Array.from(container.querySelectorAll('a')).find(button => button.textContent === 'Hizmetler')?.getAttribute('aria-disabled') === 'true').toBe(true)
    expect(Array.from(container.querySelectorAll<HTMLButtonElement>('button')).find(button => button.textContent === 'Çıkış yap')?.disabled).toBe(true)
    await act(async () => finish?.(Response.json({ member: { ...member, version: 'new-version' }, selected: [{ id: service.id, version: service.version }] })))
    expect(container.textContent).toContain('Personelin hizmet seçimleri kaydedildi.')
  })
  it('hizmet taslağında gezinme/çıkışı onaylatır ve bekleyen kayıt sırasında ikisini de kapatır', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await render(); await click('Hizmetler'); await click('Yeni hizmet'); await fill('service-name', 'Taslak Hizmet')
    await click('Personel'); await click('Çıkış yap'); expect(confirm).toHaveBeenCalledTimes(2)
    expect(container.querySelector<HTMLInputElement>('#service-name')?.value).toBe('Taslak Hizmet')
    await fill('service-duration', '30'); await fill('service-price', '350,00')
    let finish: ((response: Response) => void) | undefined
    const original = vi.mocked(fetch).getMockImplementation()
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (input === '/api/services/' && options?.method === 'POST') return new Promise<Response>(resolve => { finish = resolve })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    await submit('Hizmet ekle')
    expect(Array.from(container.querySelectorAll('nav button, nav a[data-navigation]')).every(control => control.matches(':disabled, [aria-disabled="true"]'))).toBe(true)
    expect(Array.from(container.querySelectorAll<HTMLButtonElement>('button')).find(button => button.textContent === 'Çıkış yap')?.disabled).toBe(true)
    await act(async () => finish?.(Response.json({ id: 'service-1', name: 'Taslak Hizmet', durationMinutes: 30, price: '350.00', currency: 'TRY', isActive: true, version: 'version-1' }, { status: 201 })))
    await click('Personel'); expect(container.querySelector('#service-name')).toBeNull()
    confirm.mockRestore()
  })
  it('kaydedilmemiş personel formundan gezinme ve çıkışı onaylatır; reddedince taslağı korur', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await render(); await click('Personel'); await click('Yeni personel'); await fill('member-name', 'Taslak Kişi')
    await click('İşletme bilgileri'); await click('Çıkış yap')
    expect(confirm).toHaveBeenCalledTimes(2)
    expect(container.querySelector<HTMLInputElement>('#member-name')?.value).toBe('Taslak Kişi')
    expect(vi.mocked(fetch).mock.calls.some(([path]) => path === '/api/auth/logout')).toBe(false)
    confirm.mockReturnValue(true); await click('İşletme bilgileri'); await click('Personel')
    expect(container.querySelector('#member-name')).toBeNull()
    confirm.mockRestore()
  })
  it('bölüm değiştirirken profil taslağını korur; parola alanlarını temizler ve başlığa odaklanır', async () => {
    await render()
    await fill('business-name', 'Kaydedilmemiş ad')
    await click('Hesap ve güvenlik')
    expect(document.activeElement).toBe(container.querySelector('h1'))
    expect(container.querySelector('nav [aria-current="page"]')?.textContent).toBe('Hesap ve güvenlik')
    expect(container.querySelector('#business-profile-title')?.closest('[hidden]')).not.toBeNull()
    await fill('current-password', 'Synthetic!Password123')
    await click('İşletme bilgileri')
    expect(container.querySelector<HTMLInputElement>('#business-name')?.value).toBe('Kaydedilmemiş ad')
    await click('Hesap ve güvenlik')
    expect(container.querySelector<HTMLInputElement>('#current-password')?.value).toBe('')
  })

  it('profil yenilemesini onaylatır; vazgeçince taslağı, onaylayınca sunucu bilgisini tutar', async () => {
    await render()
    await fill('business-name', 'Taslak')
    const original = vi.mocked(fetch).getMockImplementation()
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (input === '/api/business-profile/' && options?.method === 'POST') return new Response(null, { status: 409 })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    await submit('İşletme profilini düzenle')
    await click('Güncel bilgileri yükle')
    expect(container.querySelector<HTMLInputElement>('#business-name')?.value).toBe('Taslak')
    await click('Değişiklikleri koru')
    expect(container.querySelector('[aria-label="Kaydedilmemiş değişiklikler"]')).toBeNull()
    await click('Güncel bilgileri yükle')
    await click('Değişiklikleri sil ve yükle')
    expect(container.querySelector<HTMLInputElement>('#business-name')?.value).toBe(profile.name)
  })

  it('işlem beklerken gezinmeyi ve çıkışı kapatır; teslim kodlarını bölümden ayrılınca temizler', async () => {
    await render()
    await click('Çalışan erişimleri')
    let finish: ((response: Response) => void) | undefined
    const requests = vi.mocked(fetch)
    const original = requests.getMockImplementation()
    requests.mockImplementation(async (input, options) => {
      if (input === '/api/staff-password-resets/') return new Promise<Response>(resolve => { finish = resolve })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    await fill('staff-reset-email', 'staff@example.test')
    const checkbox = container.querySelector<HTMLInputElement>('form[aria-label="Çalışan sıfırlama kodu üret"] input[type="checkbox"]')
    if (!checkbox) throw new Error('Onay yok')
    await act(async () => checkbox.click())
    await submit('Çalışan sıfırlama kodu üret')
    expect(Array.from(container.querySelectorAll('nav button, nav a[data-navigation]')).every(control => control.matches(':disabled, [aria-disabled="true"]'))).toBe(true)
    const returnButtons = [...container.querySelectorAll<HTMLButtonElement>('main button')].filter(button => button.textContent === 'Bölüm kısayollarına dön')
    expect(returnButtons).toHaveLength(3)
    expect(returnButtons.every(button => button.disabled)).toBe(true)
    expect(Array.from(container.querySelectorAll<HTMLButtonElement>('button')).find(button => button.textContent === 'Çıkış yap')?.disabled).toBe(true)
    if (!finish) throw new Error('Yanıt yok')
    await act(async () => finish?.(Response.json({ token: 'synthetic-delivery-code', expiresAt: '2026-10-01T23:00:00Z' })))
    expect(container.querySelector('#issued-staff-reset')).not.toBeNull()
    await click('Hesap ve güvenlik')
    expect(container.querySelector('#issued-staff-reset')).toBeNull()
    await click('Çalışan erişimleri')
    expect(container.querySelector('#issued-staff-reset')).toBeNull()
  })

  it('çıkışta yönetim ve taslakları kaldırır; giriş ekranına döner', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
    await render()
    await fill('business-name', 'Taslak')
    await click('Çıkış yap')
    expect(confirm).toHaveBeenCalledOnce()
    expect(container.querySelector('nav')).toBeNull()
    expect(container.querySelector('#business-name')).toBeNull()
    expect(container.querySelector('h1')?.textContent).toBe('İşletme girişi')
  })

  it('eşzamanlı iki erişim isteğinin ikisi de bitmeden gezinmeyi açmaz', async () => {
    await render()
    await click('Çalışan erişimleri')
    const completions: Record<string, (response: Response) => void> = {}
    const requests = vi.mocked(fetch)
    const original = requests.getMockImplementation()
    requests.mockImplementation(async (input, options) => {
      if ((input === '/api/staff-invitations/' || input === '/api/staff-password-resets/') && options?.method === 'POST') {
        return new Promise<Response>(resolve => { completions[String(input)] = resolve })
      }
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    await fill('invite-email', 'invite@example.test')
    await fill('staff-reset-email', 'staff@example.test')
    for (const checkbox of container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')) await act(async () => checkbox.click())
    await act(async () => {
      for (const label of ['Çalışan daveti oluştur', 'Çalışan sıfırlama kodu üret']) {
        const form = container.querySelector(`form[aria-label="${label}"]`)
        if (!form) throw new Error('Erişim formu yok')
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
      }
    })
    await act(async () => completions['/api/staff-invitations/']?.(Response.json({ id: 'invite', token: 'synthetic-invite', expiresAt: '2026-10-02T01:00:00Z' })))
    expect(Array.from(container.querySelectorAll('nav button, nav a[data-navigation]')).every(control => control.matches(':disabled, [aria-disabled="true"]'))).toBe(true)
    await act(async () => completions['/api/staff-password-resets/']?.(Response.json({ token: 'synthetic-reset', expiresAt: '2026-10-01T23:00:00Z' })))
    expect(Array.from(container.querySelectorAll('nav button, nav a[data-navigation]')).every(control => !control.matches(':disabled, [aria-disabled="true"]'))).toBe(true)
  })

  it.each([
    { ...owner, ownerAccess: false, staffAccess: true, mfaEnabled: false },
    { ...owner, staffAccess: true },
  ])('çalışan görünümünde işletme ve erişim yönetimini açmaz', async account => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json(account)))
    await render()
    const navigationText = Array.from(container.querySelectorAll('nav')).map(nav => nav.textContent).join(' ')
    expect(navigationText).toContain('Hesap')
    expect(navigationText).toContain('Hesap ve güvenlik')
    for (const label of ['Randevular', 'İşletme', 'Ekip', 'Personel', 'Hizmetler', 'Rezervasyon ayarları', 'Çalışan erişimleri', 'Değişiklik kayıtları']) {
      expect(navigationText).not.toContain(label)
    }
    expect(container.querySelector('#business-name')).toBeNull()
    expect(container.textContent).not.toContain('Davet oluştur')
    expect(container.querySelector('form[aria-label="Parola değiştirme"]')).not.toBeNull()
  })

  it('geçici MFA oturumuna yönetim bölümleri sunmaz', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json({ ...owner, ownerAccess: false })))
    await render()
    expect(container.querySelector('nav')).toBeNull()
    expect(container.querySelector('h1')?.textContent).toBe('Yeniden giriş yapın')
  })

  it('profil alanı hatasını alanla ilişkilendirir; sunucu alan hatasında ilgili alana odaklanır', async () => {
    await render()
    await fill('business-email', 'gecersiz-adres')
    const button = container.querySelector<HTMLButtonElement>('button[type="submit"]')
    if (!button) throw new Error('Kaydet yok')
    await act(async () => button.click())
    expect(container.querySelector('#business-email')?.getAttribute('aria-invalid')).toBe('true')
    expect(container.querySelector('#business-email')?.getAttribute('aria-describedby')).toBe('business-field-error')
    await fill('business-email', 'salon@example.test')
    expect(container.querySelector('#business-email')?.hasAttribute('aria-invalid')).toBe(false)
    const requests = vi.mocked(fetch)
    const original = requests.getMockImplementation()
    requests.mockImplementation(async (input, options) => {
      if (input === '/api/business-profile/' && options?.method === 'POST') return Response.json({ errors: { phone: ['Telefon alanını kontrol edin.'] } }, { status: 400 })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    await submit('İşletme profilini düzenle')
    expect(document.activeElement?.id).toBe('business-phone')
    expect(document.activeElement?.getAttribute('aria-describedby')).toBe('business-field-error')
    expect(container.querySelector('#business-field-error')?.textContent).toBe('Telefon alanını kontrol edin.')
  })

  it('giriş ve ikinci adım tamamlanmadan işletme yönetimini göstermez', async () => {
    let loggedIn = false
    const requests = vi.fn(async (path: string) => {
      if (path === '/api/auth/me') return loggedIn ? Response.json(owner) : new Response(null, { status: 401 })
      if (path === '/api/auth/csrf') return Response.json({ token: 'synthetic-csrf' })
      if (path === '/api/auth/login') return new Response(null, { status: 202 })
      if (path === '/api/auth/mfa/login') { loggedIn = true; return new Response(null, { status: 204 }) }
      if (path === '/api/business-profile/') return Response.json(profile)
      throw new Error('Beklenmeyen test isteği')
    })
    vi.stubGlobal('fetch', requests)
    await render()
    await fill('email', owner.email)
    await fill('password', 'Synthetic!Password123')
    const form = container.querySelector('form')
    if (!form) throw new Error('Giriş yok')
    await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
    expect(container.querySelector('nav')).toBeNull()
    expect(container.querySelector('h1')?.textContent).toBe('İkinci adımı tamamlayın')
    await fill('mfa-code', '123456')
    const mfaForm = container.querySelector('form')
    if (!mfaForm) throw new Error('İkinci adım yok')
    await act(async () => mfaForm.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
    expect(container.querySelector('nav')).not.toBeNull()
    expect(container.querySelector('h1')?.textContent).toBe('İşletme bilgileri')
    expect(requests.mock.calls.filter(([path]) => path === '/api/auth/csrf')).toHaveLength(2)
  })
})


describe('Abonelik gezinmesi ve yetki', () => {
  it('Owner abonelik bağlantısını Hesap grubunda açar ve doğrudan adresi çözer', async () => {
    const original = vi.mocked(fetch).getMockImplementation()
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (String(input).startsWith('/api/subscription?')) return Response.json({ asOf: '2026-10-30', timeZone: 'Europe/Istanbul', currency: 'TRY', recorded: false, restrictionsApplied: false, currentPeriod: null, periods: [], page: 1, pageSize: 12, totalCount: 0, hasMore: false })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    window.history.replaceState(null, '', '/yonetim/isletme'); await render(); await click('Aboneliğiniz')
    expect(location.pathname).toBe('/yonetim/abonelik')
    expect(container.querySelector('h1')?.textContent).toBe('Aboneliğiniz')
    expect(container.textContent).toContain('Henüz abonelik kaydı yok')
    expect(container.querySelector('a[aria-label="Aboneliğiniz"]')?.closest('section')?.querySelector('h2')?.textContent).toBe('Erişim ve hesap')
  })
  it('Staff doğrudan abonelik adresinde bile bilgiyi istemez veya menü bağlantısı göstermez', async () => {
    const original = vi.mocked(fetch).getMockImplementation()
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (input === '/api/auth/me') return Response.json({ email: 'staff@example.test', mfaEnabled: false, ownerAccess: false, staffAccess: true })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    window.history.replaceState(null, '', '/yonetim/abonelik'); await render()
    expect(container.querySelector('h1')?.textContent).toBe('Erişim izni yok')
    expect(container.querySelector('a[aria-label="Aboneliğiniz"]')).toBeNull()
    expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).startsWith('/api/subscription'))).toBe(false)
  })
  it('MFA ile Staff yalnız izinli menüleri görür ve yazma adresleri doğrudan açılmaz', async () => {
    const original = vi.mocked(fetch).getMockImplementation()
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (input === '/api/auth/me') return Response.json({
        email: 'staff@example.test', mfaEnabled: true, ownerAccess: false, staffAccess: true,
        staffPermissions: ['AppointmentRead', 'AppointmentReschedule', 'ServiceRead'],
      })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    window.history.replaceState(null, '', '/yonetim/randevular/yeni')
    await render()
    expect(container.querySelector('h1')?.textContent).toBe('Erişim izni yok')
    expect(Array.from(container.querySelectorAll('#management-navigation a[data-navigation]')).map(link => link.textContent)).toEqual([
      'Randevular', 'Hizmetler', 'Hesap ve güvenlik',
    ])
    await click('Hizmetler')
    expect(container.querySelector('h1')?.textContent).toBe('Hizmetler')
    expect(container.querySelector('a[aria-label="Yeni hizmet"]')).toBeNull()
    expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).startsWith('/api/subscription'))).toBe(false)
  })
  it('Staff randevu oluşturma rotasında yalnız formun dar seçim uçlarını kullanır', async () => {
    const original = vi.mocked(fetch).getMockImplementation()
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (input === '/api/auth/me') return Response.json({
        email: 'staff@example.test', mfaEnabled: true, ownerAccess: false, staffAccess: true,
        staffPermissions: ['AppointmentRead', 'AppointmentCreate'],
      })
      if (String(input).startsWith('/api/appointments/creation-services?'))
        return Response.json({ items: [], page: 1, hasMore: false, pageSize: 50, totalCount: 0 })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    window.history.replaceState(null, '', '/yonetim/randevular/yeni')
    await render()
    expect(container.querySelector('h1')?.textContent).toBe('Yeni randevu')
    expect(container.querySelector('form[aria-label="Yeni randevu"]')).toBeTruthy()
    expect(container.querySelector('a[aria-label="Hizmetler"]')).toBeNull()
    expect(container.querySelector('a[aria-label="Personel"]')).toBeNull()
    const paths = vi.mocked(fetch).mock.calls.map(([url]) => String(url))
    expect(paths).toContain('/api/appointments/creation-services?page=1&pageSize=50')
    expect(paths.some(url => url.startsWith('/api/services/') || url.startsWith('/api/staff-members/'))).toBe(false)
  })
  it.each([
    [['AppointmentRead'], false],
    [['AppointmentRead', 'AppointmentReschedule'], true],
    [['AppointmentRead', 'AppointmentReassign'], true],
    [['AppointmentReassign'], false],
  ])('Staff doğrudan taşıma rotasına gerekli izinlerle girer (%s)', async (staffPermissions, allowed) => {
    const original = vi.mocked(fetch).getMockImplementation()
    const path = '/api/appointments/00000004-0000-0000-0000-000000000001'
    vi.mocked(fetch).mockImplementation(async (input, options) => {
      if (input === '/api/auth/me') return Response.json({
        email: 'staff@example.test', mfaEnabled: true, ownerAccess: false, staffAccess: true, staffPermissions,
      })
      if (input === path) return new Response(null, { status: 404 })
      if (!original) throw new Error('Test isteği yok')
      return original(input, options)
    })
    window.history.replaceState(null, '', '/yonetim/randevular/00000004-0000-0000-0000-000000000001/tasi')
    await render()
    expect(container.querySelector('h1')?.textContent).toBe(allowed ? 'Randevuyu taşı' : 'Erişim izni yok')
    expect(vi.mocked(fetch).mock.calls.some(([url]) => url === path)).toBe(allowed)
  })
})

it('çalışan erişiminde tek sayfa başlığı ve davet kısayolu gerçek e-posta alanını odaklar', async () => {
  await render(); await click('Çalışan erişimleri')
  expect(container.querySelectorAll('main h1')).toHaveLength(1)
  expect(container.querySelector('main h1')?.textContent).toBe('Çalışan erişimleri')
  expect(container.querySelector('#access-role-title')?.textContent).toBe('Erişim sınırları')
  const before = vi.mocked(fetch).mock.calls.length
  await click('Yeni davet')
  expect(document.activeElement).toBe(container.querySelector('#invite-email'))
  expect(scroll).toHaveBeenLastCalledWith({ block: 'start', behavior: 'instant' })
  expect(scroll.mock.contexts.at(-1)).toBe(container.querySelector('#staff-invitation-title'))
  expect(vi.mocked(fetch).mock.calls).toHaveLength(before)
})

it('erişim bölüm kısayolları form taslaklarını korur ve API isteği üretmez', async () => {
  await render(); await click('Çalışan erişimleri')
  const input = container.querySelector<HTMLInputElement>('#invite-email')
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set
  if (!input || !setter) throw new Error('Davet e-postası yok')
  await act(async () => { setter.call(input, 'draft@example.test'); input.dispatchEvent(new Event('input', { bubbles: true })) })
  await fill('staff-reset-email', 'reset@example.test')
  const shortcuts = container.querySelector('nav[aria-label="Erişim bölümleri"]')
  const before = vi.mocked(fetch).mock.calls.length
  for (const [label, id] of [['Hesaplar', 'staff-accounts-title'], ['Davet oluştur', 'staff-invitation-title'], ['Bekleyen davetler', 'pending-invitations-title'], ['Sıfırlama kodu', 'staff-reset-title']]) {
    const button = Array.from(container.querySelectorAll<HTMLButtonElement>('nav[aria-label="Erişim bölümleri"] button')).find(item => item.textContent === label)
    if (!button) throw new Error('Bölüm kısayolu yok')
    await act(async () => button.click())
    expect(document.activeElement?.id).toBe(id)
    expect(scroll.mock.contexts.at(-1)).toBe(container.querySelector('#' + id))
    expect(input.value).toBe('draft@example.test')
  }
  const returnButtons = [...container.querySelectorAll<HTMLButtonElement>('main button')].filter(button => button.textContent === 'Bölüm kısayollarına dön')
  expect(returnButtons).toHaveLength(3)
  for (const button of returnButtons) {
    expect(button.type).toBe('button')
    expect(button.form).toBeNull()
    await act(async () => button.click())
    expect(document.activeElement).toBe(shortcuts)
    expect(scroll.mock.contexts.at(-1)).toBe(shortcuts)
    expect(scroll).toHaveBeenLastCalledWith({ block: 'start', behavior: 'instant' })
    expect(input.value).toBe('draft@example.test')
    expect(container.querySelector<HTMLInputElement>('#staff-reset-email')?.value).toBe('reset@example.test')
  }
  expect(vi.mocked(fetch).mock.calls).toHaveLength(before)
})

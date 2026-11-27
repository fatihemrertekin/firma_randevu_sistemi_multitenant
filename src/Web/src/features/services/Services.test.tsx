// @vitest-environment jsdom
import { RequestVerificationError } from '../../app/api'
import { act } from 'react'
import { createMemoryRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { NavigationEvents } from '../../app/NavigationEvents'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import Services from './Services'
import type { ServicePost } from './servicesApi'

// jsdom lacks native dialog APIs; real browser acceptance checks modal/inert/Escape.
HTMLDialogElement.prototype.showModal = function () { this.open = true }

const service = { id: 'service-1', name: 'Saç kesimi', durationMinutes: 30, price: '350.00', currency: 'TRY', isActive: true, version: 'version-1' }
let container: HTMLDivElement
let root: Root
beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  vi.stubGlobal('fetch', vi.fn(async input => String(input).includes('?') ? Response.json({ items: [service], page: 1, hasMore: false, pageSize: 20, totalCount: 1 }) : Response.json(service)))
  container = document.createElement('div'); document.body.append(container); root = createRoot(container)
})
afterEach(async () => { await act(async () => root.unmount()); container.remove(); vi.unstubAllGlobals(); vi.restoreAllMocks() })
async function click(text: string) {
  const matches = Array.from(container.querySelectorAll<HTMLElement>('button, a[data-navigation]')).filter(item => item.textContent === text || item.getAttribute('aria-label') === text)
  const button = matches.find(item => !item.matches(':disabled') && item.getAttribute('aria-disabled') !== 'true') ?? matches[0]
  if (!button) throw new Error('Düğme yok: ' + text)
  await act(async () => button.click())
}
async function fill(id: string, value: string) {
  const input = container.querySelector<HTMLInputElement>('#service-' + id)
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set
  if (!input || !setter) throw new Error('Alan yok')
  await act(async () => { setter.call(input, value); input.dispatchEvent(new Event('input', { bubbles: true })) })
}
async function submit() {
  const form = container.querySelector('form')
  if (!form) throw new Error('Form yok')
  await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
}
async function render(post = vi.fn<ServicePost>(async () => Response.json(service)), dirty = vi.fn(), busy = vi.fn()) {
  const router = createMemoryRouter([{ path: '*', element: <Services post={post} onDirtyChange={dirty} onBusyChange={busy} /> }], { initialEntries: ['/yonetim/hizmetler'] })
  await act(async () => root.render(<NavigationEvents value={listener => (() => { let key = router.state.location.key; return router.subscribe(state => { if (state.location.key !== key) { key = state.location.key; listener(state.location) } }) })()}><RouterProvider router={router} /></NavigationEvents>))
  return { post, dirty, busy, router }
}
async function newService() { await click('Yeni hizmet'); await fill('name', 'Yeni Hizmet'); await fill('duration', '45'); await fill('price', '0,29') }

describe('Hizmet yönetimi', () => {
  it('kayıt boyutu tek üst kontrolden değişir ve ikinci sayfadan ilk sayfaya döner', async () => {
    const { router } = await render()
    vi.mocked(fetch).mockImplementation(async input => {
      const url = new URL(String(input), 'http://test.local'), page = Number(url.searchParams.get('page') ?? 1), pageSize = Number(url.searchParams.get('pageSize') ?? 20)
      return Response.json({ items: [service], page, pageSize, totalCount: 21, hasMore: page < Math.ceil(21 / pageSize) })
    })
    await act(async () => { await router.navigate('/yonetim/hizmetler?sayfa=2&boyut=10') })
    expect(container.querySelectorAll('select[aria-label="Sayfadaki kayıt sayısı"]')).toHaveLength(1)
    const select = container.querySelector<HTMLSelectElement>('select')
    await act(async () => { if (select) { select.value = '50'; select.dispatchEvent(new Event('change', { bubbles: true })) } })
    expect(router.state.location.search).toBe('?boyut=50')
    expect(vi.mocked(fetch).mock.calls.at(-1)?.[0]).toBe('/api/services/?page=1&pageSize=50')
  })
  it('okuma hatasında bilinmeyen kayıt sayısını göstermez; yenileme gerçek listeyi geri getirir', async () => {
    vi.mocked(fetch).mockResolvedValueOnce(new Response(null, { status: 500 }))
    await render()
    expect(container.querySelector('[role="alert"]')).not.toBeNull()
    expect(container.querySelector('nav[aria-label="Hizmet sayfaları"]')).toBeNull()
    await click('Listeyi yenile')
    expect(container.querySelector('[role="alert"]')).toBeNull()
    expect(container.textContent).toContain(service.name)
  })
  it('onay penceresinde Escape iptal eder; silme isteği sürerken pencereyi kapatmaz', async () => {
    let finish: ((response: Response) => void) | undefined
    const { post } = await render(vi.fn<ServicePost>(() => new Promise(resolve => { finish = resolve })))
    await click('Düzenle'); await click('Sil')
    await act(async () => container.querySelector('dialog')?.dispatchEvent(new Event('cancel', { bubbles: true, cancelable: true })))
    expect(container.querySelector('dialog')).toBeNull()
    expect(document.activeElement?.textContent).toBe('Sil')
    await click('Sil')
    await act(async () => {
      const dialog = container.querySelector('dialog')
      dialog?.querySelector<HTMLButtonElement>('button')?.click()
      dialog?.dispatchEvent(new Event('cancel', { bubbles: true, cancelable: true }))
      Array.from(dialog?.querySelectorAll<HTMLButtonElement>('button') ?? []).find(button => button.textContent === 'Vazgeç')?.click()
    })
    const dialog = container.querySelector('dialog')
    await act(async () => dialog?.dispatchEvent(new Event('cancel', { bubbles: true, cancelable: true })))
    expect(container.querySelector('dialog')).toBe(dialog)
    expect(post).toHaveBeenCalledTimes(1)
    await act(async () => finish?.(new Response(null, { status: 500 })))
    expect(container.querySelector('dialog')).toBeNull()
  })
  it('liste yalnız düzenleme bağlantısı sunar; seçili kayıt ayrı formda yüklenir', async () => {
    await render()
    expect(container.querySelector('form')).toBeNull()
    expect(container.querySelector('h1')?.textContent).toBe('Hizmetler')
    expect(container.textContent).not.toContain('Pasifleştir')
    vi.mocked(fetch).mockClear()
    await click('Düzenle')
    expect(container.querySelector('h1')?.textContent).toBe('Hizmeti düzenle')
    expect(container.textContent).toContain(service.name)
    expect(container.querySelector('ul')).toBeNull()
    expect(vi.mocked(fetch).mock.calls.map(call => call[0])).toEqual(['/api/services/service-1'])
  })
  it('taslak ve bekleyen form isteği durum/silme işlemlerini kapatır', async () => {
    let finish: ((response: Response) => void) | undefined
    const { post } = await render(vi.fn<ServicePost>(() => new Promise(resolve => { finish = resolve })))
    await click('Düzenle'); await fill('price', '400')
    for (const text of ['Sil', 'Pasifleştir']) {
      expect(Array.from(container.querySelectorAll('button')).find(button => button.textContent === text)?.disabled).toBe(true)
    }
    await click('Sil'); expect(post).not.toHaveBeenCalled()
    await submit(); expect(post).toHaveBeenCalledTimes(1)
    expect(container.querySelector('fieldset')?.disabled).toBe(true)
    await act(async () => finish?.(new Response(null, { status: 500 })))
  })
  it('durum işleminden sonra GET ile alınan güncel sürümle form kaydeder', async () => {
    const post = vi.fn<ServicePost>(async () => Response.json({ ...service, isActive: false, version: 'version-2' }))
    await render(post); await click('Düzenle')
    vi.mocked(fetch).mockResolvedValueOnce(Response.json({ ...service, name: 'Güncel ad', isActive: false, version: 'version-3' }))
    await click('Pasifleştir'); await click('Durumu değiştir')
    expect(container.querySelector('h1')?.textContent).toBe('Hizmeti düzenle')
    expect(container.textContent).toContain('Güncel ad')
    await fill('price', '400'); await submit()
    expect(post.mock.calls[1]?.slice(0, 2)).toEqual(['/api/services/service-1', { name: 'Güncel ad', durationMinutes: 30, price: '400.00', version: 'version-3' }])
  })
  it('ikinci sayfadan düzenleme, vazgeçme ve kaydetme aynı sayfaya döner', async () => {
    const { router } = await render()
    vi.mocked(fetch).mockImplementation(async input => String(input).includes('?')
      ? Response.json({ items: [service], page: 2, hasMore: false, pageSize: 20, totalCount: 21 }) : Response.json(service))
    vi.mocked(fetch).mockResolvedValueOnce(Response.json({ items: [service], page: 2, hasMore: false, pageSize: 20, totalCount: 21 }))
    await act(async () => { await router.navigate('/yonetim/hizmetler?sayfa=2') })
    await click('Düzenle'); expect(router.state.location.search).toBe('?sayfa=2')
    await click('Vazgeç'); expect(router.state.location.search).toBe('?sayfa=2')
    await click('Düzenle'); await fill('price', '400'); await submit()
    expect(router.state.location.pathname).toBe('/yonetim/hizmetler')
    expect(router.state.location.search).toBe('?sayfa=2')
  })
  it('silme onayı iptal edilebilir; başarı yalnız 204 sonrası görünür ve çift gönderim engellenir', async () => {
    let finish: ((response: Response) => void) | undefined
    const { post } = await render(vi.fn<ServicePost>(() => new Promise(resolve => { finish = resolve })))
    await click('Düzenle'); await click('Sil'); expect(post).not.toHaveBeenCalled()
    expect(document.activeElement?.textContent).toBe('Hizmeti sil')
    await click('Vazgeç'); expect(document.activeElement?.textContent).toBe('Sil')
    await click('Sil'); await click('Hizmeti sil'); await click('İşlem sürüyor…')
    expect(post).toHaveBeenCalledTimes(1)
    expect(post.mock.calls[0]?.slice(0, 2)).toEqual(['/api/services/service-1/delete', { version: 'version-1' }])
    expect(container.textContent).not.toContain('hizmet listesinden silindi.')
    vi.mocked(fetch).mockResolvedValue(Response.json({ items: [], page: 1, hasMore: false, pageSize: 20, totalCount: 0 }))
    await act(async () => finish?.(new Response(null, { status: 204 })))
    expect(container.textContent).toContain('Saç kesimi hizmet listesinden silindi.')
    expect(container.querySelector('fieldset')).toBeNull()
    expect(container.querySelector('ul')).toBeNull()
    expect(container.textContent).toContain('Bu sayfada hizmet yok.')
    expect(container.querySelector('nav[aria-label="Hizmet sayfaları"]')?.textContent).toBe('Kayıt yok')
  })
  it('eski sürümle silme reddedilince kayıt görünür kalır ve tekrar göndermek için yenileme gerekir', async () => {
    const { post } = await render(vi.fn<ServicePost>(async () => new Response(null, { status: 409 })))
    await click('Düzenle'); await click('Sil'); await click('Hizmeti sil')
    expect(container.textContent).toContain('Hizmet kaydı değişti.')
    expect(container.textContent).not.toContain('hizmet listesinden silindi.')
    expect(container.querySelector('button[type="submit"]')?.matches(':disabled')).toBe(true)
    await click('Sil'); expect(post).toHaveBeenCalledTimes(1)
    await click('Güncel kaydı yükle'); expect(container.querySelector('[aria-label="Hizmet silme onayı"]')).toBeNull()
  })
  it('tutarı ondalık metin olarak gönderir; çift ve belirsiz eklemede aynı kimliği korur', async () => {
    let finish: ((response: Response) => void) | undefined
    const post = vi.fn<ServicePost>(() => new Promise<Response>(resolve => { finish = resolve }))
    const { busy } = await render(post); await newService(); await submit(); await submit()
    expect(post).toHaveBeenCalledTimes(1); expect(busy).toHaveBeenLastCalledWith(true)
    const request = post.mock.calls[0]?.[1]
    expect(request).toEqual({ id: expect.any(String), name: 'Yeni Hizmet', durationMinutes: 45, price: '0.29' })
    expect(container.textContent).not.toContain('Hizmet kaydedildi.')
    await act(async () => finish?.(new Response(null, { status: 500 })))
    await submit(); expect(post.mock.calls[1]?.[1]).toEqual(request)
    await act(async () => finish?.(Response.json(service, { status: 201 })))
    expect(container.textContent).toContain('Hizmet kaydedildi.'); expect(container.querySelector('form')).toBeNull()
    expect(busy).toHaveBeenLastCalledWith(false)
  })
  it('ad/süre/fiyat alan hatasını sırayla odaklar ve fazla basamağı yuvarlamaz', async () => {
    const { post } = await render(); await click('Yeni hizmet'); await submit()
    expect(document.activeElement).toBe(container.querySelector('#service-name'))
    await fill('name', 'Hizmet'); await fill('duration', '1.5'); await fill('price', '1.005'); await submit()
    expect(document.activeElement).toBe(container.querySelector('#service-duration'))
    await fill('duration', '30'); await submit()
    expect(document.activeElement).toBe(container.querySelector('#service-price'))
    expect(container.querySelector('#service-price')?.getAttribute('aria-invalid')).toBe('true')
    expect(post).not.toHaveBeenCalled()
  })
  it('sunucunun 400 alan hatasını işlem bittikten sonra odaklar ve taslağı korur', async () => {
    await render(vi.fn<ServicePost>(async () => Response.json({ errors: { price: ['Sentetik fiyat doğrulaması.'] } }, { status: 400 })))
    await newService(); await submit()
    expect(container.querySelector<HTMLInputElement>('#service-price')?.value).toBe('0,29')
    expect(document.activeElement).toBe(container.querySelector('#service-price'))
    expect(container.textContent).toContain('Sentetik fiyat doğrulaması.')
    expect(container.textContent).not.toContain('Hizmet kaydedildi.')
  })
  it('409 taslağını korur; güncel ad/süre/fiyatı yükleyip yeni sürümle düzenler', async () => {
    const post = vi.fn<ServicePost>(async () => new Response(null, { status: 409 }))
    await render(post); await click('Düzenle'); await fill('price', '499,99'); await submit()
    expect(post.mock.calls[0]?.[1]).toEqual({ name: 'Saç kesimi', durationMinutes: 30, price: '499.99', version: 'version-1' })
    expect(container.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true)
    expect(container.querySelector<HTMLInputElement>('#service-price')?.value).toBe('499,99')
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    vi.mocked(fetch).mockResolvedValueOnce(Response.json({ ...service, durationMinutes: 60, price: '900.00', version: 'version-2' }))
    await click('Güncel kaydı yükle'); await fill('price', '999,99'); await submit()
    expect(post.mock.calls[1]?.[1]).toEqual({ name: 'Saç kesimi', durationMinutes: 60, price: '999.99', version: 'version-2' })
  })
  it('durum onayını ve klavye odağını korur; aktif/pasif başarıyı sunucudan sonra gösterir', async () => {
    const post = vi.fn<ServicePost>(async () => Response.json({ ...service, isActive: false, version: 'version-2' }))
    await render(post); expect(container.textContent).toContain('30 dk'); expect(container.textContent).toContain('350,00 ₺')
    await click('Düzenle')
    await click('Pasifleştir'); expect(post).not.toHaveBeenCalled()
    expect(container.querySelector('[aria-label="Hizmet durum değişikliği onayı"]')?.textContent).toContain('Kayıt silinmez; hizmetin adı, süresi ve fiyatı korunur.')
    expect(document.activeElement?.textContent).toBe('Durumu değiştir')
    await click('Vazgeç'); expect(document.activeElement?.textContent).toBe('Pasifleştir')
    await click('Pasifleştir')
    vi.mocked(fetch).mockResolvedValue(Response.json({ ...service, isActive: false, version: 'version-2' }))
    await click('Durumu değiştir')
    expect(post.mock.calls[0]?.[1]).toEqual({ isActive: false, version: 'version-1' })
    expect(container.textContent).toContain('Saç kesimi pasifleştirildi.'); expect(container.textContent).toContain('Aktifleştir')
  })
  it.each([[401, 'Oturumunuz sona erdi.'], [403, 'yetkiniz yok.'], [409, 'kaydı değişti.'], [429, 'Çok sık denendi.'], [500, 'Sonuç doğrulanamadı.']])('%s hatasında başarı üretmez; güncel kaydı yükleme sunar', async (status, text) => {
    await render(vi.fn<ServicePost>(async () => new Response(null, { status }))); await click('Düzenle'); await click('Pasifleştir'); await click('Durumu değiştir')
    expect(container.querySelector('[role="alert"]')?.textContent).toContain(text)
    expect(container.textContent).not.toContain('pasifleştirildi.')
    await click('Güncel kaydı yükle'); expect(container.querySelector('[aria-label="Hizmet durum değişikliği onayı"]')).toBeNull()
  })
  it('yükleme/boş/sayfalama ve bozuk para yanıtını ayırır', async () => {
    let finish: ((response: Response) => void) | undefined
    vi.mocked(fetch).mockImplementationOnce(() => new Promise<Response>(resolve => { finish = resolve }))
    await render(); expect(container.textContent).toContain('Hizmetler yükleniyor…')
    await act(async () => finish?.(Response.json({ items: [], page: 1, hasMore: true, pageSize: 20, totalCount: 21 })))
    expect(container.textContent).toContain('Bu sayfada hizmet yok.')
    vi.mocked(fetch).mockResolvedValueOnce(Response.json({ items: [service], page: 2, hasMore: false, pageSize: 20, totalCount: 21 }))
    await click('Sonraki sayfa'); expect(vi.mocked(fetch).mock.calls.at(-1)?.[0]).toBe('/api/services/?page=2')
    vi.mocked(fetch).mockResolvedValueOnce(Response.json({ items: [{ ...service, price: 350.01 }], page: 2, hasMore: false, pageSize: 20, totalCount: 21 }))
    await click('Listeyi yenile'); expect(container.querySelector('[role="alert"]')?.textContent).toContain('Liste yanıtı doğrulanamadı.')
    expect(container.textContent).not.toContain('350,01 ₺')
  })
})

it('güvenlik reddinde hizmet taslağını ve yeniden denemeyi korur, alanı suçlamaz', async () => {
  const post = vi.fn<ServicePost>().mockRejectedValueOnce(new RequestVerificationError('Güvenlik doğrulaması geçersiz; işlem uygulanmadı.')).mockResolvedValueOnce(Response.json(service))
  await render(post); await newService(); await submit()
  expect(container.querySelector('[role=alert]')?.textContent).toContain('Güvenlik doğrulaması')
  expect(container.querySelector<HTMLInputElement>('#service-name')?.value).toBe('Yeni Hizmet')
  expect(container.querySelector('[aria-invalid=true]')).toBeNull()
  await submit(); expect(post).toHaveBeenCalledTimes(2)
})

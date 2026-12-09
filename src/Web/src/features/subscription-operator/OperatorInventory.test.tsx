// @vitest-environment jsdom
import { act } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import OperatorApplication from './OperatorApplication'
import { createDraft, readInstallations, readServerConnection, readTargetCatalog, verifyDraft, type DraftInput } from './inventoryApi'

const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`
const base = { version: id(1000), createdAt: '2026-11-23T08:00:00Z', updatedAt: '2026-11-23T08:00:00Z' }
const server = (n: number) => ({ ...base, id: id(n), code: `host-${n}`, displayName: `Sunucu ${n}`, coolifyServerUuid: `uuid-${n}`, enabledForProvisioning: false })
const draft: DraftInput = { code: 'ornek-salon', displayName: 'Örnek Salon', serverId: id(51), domain: null, subscriptionTargetId: null }
const installation = (input: DraftInput = draft, n = 100) => ({ ...base, ...input, id: id(n), status: 'Draft' })
const signal = new AbortController().signal
const list = (items: unknown[], page = 1, pageSize = 10, hasMore = false) => Response.json({ items, page, pageSize, hasMore })

function transport(handler: (url: URL, init?: RequestInit) => Promise<Response> | Response) {
  const fetch = vi.fn(async (path: RequestInfo | URL, init?: RequestInit) => {
    if (path === '/api/auth/me') return Response.json({ email: 'operator@example.test', operatorAccess: true, mfaEnabled: true })
    if (path === '/api/auth/csrf') return Response.json({ token: 'test-csrf' })
    return handler(new URL(String(path), 'https://localhost'), init)
  })
  vi.stubGlobal('fetch', fetch)
  return fetch
}

let container: HTMLDivElement, root: Root
beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  vi.spyOn(window, 'confirm').mockReturnValue(true)
  container = document.createElement('div')
  document.body.append(container)
  root = createRoot(container)
})
afterEach(async () => {
  await act(async () => root.unmount())
  container.remove()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

function button(label: string) {
  const result = [...container.querySelectorAll<HTMLButtonElement>('button')].find(item => !item.closest('[hidden], dialog:not([open])') &&
    (item.getAttribute('aria-label') === label || item.textContent === label))
  if (!result) throw new Error(`Düğme bulunamadı: ${label}`)
  return result
}
async function click(label: string) { await act(async () => button(label).click()) }
async function fill(id: string, value: string) {
  const input = container.querySelector<HTMLInputElement>(`#${id}`)
  if (!input) throw new Error(`Alan bulunamadı: ${id}`)
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set?.call(input, value)
    input.dispatchEvent(new Event('input', { bubbles: true }))
  })
}
async function select(selector: string, value: string) {
  const input = container.querySelector<HTMLSelectElement>(selector)
  if (!input) throw new Error(`Seçim bulunamadı: ${selector}`)
  await act(async () => { input.value = value; input.dispatchEvent(new Event('change', { bubbles: true })) })
}
async function render() { await act(async () => root.render(<OperatorApplication />)) }

describe('Merkezi Operatör envanteri', () => {
  it('askı gerekçesi ve onayı ister, belirsiz sonuçta aynı işlemi tekrarlar ve denetim sonucunu gösterir', async () => {
    const path = `/api/control/installations/${id(100)}/lifecycle`
    const sent: unknown[] = []
    let suspended = false
    transport((url, init) => {
      if (url.pathname === path + '/suspend' && init?.method === 'POST') {
        sent.push(JSON.parse(String(init.body)))
        if (sent.length === 1) return new Response(null, { status: 503 })
        suspended = true
        return new Response(null, { status: 204 })
      }
      if (url.pathname === path) return Response.json({ status: suspended ? 'Suspended' : 'Active',
        version: suspended ? id(1001) : base.version, events: suspended ? [{ operationId: id(5), operatorId: id(80),
          outcome: 'Suspended', reason: 'Sentetik gerekçe', occurredAt: base.createdAt }] : [] })
      if (url.pathname.endsWith('/servers')) return list([server(51)], 1, 50)
      if (url.pathname.endsWith('/installations')) return list([{ ...installation(), status: 'Active',
        routingMode: 'CentralPath', lifecycleAvailable: true }])
      return new Response(null, { status: 404 })
    })
    await render()
    const details = container.querySelector('details')!
    await act(async () => { details.open = true; details.dispatchEvent(new Event('toggle')) })
    expect(button('Askıya al').disabled).toBe(true)
    const reason = container.querySelector('textarea')!
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')?.set?.call(reason, 'Sentetik gerekçe')
      reason.dispatchEvent(new Event('input', { bubbles: true }))
    })
    expect(button('Askıya al').disabled).toBe(true)
    await act(async () => container.querySelector<HTMLInputElement>('input[type=checkbox]')!.click())
    await click('Askıya al')
    expect(sent).toHaveLength(1)
    expect(reason.disabled).toBe(true)
    await click('Aynı işlemi yeniden dene')
    expect(sent[1]).toEqual(sent[0])
    expect(sent[0]).toMatchObject({ version: base.version, reason: 'Sentetik gerekçe', confirmed: true })
    expect(container.textContent).toContain('İşletme askıya alındı.')
    expect(container.textContent).toContain(id(80))
    expect(button('Yeniden etkinleştir').disabled).toBe(true)
  })

  it('Owner hazır kaydını gösterir ve ikinci onaydan sonra sürüme bağlı aktivasyon talebi gönderir', async () => {
    const path = `/api/control/installations/${id(100)}/onboarding`
    const requests = transport((url, init) => {
      if (url.pathname === path + '/activate' && init?.method === 'POST')
        return new Response(null, { status: 202 })
      if (url.pathname === path) return Response.json({ status: 'ReadyForActivation', version: base.version,
        routingRevision: 2, events: ['OwnerReady', 'Provision'].map(outcome => ({ outcome,
          operatorId: id(80), occurredAt: base.createdAt, correlationId: id(90), password: 'never visible' })) })
      if (url.pathname.endsWith('/servers')) return list([server(51)], 1, 50)
      if (url.pathname.endsWith('/installations')) return list([{ ...installation(), status: 'ReadyForActivation', onboardingAvailable: true }])
      return new Response(null, { status: 404 })
    })
    await render()
    const details = container.querySelector('details')
    if (!details) throw new Error('Kurulum ayrıntısı bulunamadı')
    await act(async () => { details.open = true; details.dispatchEvent(new Event('toggle')) })
    expect(container.textContent).toContain('Owner parolası ve MFA doğrulandı')
    expect(container.textContent).not.toContain('never visible')
    await click('Aktivasyonu değerlendir')
    expect(requests.mock.calls.filter(([, init]) => init?.method === 'POST')).toHaveLength(0)
    await click('Aktivasyon onayını kaydet')
    const writes = requests.mock.calls.filter(([, init]) => init?.method === 'POST')
    expect(writes).toHaveLength(1)
    expect(writes[0][0]).toBe(path + '/activate')
    expect(JSON.parse(String(writes[0][1]?.body))).toEqual({ operationId: id(90), version: base.version })
  })

  it('bağlantıyı yalnız eylemden sonra ve çift tıklamada tek kez sorgular; sonucu kurulum izninden ayrı gösterir', async () => {
    let resolveCheck: ((value: Response) => void) | undefined
    const check = new Promise<Response>(resolve => { resolveCheck = resolve })
    const path = `/api/control/servers/${id(51)}/connection`
    const requests = transport(url => {
      if (url.pathname === path) return check
      return url.pathname.endsWith('/servers') ? list([server(51)]) : list([])
    })
    await render(); await click('Sunucular')
    expect(requests.mock.calls.some(([url]) => url === path)).toBe(false)
    const action = button('Bağlantıyı kontrol et · Sunucu 51')
    await act(async () => { action.click(); action.click() })
    expect(requests.mock.calls.filter(([url]) => url === path)).toHaveLength(1)
    expect(button('Kontrol ediliyor · Sunucu 51').disabled).toBe(true)
    await act(async () => resolveCheck?.(Response.json({ serverId: id(51), status: 'Verified', checkedAt: base.createdAt,
      coolifyVersion: '4.7.5', privateKey: 'fake-private-key' })))
    expect(container.textContent).toContain('Bağlantı doğrulandı.')
    expect(container.textContent).toContain('Coolify 4.7.5')
    expect(container.textContent).toContain('İzin yok')
    expect(container.textContent).not.toContain('fake-private-key')
  })

  it.each([{ serverId: id(50) }, { status: 'other' }, { checkedAt: 'unknown' }, { coolifyVersion: 'secret' },
    { status: 'Forbidden', coolifyVersion: '4.7.5' }])('bağlantı DTO sözleşmesini denetler (%j)', async override => {
    transport(() => Response.json({ serverId: id(51), status: 'Verified', checkedAt: base.createdAt, coolifyVersion: '4.7.5', ...override }))
    await expect(readServerConnection(id(51), signal)).rejects.toMatchObject({ kind: 'invalid' })
  })

  it('hasMore ile sayfalar, boyut değiştiğinde ilk sayfaya döner ve kapanan görünümün yanıtını kullanmaz', async () => {
    let resolveOld: ((value: Response) => void) | undefined
    const old = new Promise<Response>(resolve => { resolveOld = resolve })
    const reads = transport((url) => {
      const page = Number(url.searchParams.get('page')), size = Number(url.searchParams.get('pageSize'))
      if (url.pathname.endsWith('/servers')) return list([server(51)], page, size)
      if (page === 3) return old
      return list(Array.from({ length: size }, (_, index) => installation({ ...draft, displayName: `Kayıt ${page}-${index}`, code: `kod-${index}` }, index)), page, size, true)
    })
    await render()
    expect(container.textContent).toContain('Kayıt 1-0')
    expect(container.textContent).not.toContain('Sayfa 1 /')
    await click('Sonraki sayfa')
    expect(container.textContent).toContain('Kayıt 2-0')
    await select('select[aria-label="Sayfadaki kayıt sayısı"]', '20')
    expect(reads.mock.calls.some(([url]) => url === '/api/control/installations?page=1&pageSize=20')).toBe(true)
    await click('Sonraki sayfa'); await click('Sonraki sayfa')
    await click('Sunucular')
    await act(async () => resolveOld?.(list([installation({ ...draft, displayName: 'Geç gelen kayıt' })], 3, 20)))
    expect(container.textContent).not.toContain('Geç gelen kayıt')
    expect(container.textContent).toContain('Sunucu 51')
    expect(container.textContent).toContain('İzin yok')
    expect(reads.mock.calls.find(([url]) => String(url).includes('installations?page=3'))?.[1]?.signal?.aborted).toBe(true)
  })

  it('katalogların ikinci sayfalarını tek tek yükler, manuel kodu ve kaydedilmemiş formu korur, tek CSRF POST gönderir', async () => {
    let finish: ((response: Response) => void) | undefined
    const save = new Promise<Response>(resolve => { finish = resolve })
    const fetch = transport((url, init) => {
      const page = Number(url.searchParams.get('page')), size = Number(url.searchParams.get('pageSize'))
      if (url.pathname === '/api/targets') {
        expect(url.searchParams.get('includeSummary')).toBe('false')
        return Response.json({ page, total: 13, items: Array.from({ length: page === 1 ? 12 : 1 }, (_, i) => ({ id: `firm-${page}-${i}`, name: `Firma ${page}-${i}` })) })
      }
      if (url.pathname.endsWith('/servers')) return page === 1 ? list(Array.from({ length: 50 }, (_, i) => server(i + 1)), 1, 50, true) : list([server(51)], 2, 50)
      if (init?.method === 'POST') return save
      return list([], page, size)
    })
    await render(); await click('Yeni işletme taslağı')
    await click('Daha fazla sunucu yükle'); await click('Daha fazla abonelik hedefi yükle')
    expect(container.querySelector('#draft-subscriptionTargetId')?.textContent).toContain('Firma 2-0')
    await fill('draft-displayName', 'Örnek İşletme')
    expect(container.querySelector<HTMLInputElement>('#draft-code')?.value).toBe('ornek-isletme')
    await fill('draft-code', ' ORNEK-SALON '); await fill('draft-displayName', ' Örnek Salon ')
    await select('#draft-serverId', id(51))
    vi.mocked(window.confirm).mockReturnValueOnce(false)
    await click('Hesap güvenliği')
    expect(button('Taslak oluştur').disabled).toBe(false)
    await click('Hesap güvenliği'); await click('İşletmeler'); await click('Taslağa dön')
    expect(container.querySelector<HTMLInputElement>('#draft-code')?.value).toBe(' ORNEK-SALON ')
    const form = container.querySelector('form')
    await act(async () => {
      for (let i = 0; i < 2; i++) form?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
    })
    const writes = fetch.mock.calls.filter(([, init]) => init?.method === 'POST')
    expect(writes).toHaveLength(1)
    expect(writes[0][1]?.headers).toMatchObject({ 'X-CSRF-TOKEN': 'test-csrf' })
    expect(JSON.parse(String(writes[0][1]?.body))).toEqual(draft)
    expect(button('Hesap güvenliği').disabled).toBe(true)
    await act(async () => finish?.(Response.json(installation(), { status: 201 })))
    expect(container.textContent).toContain('İşletme taslağı oluşturuldu.')
    expect(fetch.mock.calls.filter(([url]) => url === '/api/control/installations?page=1&pageSize=10')).toHaveLength(3)
  })

  it('boş sunucu için gönderimi engeller ve bozuk hedef kataloğunu boş katalog olarak sunmaz', async () => {
    transport(url => url.pathname === '/api/targets' ? Response.json({ page: 1, total: 1, items: [] }) :
      list([], 1, Number(url.searchParams.get('pageSize'))))
    await render(); await click('Yeni işletme taslağı')
    expect(container.textContent).toContain('Kayıtlı sunucu yok.')
    expect(container.textContent).toContain('Abonelik hedefi eşlemeden devam edebilirsiniz.')
    expect(button('Taslak oluştur').disabled).toBe(true)
  })

  it.each([[400, 'validation'], [401, 'session'], [403, 'forbidden'], [404, 'missing'], [429, 'limited'], [503, 'unavailable']] as const)(
    '%s okuma hatasını ayrı sınıflandırır ve ham mesajı kullanmaz', async (status, kind) => {
      transport(() => Response.json({ title: 'postgres://internal' }, { status, headers: { 'Retry-After': '20' } }))
      await expect(readInstallations(1, 10, signal)).rejects.toMatchObject({ kind, message: expect.not.stringContaining('postgres://') })
    })

  it.each([['İşletme kodu zaten kayıtlı.', 'code'], ['Alan adı zaten kayıtlı.', 'domain'], ['Abonelik hedefi zaten eşlenmiş.', 'subscriptionTargetId']])(
    '409 yanıtındaki tek alanı işaretler ve başarı saymaz', async (title, field) => {
      transport(() => Response.json({ title, detail: 'internal' }, { status: 409 }))
      await expect(createDraft(draft)).rejects.toMatchObject({ kind: 'conflict', field })
    })

  it('geçersiz JSON, DTO, beklenmeyen 201 ve ağ hatasını ayırır', async () => {
    transport(() => new Response('{'))
    await expect(readInstallations(1, 10, signal)).rejects.toMatchObject({ kind: 'invalid' })
    transport(() => list([{ ...installation(), status: 'Active' }]))
    await expect(readInstallations(1, 10, signal)).rejects.toMatchObject({ kind: 'invalid' })
    transport(() => Response.json(installation({ ...draft, domain: 'kayit.example' }), { status: 201 }))
    await expect(createDraft(draft)).rejects.toMatchObject({ kind: 'uncertain' })
    transport(() => { throw new TypeError('internal') })
    await expect(readTargetCatalog(1, signal)).rejects.toMatchObject({ kind: 'network' })
  })

  it('aktif işletmeyi doğrulanmış alan adıyla listeler ve taslak yanıtında reddeder', async () => {
    const active = { ...installation({ ...draft, domain: 'salon.example.test' }), status: 'Active' }
    transport(() => list([active]))
    await expect(readInstallations(1, 10, signal)).resolves.toMatchObject({ items: [active] })
    transport(() => Response.json(active, { status: 201 }))
    await expect(createDraft({ ...draft, domain: active.domain })).rejects.toMatchObject({ kind: 'uncertain' })
  })

  it('merkezi path kaydını kendi domain alanı olmadan listeler', async () => {
    const active = { ...installation(), status: 'Active', routingMode: 'CentralPath' }
    transport(() => list([active]))
    await expect(readInstallations(1, 10, signal)).resolves.toMatchObject({ items: [active] })
    transport(() => Response.json({ ...active, status: 'Draft' }, { status: 201 }))
    await expect(createDraft(draft)).rejects.toMatchObject({ kind: 'uncertain' })
  })

  it('zaman aşımında otomatik POST tekrarlamaz ve aynı kodun diğer alanlarını ikinci sayfada doğrular', async () => {
    let candidate = installation()
    const fetch = transport((url, init) => {
      if (init?.method === 'POST') throw new DOMException('timeout', 'TimeoutError')
      return url.searchParams.get('page') === '1'
        ? list(Array.from({ length: 50 }, (_, i) => installation({ ...draft, code: `baslangic-${i}` }, i)), 1, 50, true)
        : list([candidate], 2, 50)
    })
    await expect(createDraft(draft)).rejects.toMatchObject({ kind: 'uncertain' })
    await expect(verifyDraft(draft, signal)).resolves.toBe('match')
    candidate = installation({ ...draft, domain: 'farkli.example' })
    await expect(verifyDraft(draft, signal)).resolves.toBe('different')
    candidate = installation({ ...draft, code: 'baska-kod' })
    await expect(verifyDraft(draft, signal)).resolves.toBe('unknown')
    expect(fetch.mock.calls.filter(([, init]) => init?.method === 'POST')).toHaveLength(1)
  })
})

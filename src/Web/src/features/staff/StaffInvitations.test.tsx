// @vitest-environment jsdom
import { act } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from '../../App'
import StaffInvitations from './StaffInvitations'

let container: HTMLDivElement
let root: Root
beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  container = document.createElement('div')
  document.body.append(container)
  root = createRoot(container)
})
afterEach(async () => { await act(async () => root.unmount()); container.remove(); vi.unstubAllGlobals() })
async function fill(id: string, value: string) {
  const input = container.querySelector<HTMLInputElement>(`#${id}`)
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set
  if (!input || !setter) throw new Error('Davet alanı yok')
  await act(async () => { setter.call(input, value); input.dispatchEvent(new Event('input', { bubbles: true })) })
}
async function click(text: string) {
  const button = Array.from(container.querySelectorAll<HTMLButtonElement>('button, a[data-navigation]')).find(item => item.textContent === text)
  if (!button) throw new Error('Davet butonu yok')
  await act(async () => button.click())
}
async function submit(label: string) {
  const form = container.querySelector(`form[aria-label="${label}"]`)
  if (!form) throw new Error('Davet formu yok')
  await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
}
async function acceptApp(response: () => Promise<Response>) {
  const requests = vi.fn(async (path: string) => {
    if (path === '/api/auth/me') return new Response(null, { status: 401 })
    if (path === '/api/auth/csrf') return Response.json({ token: 'synthetic-csrf' })
    if (path === '/api/staff-invitations/accept') return response()
    throw new Error('Beklenmeyen istek')
  })
  vi.stubGlobal('fetch', requests)
  await act(async () => root.render(<App />))
  await click('Çalışan davetim var')
  return requests
}
async function fillAccept(confirm = 'Synthetic!Staff123') {
  await fill('accept-email', 'staff@example.test')
  await fill('accept-token', 'synthetic-invitation')
  await fill('accept-password', 'Synthetic!Staff123')
  await fill('accept-confirm', confirm)
}

describe('Çalışan daveti', () => {
  it('seçilen izinleri davete ekler ve bağımlı izinleri ajanda izniyle birlikte tutar', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json([])))
    const post = vi.fn(async () => Response.json({ id: 'invite-1', token: 'synthetic', expiresAt: '2026-10-02T00:00:00Z' }))
    await act(async () => root.render(<StaffInvitations post={post} disabled={false} onBusyChange={vi.fn()} />))
    const checkboxes = Array.from(container.querySelectorAll<HTMLInputElement>('input[type="checkbox"]'))
    const agenda = checkboxes.find(box => box.labels?.[0]?.textContent?.includes('Ajanda ve randevu'))
    const create = checkboxes.find(box => box.labels?.[0]?.textContent?.includes('Yeni randevu oluşturma'))
    const reschedule = checkboxes.find(box => box.labels?.[0]?.textContent?.includes('Tarih ve saat değiştirme'))
    const reassign = checkboxes.find(box => box.labels?.[0]?.textContent?.includes('Başka personele taşıma'))
    expect(agenda).toBeDefined()
    expect(create).toBeDefined()
    expect(reschedule).toBeDefined()
    expect(reassign).toBeDefined()
    expect(container.textContent).toContain('Randevunun zamanını değiştirme ve başka personele atama ayrı izinlerdir.')
    await act(async () => create?.click())
    expect(agenda?.checked).toBe(true)
    await act(async () => agenda?.click())
    expect(create?.checked).toBe(false)
    await act(async () => reschedule?.click())
    expect(agenda?.checked).toBe(true)
    expect(reassign?.checked).toBe(false)
    await act(async () => reassign?.click())
    await act(async () => { create?.click(); checkboxes[0]?.click() })
    await fill('invite-email', 'staff@example.test')
    await submit('Çalışan daveti oluştur')
    expect(post).toHaveBeenCalledWith('/api/staff-invitations/', {
      email: 'staff@example.test', verifiedRecipient: true,
      permissions: ['AppointmentRead', 'AppointmentReschedule', 'AppointmentReassign', 'AppointmentCreate'],
    })
  })
  it('sayfaya dönüşte davetleri okur; form taslağını korur ve olayı çoğaltmaz', async () => {
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible')
    const requests = vi.fn().mockResolvedValueOnce(Response.json([{ id: 'invite-1', email: 'staff@example.test', expiresAt: '2026-10-02T00:00:00Z' }]))
      .mockResolvedValueOnce(Response.json([]))
    vi.stubGlobal('fetch', requests)
    await act(async () => root.render(<StaffInvitations post={vi.fn()} disabled={false} onBusyChange={vi.fn()} />))
    await fill('invite-email', 'draft@example.test')
    await act(async () => { window.dispatchEvent(new Event('focus')); document.dispatchEvent(new Event('visibilitychange')) })
    expect(requests).toHaveBeenCalledTimes(2)
    expect(container.textContent).toContain('Geçerli bekleyen davet yok.')
    expect(container.querySelector<HTMLInputElement>('#invite-email')?.value).toBe('draft@example.test')
    vi.restoreAllMocks()
  })
  it('bozuk liste yanıtını boş liste veya geçerli davet olarak göstermez', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json([{ id: 'invite-1', email: 'staff@example.test', expiresAt: 'invalid' }])))
    await act(async () => root.render(<StaffInvitations post={vi.fn()} disabled={false} onBusyChange={vi.fn()} />))
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('Davet listesi doğrulanamadı')
    expect(container.textContent).not.toContain('Geçerli bekleyen davet yok.')
    expect(container.querySelectorAll('li')).toHaveLength(0)
  })
  it.each([null, { id: 'invite-1', token: '', expiresAt: '2026-10-02T00:00:00Z' },
    { id: 'invite-1', token: 'synthetic', expiresAt: 'invalid' }])('bozuk kod yanıtını teslim kodu olarak sunmaz (%j)', async body => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json([])))
    const post = vi.fn(async () => Response.json(body))
    await act(async () => root.render(<StaffInvitations post={post} disabled={false} onBusyChange={vi.fn()} />))
    await fill('invite-email', 'staff@example.test')
    await act(async () => container.querySelector<HTMLInputElement>('input[type="checkbox"]')?.click())
    await submit('Çalışan daveti oluştur')
    expect(container.querySelector('#issued-invitation')).toBeNull()
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('sonucu doğrulanamadı')
    expect(post).toHaveBeenCalledTimes(1)
  })
  it('boş listede yenileme göstermez; yükleme hatasından yeniden deneyerek toparlanır', async () => {
    const fetchInvitations = vi.fn().mockResolvedValueOnce(new Response(null, { status: 503 })).mockResolvedValueOnce(Response.json([]))
    vi.stubGlobal('fetch', fetchInvitations)
    const post = vi.fn()
    await act(async () => root.render(<StaffInvitations post={post} disabled={false} onBusyChange={vi.fn()} />))
    expect(container.querySelector('[role="alert"]')).not.toBeNull()
    expect(container.textContent).not.toContain('Geçerli bekleyen davet yok.')
    await click('Davetleri yenile')
    expect(fetchInvitations).toHaveBeenCalledTimes(2)
    expect(post).not.toHaveBeenCalled()
    expect(container.querySelector('[role="alert"]')).toBeNull()
    expect(container.textContent).toContain('Geçerli bekleyen davet yok.')
    expect(container.textContent).not.toContain('Davetleri yenile')
  })
  it('alıcı onayı ister, çift üretimi engeller; kodu geçici/maskeli gösterir ve iptalde temizler', async () => {
    let issued = false
    vi.stubGlobal('fetch', vi.fn(async () => Response.json(issued ? [{ id: 'invite-1', email: 'staff@example.test', expiresAt: '2026-10-02T00:00:00Z' }] : [])))
    let finish: ((response: Response) => void) | undefined
    const waiting = new Promise<Response>(resolve => { finish = resolve })
    const post = vi.fn(async (path: string) => {
      if (path.endsWith('/revoke')) { issued = false; return new Response(null, { status: 204 }) }
      return waiting
    })
    await act(async () => root.render(<StaffInvitations post={post} disabled={false} onBusyChange={vi.fn()} />))
    await fill('invite-email', 'staff@example.test')
    expect(container.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true)
    await submit('Çalışan daveti oluştur')
    expect(post).not.toHaveBeenCalled()
    const checkbox = container.querySelector<HTMLInputElement>('input[type="checkbox"]')
    if (!checkbox) throw new Error('Alıcı onayı yok')
    await act(async () => checkbox.click())
    await submit('Çalışan daveti oluştur')
    await submit('Çalışan daveti oluştur')
    expect(post).toHaveBeenCalledTimes(1)
    expect(container.querySelector<HTMLInputElement>('#invite-email')?.disabled).toBe(true)
    if (!finish) throw new Error('Yanıt yok')
    issued = true
    await act(async () => finish?.(Response.json({ id: 'invite-1', token: 'synthetic-token', expiresAt: '2026-10-02T00:00:00Z' })))
    expect(container.querySelector<HTMLInputElement>('#issued-invitation')?.type).toBe('password')
    expect(container.querySelector<HTMLInputElement>('#issued-invitation')?.value).toBe('synthetic-token')
    expect(container.textContent).not.toContain('synthetic-token')
    expect(container.textContent).not.toContain('Davetleri yenile')
    await click('Daveti iptal et')
    expect(container.querySelector('#issued-invitation')).toBeNull()
    expect(container.textContent).toContain('Geçerli bekleyen davet yok')
  })

  it('kabulde çift gönderimi engeller ve otomatik giriş yerine normal girişe döner', async () => {
    let finish: ((response: Response) => void) | undefined
    const waiting = new Promise<Response>(resolve => { finish = resolve })
    const requests = await acceptApp(() => waiting)
    await fillAccept()
    await submit('Çalışan davetini kabul et')
    await submit('Çalışan davetini kabul et')
    expect(requests.mock.calls.filter(([path]) => path === '/api/staff-invitations/accept')).toHaveLength(1)
    expect(Array.from(container.querySelectorAll<HTMLInputElement>('input')).every(input => input.disabled)).toBe(true)
    if (!finish) throw new Error('Yanıt yok')
    await act(async () => finish?.(new Response(null, { status: 204 })))
    expect(container.textContent).toContain('Çalışan hesabınız açıldı')
    expect(container.textContent).toContain('İşletme girişi')
    expect(container.querySelector('#accept-token')).toBeNull()
    expect(container.querySelector<HTMLInputElement>('#password')?.value).toBe('')
  })

  it('kodu açık onayla gösterip elle seçmeye izin verir, temizlemede kodu kaldırır', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json([])))
    const post = vi.fn(async () => Response.json({ id: 'invite-1', token: 'synthetic-token', expiresAt: '2026-10-02T00:00:00Z' }))
    await act(async () => root.render(<StaffInvitations post={post} disabled={false} onBusyChange={vi.fn()} />))
    await fill('invite-email', 'staff@example.test')
    const checkbox = container.querySelector<HTMLInputElement>('input[type="checkbox"]')
    if (!checkbox) throw new Error('Alıcı onayı yok')
    await act(async () => checkbox.click())
    await submit('Çalışan daveti oluştur')
    expect(Array.from(container.querySelectorAll<HTMLButtonElement>('button, a[data-navigation]')).some(button => button.textContent === 'Davet kodunu kopyala')).toBe(false)
    expect(container.querySelector<HTMLInputElement>('#issued-invitation')?.type).toBe('password')
    await click('Kodu göster')
    const input = container.querySelector<HTMLInputElement>('#issued-invitation')
    if (!input) throw new Error('Kod alanı yok')
    await act(async () => input.focus())
    expect(input.type).toBe('text')
    expect(input.selectionStart).toBe(0)
    expect(input.selectionEnd).toBe('synthetic-token'.length)
    await click('Kodu gizle')
    expect(input.type).toBe('password')
    await click('Kodu teslim ettim, temizle')
    expect(container.querySelector('#issued-invitation')).toBeNull()
  })

  it('parola uyuşmazlığını göndermeden reddeder; iptal/yeniden açmada sırları temizler', async () => {
    const requests = await acceptApp(async () => new Response(null, { status: 204 }))
    expect(document.activeElement).toBe(container.querySelector('h1'))
    await fillAccept('different')
    await submit('Çalışan davetini kabul et')
    expect(container.textContent).toContain('aynı olmalı')
    expect(requests.mock.calls.some(([path]) => path === '/api/staff-invitations/accept')).toBe(false)
    expect(container.querySelector<HTMLInputElement>('#accept-password')?.value).toBe('')
    const confirm = container.querySelector<HTMLInputElement>('#accept-confirm')
    const alert = container.querySelector('[role="alert"]')
    expect(confirm?.value).toBe('')
    expect(confirm?.getAttribute('aria-invalid')).toBe('true')
    expect(confirm?.getAttribute('aria-describedby')).toBe(alert?.id)
    expect(confirm?.closest('[data-ui-control]')?.nextElementSibling).toBe(alert)
    expect(document.activeElement).toBe(alert)
    await fill('accept-password', 'Synthetic!Staff123')
    expect(confirm?.hasAttribute('aria-invalid')).toBe(false)
    expect(confirm?.hasAttribute('aria-describedby')).toBe(false)
    expect(container.querySelector('[role="alert"]')).toBeNull()
    await click('Girişe dön')
    await click('Çalışan davetim var')
    expect(container.querySelector<HTMLInputElement>('#accept-token')?.value).toBe('')
    expect(document.activeElement).toBe(container.querySelector('h1'))
  })

  it.each([400, 429, 500])('hata/limit (%i) yanıtında sırları temizler, başarı iddia etmez', async status => {
    await acceptApp(async () => status === 400 ? Response.json({ title: 'Davet geçersiz.' }, { status }) : new Response(null, { status }))
    await fillAccept()
    await submit('Çalışan davetini kabul et')
    expect(container.querySelector('[role="alert"]')).not.toBeNull()
    expect(container.querySelector<HTMLInputElement>('#accept-token')?.value).toBe('')
    expect(container.querySelector<HTMLInputElement>('#accept-password')?.value).toBe('')
    expect(container.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(false)
  })

  it('bağlantı belirsizliğinde otomatik tekrar yapmaz', async () => {
    const requests = await acceptApp(async () => { throw new TypeError('synthetic network failure') })
    await fillAccept()
    await submit('Çalışan davetini kabul et')
    expect(container.textContent).toContain('otomatik tekrar yapılmadı')
    expect(requests.mock.calls.filter(([path]) => path === '/api/staff-invitations/accept')).toHaveLength(1)
  })

  it('Staff kendi hesabını görür, Owner formlarını göremez', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json({ email: 'staff@example.test', staffAccess: true, ownerAccess: false, mfaEnabled: false })))
    await act(async () => root.render(<App />))
    const securitySummary = container.querySelector('[aria-label="Güvenlik durumu"]')
    expect(securitySummary?.textContent).toContain('MFA kapalı')
    expect(securitySummary?.textContent).not.toContain('Kurtarma e-postası')
    expect(container.querySelector('form[aria-label="MFA kurtarma kodlarını yenile"]')).toBeNull()
    expect(container.textContent).toContain('staff@example.test')
    expect(container.querySelector('form[aria-label="Parola değiştirme"]')).not.toBeNull()
    expect(container.textContent).not.toContain('Davet oluştur')
    expect(container.textContent).not.toContain('Bekleyen davetler')
    expect(container.textContent).not.toContain('İki aşamalı girişi kurun')
  })
})

 it('native e-posta hatasını alan etiketiyle ilişkilendirir ve düzenleyince temizler', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => Response.json([])))
  await act(async () => root.render(<StaffInvitations post={vi.fn()} disabled={false} onBusyChange={vi.fn()} />))
  const input = container.querySelector<HTMLInputElement>('#invite-email')
  if (!input) throw new Error('E-posta alanı yok')
  await act(async () => input.dispatchEvent(new Event('invalid', { bubbles: false, cancelable: true })))
  expect(input.getAttribute('aria-invalid')).toBe('true')
  expect(input.getAttribute('aria-describedby')).toBe('invite-email-error')
  expect(container.querySelector('#invite-email-error')?.textContent).toContain('Geçerli bir e-posta')
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set
  if (!setter) throw new Error('Input setter yok')
  await act(async () => { setter.call(input, 'synthetic@example.test'); input.dispatchEvent(new Event('input', { bubbles: true })) })
  expect(input.getAttribute('aria-invalid')).toBeNull()
  expect(container.querySelector('#invite-email-error')).toBeNull()
 })

// @vitest-environment jsdom
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { expect, it, vi } from 'vitest'
import OwnerAccountSetup from './OwnerAccountSetup'

it('doğrulama özetiyle kurulum sırrını ayırır, geçersiz izni gösterir ve kodları saklamaz', async () => {
  const verifier = 'AB'.repeat(32)
  const digest = 'CD'.repeat(32)
  const codes = Array.from({ length: 8 }, (_, index) => 'sentetik-kod-' + index)
  let check = 0
  const digestInput = vi.fn(async () => new Uint8Array(32).fill(205).buffer)
  const fetcher = vi.fn(async (path: string) => {
    if (path.endsWith('/csrf')) return Response.json({ token: 'csrf-test' })
    if (path.endsWith('/check') && check++ === 0) return new Response(null, { status: 400 })
    if (path.endsWith('/check')) return Response.json({ authenticator: 'A'.repeat(32), challenge: 'challenge-test', recovery: true })
    return Response.json({ recoveryCodes: codes, recovery: true })
  })
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  vi.stubGlobal('crypto', { getRandomValues: (bytes: Uint8Array) => bytes.fill(171), subtle: { digest: digestInput } })
  vi.stubGlobal('fetch', fetcher)
  const element = document.createElement('div')
  document.body.append(element)
  const root = createRoot(element)
  async function click(label: string) {
    const button = [...element.querySelectorAll('button')].find(item => item.textContent === label)
    if (!button) throw new Error('Düğme bulunamadı')
    await act(async () => button.click())
  }
  try {
    await act(async () => root.render(<OwnerAccountSetup slug="fixture-a" />))
    await click('Doğrulama kodu oluştur')
    expect(element.querySelector<HTMLInputElement>('#owner-verification')?.value).toBe(digest)
    expect(digestInput).toHaveBeenCalledWith('SHA-256', new TextEncoder().encode('fixture-a:' + verifier))
    expect(element.innerHTML).not.toContain(verifier)
    await click('Onayı kontrol et')
    expect(element.querySelector('[role=alert]')?.textContent).toContain('Süresi dolan, kullanılan veya iptal edilen')
    await click('Onayı kontrol et')
    const password = element.querySelector<HTMLInputElement>('#owner-password')
    const code = element.querySelector<HTMLInputElement>('#owner-code')
    const form = element.querySelector('form')
    if (!password || !code || !form) throw new Error('Kurulum formu bulunamadı')
    password.value = 'Sentetik!1234'
    code.value = '123456'
    await act(async () => form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })))
    expect(element.querySelectorAll('li')).toHaveLength(8)
    expect(element.querySelector('a')?.getAttribute('href')).toBe('/isletme/fixture-a/giris')
    expect(fetcher).toHaveBeenLastCalledWith('/isletme/fixture-a/api/owner-access/complete', expect.objectContaining({
      mode: 'same-origin', cache: 'no-store', redirect: 'error', referrerPolicy: 'no-referrer',
      body: JSON.stringify({ verifier, challenge: 'challenge-test', password: 'Sentetik!1234', code: '123456' }),
    }))
    expect(localStorage.length).toBe(0)
    expect(sessionStorage.length).toBe(0)
    expect(location.hash + location.search).toBe('')
  } finally {
    await act(async () => root.unmount())
    element.remove()
    vi.unstubAllGlobals()
  }
})

// @vitest-environment jsdom
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import { MemoryRouter } from 'react-router'
import { expect, it, vi } from 'vitest'
import AppointmentPendingNotice from './AppointmentPendingNotice'

it('görünür panelde yeni talebi bildirir, gizli panelde sorgulamaz ve bekleme sınırına uyar', async () => {
  vi.useFakeTimers()
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible')
  const fetch = vi.fn()
    .mockResolvedValueOnce(Response.json({ totalCount: 0, latestPublicRequestAt: null }))
    .mockResolvedValueOnce(Response.json({ totalCount: 1, latestPublicRequestAt: '2026-10-16T01:15:00Z' }))
    .mockResolvedValueOnce(new Response(null, { status: 429, headers: { 'Retry-After': '120' } }))
    .mockResolvedValueOnce(new Response(null, { status: 403 }))
  vi.stubGlobal('fetch', fetch)
  const container = document.createElement('div')
  document.body.append(container)
  const root = createRoot(container)
  try {
    await act(async () => root.render(<MemoryRouter><AppointmentPendingNotice disabled={false} /></MemoryRouter>))
    expect(fetch).toHaveBeenCalledTimes(1)
    expect(container.textContent).toBe('')
    visibility.mockReturnValue('hidden')
    await act(async () => vi.advanceTimersByTimeAsync(60_000))
    expect(fetch).toHaveBeenCalledTimes(1)
    visibility.mockReturnValue('visible')
    await act(async () => { document.dispatchEvent(new Event('visibilitychange')) })
    expect(container.querySelector('[role=status]')?.textContent).toContain('Yeni randevu talebi var')
    expect(container.querySelector('a')?.getAttribute('href')).toBe('/yonetim/randevular?gorunum=bekleyen')
    await act(async () => vi.advanceTimersByTimeAsync(60_000))
    expect(fetch).toHaveBeenCalledTimes(3)
    await act(async () => vi.advanceTimersByTimeAsync(60_000))
    expect(fetch).toHaveBeenCalledTimes(3)
    await act(async () => vi.advanceTimersByTimeAsync(60_000))
    expect(fetch).toHaveBeenCalledTimes(4)
    expect(container.textContent).toBe('')
  } finally {
    await act(async () => root.unmount())
    container.remove()
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
    vi.useRealTimers()
  }
})

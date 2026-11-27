// @vitest-environment jsdom
import { act, type ComponentProps } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import Pagination from './Pagination'
let root: Root, container: HTMLDivElement
beforeEach(() => { vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true); container = document.createElement('div'); document.body.append(container); root = createRoot(container) })
afterEach(async () => { await act(async () => root.unmount()); container.remove(); vi.unstubAllGlobals() })
async function render(overrides: Partial<ComponentProps<typeof Pagination>> = {}) {
  const props = { page: 1, pageSize: 20, itemCount: 20, totalCount: 240, hasNext: true, disabled: false, label: 'Test sayfaları', onPageChange: vi.fn(), onPageSizeChange: vi.fn(), ...overrides }
  await act(async () => root.render(<Pagination {...props} />)); return props
}
function button(name: string) { const b = container.querySelector<HTMLButtonElement>(`button[aria-label="${name}"]`); if (!b) throw new Error(name); return b }
it.each([0, 1, 20])('%i kayıt tek sayfada gereksiz işlem üretmez', async totalCount => {
  await render({ totalCount, itemCount: totalCount, hasNext: false }); expect(container.textContent).toContain(totalCount ? `${totalCount} kayıttan 1–${totalCount}` : 'Kayıt yok')
  expect(container.querySelector('button')).toBeNull(); expect(container.querySelectorAll('select')).toHaveLength(totalCount > 10 ? 1 : 0)
})
it.each([0, undefined])('ilk sayfadaki doğrulanmış boş yanıtı gösterir (%s)', async totalCount => {
  await render({ totalCount, itemCount: 0, hasNext: false })
  expect(container.textContent).toContain('Kayıt yok')
  expect(container.textContent).not.toContain('0–0')
})
it.each([{ loading: true }, { hasResult: false, disabled: true }])('boş sonuç doğrulanmadan kayıt yok duyurmaz (%o)', async state => {
  await render({ totalCount: undefined, itemCount: 0, hasNext: false, ...state })
  expect(container.textContent).not.toContain('Kayıt yok')
  expect(container.querySelector('[aria-hidden="true"]')?.textContent).toBe('—')
})
it.each([40, undefined])('boş sonraki sayfada geri dönüşü korur (%s)', async totalCount => {
  const p = await render({ page: 2, knownPages: 2, totalCount, itemCount: 0, hasNext: false })
  expect(container.textContent).toContain('Bu sayfada kayıt yok')
  expect(button('Sonraki sayfa').disabled).toBe(true)
  await act(async () => button('Önceki sayfa').click())
  expect(p.onPageChange).toHaveBeenCalledWith(1)
})
it('iki sayfada ilk/son numara ve önceki/sonraki doğru çalışır', async () => {
  const p = await render({ totalCount: 21 }); expect(button('Önceki sayfa').disabled).toBe(true)
  await act(async () => button('Sayfa 2').click()); expect(p.onPageChange).toHaveBeenCalledWith(2)
  await act(async () => button('Sonraki sayfa').click()); expect(p.onPageChange).toHaveBeenCalledWith(2)
  await render({ page: 2, totalCount: 21, itemCount: 1, hasNext: false }); expect(button('Sonraki sayfa').disabled).toBe(true)
  expect(container.textContent).toContain('21 kayıttan 21–21'); expect(button('Sayfa 2').getAttribute('aria-current')).toBe('page')
})
it('uzun listede kontrollü pencere, ilk/son ve statik ellipsis vardır', async () => {
  const p = await render({ page: 6 }); expect([...container.querySelectorAll('[aria-label^="Sayfa "]')].map(x => x.textContent)).toEqual(['1', '5', '6', '7', '12'])
  expect(container.querySelectorAll('[aria-hidden="true"]')).toHaveLength(4)
  await act(async () => { button('Sayfa 1').click(); button('Sayfa 12').click() }); expect(p.onPageChange).toHaveBeenNthCalledWith(1, 1); expect(p.onPageChange).toHaveBeenNthCalledWith(2, 12)
  expect(container.querySelectorAll('button')).toHaveLength(7)
  expect(button('Sayfa 1').title).toBe('İlk sayfa'); expect(button('Sayfa 12').title).toBe('Son sayfa')
})
it.each([{ disabled: true }, { loading: true }])('yükleme/disabled bütün etkileşimleri kilitler: %o', async state => {
  const p = await render(state); expect(container.querySelector('nav')?.getAttribute('aria-busy')).toBe(state.loading ? 'true' : null)
  for (const b of container.querySelectorAll<HTMLButtonElement>('button')) { expect(b.disabled).toBe(true); b.click() }
  expect(container.querySelector<HTMLSelectElement>('select')?.disabled).toBe(true); expect(p.onPageChange).not.toHaveBeenCalled()
})
it('boyut callbackini korur ve üst kontrol kullanılırsa ikinci seçim üretmez', async () => {
  const p = await render(); const select = container.querySelector('select')
  await act(async () => { if (select) { select.value = '50'; select.dispatchEvent(new Event('change', { bubbles: true })) } }); expect(p.onPageSizeChange).toHaveBeenCalledWith(50)
  await render({ hidePageSize: true }); expect(container.querySelector('select')).toBeNull()
})
it('filtre toplamı daraltınca geçersiz sayfayı düzeltir; pending sonuçla düzeltmez', async () => {
  const p = await render({ page: 12, totalCount: 21, itemCount: 0, disabled: true }); expect(p.onPageChange).not.toHaveBeenCalled()
  await render({ page: 12, totalCount: 21, itemCount: 0, onPageChange: p.onPageChange }); expect(p.onPageChange).toHaveBeenCalledExactlyOnceWith(2)
})
it('cursor kipinde bilinen toplamı veya son sayfayı uydurmaz', async () => {
  const p = await render({ page: 3, knownPages: 3, totalCount: undefined, itemCount: 7 }); expect(container.textContent).toContain('41–47 kayıt · Sayfa 3')
  expect(container.querySelector('[title="Son sayfa"]')).toBeNull(); expect(container.textContent).not.toContain('/ 3')
  await act(async () => button('Sonraki sayfa').click()); expect(p.onPageChange).toHaveBeenCalledWith(4)
})

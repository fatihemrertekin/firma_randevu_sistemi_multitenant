// @vitest-environment jsdom
import { act, createRef, useEffect } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import AccessManagement from './AccessManagement'

type ListProps = { onListSettled?: (ready: boolean) => void }
vi.mock('./StaffAccounts', () => ({
  default: function SettledAccounts({ onListSettled }: ListProps) {
    useEffect(() => { onListSettled?.(true) }, [onListSettled])
    return <section><h2 id="staff-accounts-title" tabIndex={-1}>Hesaplar</h2></section>
  },
}))
vi.mock('./StaffInvitations', () => ({
  default: function SettledInvitations({ onListSettled }: ListProps) {
    useEffect(() => { onListSettled?.(true) }, [onListSettled])
    return <>
      <section><h2 id="staff-invitation-title" tabIndex={-1}>Davet</h2><input id="invite-email" /></section>
      <section><h2 id="pending-invitations-title" tabIndex={-1}>Bekleyen</h2></section>
    </>
  },
}))
vi.mock('./StaffPasswordReset', () => ({ default: () => <section><h2 id="staff-reset-title" tabIndex={-1}>Sıfırlama</h2></section> }))

let container: HTMLDivElement, root: Root
const scroll = vi.fn()
const originalScroll = Object.getOwnPropertyDescriptor(Element.prototype, 'scrollIntoView')
beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  Object.defineProperty(Element.prototype, 'scrollIntoView', { configurable: true, value: scroll })
  scroll.mockClear(); container = document.createElement('div'); document.body.append(container); root = createRoot(container)
})
afterEach(async () => {
  await act(async () => root.unmount()); container.remove(); vi.unstubAllGlobals()
  if (originalScroll) Object.defineProperty(Element.prototype, 'scrollIntoView', originalScroll)
  else Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
})
async function render(disabled = false) {
  await act(async () => root.render(<AccessManagement headingRef={createRef()} post={vi.fn()} disabled={disabled} onBusyChange={vi.fn()} />))
}
it('dört kısayol görünür başlığı da açıkça üst hizaya kaydırır, odak ve seçili bölümü günceller', async () => {
  await render()
  const buttons = [...container.querySelectorAll<HTMLButtonElement>('nav button')]
  const ids = ['staff-accounts-title', 'staff-invitation-title', 'pending-invitations-title', 'staff-reset-title']
  for (const [index, button] of buttons.entries()) {
    await act(async () => button.click())
    expect(document.activeElement?.id).toBe(ids[index])
    expect(scroll).toHaveBeenLastCalledWith({ block: 'start', behavior: 'instant' })
    expect(button.getAttribute('aria-current')).toBe('location')
    expect(container.querySelectorAll('nav [aria-current]')).toHaveLength(1)
  }
})
it('Yeni davet alanı odaklanır; bölüm kısayolları davet taslağını kaldırmaz', async () => {
  await render()
  const field = container.querySelector<HTMLInputElement>('#invite-email') as HTMLInputElement
  field.value = 'draft@example.test'
  const create = [...container.querySelectorAll<HTMLButtonElement>('button')].find(b => b.textContent === 'Yeni davet') as HTMLButtonElement
  await act(async () => create.click())
  expect(document.activeElement).toBe(field)
  await act(async () => container.querySelector<HTMLButtonElement>('nav button')?.click())
  expect(container.querySelector('#invite-email')).toBe(field); expect(field.value).toBe('draft@example.test')
})
it('bekleyen işlemde bütün kısayollar kilitli kalır', async () => {
  await render(true)
  for (const button of container.querySelectorAll<HTMLButtonElement>('button')) {
    expect(button.disabled).toBe(true); await act(async () => button.click())
  }
  expect(scroll).not.toHaveBeenCalled()
})

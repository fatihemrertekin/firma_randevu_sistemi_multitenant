// @vitest-environment jsdom
import { act, createRef } from 'react'
import { createRoot, type Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import Button, { IconButton } from './Button'
import { Input, Select, Textarea } from './Controls'
import FormField from './FormField'

let container: HTMLDivElement
let root: Root
beforeEach(() => {
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true)
  container = document.createElement('div'); document.body.append(container); root = createRoot(container)
})
afterEach(async () => { await act(async () => root.unmount()); container.remove(); vi.unstubAllGlobals() })

describe('Ortak UI sözleşmeleri', () => {
  it('bekleyen düğme tekrar göndermez; varsayılan düğme formu submit etmez', async () => {
    const clicked = vi.fn(), submitted = vi.fn((event: React.FormEvent) => event.preventDefault())
    await act(async () => root.render(<form onSubmit={submitted}><Button onClick={clicked}>İptal</Button><Button loading onClick={clicked}>Kaydet</Button></form>))
    const buttons = container.querySelectorAll('button')
    await act(async () => { buttons[0].click(); buttons[1].click() })
    expect(clicked).toHaveBeenCalledTimes(1); expect(submitted).not.toHaveBeenCalled()
    expect(buttons[1].getAttribute('aria-busy')).toBe('true'); expect(buttons[1].disabled).toBe(true)
    await act(async () => root.render(<form onSubmit={submitted}><Button type="submit">Kaydet</Button></form>))
    await act(async () => container.querySelector('button')?.click())
    expect(submitted).toHaveBeenCalledTimes(1)
  })

  it('alan etiketi, yardım ve hata bağı aynı native input/ref üzerinde kalır', async () => {
    const ref = createRef<HTMLInputElement>()
    await act(async () => root.render(<><p id="external-help">Ek bilgi</p><FormField id="name" label="Ad" hint="Yardım" error="Alan hatası">
      <Input ref={ref} name="name" autoComplete="name" aria-describedby="external-help" />
    </FormField></>))
    const input = container.querySelector('input')
    expect(ref.current).toBe(input); expect(container.querySelector('label')?.htmlFor).toBe(input?.id)
    expect(input?.getAttribute('aria-invalid')).toBe('true')
    expect(input?.getAttribute('aria-describedby')).toBe('external-help name-help name-error')
    await act(async () => root.render(<FormField id="name" label="Ad"><Input /></FormField>))
    expect(container.querySelector('input')?.hasAttribute('aria-invalid')).toBe(false)
    expect(container.querySelector('input')?.hasAttribute('aria-describedby')).toBe(false)
  })

  it('kontrollerin native name/disabled/value semantiğini ve ikon adını korur', async () => {
    await act(async () => root.render(<fieldset disabled><Input name="name" defaultValue="Örnek" /><Select name="mode" defaultValue="manual"><option value="manual">Elle</option></Select><Textarea name="notes" defaultValue="Not" /><IconButton aria-label="Menüyü aç"><svg aria-hidden="true" /></IconButton></fieldset>))
    expect(container.querySelector('input')?.matches(':disabled')).toBe(true)
    expect(container.querySelector('select')?.value).toBe('manual')
    expect(container.querySelector('textarea')?.value).toBe('Not')
    expect(container.querySelector('button')?.getAttribute('aria-label')).toBe('Menüyü aç')
  })
})

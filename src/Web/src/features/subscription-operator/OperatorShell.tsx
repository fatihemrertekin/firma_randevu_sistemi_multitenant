import { useEffect, useRef, useState, type ReactNode } from 'react'
import Button, { IconButton } from '../../components/ui/Button'
import mark from '../../assets/firma-randevu-brand-mark.png'
import inventoryStyles from './OperatorInventory.module.css'

export type OperatorView = 'firms' | 'servers' | 'billing' | 'security' | 'draft'
const links = [
  ['firms', 'İşletmeler'], ['servers', 'Sunucular'],
  ['billing', 'Abonelik ve ödemeler'], ['security', 'Hesap güvenliği'],
] as const

export function OperatorBrand() {
  return <div className={inventoryStyles.operatorBrand}>
    <img src={mark} width={1065} height={852} alt="" />
    <div><strong>Firma Randevu</strong><span>Operatör paneli</span></div>
  </div>
}

export default function OperatorShell({ active, view, email, blocked, onView, onLogout, children }: {
  active: boolean
  view: OperatorView
  email: string
  blocked: boolean
  onView: (view: OperatorView) => boolean
  onLogout: () => void
  children: ReactNode
}) {
  const drawer = useRef<HTMLDialogElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)
  const content = useRef<HTMLDivElement>(null)
  const overflow = useRef<string | null>(null)
  const previousView = useRef(view)
  const fromDrawer = useRef(false)
  const [open, setOpen] = useState(false)
  const current = view === 'draft' ? 'firms' : view

  function restoreScroll() {
    if (overflow.current === null) return
    document.body.style.overflow = overflow.current
    overflow.current = null
  }

  useEffect(() => {
    if (!active && drawer.current?.open) drawer.current.close()
  }, [active])
  useEffect(() => {
    if (typeof window.matchMedia !== 'function') return
    const media = window.matchMedia('(max-width: 60rem)')
    const resize = () => { if (!media.matches && drawer.current?.open) drawer.current.close() }
    media.addEventListener('change', resize)
    return () => { media.removeEventListener('change', resize); restoreScroll() }
  }, [])
  useEffect(() => {
    if (!active || previousView.current === view) return
    previousView.current = view
    if (fromDrawer.current) { fromDrawer.current = false; return }
    const heading = [...content.current?.querySelectorAll<HTMLElement>('h1') ?? []].find(item => !item.closest('[hidden]'))
    const destination = heading?.matches('[tabindex]') ? heading : content.current
    destination?.focus()
  }, [active, view])

  function openMenu() {
    if (blocked || drawer.current?.open || !drawer.current) return
    drawer.current.showModal()
    overflow.current = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    setOpen(true)
  }

  function closed() {
    restoreScroll()
    setOpen(false)
    if (active && trigger.current?.getClientRects().length) trigger.current.focus()
  }

  function navigate(next: OperatorView, mobile: boolean) {
    if (!onView(next)) return
    if (mobile) {
      fromDrawer.current = next !== view
      drawer.current?.close()
    }
  }

  function navigation(mobile: boolean) {
    return <nav className={inventoryStyles.operatorNav} aria-label="Operatör navigasyonu">
      {links.map(([key, label]) => <button type="button" key={key} aria-current={current === key ? 'page' : undefined}
        disabled={blocked} onClick={() => navigate(key, mobile)}>{label}</button>)}
    </nav>
  }

  return <div className={inventoryStyles.operatorShell}>
    <button className={inventoryStyles.operatorSkip} type="button" onClick={() => { content.current?.focus(); content.current?.scrollIntoView() }}>İçeriğe geç</button>
    <aside className={inventoryStyles.operatorRail}><OperatorBrand />{navigation(false)}</aside>
    <dialog className={inventoryStyles.operatorDrawer} ref={drawer} id="operator-mobile-navigation" aria-label="Operatör menüsü" onClose={closed}>
      <div className={inventoryStyles.operatorDrawerHead}><OperatorBrand /><Button size="sm" onClick={() => drawer.current?.close()}>Kapat</Button></div>
      {navigation(true)}
      <div className={inventoryStyles.operatorDrawerAccount}><span>{email}</span>
        <Button disabled={blocked} onClick={() => { drawer.current?.close(); onLogout() }}>Çıkış yap</Button></div>
    </dialog>
    <div className={inventoryStyles.operatorWorkspace}>
      <header className={inventoryStyles.operatorTopbar}>
        <div className={inventoryStyles.operatorMobileTools}>
          <IconButton aria-label="Menü" aria-haspopup="dialog" aria-controls="operator-mobile-navigation" aria-expanded={open}
            ref={trigger} disabled={blocked} onClick={openMenu} variant="ghost">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M4 6h16M4 12h16M4 18h16" /></svg>
          </IconButton>
          <strong>Firma Randevu</strong>
        </div>
        <div className={inventoryStyles.operatorSession}><span>{email}</span><Button disabled={blocked} onClick={onLogout}>Çıkış yap</Button></div>
      </header>
      <div ref={content} tabIndex={-1} className={inventoryStyles.operatorContent}>{children}</div>
    </div>
  </div>
}

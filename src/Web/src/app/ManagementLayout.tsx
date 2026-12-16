import { useCallback, useEffect, useEffectEvent, useRef, useState } from 'react'
import { useLocation, useNavigate } from 'react-router'
import { authPaths, canCreateAppointment, canOpenManagementRoute, canViewManagementSection, managementHome, resolveRoute, sectionPaths, type Section } from './routes'
import NavigationLink from './NavigationLink'
import useNavigationGuard from './useNavigationGuard'
import { CompletedNavigation } from './CompletedNavigation'
import { useNavigationChange } from './NavigationEvents'
import type { Account } from './api'
import { postWithCsrf } from './api'
import { hasSyntheticDelivery, isTenantManagement, isTenantSubscriptionEnabled } from '../features/auth/tenantIdentityScope'
import type useAuthentication from '../features/auth/useAuthentication'
import AccountSecurity from '../features/auth/AccountSecurity'
import BusinessProfile from '../features/business/BusinessProfile'
import BusinessHours from '../features/business/BusinessHours'
import AccessManagement from '../features/staff/AccessManagement'
import StaffMembers from '../features/staff/StaffMembers'
import Services from '../features/services/Services'
import styles from './ManagementLayout.module.css'
import ErrorMessage from '../components/ErrorMessage'
import { PageHeader } from '../components/ui/Layout'
import AuditLog from '../features/audit/AuditLog'
import BookingPolicy from '../features/booking-policy/BookingPolicy'
import Appointments from '../features/appointments/Appointments'
import AppointmentPendingNotice from '../features/appointments/AppointmentPendingNotice'
import Subscription from '../features/subscriptions/Subscription'
import WhatsAppSettings from '../features/whatsapp/WhatsAppSettings'
import brandMark from '../assets/firma-randevu-brand-mark.png'

type Group = 'daily' | 'business' | 'account'
const groups = [
  { id: 'daily', title: 'Günlük iş' },
  { id: 'business', title: 'İşletme' },
  { id: 'account', title: 'Erişim ve hesap' },
] as const
const sectionGroups: Record<Exclude<Section, 'audit'>, Group> = {
  appointments: 'daily', services: 'daily', personnel: 'daily', business: 'business', hours: 'business', bookingPolicy: 'business', whatsapp: 'business', access: 'account', security: 'account', subscription: 'account',
}

function NavigationIcon({ kind }: { kind: Section }) {
  const paths = {
    whatsapp: 'M4 4h16v13H9l-5 4V4M8 8h8M8 12h6',
    business: 'M3 10h18M5 10v11h14V10M3 10l2-7h14l2 7M9 21v-7h6v7M3 10v2h4v-2m2 0v2h6v-2m2 0v2h4v-2',
    personnel: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M16 3a4 4 0 0 1 0 8M22 21v-2a4 4 0 0 0-3-3.87M13 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0',
    hours: 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0M12 7v5l3 2',
    services: 'M9 6h12M9 12h12M9 18h12M3 6h2M3 12h2M3 18h2',
    access: 'M12 3l8 3v6c0 5-8 9-8 9s-8-4-8-9V6zM8 12l3 3 5-6',
    security: 'M5 10h14v11H5zM8 10V7a4 4 0 0 1 8 0v3M12 14v3',
    subscription: 'M4 4h16v16H4zM4 9h16M8 13h8M8 17h4',
    audit: 'M6 2h9l4 4v16H6zM14 2v5h5M9 11h7M9 15h7M9 19h4',
    bookingPolicy: 'M3 5h18v16H3zM7 3v4M17 3v4M3 11h18M8 15h3M8 18h6',
    appointments: 'M3 5h18v16H3zM7 3v4M17 3v4M3 11h18M7 15h3M14 15h3M7 18h3',
  }
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={paths[kind]} /></svg>
}
const sections = [
  { id: 'appointments', title: 'Randevular', description: 'Günlük randevuları çalışanlara göre görüntüleyin ve yönetin.' },
  { id: 'services', title: 'Hizmetler', description: 'Hizmetlerin adını, süresini ve fiyatını yönetin.' },
  { id: 'personnel', title: 'Personel', description: 'İşletmede hizmet veren kişilerin adını ve aktiflik durumunu yönetin.' },
  { id: 'business', title: 'İşletme bilgileri', description: 'İşletmenizin adını ve iletişim bilgilerini yönetin.' },
  { id: 'hours', title: 'İşletme saatleri', description: 'Açılış, kapanış ve kapalı günleri belirleyin.' },
  { id: 'bookingPolicy', title: 'Rezervasyon ayarları', description: 'Randevu zamanlarını ve çevrim içi rezervasyon koşullarını belirleyin.' },
  { id: 'whatsapp', title: 'WhatsApp Hatırlatmaları', description: 'Kendi işletme numaranızla, yalnız izin veren müşterilere randevu hatırlatması gönderin.' },
  { id: 'security', title: 'Hesap ve güvenlik', description: 'Hesabınızı koruyun ve parolanızı değiştirin.' },
  { id: 'access', title: 'Çalışan erişimleri', description: 'Çalışan hesaplarını, davetleri ve parola sıfırlama işlemlerini yönetin.' },
  { id: 'subscription', title: 'Aboneliğiniz', description: 'Abonelik döneminizi, son ödeme tarihini ve doğrulanan ödeme bilgilerini görün.' },
  { id: 'audit', title: 'Değişiklik kayıtları', description: 'Yapılan işlemlerin zamanını, yapan hesabı ve ilgili kaydı görüntüleyin.' },
] as const

type Props = { auth: ReturnType<typeof useAuthentication>; account: Account; onStaffMfaSetup?: () => void }

export default function ManagementLayout({ auth, account, onStaffMfaSetup }: Props) {
  const owner = account.mfaEnabled && account.ownerAccess && !account.staffAccess
  const location = useLocation(), go = useNavigate()
  const route = resolveRoute(location.pathname)
  const forbidden = route.kind === 'management' && !canOpenManagementRoute(account, route)
  const tenantManagement = isTenantManagement()
  const subscriptionEnabled = !tenantManagement || isTenantSubscriptionEnabled()
  const section = route.kind === 'management' && !forbidden &&
    (!tenantManagement || hasSyntheticDelivery() || route.section !== 'whatsapp') && (subscriptionEnabled || route.section !== 'subscription') ? route.section : null
  const [pendingRequests, setPendingRequests] = useState(0)
  const [accessBusy, setAccessBusy] = useState(0)
  const onAccessBusyChange = useCallback((busy: boolean) => { setAccessBusy(current => current + (busy ? 1 : -1)) }, [])
  const [definitionBusy, setDefinitionBusy] = useState(false)
  const [profileBusy, setProfileBusy] = useState(false)
  const [businessName, setBusinessName] = useState('')
  const guard = useRef({ dirty: false, profileDirty: false, busy: false })
  const setDefinitionDirty = useCallback((value: boolean) => { guard.current.dirty = value }, [])
  const setProfileDirty = useCallback((value: boolean) => { guard.current.profileDirty = value }, [])
  const { setAccount, setMfaRequired, setCode, setPassword, setNotice } = auth
  const appointmentUnauthorized = useCallback(() => {
    setAccount(null); setMfaRequired(false); setCode(''); setPassword('')
    setNotice('Oturumunuz sona erdi. Yeniden giriş yapın.')
  }, [setAccount, setMfaRequired, setCode, setPassword, setNotice])
  const [navigationCollapsed, setNavigationCollapsed] = useState(false)
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false)
  const [mobile, setMobile] = useState(() => typeof window.matchMedia === 'function' ? window.matchMedia('(max-width: 900px)').matches : window.innerWidth <= 900)
  const drawer = useRef<HTMLDialogElement>(null)
  const closeFocus = useRef<'menu' | 'heading'>('menu')
  const menuButton = useRef<HTMLButtonElement>(null)
  const collapseButton = useRef<HTMLButtonElement>(null)
  const heading = useRef<HTMLHeadingElement>(null)
  const blocked = auth.busy || pendingRequests > 0 || definitionBusy || profileBusy || accessBusy > 0
  const current = sections.find(item => item.id === section)
  useEffect(() => { guard.current.busy = blocked }, [blocked])
  useNavigationGuard(guard, useCallback(() => { guard.current.dirty = false }, []))
  const post = useCallback(async (path: string, body: object, signal?: AbortSignal) => {
    setPendingRequests(current => current + 1)
    try { return await postWithCsrf(path, body, signal) }
    finally { setPendingRequests(current => current - 1) }
  }, [])

  useNavigationChange(() => {
    auth.clearPasswordFields()
    auth.setError('')
    auth.setNotice('')
    closeFocus.current = 'heading'
    setMobileMenuOpen(false)
  })
  useEffect(() => {
    if (typeof window.matchMedia !== 'function') return
    const query = window.matchMedia('(max-width: 900px)')
    const change = () => { setMobile(query.matches); if (!query.matches) setMobileMenuOpen(false) }
    query.addEventListener('change', change)
    return () => query.removeEventListener('change', change)
  }, [])
  useEffect(() => {
    const node = drawer.current
    if (!node) return
    if (mobileMenuOpen && !node.open) node.showModal()
    else if (!mobileMenuOpen && node.open) node.close()
  }, [mobile, mobileMenuOpen])
  useEffect(() => {
    if (!mobile || !mobileMenuOpen) return
    const overflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    return () => { document.body.style.overflow = overflow }
  }, [mobile, mobileMenuOpen])
  const focus = useEffectEvent(() => {
    heading.current?.focus()
    document.title = `${(section === 'appointments' ? heading.current?.textContent : current?.title) ?? (forbidden ? 'Erişim izni yok' : 'Sayfa bulunamadı')} · Randevu`
  })
  useEffect(() => { focus() }, [location.pathname, location.search])

  function logout() {
    if (blocked) return
    if ((guard.current.dirty || guard.current.profileDirty) && !window.confirm('Kaydedilmemiş değişiklikler silinsin ve çıkış yapılsın mı?')) return
    void auth.handleLogout().then(success => {
      if (success) { guard.current = { dirty: false, profileDirty: false, busy: false }; void go(authPaths.login, { replace: true }) }
    })
  }

  function closeMenu() {
    closeFocus.current = 'menu'
    drawer.current?.close()
    setMobileMenuOpen(false)
    menuButton.current?.focus()
  }

  const completeNavigation = useCallback((to: string, options?: import('react-router').NavigateOptions, preserveDraft = false) => {
    if (!preserveDraft) guard.current.dirty = false
    guard.current.busy = false; void go(to, options)
  }, [go])
  const visibleSections = sections.filter(item => item.id !== 'audit').filter(item => canViewManagementSection(account, item.id) &&
    (!tenantManagement || hasSyntheticDelivery() || item.id !== 'whatsapp') && (subscriptionEnabled || item.id !== 'subscription'))
  const navigation = <>
    <div className={styles.navigationTools}>
      <span className={styles.brand}><img className={styles.brandMark} src={brandMark} width={1065} height={852} alt="FirmaRandevu" decoding="async" /><span className={styles.brandName} aria-hidden="true">FirmaRandevu</span></span>
      {mobile ? <button type="button" aria-label="Menüyü kapat" onClick={closeMenu} autoFocus><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M6 6l12 12M18 6L6 18" /></svg></button>
        : <button ref={collapseButton} type="button" className={styles.collapseMenu} disabled={blocked}
          aria-label={navigationCollapsed ? 'Menüyü genişlet' : 'Menüyü daralt'} title={navigationCollapsed ? 'Menüyü genişlet' : 'Menüyü daralt'}
          aria-controls="management-navigation" aria-expanded={!navigationCollapsed} onClick={() => setNavigationCollapsed(value => !value)}>
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M9 3v18M4 3h16v18H4z" /></svg>
        </button>}
    </div>
    <nav className={styles.rail} aria-label="Yönetim">
      {groups.filter(group => visibleSections.some(item => sectionGroups[item.id] === group.id)).map(group => <section className={styles.group} key={group.id} aria-labelledby={`management-group-${group.id}`}>
        <h2 id={`management-group-${group.id}`}>{group.title}</h2>
        {visibleSections.filter(item => sectionGroups[item.id] === group.id).map(item =>
          <NavigationLink key={item.id} to={sectionPaths[item.id]} aria-current={section === item.id ? 'page' : undefined}
            aria-label={item.title} disabled={blocked} onClick={() => { if (section === item.id) { closeFocus.current = 'heading'; setMobileMenuOpen(false); heading.current?.focus() } }}>
            <NavigationIcon kind={item.id} /><span className={styles.navLabel}>{item.title}</span></NavigationLink>)}
      </section>)}
    <footer className={styles.navigationFooter}>
      {owner && <NavigationLink to={sectionPaths.audit} disabled={blocked} aria-label="Değişiklik kayıtları" aria-current={section === 'audit' ? 'page' : undefined}
        onClick={() => { if (section === 'audit') { closeFocus.current = 'heading'; setMobileMenuOpen(false); heading.current?.focus() } }}>
        <NavigationIcon kind="audit" /><span className={styles.navLabel}>Değişiklik kayıtları</span>
      </NavigationLink>}
      <div className={styles.mobileAccount}><div><strong>{owner ? 'İşletme Sahibi' : 'Çalışan'}</strong><p>{account.email}</p></div><button type="button" disabled={blocked} onClick={logout}>Çıkış yap</button></div>
    </footer>
    </nav>
  </>
  return <CompletedNavigation value={completeNavigation}>
    <div className={`management-theme ${styles.page}`} onKeyDown={event => {
      if (event.key === 'Escape' && navigationCollapsed && event.target instanceof HTMLElement && event.target.closest('#management-navigation') && !mobile) collapseButton.current?.focus()
    }}>
    <a className={styles.skipLink} href="#management-main">İçeriğe geç</a>
    <div className={styles.layout} data-mobile-open={mobileMenuOpen} data-navigation-collapsed={navigationCollapsed}>
      {mobile ? <dialog ref={drawer} id="management-navigation" className={styles.navigation} aria-label="Yönetim menüsü"
        onClose={() => { setMobileMenuOpen(false); (closeFocus.current === 'heading' ? heading.current : menuButton.current)?.focus(); closeFocus.current = 'menu' }}
        onClick={event => { if (event.target === event.currentTarget) { const r = event.currentTarget.getBoundingClientRect(); if (event.clientX < r.left || event.clientX > r.right || event.clientY < r.top || event.clientY > r.bottom) closeMenu() } }}>
        {navigation}
      </dialog> : <aside id="management-navigation" className={styles.navigation}>{navigation}</aside>}
      <div className={styles.workspace}>
      <header className={styles.header} data-app-topbar>
        <div className={styles.mobileTools}><button className={styles.mobileToggle} ref={menuButton} type="button" aria-label="Menü" aria-controls="management-navigation" aria-haspopup="dialog"
          aria-expanded={mobileMenuOpen} disabled={blocked} onClick={() => { closeFocus.current = 'menu'; setMobileMenuOpen(true) }}><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M4 6h16M4 12h16M4 18h16" /></svg></button><span className={styles.brand}>FirmaRandevu</span></div>
        <p className={styles.breadcrumb}>Çalışma alanı / {current?.title ?? (forbidden ? 'Erişim izni yok' : 'Sayfa bulunamadı')}</p>
        <div className={styles.account}><div>
          <div className={styles.accountIdentity}>{owner && businessName && <><span className={styles.businessName}>{businessName}</span><span aria-hidden="true">●</span></>}
            <span>{owner ? 'İşletme Sahibi' : 'Çalışan'}</span></div><span className={styles.email}>{account.email}</span></div>
          <button type="button" disabled={blocked} onClick={logout}>Çıkış yap</button>
        </div>
        <NavigationLink className={styles.mobileSecurity} to={sectionPaths.security} disabled={blocked} aria-label="Hesap ve güvenlik"><NavigationIcon kind="security" /></NavigationLink>
      </header>
      <main id="management-main" className={styles.content}>
        {tenantManagement && canViewManagementSection(account, 'appointments') &&
          <AppointmentPendingNotice disabled={blocked} />}
        {section !== 'security' && !(section === 'services' || section === 'appointments' || section === 'personnel' || section === 'access' || section === 'subscription' || section === 'audit') && (current
          ? <PageHeader headingRef={heading} title={current.title} description={current.description} />
          : <>
            <h1 ref={heading} tabIndex={-1}>{forbidden ? 'Erişim izni yok' : 'Sayfa bulunamadı'}</h1>
            <p>{forbidden ? 'Hesabınızın bu bölüme erişim izni yok.' : 'Bu adres uygulamada bulunmuyor.'}</p>
          </>)}
        {!current && <NavigationLink to={managementHome(account)}>Yetkili ekrana dön</NavigationLink>}
        {owner && <div hidden={section !== 'business'} className={styles.profilePanel}>
          <BusinessProfile post={post} disabled={auth.busy || pendingRequests > 0 || definitionBusy}
            onDirtyChange={setProfileDirty} onBusyChange={setProfileBusy} onConfirmedNameChange={setBusinessName} />
        </div>}
        {section === 'personnel' && <div className={styles.profilePanel}>
          <StaffMembers headingRef={heading} viewOnly={!owner} onUnauthorized={appointmentUnauthorized}
            post={post} onDirtyChange={setDefinitionDirty} onBusyChange={setDefinitionBusy} />
        </div>}
        {owner && section === 'hours' && <div className={styles.profilePanel}>
          <BusinessHours post={post} onDirtyChange={setDefinitionDirty} onBusyChange={setDefinitionBusy} />
        </div>}
        {owner && section === 'bookingPolicy' && <BookingPolicy post={post} onDirtyChange={setDefinitionDirty} onBusyChange={setDefinitionBusy} />}
        {owner && section === 'whatsapp' && <WhatsAppSettings post={post} onDirtyChange={setDefinitionDirty} onBusyChange={setDefinitionBusy} onUnauthorized={appointmentUnauthorized} />}
        {section === 'appointments' && <Appointments viewOnly={!owner} canCreate={canCreateAppointment(account)} staffPermissions={account.staffPermissions} post={post} onDirtyChange={setDefinitionDirty} onBusyChange={setDefinitionBusy}
          headingRef={heading} onUnauthorized={appointmentUnauthorized} />}
        {section === 'services' && <div className={styles.profilePanel}>
          <Services viewOnly={!owner} onUnauthorized={appointmentUnauthorized} post={post} onDirtyChange={setDefinitionDirty} onBusyChange={setDefinitionBusy} headingRef={heading} />
        </div>}
        {owner && section === 'subscription' && <Subscription headingRef={heading} key={location.search} onUnauthorized={appointmentUnauthorized} />}
        {owner && section === 'audit' && <AuditLog headingRef={heading} />}
        {section === 'security' && <AccountSecurity account={account} auth={auth} owner={owner} onStaffMfaSetup={onStaffMfaSetup}
          headingRef={heading} post={post} disabled={blocked} onBusyChange={setDefinitionBusy} />}
        {owner && section === 'access' && <AccessManagement headingRef={heading} post={post} disabled={blocked}
          onBusyChange={onAccessBusyChange} onDirtyChange={setDefinitionDirty} />}
        {section !== 'security' && <ErrorMessage message={auth.error} />}
      </main>
      </div>
    </div>
  </div></CompletedNavigation>
}

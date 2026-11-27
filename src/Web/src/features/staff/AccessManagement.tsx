import { useRef, useState, type Ref } from 'react'
import Button from '../../components/ui/Button'
import useUnsavedChanges from '../../app/useUnsavedChanges'
import { PageHeader } from '../../components/ui/Layout'
import StaffAccounts from './StaffAccounts'
import StaffInvitations from './StaffInvitations'
import StaffPasswordReset from './StaffPasswordReset'
import styles from './StaffAccounts.module.css'

type Props = { post: (path: string, body: object, signal?: AbortSignal) => Promise<Response>; disabled: boolean; onBusyChange: (busy: boolean) => void; headingRef: Ref<HTMLHeadingElement>; onDirtyChange?: (dirty: boolean) => void }
const ignoreDirtyChange = () => {}
const sections = [{ id: 'staff-accounts-title', label: 'Hesaplar' }, { id: 'staff-invitation-title', label: 'Davet oluştur' }, { id: 'pending-invitations-title', label: 'Bekleyen davetler' }, { id: 'staff-reset-title', label: 'Sıfırlama kodu' }]

export default function AccessManagement({ headingRef, onDirtyChange = ignoreDirtyChange, ...props }: Props) {
  const [activeSection, setActiveSection] = useState(sections[0].id)
  const [editingDirty, setEditingDirty] = useState(false)
  const [invitationDirty, setInvitationDirty] = useState(false)
  const [accountsReady, setAccountsReady] = useState(false)
  const [invitationsReady, setInvitationsReady] = useState(false)
  const ready = accountsReady && invitationsReady
  useUnsavedChanges(editingDirty || invitationDirty, onDirtyChange)
  const shortcuts = useRef<HTMLElement>(null)
  function goToSection(id: string, fieldId?: string) {
    const heading = document.getElementById(id)
    if (!heading) return
    setActiveSection(id)
    const target = fieldId ? document.getElementById(fieldId) : heading
    target?.focus({ preventScroll: true })
    heading.scrollIntoView({ block: 'start', behavior: 'instant' })
  }
  function returnToShortcuts() {
    const navigation = shortcuts.current
    if (!navigation) return
    navigation.focus({ preventScroll: true })
    navigation.scrollIntoView({ block: 'start', behavior: 'instant' })
  }
  const returnAction = <div className={styles.returnAction}>
    <Button size="sm" variant="ghost" disabled={props.disabled} onClick={returnToShortcuts}>Bölüm kısayollarına dön</Button>
  </div>
  return <div className={styles.surface}>
    <PageHeader headingRef={headingRef} title="Çalışan erişimleri" description="Giriş hesaplarını, davetleri ve güvenli kod teslimini yönetin."
      actions={<Button variant="primary" disabled={props.disabled || !ready} onClick={() => goToSection('staff-invitation-title', 'invite-email')}>Yeni davet</Button>} />
    <nav ref={shortcuts} tabIndex={-1} className={styles.sectionNavigation} aria-label="Erişim bölümleri">{sections.map((section, index) => <Button key={section.id} variant="ghost" disabled={props.disabled || index > 0 && !ready}
      aria-current={activeSection === section.id ? 'location' : undefined}
      onClick={() => goToSection(section.id)}>{section.label}</Button>)}</nav>
    <p className={styles.deliveryNote}>Bölümden ayrıldığınızda ekrandaki teslim kodları temizlenir.</p>
    <StaffAccounts {...props} onDirtyChange={setEditingDirty} onListSettled={setAccountsReady} />
    {accountsReady && !invitationsReady && <p className={styles.state} role="status">Davetler yükleniyor…</p>}
    <div hidden={!ready}>
      <StaffInvitations {...props} onDirtyChange={setInvitationDirty} onListSettled={setInvitationsReady} returnAction={returnAction} />
      <div className={styles.resetLayout}>
        <StaffPasswordReset {...props} returnAction={returnAction} />
        <aside className={`${styles.paper} ${styles.helper}`} aria-labelledby="access-role-title">
          <h2 id="access-role-title">Erişim sınırları</h2>
          <dl><dt>İşletme sahibi</dt><dd>MFA ile hesapları, davetleri ve sıfırlama kodlarını yönetir.</dd>
            <dt>Çalışan</dt><dd>Kendi hesabını yönetir. İşletme sahibi, operasyon izinlerini hesap bazında belirler.</dd></dl>
          <p>Bu bölüm personel kaydı oluşturmaz. Personelin hizmetleri ve çalışma saatleri Personel bölümünde yönetilir.</p>
        </aside>
      </div>
    </div>
  </div>
}

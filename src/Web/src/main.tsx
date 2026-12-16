import { createRoot } from 'react-dom/client'
import { isTenantIdentityHost, ownerSetupSlug } from './features/auth/tenantIdentityScope'
import { isTenantBookingHost } from './features/public-booking/bookingScope'
import Button from './components/ui/Button'
import './styles/global.css'

const root = document.getElementById('root')

if (!root) {
  throw new Error('Uygulama kök öğesi bulunamadı.')
}

async function loadSurface(ownerAccess: boolean) {
  if (ownerAccess) {
    const slug = ownerSetupSlug()
    if (!slug) return <main>Hesap kurulum adresi geçersiz.</main>
    const { default: OwnerAccountSetup } = await import('./features/auth/OwnerAccountSetup')
    return <OwnerAccountSetup slug={slug} />
  }
  if (isTenantIdentityHost()) {
    const { default: TenantIdentityApp } = await import('./features/auth/TenantIdentityApp')
    return <TenantIdentityApp />
  }
  if (isTenantBookingHost()) {
    const { default: BookingRouter } = await import('./app/AppRouter')
    return <BookingRouter />
  }
  const { default: App } = await import('./App')
  return <App />
}

const application = createRoot(root)
application.render(<main role="status">Sayfa yükleniyor…</main>)
void loadSurface(root.hasAttribute('data-owner-access')).then(screen => application.render(screen), () => {
  application.render(<main>
    <p role="alert">Sayfa yüklenemedi. Tekrar yüklemeyi deneyin.</p>
    <Button onClick={() => window.location.reload()}>Yeniden yükle</Button>
  </main>)
})

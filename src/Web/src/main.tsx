import { createRoot } from 'react-dom/client'
import App from './App'
import TenantIdentityApp from './features/auth/TenantIdentityApp'
import OwnerAccountSetup from './features/auth/OwnerAccountSetup'
import { isTenantIdentityHost, ownerSetupSlug } from './features/auth/tenantIdentityScope'
import './styles/global.css'

const root = document.getElementById('root')

if (!root) {
  throw new Error('Uygulama kök öğesi bulunamadı.')
}

const ownerSlug = ownerSetupSlug()
const panel = isTenantIdentityHost() ? <TenantIdentityApp /> : <App />
const ownerSetup = ownerSlug ? <OwnerAccountSetup slug={ownerSlug} /> : <main>Hesap kurulum adresi geçersiz.</main>
createRoot(root).render(root.hasAttribute('data-owner-access') ? ownerSetup : panel)

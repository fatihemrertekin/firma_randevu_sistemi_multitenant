import { createRoot } from 'react-dom/client'
import App from './App'
import TenantIdentityApp from './features/auth/TenantIdentityApp'
import { isTenantIdentityHost } from './features/auth/tenantIdentityScope'
import './styles/global.css'

const root = document.getElementById('root')

if (!root) {
  throw new Error('Uygulama kök öğesi bulunamadı.')
}

createRoot(root).render(isTenantIdentityHost() ? <TenantIdentityApp /> : <App />)

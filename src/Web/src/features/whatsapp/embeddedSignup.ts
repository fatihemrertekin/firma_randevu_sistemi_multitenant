import { isId } from '../appointments/appointmentsApi'
import { read } from './whatsappApi'

export type SignupStart = { version: string; state: string; appId: string; configurationId: string; graphVersion: string }
type Session = { wabaId: string; phoneId: string }
type Login = { authResponse?: { code?: string } }
type Facebook = { init: (config: object) => void; login: (callback: (value: Login) => void, config: object) => void }
declare global { interface Window { FB?: Facebook } }

export async function prepareSignup(response: Response): Promise<SignupStart> {
  const start = await read<SignupStart>(response, (v: unknown): v is SignupStart => typeof v === 'object' && v !== null && 'version' in v && isId(v.version) &&
    'state' in v && typeof v.state === 'string' && 'appId' in v && typeof v.appId === 'string' && 'configurationId' in v && typeof v.configurationId === 'string' &&
    'graphVersion' in v && typeof v.graphVersion === 'string')
  if (!window.FB) await new Promise<void>((resolve, reject) => {
    const script = document.createElement('script')
    const timeout = window.setTimeout(() => { script.remove(); reject(new Error('Meta bağlantı aracı yüklenemedi. Yeniden deneyin.')) }, 15000)
    script.src = 'https://connect.facebook.net/tr_TR/sdk.js'; script.async = true; script.referrerPolicy = 'no-referrer'
    script.onload = () => { clearTimeout(timeout); resolve() }; script.onerror = () => { clearTimeout(timeout); script.remove(); reject(new Error('Meta bağlantı aracı yüklenemedi.')) }
    document.head.append(script)
  })
  if (!window.FB) throw new Error('Meta bağlantı aracı kullanılamıyor.')
  return start
}

// Hazırlıktan sonraki doğrudan kullanıcı tıklaması popup için tarayıcı yetkisini korur.
export function signup(start: SignupStart): Promise<{ version: string; state: string; code: string; wabaId: string; phoneId: string }> {
  const fb = window.FB
  if (!fb) throw new Error('Meta bağlantı aracı kullanılamıyor.')
  fb.init({ appId: start.appId, version: start.graphVersion, cookie: false, xfbml: false })
  return new Promise((resolve, reject) => {
    let session: Session | null = null, code: string | null = null, settled = false
    const cleanup = () => { settled = true; clearTimeout(timeout); window.removeEventListener('message', listener) }
    const finish = () => { if (!settled && session && code) { cleanup(); resolve({ version: start.version, state: start.state, code, ...session }) } }
    const listener = (event: MessageEvent<unknown>) => {
      if (!['https://www.facebook.com', 'https://web.facebook.com'].includes(event.origin) || event.source === window || event.source === null) return
      try {
        const value: unknown = typeof event.data === 'string' ? JSON.parse(event.data) : event.data
        if (typeof value !== 'object' || value === null || !('type' in value) || value.type !== 'WA_EMBEDDED_SIGNUP' || !('event' in value)) return
        if (value.event === 'CANCEL' || value.event === 'ERROR') { cleanup(); reject(new Error('Meta bağlantısı tamamlanmadı. Hesabınız otomatik etkinleştirilmedi.')); return }
        if (!['FINISH', 'FINISH_WHATSAPP_BUSINESS_APP_ONBOARDING'].includes(String(value.event)) || !('data' in value) || typeof value.data !== 'object' || value.data === null) return
        const data = value.data
        const phone = 'phone_number_id' in data ? data.phone_number_id : ''
        if ('waba_id' in data && typeof data.waba_id === 'string' && /^\d{1,32}$/.test(data.waba_id) &&
            typeof phone === 'string' && (phone === '' && value.event === 'FINISH_WHATSAPP_BUSINESS_APP_ONBOARDING' || /^\d{1,32}$/.test(phone))) {
          session = { wabaId: data.waba_id, phoneId: phone }; finish()
        }
      } catch { /* İlgisiz postMessage verisi yetki veya başarı üretmez. */ }
    }
    const timeout = window.setTimeout(() => { cleanup(); reject(new Error('Meta bağlantısı zaman aşımına uğradı. Yeniden başlatın.')) }, 120000)
    window.addEventListener('message', listener)
    fb.login(value => {
      if (settled) return
      if (!value.authResponse?.code) { cleanup(); reject(new Error('Meta yetkilendirmesi tamamlanmadı.')); return }
      code = value.authResponse.code; finish()
    }, { config_id: start.configurationId, response_type: 'code', override_default_response_type: true,
      extras: { setup: {}, featureType: 'whatsapp_business_app_onboarding', sessionInfoVersion: '3' }, state: start.state })
  })
}

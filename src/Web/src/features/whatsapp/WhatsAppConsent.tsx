import { useEffect, useRef, useState } from 'react'
import Button from '../../components/ui/Button'
import { getApi, postWithCsrf } from '../../app/api'
import { hasSyntheticDelivery } from '../auth/tenantIdentityScope'
import ErrorMessage from '../../components/ErrorMessage'
import { success } from './whatsappApi'
import styles from './WhatsAppSettings.module.css'

type Challenge = { message: string; url: string | null; expiresAt: string }
const utilityTextVersion = 'whatsapp-appointment-v3'
export default function WhatsAppConsent({ id, token }: { id: string; token?: string }) {
  const [consent, setConsent] = useState<{ available: boolean; accepted: boolean; revoked: boolean; utility: boolean; acceptedUtility: boolean } | null>(null)
  const [challenge, setChallenge] = useState<Challenge | null>(null), [busy, setBusy] = useState(false), [error, setError] = useState(''), [revision, setRevision] = useState(0)
  const pending = useRef(false)
  const endpoint = `/api/public-booking/appointments/${id}/whatsapp-consent`
  useEffect(() => {
    const controller = new AbortController()
    void getApi(endpoint, { cache: 'no-store', headers: token ? { Authorization: `Bearer ${token}` } : {}, signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]) })
      .then(async response => { await success(response); const value: unknown = await response.json()
        if (typeof value !== 'object' || value === null || !('available' in value) || typeof value.available !== 'boolean' || !('accepted' in value) || typeof value.accepted !== 'boolean' || !('revoked' in value) || typeof value.revoked !== 'boolean') throw new Error('İzin durumu doğrulanamadı.')
        if (!controller.signal.aborted) setConsent({
          available: value.available, accepted: value.accepted, revoked: value.revoked,
          utility: 'textVersion' in value && value.textVersion === utilityTextVersion,
          acceptedUtility: 'acceptedTextVersion' in value && value.acceptedTextVersion === utilityTextVersion,
        })
      }).catch((failure: unknown) => { if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : 'İzin yüklenemedi.') })
    return () => controller.abort()
  }, [endpoint, token, revision])
  async function action(start: boolean) {
    if (pending.current) return
    pending.current = true; setBusy(true); setError('')
    try {
      const startBody = consent?.utility ? { textVersion: utilityTextVersion } : {}
      const response = await postWithCsrf(endpoint + (start ? '/start' : ''), start ? startBody : { accepted: false, textVersion: 'whatsapp-appointment-v2' }, AbortSignal.timeout(15000), token)
      await success(response)
      if (start) {
        const value: unknown = await response.json()
        const pattern = consent?.utility
          ? /^RANDEVU IZIN [0-9a-f]{32}\.[A-Za-z0-9_-]{43}\.[A-Za-z0-9_-]{43}$/
          : /^RANDEVU IZIN [A-Za-z0-9_-]{43}$/
        if (typeof value !== 'object' || value === null || !('message' in value) || typeof value.message !== 'string' || !pattern.test(value.message) ||
          !('url' in value) || !(hasSyntheticDelivery() && value.url === null) && (typeof value.url !== 'string' || !/^https:\/\/wa\.me\/[1-9][0-9]{7,14}\?text=/.test(value.url)) || !('expiresAt' in value) || typeof value.expiresAt !== 'string' || !Number.isFinite(Date.parse(value.expiresAt))) throw new Error('İzin bağlantısı doğrulanamadı.')
        setChallenge({ message: value.message, url: value.url, expiresAt: value.expiresAt })
      } else setChallenge(null)
      setRevision(v => v + 1)
    } catch (failure) { setError(failure instanceof Error ? failure.message : 'İşlem doğrulanamadı. Durumu yenileyin.') }
    finally { setBusy(false); pending.current = false }
  }
  const utilityScope = consent?.accepted ? consent.acceptedUtility : consent?.utility
  return <section className={styles.section} aria-labelledby="whatsapp-consent-title"><h2 id="whatsapp-consent-title">{utilityScope ? 'WhatsApp bildirim tercihi' : 'WhatsApp hatırlatma tercihi'}</h2>
    <ErrorMessage message={error} />
    {!consent && !error && <p role="status">Tercihiniz yükleniyor…</p>}
    {utilityScope && <p>İzniniz bu randevuyla sınırlıdır. Rezervasyonda yazdığınız numaranın WhatsApp hesabından izin mesajını Firma Randevu’ya gönderdiğinizde talep, onay, iptal, değişiklik ve hatırlatma bildirimlerini alabilirsiniz. Randevunuz bu tercihten bağımsızdır.</p>}
    {hasSyntheticDelivery() ? <p>Sentetik izin denemesi. İzin kodu yalnız yerel kabulde kullanılır.</p> : <>
      {!utilityScope && <p>Randevunuz bu tercihten bağımsızdır. Hatırlatma isterseniz kodu, rezervasyonda yazdığınız numaranın WhatsApp hesabından işletmeye gönderin. Mesaj yalnız bu randevu için hatırlatma izni verir; pazarlama izni değildir.</p>}
      <p className={styles.help}>Telefon numaranız ve randevu bilgileriniz {utilityScope ? 'izinli randevu bildirimleri' : 'hatırlatma'} amacıyla Meta'ya iletilir. {utilityScope && 'Bu izin pazarlamayı kapsamaz. '}İşletmenin aydınlatma metnini inceleyin. Bağlantıyı açmak veya kodu hazırlamak izin sayılmaz.</p></>}
    {consent?.accepted && <p role="status">Bu randevu için WhatsApp izniniz gelen mesajla doğrulandı.</p>}
    {consent?.revoked && <p role="status">Bu randevu için izniniz geri alındı; yeniden açılamaz.</p>}
    {consent && !consent.available && <p>WhatsApp bağlantısı kullanıma açık değil. Randevunuz etkilenmez.</p>}
    {consent?.available && !consent.accepted && !consent.revoked && <Button disabled={busy} onClick={() => void action(true)}>WhatsApp izin kodunu hazırla</Button>}
    {challenge && !consent?.accepted && !consent?.revoked && <><p>İşletmeye göndereceğiniz mesaj:</p><p><code>{challenge.message}</code></p>
      {challenge.url && <a href={challenge.url} target="_blank" rel="noopener noreferrer">WhatsApp'ta mesajı aç</a>}<p>Son geçerlilik: {new Date(challenge.expiresAt).toLocaleString('tr-TR')}. {challenge.url && " Mesajı kendiniz gönderin, ardından durumu yenileyin."}</p></>}
    {consent?.accepted && <Button disabled={busy} onClick={() => void action(false)}>WhatsApp iznimi geri al</Button>}
    <Button disabled={busy} onClick={() => { setError(''); setRevision(v => v + 1) }}>İzin durumunu yenile</Button>
  </section>
}

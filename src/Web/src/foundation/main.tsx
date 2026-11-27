import { createRoot } from 'react-dom/client'
import { useRef, useState } from 'react'
import Button, { IconButton, type ButtonProps } from '../components/ui/Button'
import { Input, Select, Textarea } from '../components/ui/Controls'
import FormField from '../components/ui/FormField'
import { ButtonGroup, Card, ContentSection, FormGrid, PageContainer, PageHeader, ResponsiveGrid } from '../components/ui/Layout'
import '../styles/global.css'
import styles from './quality.module.css'

function Eye() {
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" aria-hidden="true"><path d="M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12Z" /><circle cx="12" cy="12" r="3" /></svg>
}
function SearchIcon() {
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75"><circle cx="10" cy="10" r="6" /><path d="m15 15 6 6" /></svg>
}

const variants: NonNullable<ButtonProps['variant']>[] = ['primary', 'secondary', 'outline', 'ghost', 'destructive']
const sizes: NonNullable<ButtonProps['size']>[] = ['xs', 'sm', 'md', 'lg']

function ButtonExamples({ dark = false }: { dark?: boolean }) {
  return <Card className={dark ? 'ui-dark' : undefined} aria-label={dark ? 'Koyu tema düğmeleri' : 'Açık tema düğmeleri'}>
    <h2>{dark ? 'Koyu yüzey' : 'Açık yüzey'}</h2>
    <div className={styles.buttonRows}>{variants.map(variant => <div className={styles.variantRow} key={variant} data-button-row>
      <strong>{variant}</strong><ButtonGroup>{sizes.map(size => <Button key={size} variant={variant} size={size}>{size.toUpperCase()}</Button>)}
        <Button variant={variant} disabled>Kapalı</Button><Button variant={variant} loading>Bekliyor</Button>
      </ButtonGroup>
    </div>)}</div>
    <ButtonGroup><Button>Vazgeç</Button><Button variant="ghost">Uzun Türkçe açıklaması olan yardımcı işlem</Button><IconButton aria-label="Örnek simge"><Eye /></IconButton></ButtonGroup>
  </Card>
}

function QualityPage() {
  const [showPassword, setShowPassword] = useState(false), [error, setError] = useState(false), [notice, setNotice] = useState('')
  const modal = useRef<HTMLDialogElement>(null), drawer = useRef<HTMLDialogElement>(null)
  return <PageContainer>
    <PageHeader title="V2 ortak bileşenler" description="Gerçek React bileşenleri. Bu geliştirme sayfası API’ye bağlanmaz ve production paketine eklenmez."
      actions={<Button onClick={() => setError(value => !value)}>Alan hatasını değiştir</Button>} />
    <ContentSection>
      <ButtonExamples /><ButtonExamples dark />
      <Card aria-label="İki sütunlu form">
        <h2>İki sütunlu form</h2>
        <form onSubmit={event => { event.preventDefault(); setNotice('Yerel bileşen kontrolü tamamlandı; API çağrısı yapılmadı.') }}>
          <FormGrid>
            <FormField id="quality-name" label="İşletmenin müşteriye gösterilen uzun Türkçe adı" hint="Bu yardım metni alanı veya yanındaki kontrolü kaydırmaz." error={error ? 'Bu uzun hata açıklaması yanındaki alanla çakışmadan satıra kırılmalıdır.' : undefined}>
              <Input name="businessName" placeholder="Örnek işletme" required />
            </FormField>
            <FormField id="quality-mode" label="Rezervasyon onay yöntemi"><Select name="approval"><option>İşletme onayı</option><option>Otomatik</option></Select></FormField>
            <FormField id="quality-password" label="Parola" hint="Görünürlük düğmesi alanın yüksekliğini değiştirmez.">
              <Input name="password" type={showPassword ? 'text' : 'password'} autoComplete="off" trailingAction={<IconButton size="xs" variant="ghost" aria-label={showPassword ? 'Parolayı gizle' : 'Parolayı göster'} onClick={() => setShowPassword(value => !value)}><Eye /></IconButton>} />
            </FormField>
            <FormField id="quality-search" label="Firma ara"><Input name="search" type="search" leadingIcon={<SearchIcon />} /></FormField>
          </FormGrid>
          <ButtonGroup><Button type="submit" variant="primary">Yerel formu kontrol et</Button><Button onClick={() => setError(false)}>Vazgeç</Button></ButtonGroup>
          {notice && <p role="status">{notice}</p>}
        </form>
      </Card>
      <Card aria-label="Üç sütunlu form">
        <h2>Üç sütunlu form</h2>
        <FormGrid columns={3}>
          <FormField id="quality-date" label="Tarih"><Input type="date" defaultValue="2026-11-06" /></FormField>
          <FormField id="quality-compact" label="Kompakt alan"><Input compact defaultValue="36 px" /></FormField>
          <FormField id="quality-disabled" label="Kullanılamayan alan"><Input disabled defaultValue="Salt örnek" /></FormField>
        </FormGrid>
        <FormField id="quality-notes" label="Açıklama" hint="Çok satırlı metin kendi yüksekliğini kullanır." error={error ? 'Açıklamayı kontrol edin.' : undefined}><Textarea rows={4} /></FormField>
      </Card>
      <ResponsiveGrid columns={3}>{['Kısa içerik', 'Uzun içerikle hizalama', 'Türkçe karakterler'].map((title, i) => <Card key={title}><h2>{title}</h2><p>{i === 1 ? 'Kartın metni daha uzun olduğunda aynı grid satırındaki kartların dış kenarları hizalı kalır. İçerik sabit yükseklikle kesilmez.' : 'ÇĞİÖŞÜ çğıöşü · ₺1.234,50'}</p></Card>)}</ResponsiveGrid>
      <Card><h2>Katmanlı içerik ve klavye</h2><ButtonGroup><Button onClick={() => modal.current?.showModal()}>Modal örneğini aç</Button><Button onClick={() => drawer.current?.showModal()}>Drawer örneğini aç</Button></ButtonGroup></Card>
      <dialog ref={modal} className={styles.dialog} aria-labelledby="quality-modal-title">
        <h2 id="quality-modal-title">İşlem onayı örneği</h2><p>Bu katman veri değiştirmez. Klavye odağı native dialog içinde kalır.</p>
        <Button autoFocus onClick={() => modal.current?.close()}>Kapat</Button>
      </dialog>
      <dialog ref={drawer} className={`${styles.dialog} ${styles.drawer}`} aria-labelledby="quality-drawer-title">
        <h2 id="quality-drawer-title">Drawer örneği</h2><p>Yalnız ortak yerleşim kontrolüdür; uygulama navigasyonuna yeni bir drawer eklemez.</p>
        <Button autoFocus onClick={() => drawer.current?.close()}>Kapat</Button>
      </dialog>
    </ContentSection>
  </PageContainer>
}

const root = document.getElementById('root')
if (!root) throw new Error('Bileşen sayfasının kök öğesi bulunamadı.')
createRoot(root).render(<QualityPage />)

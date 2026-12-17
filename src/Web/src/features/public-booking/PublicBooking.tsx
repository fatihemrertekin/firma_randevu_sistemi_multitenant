import { useCallback, useEffect, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router'
import BookingWizard from './BookingWizard'
import BookingResult from './BookingResult'
import MyAppointments from './MyAppointments'
import { isCatalog, readAccess, resultId, resultPath, type Catalog, type LinkAccess, type Receipt, type Result } from './publicBookingApi'
import { bookingBase, hasBookingLookup, isTenantBookingHost } from './bookingScope'
import usePublicRead from './usePublicRead'
import styles from './PublicBooking.module.css'
import brandMark from '../../assets/firma-randevu-brand-mark.png'

export default function PublicBooking({ initialAccess }: { initialAccess: () => LinkAccess }) {
  const location = useLocation(), navigate = useNavigate(), id = resultId(location.pathname)
  const [proof, setProof] = useState(initialAccess), [created, setCreated] = useState<{ result: Result; receipt: Receipt } | null>(null), [business, setBusiness] = useState<Catalog['business'] | null>(null)
  const base = bookingBase(location.pathname)
  const lookupPath = isTenantBookingHost() && hasBookingLookup() && base ? base + '/randevularim' : null
  const lookup = lookupPath !== null && (location.pathname === lookupPath || location.pathname === lookupPath + '/')
  const [otpRequired, setOtpRequired] = useState(false)
  const onBusiness = useCallback((value: Catalog['business'], otp: boolean) => { setBusiness(value); setOtpRequired(otp) }, [])
  const resultCatalog = usePublicRead(id || lookup ? '/catalog?page=1&pageSize=1' : null, isCatalog, 0)
  const validRoot = base !== null && (location.pathname === base || location.pathname === base + '/')
  const visibleBusiness = validRoot || id || lookup ? business ?? resultCatalog?.data?.business : null
  const canLookUp = lookupPath && (id || lookup ? resultCatalog?.data?.phoneVerificationRequired === true : validRoot && otpRequired)
  useEffect(() => {
    document.title = lookup ? 'Randevularım · FirmaRandevu' : 'Randevu · Çevrim içi rezervasyon'
    const capture = () => { const next = initialAccess() ?? readAccess(); if (next) { setCreated(null); setProof(next); void navigate(resultPath(next.id), { replace: true }) } }
    window.addEventListener('hashchange', capture)
    if (isTenantBookingHost()) window.addEventListener('popstate', capture)
    return () => {
      window.removeEventListener('hashchange', capture)
      window.removeEventListener('popstate', capture)
    }
  }, [initialAccess, lookup, navigate])
  return <main className={`auth-theme ${styles.shell}`}>
    <header className={styles.header}><div className={styles.headerInner}>
      <span className={styles.brand}><img src={brandMark} width={1065} height={852} alt="" />FirmaRandevu</span>
      {visibleBusiness?.name && <span className={styles.business}>{visibleBusiness.name}</span>}
      {lookup && base ? <Link className={styles.headerLink} to={base}>Randevu al</Link>
        : canLookUp && lookupPath && <Link className={styles.headerLink} to={lookupPath}>Randevularım</Link>}
    </div></header>
    <div className={styles.content}>{id ? <BookingResult key={`${id}:${proof?.token ?? ''}`} id={id} lookupAvailable={Boolean(canLookUp)} initialToken={proof?.id === id ? proof.token : undefined} initialResult={created?.result.id === id ? created.result : undefined} receipt={created?.result.id === id ? created.receipt : undefined}/>
      : lookup ? <MyAppointments enabled={Boolean(canLookUp)} loading={resultCatalog === null} catalogError={resultCatalog?.error} phoneLink={visibleBusiness?.phone}/>
      : validRoot ? <BookingWizard onBusiness={onBusiness} onCreated={(result, receipt) => { setCreated({ result, receipt }); void navigate(resultPath(result.id), { replace: true }) }}/>
      : <><h1>Sayfa bulunamadı</h1><p>Bu randevu adresi geçerli değil. İşletmenin paylaştığı bağlantıyı kontrol edin.</p></>}
    </div>
    {(visibleBusiness?.phone || visibleBusiness?.address) && <footer className={styles.footer}>
      {visibleBusiness.phone && <a href={`tel:${visibleBusiness.phone}`}>{visibleBusiness.phone}</a>}
      {visibleBusiness.address && <p>{visibleBusiness.address}</p>}
    </footer>}
  </main>
}

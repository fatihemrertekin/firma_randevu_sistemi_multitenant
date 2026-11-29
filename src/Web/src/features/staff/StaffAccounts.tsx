import { getApi, requestErrorMessage } from '../../app/api'
import { useEffect, useEffectEvent, useRef, useState } from 'react'
import Button from '../../components/ui/Button'
import ErrorMessage from '../../components/ErrorMessage'
import styles from './StaffAccounts.module.css'
import { useLocation, useNavigate } from 'react-router'
import { pageSearch, readPage, readPageSize, sectionPaths } from '../../app/routes'
import Pagination from '../../components/Pagination'
import { isPageMetadata, type PageMetadata } from '../../app/pageMetadata'
import { useNavigationChange } from '../../app/NavigationEvents'
import { useCompletedNavigation } from '../../app/CompletedNavigation'

import StaffPermissionFields from './StaffPermissionFields'
import { readPermissions, type StaffPermission } from './staffPermissions'

type StaffAccount = { id: string; email: string; isActive: boolean; version: string; permissions?: unknown }
type StaffPage = PageMetadata & { items: StaffAccount[] }
type Props = {
  post: (path: string, body: object, signal?: AbortSignal) => Promise<Response>
  disabled: boolean
  onBusyChange: (busy: boolean) => void
}

class StaffRequestError extends Error { }
function isAccount(value: unknown): value is StaffAccount {
  return typeof value === 'object' && value !== null &&
    'id' in value && typeof value.id === 'string' && 'email' in value && typeof value.email === 'string' &&
    'isActive' in value && typeof value.isActive === 'boolean' && 'version' in value && typeof value.version === 'string'
}
function parsePage(value: unknown): StaffPage {
  if (typeof value !== 'object' || value === null || !('items' in value) || !Array.isArray(value.items) ||
    !value.items.every(isAccount) ||
    !isPageMetadata(value) || value.items.length > value.pageSize) throw new StaffRequestError('Liste yanıtı doğrulanamadı. Listeyi yenile.')
  return { items: value.items, page: value.page, hasMore: value.hasMore, pageSize: value.pageSize, totalCount: value.totalCount }
}

function failure(status: number) {
  if (status === 401) return 'Oturumun sona erdi. Yeniden giriş yap.'
  if (status === 403) return 'Bu işlem için yetkin yok.'
  if (status === 409) return 'Hesap değişti. Listeyi yenileyip yeniden seç.'
  if (status === 404) return 'Hesap artık bu listede değil. Listeyi yenile.'
  if (status === 429) return 'Çok sık denendi. Bir süre bekleyip yeniden dene.'
  if (status === 400) return 'İşlem doğrulanamadı. Listeyi yenileyip yeniden dene.'
  return 'Sonuç doğrulanamadı. Listeyi yenileyerek hesabın durumunu kontrol et.'
}

export default function StaffAccounts({ post, disabled, onBusyChange, onDirtyChange, onListSettled }: Props & { onDirtyChange?: (dirty: boolean) => void; onListSettled?: (ready: boolean) => void }) {
  const location = useLocation(), navigate = useNavigate(), completed = useCompletedNavigation()
  const page = readPage(location.search), pageSize = readPageSize(location.search)
  const [revision, setRevision] = useState(0)
  const [data, setData] = useState<StaffPage | null>(null)
  const [loading, setLoading] = useState(true)
  useEffect(() => { if (!loading) onListSettled?.(true) }, [loading, onListSettled])
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [target, setTarget] = useState<StaffAccount | null>(null)
  const [busy, setBusy] = useState(false)
  const [editingPermissions, setEditingPermissions] = useState(false)
  const [permissions, setPermissions] = useState<StaffPermission[]>([])
  const savedPermissions = readPermissions(target?.permissions)
  const permissionChange = permissions.length !== savedPermissions.length ||
    permissions.some(permission => !savedPermissions.includes(permission))
  useEffect(() => { onDirtyChange?.(target !== null && editingPermissions && permissionChange) },
    [target, editingPermissions, permissionChange, onDirtyChange])
  const sending = useRef(false)
  const mounted = useRef(true)
  const confirm = useRef<HTMLButtonElement>(null)
  const editorLegend = useRef<HTMLLegendElement>(null)
  const heading = useRef<HTMLHeadingElement>(null)
  const opener = useRef<HTMLButtonElement | null>(null)
  const restoreFocus = useRef(false)
  const lastAutomaticRefresh = useRef(0)
  const refreshOnReturn = useEffectEvent(() => {
    if (document.visibilityState !== 'visible' || disabled || busy || loading || target || error ||
      Date.now() - lastAutomaticRefresh.current < 15000) return
    lastAutomaticRefresh.current = Date.now(); load()
  })
  useEffect(() => {
    const refresh = () => refreshOnReturn()
    window.addEventListener('focus', refresh); document.addEventListener('visibilitychange', refresh)
    return () => { window.removeEventListener('focus', refresh); document.removeEventListener('visibilitychange', refresh) }
  }, [])
  useEffect(() => { if (busy) { onBusyChange(true); return () => onBusyChange(false) } }, [busy, onBusyChange])
  useNavigationChange(next => { if (next.pathname === sectionPaths.access) { setLoading(true); setError(''); setData(null) } })
  useEffect(() => { mounted.current = true; return () => { mounted.current = false } }, [])
  useEffect(() => {
    if (target && editingPermissions) editorLegend.current?.focus()
    else if (target) confirm.current?.focus()
    else if (restoreFocus.current) { restoreFocus.current = false; opener.current?.focus() }
  }, [target, editingPermissions])
  useEffect(() => {
    const controller = new AbortController()
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(15000)])
    void getApi(`/api/staff-accounts/?page=${page}${pageSize !== 20 ? `&pageSize=${pageSize}` : ''}`, { cache: 'no-store', signal })
      .then(async response => {
        if (!response.ok) throw new StaffRequestError(failure(response.status))
        const body = parsePage(await response.json())
        if (!controller.signal.aborted) {
          setData(body)
          if (body.page !== page) completed(sectionPaths.access + pageSearch(body.page, pageSize), { replace: true })
        }
      }).catch((problem: unknown) => {
        if (!controller.signal.aborted) setError(problem instanceof StaffRequestError ? problem.message : 'Liste alınamadı. Yeniden dene.')
      }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [page, pageSize, revision, completed, location.key])

  function load(nextPage = page, size = pageSize) {
    setLoading(true); setError(''); setData(null); setTarget(null)
    if (nextPage !== page || size !== pageSize) void navigate(sectionPaths.access + pageSearch(nextPage, size))
    else setRevision(value => value + 1)
  }
  function reload() { setNotice(''); load(); heading.current?.focus() }
  function cancel() { restoreFocus.current = true; setTarget(null) }
  async function saveAccount(change: "activate" | "deactivate" | "permissions") {
    if (!target || sending.current || disabled || (change === 'permissions' && !permissionChange)) return
    sending.current = true; setBusy(true); setError(''); setNotice('')
    try {
      const body = change === 'permissions' ? { version: target.version, permissions } : { version: target.version }
      const response = await post(`/api/staff-accounts/${target.id}/${change}`, body, AbortSignal.timeout(15000))
      if (!response.ok) throw new StaffRequestError(failure(response.status))
      if (!mounted.current) return
      setTarget(null); setNotice(change === 'permissions'
        ? 'İzinler kaydedildi. Çalışan yeniden giriş yapmalı.'
        : target.isActive
        ? 'Çalışan hesabı pasifleştirildi. Yeni giriş engellendi ve açık oturumları iptal edildi.'
        : 'Çalışan hesabı etkinleştirildi. Çalışan mevcut parolasıyla yeniden giriş yapabilir.')
      load(); heading.current?.focus()
    } catch (problem: unknown) {
      if (mounted.current) setError(problem instanceof StaffRequestError ? problem.message : requestErrorMessage(problem, failure(500)))
    } finally {
      sending.current = false
      if (mounted.current) setBusy(false)
    }
  }

  return <section className={styles.paper} aria-labelledby="staff-accounts-title">
    <header className={styles.sectionHeader}>
    <h2 id="staff-accounts-title" ref={heading} className={styles.heading} tabIndex={-1}>Çalışan hesapları</h2>
    <p>Çalışanların panele giriş erişimini yönetin. Personel kayıtları, hizmetleri ve çalışma saatleri ayrı yönetilir.</p>
    {data && <span className={styles.count}>{data.totalCount} çalışan hesabı</span>}</header>
    <ErrorMessage message={error} />
    {notice && <p className={styles.notice} role="status">{notice}</p>}
    {loading && <div className={styles.state} role="status">Çalışan hesapları yükleniyor…<div className={styles.accountSkeleton} aria-hidden="true" /></div>}
    {!loading && data?.items.length === 0 && <p className={styles.state}>Bu sayfada çalışan hesabı yok. Yeni çalışan için aşağıdaki davet bölümünü kullanın.</p>}
    {data && <><div className={styles.columns} aria-hidden="true"><span>Hesap e-postası</span><span>Durum</span><span>Erişim</span><span>İşlem</span></div><ul className={styles.list} aria-label="Çalışan hesapları">
      {data.items.map(account => <li key={account.id} className={styles.row}>
        <strong className={styles.account}>{account.email}</strong><span className={styles.badge} data-active={account.isActive}>{account.isActive ? '● Aktif' : '○ Pasif'}</span><Button type="button" size="sm" variant="ghost" disabled={disabled || busy || loading || target !== null}
          aria-label={`${account.email} izinlerini düzenle`}
          onClick={event => {
            opener.current = event.currentTarget; setEditingPermissions(true); setPermissions(readPermissions(account.permissions))
            setTarget(account); setError(''); setNotice('')
          }}>{readPermissions(account.permissions).length} izin</Button>
        <Button type="button" variant={account.isActive ? 'outline' : 'primary'} disabled={disabled || busy || loading || target !== null}
          aria-label={`${account.email} hesabını ${account.isActive ? 'pasifleştir' : 'etkinleştir'}`}
          onClick={event => { opener.current = event.currentTarget; setEditingPermissions(false); setTarget(account); setError(''); setNotice('') }}>{account.isActive ? 'Pasifleştir' : 'Etkinleştir'}</Button>
      </li>)}
    </ul></>}
    {target && editingPermissions && <form className={styles.confirmation} aria-label="Çalışan izinlerini düzenle"
      onSubmit={event => { event.preventDefault(); void saveAccount('permissions') }}>
      <fieldset className={styles.permissions} disabled={disabled || busy}>
        <legend ref={editorLegend} tabIndex={-1}>{target.email} izinleri</legend>
        <StaffPermissionFields value={permissions} onChange={setPermissions} disabled={disabled || busy} />
        <div className={styles.actions}>
          <Button type="submit" variant="primary" disabled={!permissionChange}>{busy ? 'Kaydediliyor…' : 'İzinleri kaydet'}</Button>
          <Button type="button" onClick={cancel}>Vazgeç</Button>
        </div>
      </fieldset>
    </form>}
    {target && !editingPermissions && <fieldset className={styles.confirmation} aria-label={target.isActive ? 'Hesabı pasifleştirme onayı' : 'Hesabı etkinleştirme onayı'} disabled={disabled || busy}>
      <legend>Hesabı {target.isActive ? 'pasifleştir' : 'etkinleştir'}</legend>
      <p className={styles.account}><strong>{target.email}</strong> {target.isActive
        ? 'hesabı sisteme giriş yapamayacak. Açık oturumları ve mevcut parola sıfırlama kodları geçersiz olacak. Hesap silinmez.'
        : 'hesabı mevcut parolasıyla yeniden giriş yapabilecek. Çalışanın yeni oturum açması gerekir. Personel kaydı, hizmetleri ve çalışma saatleri değişmez.'}</p>
      <div className={styles.actions}>
        <Button type="button" variant={target.isActive ? 'destructive' : 'primary'} ref={confirm} onClick={() => { void saveAccount(target.isActive ? 'deactivate' : 'activate') }}>{busy
          ? target.isActive ? 'Pasifleştiriliyor…' : 'Etkinleştiriliyor…'
          : target.isActive ? 'Hesabı pasifleştir' : 'Hesabı etkinleştir'}</Button>
        <Button type="button" onClick={cancel}>Vazgeç</Button>
      </div>
    </fieldset>}
    {(!loading || data) && <div className={styles.footer}>
      {error && <Button type="button" disabled={disabled || busy || loading} onClick={reload}>Listeyi yenile</Button>}
      <Pagination loading={loading} hasResult={data !== null && !error} label="Çalışan hesabı sayfaları" page={data?.page ?? page} pageSize={pageSize} itemCount={data?.items.length ?? 0} totalCount={data?.totalCount}
        hasNext={data?.hasMore ?? false} disabled={disabled || busy || loading || !!error || target !== null} onPageChange={next => { setNotice(''); load(next) }} onPageSizeChange={size => load(1, size)} />
    </div>}
  </section>
}

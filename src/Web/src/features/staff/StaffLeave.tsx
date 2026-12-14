import { useCallback, useEffect, useRef, useState } from 'react'
import { getApi, newRequestId, RequestVerificationError } from '../../app/api'
import Button from '../../components/ui/Button'
import { Card } from '../../components/ui/Layout'
import Pagination from '../../components/Pagination'
import { businessDay } from '../appointments/appointmentsApi'
import { MemberRequestError, readMember, type StaffMember, type StaffPost } from './staffMembersApi'
import { describeLeave, draftFromLeave, leaveMonthLabel, leavePagePath, leavePageSize, LeaveRequestError,
  readLeavePage, readSavedLeave, shiftLeaveMonth, type LeaveDraft, type StaffLeaveRecord } from './staffLeaveApi'
import StaffLeaveForm from './StaffLeaveForm'
import styles from './StaffLeave.module.css'

type Props = {
  member: StaffMember; post: StaffPost; onUnauthorized?: () => void; onMemberRead: (member: StaffMember) => void
  onDirtyChange: (dirty: boolean) => void; onBusyChange: (busy: boolean) => void
}
type Intent = { id: string; kind: 'create' | 'edit' | 'remove'; path: string; body: object }
type Editor = { target?: StaffLeaveRecord; draft: LeaveDraft }
type Access = 'loading' | 'allowed' | 'restricted' | 'unavailable'

export default function StaffLeave({ member, post, onUnauthorized, onMemberRead, onDirtyChange, onBusyChange }: Props) {
  const today = businessDay()
  const [month, setMonth] = useState(today.slice(0, 7) + '-01'), [page, setPage] = useState(1)
  const [revision, setRevision] = useState(0), [loading, setLoading] = useState(true)
  const [list, setList] = useState<Awaited<ReturnType<typeof readLeavePage>> | null>(null)
  const [access, setAccess] = useState<Access>('loading'), [accessRevision, setAccessRevision] = useState(0)
  const [editor, setEditor] = useState<Editor | null>(null), [removing, setRemoving] = useState<StaffLeaveRecord | null>(null)
  const [busy, setBusy] = useState(false), [stale, setStale] = useState(false), [uncertain, setUncertain] = useState<Intent | null>(null)
  const [listError, setListError] = useState(''), [error, setError] = useState(''), [notice, setNotice] = useState('')
  const [retryUntil, setRetryUntil] = useState(0)
  const sending = useRef(false), dialog = useRef<HTMLDialogElement>(null)
  const opener = useRef<HTMLButtonElement | null>(null), cancelRemove = useRef<HTMLButtonElement>(null)
  const heading = useRef<HTMLHeadingElement>(null), errorRegion = useRef<HTMLParagraphElement>(null)
  const path = `/api/staff-members/${member.id}/leave`
  const readOnly = !member.isActive || access !== 'allowed'
  const blocked = loading || !list || stale || retryUntil !== 0
  const formOpen = Boolean(editor)
  const draftOpen = formOpen || Boolean(removing)
  const latestRemove = list?.items.find(item => item.id === removing?.id)

  const refreshAccess = useCallback(() => { setAccess('loading'); setAccessRevision(value => value + 1) }, [])
  useEffect(() => {
    window.addEventListener('subscription-access-changed', refreshAccess)
    return () => window.removeEventListener('subscription-access-changed', refreshAccess)
  }, [refreshAccess])
  useEffect(() => {
    const controller = new AbortController()
    void getApi('/api/subscription/access', { signal: AbortSignal.any([controller.signal, AbortSignal.timeout(7000)]) })
      .then(async response => {
        if (response.status === 401 && !controller.signal.aborted) onUnauthorized?.()
        const value: unknown = response.ok ? await response.json() : null
        if (!controller.signal.aborted) setAccess(value && typeof value === 'object' && 'restrictionsApplied' in value &&
          typeof value.restrictionsApplied === 'boolean' ? value.restrictionsApplied ? 'restricted' : 'allowed' : 'unavailable')
      }).catch(() => { if (!controller.signal.aborted) setAccess('unavailable') })
    return () => controller.abort()
  }, [accessRevision, onUnauthorized])
  useEffect(() => {
    const controller = new AbortController()
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(15000)])
    void Promise.resolve().then(() => Promise.all([
      getApi(leavePagePath(path, month, page), { signal }).then(readLeavePage),
      getApi(`/api/staff-members/${member.id}`, { signal }).then(readMember),
    ])).then(([result, latest]) => {
      if (controller.signal.aborted) return
      if (latest.id !== member.id || latest.version !== result.version) {
        throw new Error('leave-snapshot')
      }
      onMemberRead(latest)
      if (result.items.length === 0 && page > 1) { setPage(page - 1); return }
      setList(result); setStale(false)
    }).catch((problem: unknown) => {
      if (controller.signal.aborted) return
      setList(null)
      if ((problem instanceof LeaveRequestError || problem instanceof MemberRequestError) && problem.status === 401) onUnauthorized?.()
      if (problem instanceof LeaveRequestError && problem.status === 429) setRetryUntil(Date.now() + problem.retryAfter * 1000)
      setListError(problem instanceof LeaveRequestError && problem.status === 403 ? 'İzinleri görüntüleme yetkiniz yok.'
        : 'Güncel izinler alınamadı. Yeniden yükleyin.')
    }).finally(() => { if (!controller.signal.aborted) setLoading(false) })
    return () => controller.abort()
  }, [path, month, page, revision, member.id, onMemberRead, onUnauthorized])
  useEffect(() => {
    if (!retryUntil) return
    const timer = setTimeout(() => setRetryUntil(0), Math.max(0, retryUntil - Date.now()))
    return () => clearTimeout(timer)
  }, [retryUntil])
  useEffect(() => { onDirtyChange(draftOpen); return () => onDirtyChange(false) }, [draftOpen, onDirtyChange])
  useEffect(() => { onBusyChange(busy); return () => onBusyChange(false) }, [busy, onBusyChange])
  useEffect(() => {
    if (removing) { dialog.current?.showModal(); cancelRemove.current?.focus() }
  }, [removing])
  useEffect(() => { if (formOpen) heading.current?.focus() }, [formOpen])
  useEffect(() => { if (error) errorRegion.current?.focus() }, [error])

  function load() {
    setLoading(true); setList(null); setListError(''); setRevision(value => value + 1)
  }
  function changeMonth(value: string) { setMonth(value); setPage(1); setNotice(''); load() }
  function openEditor(button: HTMLButtonElement, target?: StaffLeaveRecord) {
    opener.current = button
    const date = today.startsWith(month.slice(0, 7)) ? today : month
    setEditor({ target, draft: target ? draftFromLeave(target) : { mode: 'full', startDate: date, endDate: date, startTime: '09:00', endTime: '18:00' } })
    setNotice(''); setError('')
  }
  function close() {
    if (sending.current || (uncertain && !window.confirm('İşlemin sonucu henüz doğrulanmadı. Formu kapatıp izinleri yeniden yüklemek istiyor musunuz?'))) return
    setEditor(null); setRemoving(null); setError('')
    if (uncertain) { setUncertain(null); load() }
    requestAnimationFrame(() => (opener.current?.isConnected ? opener.current : heading.current)?.focus())
  }
  function reloadConflict() { setError(''); load() }
  async function write(intent: Intent) {
    if (sending.current || readOnly || blocked) return
    sending.current = true; setBusy(true); setError(''); setNotice('')
    try {
      await readSavedLeave(await post(intent.path, intent.body, AbortSignal.timeout(17000)), intent.id, intent.kind === 'remove')
      setUncertain(null); setEditor(null); setRemoving(null)
      setNotice(intent.kind === 'remove' ? 'İzin kaldırıldı.' : 'İzin kaydedildi.')
      load()
      requestAnimationFrame(() => heading.current?.focus())
    } catch (problem: unknown) {
      if (problem instanceof RequestVerificationError) { setError(problem.message); return }
      if (problem instanceof LeaveRequestError && problem.status >= 400 && problem.status < 500) {
        if (problem.status === 429) {
          setRetryUntil(Date.now() + problem.retryAfter * 1000); setError('Çok sık denendi. Bir süre bekleyip yeniden deneyin.'); return
        }
        setUncertain(null)
        if (problem.status === 401) onUnauthorized?.()
        if (problem.code === 'appointments_outside_hours') setError('İzin mevcut bir randevu veya tampon süresiyle çakışıyor. Randevu değişmedi. İzin aralığını değiştirin.')
        else if (problem.code === 'leave_overlap') setError('Bu aralık başka bir izinle kesişiyor. İzin aralığını değiştirin.')
        else if (problem.status === 409 || problem.status === 404) {
          setStale(true); setError('Güncel kayıt değişmiş olabilir. Bilgilerinizi koruyarak izinleri yeniden yükleyin ve işlemi kontrol edin.')
        } else setError(problem.status === 403 ? 'Bu işlemi yapma yetkiniz yok.' : 'İstek uygulanmadı. Girişlerinizi kontrol edin.')
      } else {
        setUncertain(intent); setError('İşlemin sonucu doğrulanamadı. Aynı isteği yeniden deneyin veya listeyi yenileyip sonucu kontrol edin.')
      }
    } finally { sending.current = false; setBusy(false) }
  }
  function save(range: { startsAt: string; endsAt: string }) {
    if (!list || !editor) return
    const target = editor.target
    const id = target?.id ?? newRequestId()
    void write({ id, kind: target ? 'edit' : 'create', path: target ? `${path}/${id}` : path,
      body: { ...range, version: list.version, ...(target ? {} : { id }) } })
  }
  const feedback = <>
    {listError && <p className={styles.feedback} role="alert">{listError}</p>}
    {error && <p ref={errorRegion} tabIndex={-1} className={styles.feedback} role="alert">{error}</p>}
    {(stale || listError) && <Button disabled={loading || busy || retryUntil !== 0} onClick={reloadConflict}>Güncel izinleri yükle</Button>}
  </>
  const previousMonth = shiftLeaveMonth(month, -1), nextMonth = shiftLeaveMonth(month, 1)
  return <Card className={styles.surface} aria-labelledby="staff-leave-title" aria-busy={loading || busy}>
    <header className={styles.header}>
      <div><h2 id="staff-leave-title" ref={heading} tabIndex={-1}>{editor ? editor.target ? 'İzni düzenle' : 'İzin ekle' : 'İzinler'}</h2>
        <p className={styles.hint}>Türkiye saati (Europe/Istanbul)</p></div>
      {!editor && !readOnly && <Button variant="primary" disabled={blocked} onClick={event => openEditor(event.currentTarget)}>İzin ekle</Button>}
    </header>
    {readOnly && <div className={styles.status} role="status">
      {!member.isActive ? 'Personel pasif. Mevcut izinleri görüntüleyebilirsiniz.' : access === 'restricted'
        ? 'Abonelik yazma kısıtı nedeniyle izinleri yalnız görüntüleyebilirsiniz.'
        : access === 'loading' ? 'Abonelik erişimi kontrol ediliyor…' : 'Abonelik durumu doğrulanamadı. İzinleri görüntüleyebilirsiniz.'}
      {member.isActive && (access === 'unavailable' || access === 'restricted') && <Button onClick={refreshAccess}>Erişimi yeniden kontrol et</Button>}
    </div>}
    {!removing && (error || listError || stale) && <div className={styles.status}>{feedback}</div>}
    {notice && <p className={styles.status} role="status">{notice}</p>}
    {loading && <p className={styles.status} role="status">İzinler yükleniyor…</p>}
    {editor ? <StaffLeaveForm draft={editor.draft} editing={Boolean(editor.target)} busy={busy} readOnly={readOnly}
      requiresReload={loading || !list || stale} uncertain={Boolean(uncertain)} retry={retryUntil !== 0}
      onChange={draft => { setEditor({ ...editor, draft }); setError('') }} onSave={save}
      onRetry={() => { if (uncertain) void write(uncertain) }} onCancel={close} /> : <>
      <div className={styles.period}>
        <strong aria-live="polite">{leaveMonthLabel(month)}</strong>
        <div className={styles.actions}>
          <Button aria-label="Önceki ay" disabled={loading || busy || previousMonth === month} onClick={() => changeMonth(previousMonth)}>‹</Button>
          <Button aria-label="Sonraki ay" disabled={loading || busy || nextMonth === month} onClick={() => changeMonth(nextMonth)}>›</Button>
        </div>
      </div>
      {list && list.items.length === 0 && !loading && <p className={styles.status}>Bu ay için kayıtlı izin yok.</p>}
      {list && list.items.length > 0 && <ul className={styles.list} aria-label="Personel izinleri">{list.items.map(item => {
        const label = describeLeave(item)
        return <li className={styles.row} key={item.id}>
          <div><strong>{label.dates}</strong><p className={styles.hint}>{label.hours}</p></div>
          {!readOnly && <div className={styles.actions}>
            <Button aria-label={`${label.dates} ${label.hours} iznini düzenle`} disabled={blocked || busy} onClick={event => openEditor(event.currentTarget, item)}>Düzenle</Button>
            <Button variant="ghost" aria-label={`${label.dates} ${label.hours} iznini kaldır`} disabled={blocked || busy} onClick={event => {
              opener.current = event.currentTarget; setError(''); setNotice(''); setRemoving(item)
            }}>Kaldır</Button>
          </div>}
        </li>
      })}</ul>}
      {list && (page > 1 || list.hasNextPage) && <div className={styles.status}><Pagination label="İzin sayfaları" page={page} pageSize={leavePageSize}
        itemCount={list.items.length} hasNext={list.hasNextPage} disabled={busy || loading || Boolean(removing)} hidePageSize
        onPageChange={value => { setPage(value); load() }} onPageSizeChange={() => {}} /></div>}
    </>}
    {removing && <dialog className={styles.dialog} ref={dialog} aria-labelledby="staff-leave-remove-title"
      onCancel={event => { event.preventDefault(); close() }}>
      <h2 id="staff-leave-remove-title">İzni kaldır</h2>
      <p><strong>{member.name}</strong> · {describeLeave(latestRemove ?? removing).dates} · {describeLeave(latestRemove ?? removing).hours}</p>
      <p className={styles.hint}>Mevcut randevular değişmez. Uygunluk kuralları karşılanıyorsa saatler yeniden açılabilir.</p>
      {feedback}
      {list && !latestRemove && !uncertain && <p role="status">Bu izin güncel sayfada bulunamadı. Listeye dönüp kontrol edin.</p>}
      <div className={styles.formActions}>
        <Button ref={cancelRemove} disabled={busy} onClick={close}>Vazgeç</Button>
        <Button variant="destructive" loading={busy} disabled={blocked || readOnly || (!latestRemove && !uncertain)} onClick={() => {
          if (list) void write(uncertain ?? { id: removing.id, kind: 'remove', path: `${path}/${removing.id}/remove`, body: { version: list.version } })
        }}>{uncertain ? 'Aynı isteği yeniden dene' : 'İzni kaldır'}</Button>
      </div>
    </dialog>}
  </Card>
}

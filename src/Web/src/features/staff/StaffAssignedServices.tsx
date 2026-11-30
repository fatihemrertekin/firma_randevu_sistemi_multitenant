import { useEffect, useState } from 'react'
import { getApi, requestErrorMessage } from '../../app/api'
import ErrorMessage from '../../components/ErrorMessage'
import Button from '../../components/ui/Button'
import { Card } from '../../components/ui/Layout'
import { isStaffChoice, MemberRequestError, memberFailure, type StaffChoice } from './staffMembersApi'
import styles from './StaffMembers.module.css'

export default function StaffAssignedServices({ memberId, onUnauthorized }: { memberId: string; onUnauthorized?: () => void }) {
  const [services, setServices] = useState<StaffChoice[] | null>(null)
  const [error, setError] = useState('')
  const [revision, setRevision] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    void getApi(`/api/staff-members/${memberId}/assigned-services`, {
      cache: 'no-store', signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]),
    }).then(async response => {
      if (!response.ok) throw new MemberRequestError(response.status)
      const data: unknown = await response.json()
      if (!Array.isArray(data) || !data.every(isStaffChoice)) throw new MemberRequestError(500)
      if (!controller.signal.aborted) setServices(data)
    }).catch((problem: unknown) => {
      if (controller.signal.aborted) return
      setError(problem instanceof MemberRequestError ? problem.message : requestErrorMessage(problem, memberFailure(500)))
      if (problem instanceof MemberRequestError && problem.status === 401) onUnauthorized?.()
    })
    return () => controller.abort()
  }, [memberId, onUnauthorized, revision])

  return <Card>
    <h2>Atanmış hizmetler</h2>
    {services === null && !error && <p role="status">Atanmış hizmetler yükleniyor…</p>}
    <ErrorMessage message={error} />
    {error && <Button variant="secondary" onClick={() => { setError(''); setRevision(value => value + 1) }}>Hizmetleri yeniden yükle</Button>}
    {services?.length === 0 && <p>Bu personele atanmış hizmet bulunmuyor.</p>}
    {!!services?.length && <ul className={styles.list} aria-label="Personelin atanmış hizmetleri">
      {services.map(service => <li className={styles.assignment} key={service.id}>
        <span className={styles.identity}>{service.name}</span>
        <span className={styles.status} data-active={service.isActive}>{service.isActive ? 'Aktif' : 'Pasif'}</span>
      </li>)}
    </ul>}
  </Card>
}

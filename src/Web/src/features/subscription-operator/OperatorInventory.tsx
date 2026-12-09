import { useState, type ReactNode } from 'react'
import Pagination from '../../components/Pagination'
import Button from '../../components/ui/Button'
import { Card, PageContainer, PageHeader } from '../../components/ui/Layout'
import { readInstallations, readServers, type Installation, type Server } from './inventoryApi'
import { useInstallationNames, useInventoryPage } from './inventoryQueries'
import ServerConnection from './ServerConnection'
import InstallationOnboarding from './InstallationOnboarding'
import InstallationLifecycle from './InstallationLifecycle'
import inventoryStyles from './OperatorInventory.module.css'

const date = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium', timeZone: 'Europe/Istanbul' })
const dateTime = new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Europe/Istanbul' })

function Table({ columns, label, children }: { columns: string[]; label: string; children: ReactNode }) {
  return <table className={inventoryStyles.inventoryTable} aria-label={label} role="table">
    <thead role="rowgroup"><tr role="row">{columns.map(column => <th key={column} scope="col" role="columnheader">{column}</th>)}</tr></thead>
    <tbody role="rowgroup">{children}</tbody>
  </table>
}

function Cell({ label, children, className }: { label: string; children: ReactNode; className?: string }) {
  return <td className={className} role="cell"><span className={inventoryStyles.mobileLabel} aria-hidden="true">{label}</span>{children}</td>
}

const status = { Draft: 'Taslak', Provisioning: 'Kuruluyor', ReadyForActivation: 'Aktivasyon bekliyor', Active: 'Aktif',
  Maintenance: 'Bakımda', Suspended: 'Askıda', Archived: 'Arşivlendi', Failed: 'Başarısız' }

function FirmRows({ rows, names, onExpired }: { rows: Installation[]; names: ReturnType<typeof useInstallationNames>; onExpired: () => void }) {
  return <Table columns={['İşletme', 'Alan adı', 'Sunucu', 'Durum', 'Abonelik hedefi', 'Kayıt tarihi']} label="İşletme envanteri">
    {rows.map(row => <tr key={row.id} role="row">
      <th scope="row" role="rowheader"><strong>{row.displayName}</strong><small>{row.code}</small></th>
      <Cell label="Alan adı">{row.domain || <span className={inventoryStyles.subtle}>Tanımlanmamış</span>}</Cell>
      <Cell label="Sunucu">{names?.servers.get(row.serverId) ?? row.serverId}</Cell>
      <Cell label="Durum" className={row.lifecycleAvailable ? `${inventoryStyles.rowStatus} ${inventoryStyles.lifecycleCell}` : inventoryStyles.rowStatus}>{row.lifecycleAvailable ? <InstallationLifecycle row={row} onExpired={onExpired} /> :
        <span className={`${inventoryStyles.inventoryPill} ${row.status === 'Active' ? inventoryStyles.allowed : inventoryStyles.draft}`}>{status[row.status]}</span>}
        {row.onboardingAvailable && <InstallationOnboarding row={row} onExpired={onExpired} />}
      </Cell>
      <Cell label="Abonelik hedefi">{row.subscriptionTargetId ? names?.targets.get(row.subscriptionTargetId) ?? row.subscriptionTargetId : <span className={inventoryStyles.subtle}>Eşlenmemiş</span>}</Cell>
      <Cell label="Kayıt tarihi" className={inventoryStyles.inventoryDate}><time dateTime={row.createdAt}>{date.format(new Date(row.createdAt))}</time></Cell>
    </tr>)}
  </Table>
}

function ServerRows({ rows, onExpired }: { rows: Server[]; onExpired: () => void }) {
  return <Table columns={['Sunucu', 'Coolify sunucu kimliği', 'Kurulum izni', 'Kayıt tarihi', 'Son güncelleme', 'Coolify bağlantısı']} label="Kayıtlı sunucular">
    {rows.map(row => <tr key={row.id} role="row">
      <th scope="row" role="rowheader"><strong>{row.displayName}</strong><small>{row.code}</small></th>
      <Cell label="Coolify sunucu kimliği">{row.coolifyServerUuid ?? '—'}</Cell>
      <Cell label="Kurulum izni" className={inventoryStyles.rowStatus}><span className={`${inventoryStyles.inventoryPill} ${row.enabledForProvisioning ? inventoryStyles.allowed : inventoryStyles.neutral}`}>
        {row.enabledForProvisioning ? 'İzin var' : 'İzin yok'}
      </span></Cell>
      <Cell label="Kayıt tarihi" className={inventoryStyles.inventoryDate}><time dateTime={row.createdAt}>{date.format(new Date(row.createdAt))}</time></Cell>
      <Cell label="Son güncelleme" className={inventoryStyles.inventoryDate}><time dateTime={row.updatedAt}>{dateTime.format(new Date(row.updatedAt))}</time></Cell>
      <Cell label="Coolify bağlantısı" className={inventoryStyles.connectionCell}><ServerConnection serverId={row.id} serverName={row.displayName} onExpired={onExpired} /></Cell>
    </tr>)}
  </Table>
}

export default function OperatorInventory({ view, onExpired, onCreate, onBilling, notice, retainedDraft }: {
  view: 'firms' | 'servers'
  onExpired: () => void
  onCreate: () => void
  onBilling: () => void
  notice: string
  retainedDraft: boolean
}) {
  const firms = view === 'firms'
  const [page, setPage] = useState(1)
  const [size, setSize] = useState(10)
  const installations = useInventoryPage(readInstallations, page, size, firms, onExpired)
  const servers = useInventoryPage(readServers, page, size, !firms, onExpired)
  const names = useInstallationNames(installations.result, firms, onExpired)
  const { result, error, retry } = firms ? installations : servers
  const create = <Button variant="primary" onClick={onCreate}>{retainedDraft ? 'Taslağa dön' : 'Yeni işletme taslağı'}</Button>
  return <main>
    <PageContainer className={inventoryStyles.inventoryPage}>
      <PageHeader title={firms ? 'İşletmeler' : 'Sunucular'} description={firms
        ? 'Merkezi işletme kayıtlarını ve bağlı sunucularını görüntüleyin.'
        : 'Merkezi envanterde kayıtlı sunucuları ve kurulum izinlerini görüntüleyin.'}
        actions={firms && (retainedDraft || !!result?.items.length) ? create : undefined} />
      {firms && notice && <p className={`${inventoryStyles.inventoryMessage} ${inventoryStyles.success}`} role="status">{notice}</p>}
      {!result ? <Card className={inventoryStyles.inventoryState} aria-busy={!error || undefined}>
        {error ? <>
          <div role="alert"><h2>{error.kind === 'missing' ? 'Envanter erişilebilir değil' : 'Envanter yüklenemedi'}</h2><p>{error.message}</p></div>
          {error.kind === 'missing' ? <Button variant="outline" onClick={onBilling}>Abonelik ve ödemelere git</Button>
            : <Button variant="outline" onClick={retry}>Yeniden dene</Button>}
        </> : <><p role="status">Envanter kayıtları yükleniyor…</p><div className={inventoryStyles.inventorySkeleton} aria-hidden="true"><div /><div /><div /></div></>}
      </Card> : <>
        <p className={`${inventoryStyles.inventoryMessage} ${firms ? inventoryStyles.warning : inventoryStyles.neutralNote}`}>
          <strong>{firms ? 'Taslak kayıt' : 'Kurulum izni'}</strong>
          <span>{firms ? 'İşletme kaydı, sunucu veya uygulama kurulumu başlatmaz.' : 'Bu alan yalnız yeni kaynak kurma iznini gösterir.'}</span>
        </p>
        {names?.error && <p role="status">Bazı katalog adları yüklenemedi. Eşleşmeyen kayıtların kimlikleri gösteriliyor.</p>}
        <Card className={inventoryStyles.inventoryTableCard} aria-label={firms ? 'İşletme listesi' : 'Sunucu listesi'}>
          {result.items.length ? <>
            {firms && installations.result ? <FirmRows rows={installations.result.items} names={names} onExpired={onExpired} /> : servers.result && <ServerRows rows={servers.result.items} onExpired={onExpired} />}
            <div className={inventoryStyles.inventoryPager}><Pagination page={page} pageSize={size} itemCount={result.items.length}
              hasNext={result.hasMore} label="Envanter sayfaları" disabled={false} onPageChange={setPage}
              onPageSizeChange={next => { setSize(next); setPage(1) }} /></div>
          </> : <div className={inventoryStyles.inventoryEmpty}>
            <h2>{page > 1 ? 'Bu sayfada kayıt yok' : firms ? 'Henüz işletme kaydı yok' : 'Kayıtlı sunucu yok'}</h2>
            {page > 1 ? <Button onClick={() => setPage(page - 1)}>Önceki sayfa</Button> : <>
              <p>{firms ? 'İlk işletmeyi merkezi envantere taslak olarak ekleyin.' : 'Bir işletme taslağı oluşturmak için envanterde en az bir sunucu kaydı olmalı.'}</p>
              {firms && !retainedDraft && create}
            </>}
          </div>}
        </Card>
      </>}
    </PageContainer>
  </main>
}

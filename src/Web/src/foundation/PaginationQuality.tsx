import { createRoot } from 'react-dom/client'
import { useState } from 'react'
import Pagination from '../components/Pagination'
import Button from '../components/ui/Button'
import { Card, PageContainer, PageHeader } from '../components/ui/Layout'
import '../styles/global.css'

const cases = [
  { id: 'empty', count: 0 }, { id: 'one', count: 1 }, { id: 'single', count: 20 }, { id: 'two', count: 21 },
  { id: 'first', count: 240 }, { id: 'middle', count: 240, page: 6 }, { id: 'last', count: 240, page: 12 },
  { id: 'disabled', count: 240, disabled: true }, { id: 'loading', count: 240, loading: true }, { id: 'cursor', count: undefined, page: 3 },
]
function Example({ entry, dark }: { entry: typeof cases[number]; dark: boolean }) {
  const [page, setPage] = useState(entry.page ?? 1), [size, setSize] = useState(20), [count, setCount] = useState(entry.count)
  const last = count === undefined ? page + 1 : Math.max(1, Math.ceil(count / size))
  return <Card className={dark ? 'ui-dark' : undefined} data-case={entry.id} data-dark={dark}>
    <h2>{entry.id} · {dark ? 'Koyu' : 'Açık'}</h2>
    <Pagination label={`${entry.id} ${dark ? 'koyu' : 'açık'} sayfalar`} page={page} pageSize={size} totalCount={count} knownPages={page}
      itemCount={count === undefined ? 7 : Math.max(0, Math.min(size, count - (page - 1) * size))} hasNext={page < last} disabled={entry.disabled ?? false} loading={entry.loading ?? false}
      onPageChange={setPage} onPageSizeChange={value => { setSize(value); setPage(1) }} />
    {entry.id === 'middle' && <Button onClick={() => setCount(1)}>Filtreyi daralt</Button>}
  </Card>
}
createRoot(document.getElementById('root')!).render(<PageContainer><PageHeader title="Pagination V2" description="Gerçek ortak React bileşeni; sentetik yerel durumlar, API veya production verisi yok." />
  {cases.flatMap(entry => [false, true].map(dark => <Example key={entry.id + dark} entry={entry} dark={dark} />))}
</PageContainer>)

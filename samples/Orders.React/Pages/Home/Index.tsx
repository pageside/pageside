import type { HomeIndex } from '../models.ts'
import { Search } from './Search.tsx'
import './Index.css'

export default function Index({ orders }: HomeIndex) {
  const total = orders.reduce((sum, o) => sum + o.total, 0)

  return (
    <main>
      <title>Översikt</title>
      <h1>Översikt</h1>
      <p>
        {orders.length} ordrar för {total.toFixed(2).replace('.', ',')} kr.{' '}
        {orders.filter(o => o.status === 'new').length} av dem väntar på att skickas.
      </p>
      <nav>
        <a href="/orders">Alla ordrar</a>
        <a href="/components">Komponenter</a>
      </nav>
      <h2>Hitta en order</h2>
      <Search orders={orders} />
    </main>
  )
}

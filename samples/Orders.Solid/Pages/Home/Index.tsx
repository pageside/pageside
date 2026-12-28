import { Title } from '@solidjs/meta'
import type { HomeIndex } from '../models.ts'
import { Search } from './Search.tsx'
import './Index.css'

export default function Index(props: HomeIndex) {
  const total = () => props.orders.reduce((sum, o) => sum + o.total, 0)

  return (
    <main>
      <Title>Översikt</Title>
      <h1>Översikt</h1>
      <p>
        {props.orders.length} ordrar för {total().toFixed(2).replace('.', ',')} kr.{' '}
        {props.orders.filter(o => o.status === 'new').length} av dem väntar på att skickas.
      </p>
      <nav>
        <a href="/orders">Alla ordrar</a>
        <a href="/components">Komponenter</a>
      </nav>
      <h2>Hitta en order</h2>
      <Search orders={props.orders} />
    </main>
  )
}

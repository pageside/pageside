import { format, parseISO } from 'date-fns'
import { sv } from 'date-fns/locale/sv'
import type { ReactNode } from 'react'
import type { OrdersDetails } from '../models.ts'
import './Details.css'

export default function Details({ order }: OrdersDetails) {
  return (
    <main>
      <title>{`Order ${order.id}`}</title>
      <h1>Order {order.id}</h1>
      <dl>
        <Row name="Kund">{order.customer}</Row>
        <Row name="Lagd">{format(parseISO(order.placed), 'd MMMM yyyy', { locale: sv })}</Row>
        <Row name="Status">{order.status === 'new' ? 'Ny' : 'Skickad'}</Row>
        <Row name="Summa">{order.total.toFixed(2).replace('.', ',')} kr</Row>
        {order.note && <Row name="Notering">{order.note}</Row>}
      </dl>
      <a href="/">Översikt</a>
    </main>
  )
}

const Row = ({ name, children }: { name: string; children: ReactNode }) => <><dt>{name}</dt><dd>{children}</dd></>

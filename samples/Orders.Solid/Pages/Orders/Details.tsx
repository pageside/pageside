import { Title } from '@solidjs/meta'
import { format, parseISO } from 'date-fns'
import { sv } from 'date-fns/locale/sv'
import { type JSX, Show } from 'solid-js'
import type { OrdersDetails } from '../models.ts'
import './Details.css'

export default function Details(props: OrdersDetails) {
  return (
    <main>
      <Title>Order {props.order.id}</Title>
      <h1>Order {props.order.id}</h1>
      <dl>
        <Row name="Kund">{props.order.customer}</Row>
        <Row name="Lagd">{format(parseISO(props.order.placed), 'd MMMM yyyy', { locale: sv })}</Row>
        <Row name="Status">{props.order.status === 'new' ? 'Ny' : 'Skickad'}</Row>
        <Row name="Summa">{props.order.total.toFixed(2).replace('.', ',')} kr</Row>
        <Show when={props.order.note}>{note => <Row name="Notering">{note()}</Row>}</Show>
      </dl>
      <a href="/">Översikt</a>
    </main>
  )
}

const Row = (props: { name: string; children: JSX.Element }) => <><dt>{props.name}</dt><dd>{props.children}</dd></>

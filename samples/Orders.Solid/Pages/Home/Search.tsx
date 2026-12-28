'use client'

import { createMemo, createSignal, createUniqueId, For } from 'solid-js'
import type { OrderRow } from '../models.ts'

/** The only part of the page that the browser gets JavaScript for. */
export function Search(props: { orders: OrderRow[] }) {
  const id = createUniqueId()
  const [text, setText] = createSignal('')
  const found = createMemo(() => props.orders.filter(o => o.customer.toLowerCase().includes(text().toLowerCase())))

  return (
    <>
      <label for={id}>Kund</label>
      <input id={id} value={text()} onInput={e => setText(e.currentTarget.value)} />
      <ul><For each={found()}>{o => <li><a href={`/orders/${o.id}`}>{o.customer}</a></li>}</For></ul>
      <p role="status">{found().length === 0 ? 'Ingen kund heter så.' : ''}</p>
    </>
  )
}

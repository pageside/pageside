'use client'

import { useId, useState } from 'react'
import type { OrderRow } from '../models.ts'

/** The only part of the page that the browser gets JavaScript for. */
export function Search({ orders }: { orders: OrderRow[] }) {
  const id = useId()
  const [text, setText] = useState('')
  const found = orders.filter(o => o.customer.toLowerCase().includes(text.toLowerCase()))

  return (
    <>
      <label htmlFor={id}>Kund</label>
      <input id={id} value={text} onChange={e => setText(e.target.value)} />
      <ul>{found.map(o => <li key={o.id}><a href={`/orders/${o.id}`}>{o.customer}</a></li>)}</ul>
      <p role="status">{found.length === 0 ? 'Ingen kund heter så.' : ''}</p>
    </>
  )
}

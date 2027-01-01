// Made from the view models in C# when the app runs in Development. Changes in this file are lost.

/** The view model of Pages/Components/Index.tsx. */
export type ComponentsIndex = {
  customers: Customer[]
}

/** The view model of Pages/Home/Index.tsx. */
export type HomeIndex = {
  orders: OrderRow[]
}

/** The view model of Pages/Orders/Details.tsx. */
export type OrdersDetails = {
  order: OrderRow
}

/** The view model of Pages/Orders/Index.tsx. */
export type OrdersIndex = {
  orders: OrderRow[]
}

export type Customer = {
  id: string
  name: string
  city: string
}

export type OrderRow = {
  id: number
  customer: string
  total: number
  status: OrderStatus
  placed: string
  note: string | null
}

export type OrderStatus = 'new' | 'shipped'

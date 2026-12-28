# Components

The Headless library has the hard parts of common components: the keyboard, the focus and what screen readers need. You write the
markup and the CSS yourself. It is the same library in React, SolidJS and C#.

They need JavaScript, so they are for what you have marked with `[Client]` or `'use client'`, see
[What the browser gets](rendering.md). Add the package first, whatever the pages are written in:

```sh
dotnet add package Pageside.Headless --prerelease
```

Then they are there as `Headless` in C#, and in `@pageside/headless/react` and `@pageside/headless/solid` when the app has been built.
A page only gets the JavaScript for them if it uses one.

## How they work

Each component is an object with attributes and events for its parts, which you spread on your own elements.

```tsx
// React
import { useMenu } from '@pageside/headless/react'

const menu = useMenu()
<button {...menu.button}>More</button>
<div {...menu.list}>
  <button {...menu.item()} onClick={copy}>Copy</button>
  <button {...menu.item()} onClick={print}>Print</button>
</div>
```

```csharp
// C#
var menu = Headless.Menu();
<button {...menu.Button}>More</button>
<div {...menu.List}>
    <button {...menu.Item()} onclick={Copy}>Copy</button>
    <button {...menu.Item()} onclick={Print}>Print</button>
</div>
```

## All components

In SolidJS the function is called `createMenu` and is in `@pageside/headless/solid`. The rest is the same.

| Component | Parts | For |
| --- | --- | --- |
| `Menu` | `button`, `list`, `item()` | a button with things to do |
| `Listbox` | `label`, `button`, `list`, `option(value)` | choosing a value from a list, like `<select>` |
| `Combobox` | `label`, `input`, `button`, `list`, `option(value)` | searching among values. Show the ones that match `query` |
| `Dialog` | `openButton`, `element`, `title`, `description`, `closeButton` | a dialog, or a question with `isAlert` |
| `Popover` | `button`, `panel` | something that opens beside a button |
| `Tooltip` | `trigger`, `tip` | a short explanation |
| `Tabs` | `list`, `tab(value)`, `panel(value)` | tabs |
| `Disclosure` | `button`, `panel` | showing and hiding something in the page |
| `Sorting` | `header(column)`, `button(column)` | headers that sort a table |
| `Editable` | `button`, `input` | a text that turns into a field when you want to change it |

In C#, the parts start with a capital letter. All sample apps show the components on `/components`, except the last two, which are
in the list of orders on `/orders`.

## Open and chosen

The component itself keeps track of whether it is open and what is chosen. If you want to own that, pass it in:

| | Open | Chosen value |
| --- | --- | --- |
| React | `useDialog({ isOpen, onOpenChange })` | `useListbox({ value, onChange })` |
| SolidJS | `createDialog({ isOpen, onOpenChange })` | `createListbox({ value, onChange })` |
| C# | `Headless.Dialog(isOpen)`, a `Signal<bool>` | `Headless.Listbox(value)`, a `Signal<string?>` |

In SolidJS, `isOpen` and `value` are functions, as you get from `createSignal`. With `open()`, `close()` and `isOpen` you control
the component from other code.

## How they look

The CSS goes by the attributes, such as `[role='menuitem']:focus`, `[aria-selected='true']`, and `[data-active]` for the option
that Enter chooses in a combobox. Place what opens beside its button like this:

```css
[popover] {
  inset: auto;
  margin: 4px 0;
  position-area: bottom span-right;
}
:popover-open { position-try-fallbacks: flip-block; }
```

Write `position-try-fallbacks` and `anchor-size()` under `:popover-open`, as above. If they also apply to what is closed, Safari
doesn't show the page until all JavaScript has loaded.

## Tables

You write a table as an ordinary `<table>`. `Sorting` keeps track of the column and the direction, and you sort the list.

```tsx
const sorting = useSorting({
  defaultValue: { column: 'placed', isDescending: false },
  onChange: ({ column, isDescending }) => setOrders(sort(orders, column, isDescending)),
})
<th {...sorting.header('placed')}><button {...sorting.button('placed')}>Placed</button></th>
```

`Editable` shows a button with the text, or a field while it is being changed. Enter saves, and so does moving on with Tab or a
click. Escape undoes. What happens to the value is up to you, in `onSave`. In the sample, the C# page saves on the server. In
React and SolidJS only the page changes, so everything is back as it was when it is reloaded.

```tsx
const total = useEditable({ value: String(order.total), onSave: text => save({ ...order, total: Number(text) }) })
<td>
  {total.isEditing
    ? <input {...total.input} type="number" min="0" step="0.01" required aria-label="Total" />
    : <button {...total.button}>{order.total} kr</button>}
</td>
```

```csharp
// C#
var sorting = Headless.Sorting("placed", onChange: (column, isDescending) =>
    orders.Value = Sort(orders.Value, column, isDescending));
var total = Headless.Editable(
    () => order.Total.Value.ToString(CultureInfo.InvariantCulture),
    text => Save(order, decimal.Parse(text, CultureInfo.InvariantCulture)));
```

- The field's own rules, such as `required` and `min`, apply. What isn't valid is not saved, and the field stays until it is
  corrected or undone.
- Give the field a name with `aria-label`, and write something on the button even when the value is empty.
- Sort in `onChange`, and the rows stay where they are while somebody changes them. If you want them to move at once, sort by
  `column` and `isDescending` every time the list is shown instead.
- A row must be the same row after it has changed, or it loses the focus. Use `key` in React and `createStore` in SolidJS. In
  C#, put what changes in a `Signal`, like the class `Order` in the list of orders.
- The list of orders is written for phones first. The CSS makes each row a card, and `@container (min-width: …)` makes it a table
  when there is room for one. It is the same HTML, so it is a table for screen readers in both cases.
- A filter needs no component. It is an ordinary field and `filter` or `Where`.

## Good to know about the components

- Always render the element that opens, even when it is closed. The browser hides it. You can render what is in it whenever you
  want.
- Don't give `<dialog>` a `display` of its own, since it would then show when it is closed too. Write `dialog[open]` if you must.
- Don't give the parts an `id` of your own, since they find each other by their ids.
- In React, an `onClick` of your own replaces the component's on the same element. It is fine on `item()`, `option()` and `tab()`,
  which have no events of their own.
- Values are text. Use the id, and look up the rest.
- Submenus, choosing several values and arrow keys between the cells of a table don't exist yet.
- Checkboxes, radio buttons, sliders and accordions are already in HTML, such as `<input type="checkbox" role="switch">` and
  `<details name="…">`. You can give them a look of your own with CSS, and they work in forms.

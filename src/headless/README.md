# @pageside/headless

Menus, dialogs, lists and other components for React and SolidJS without a look of their own. They take care of the keyboard,
the focus and what a screen reader says, and you write the elements and the CSS.

```tsx
import { useMenu } from '@pageside/headless/react' // or createMenu from '@pageside/headless/solid'

const menu = useMenu()
return <>
  <button {...menu.button}>More</button>
  <div {...menu.list}>
    <button {...menu.item()}>Copy</button>
  </div>
</>
```

More is in the [README on GitHub](https://github.com/pageside/pageside#readme), which is in Swedish.

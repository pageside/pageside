// Forms: what is in the fields, sending it, and what the server says about it. Forms.cs writes the same attributes on the
// server.

/**
 * @param id What the ids of its parts begin with.
 * @param initial What the fields begin with.
 * @param failure What the user is told when it couldn't be sent.
 * @param csjsx What is in client/csjsx.js.
 */
export function create(id, initial, failure, { signal, batch }) {
  const start = signal(initial)
  const isSending = signal(false)
  const message = signal('')
  const fields = new Map()
  const all = () => [...fields.values()]

  /** The field that an error is about. The path begins with the name of an argument, unless the method itself made the error. */
  const find = path => {
    const names = [path, path.slice(path.indexOf('.') + 1)].map(n => n.toLowerCase())
    return all().find(f => names.includes(f.name.toLowerCase()) && document.getElementById(f.error.id))
  }

  /** Shows errors at their fields, and the others together. */
  const show = errors => {
    const texts = new Map(all().map(f => [f, []]))
    const others = []
    for (const [path, messages] of Object.entries(errors)) (texts.get(find(path)) ?? others).push(...messages)
    texts.forEach((messages, field) => { field.message = messages.join(' ') })
    message.value = others.join(' ')
  }

  const replace = value => batch(() => {
    start.value = value
    all().forEach(f => f.clear())
    show({})
  })

  async function send(run, element) {
    show({})
    const value = { ...start.value }
    for (const field of all()) {
      try {
        value[field.name] = field.read()
      } catch {
        field.message = failure
      }
    }
    let problem
    if (all().every(f => !f.message)) {
      isSending.value = true
      try {
        await run(value)
      } catch (error) {
        problem = error
      }
      batch(() => {
        isSending.value = false
        if (problem) show(problem.errors ?? {})
        if (problem && !message.value && all().every(f => !f.message)) message.value = failure
      })
      if (!problem) return
    }
    // The page has been updated when this is done.
    await null
    const wrong = element.querySelector('[aria-invalid="true"]')
    // A group of radio buttons can't have the focus itself.
    ;(wrong?.querySelector('input:checked') ?? wrong?.querySelector('input') ?? wrong)?.focus()
    // The user knows about it now, but a mistake in the page should be seen by who made it too.
    if (problem && problem.name !== 'HttpRequestException') throw problem
  }

  return {
    get value() { return Object.assign({ ...start.value }, ...all().map(f => ({ [f.name]: f.value }))) },
    set value(value) { replace(value) },
    get isSending() { return isSending.value },
    get message() { return message.value },
    get error() { return { role: 'alert', hidden: !message.value } },
    element: run => ({
      id,
      method: 'post',
      onsubmit(event) {
        event.preventDefault()
        if (!isSending.value) send(run, event.currentTarget)
      },
      onreset(event) {
        event.preventDefault()
        replace(start.value)
      },
    }),
    field(name, type) {
      if (!fields.has(name)) fields.set(name, createField(`${id}-${name}`, name, type, start, signal))
      return fields.get(name)
    },
    reset: () => replace(start.value),
  }
}

/**
 * @param type How a value is read and written as text, what an empty field and one that can't be read are, and attributes.
 * The generator makes it.
 */
function createField(id, name, type, start, signal) {
  const isFlag = type.input?.type === 'checkbox'
  const message = signal('')
  /** What the user has written or checked, or null as long as it is as the form began. */
  const written = signal(null)
  const contentOf = value => value == null ? '' : type.write ? type.write(value) : value
  const content = () => written.value ?? contentOf(start.value[name])
  const write = content => {
    written.value = content
    message.value = ''
  }
  const wrong = () => {
    const isWrong = message.value !== ''
    return { 'aria-invalid': isWrong ? 'true' : null, 'aria-describedby': isWrong ? `${id}-error` : null }
  }
  const read = () => {
    const content = written.value
    return content === null ? start.value[name]
      : content === '' && 'empty' in type ? type.empty
      : type.read ? type.read(content) : content
  }
  const field = {
    name,
    read,
    get value() {
      try {
        return read()
      } catch {
        return type.otherwise
      }
    },
    set value(value) { write(contentOf(value)) },
    get message() { return message.value },
    set message(text) { message.value = text },
    label: { for: id },
    get input() {
      return {
        ...type.input,
        id,
        name,
        [isFlag ? 'checked' : 'value']: content(),
        ...wrong(),
        [isFlag ? 'onchange' : 'oninput']: ({ currentTarget: input }) => write(isFlag ? input.checked : input.value),
      }
    },
    get group() { return { role: 'radiogroup', ...wrong() } },
    radio(value, equals) {
      const own = contentOf(value)
      const ownId = `${id}-${String(own).replaceAll('%', '%25').replaceAll(' ', '%20')}`
      return {
        label: { for: ownId },
        get input() {
          return {
            type: 'radio',
            required: type.input?.required,
            id: ownId,
            name,
            value: String(own),
            checked: equals(field.value, value),
            // The one that was chosen before hears about it too, if that was before the page was ready.
            onchange: ({ currentTarget: button }) => { if (button.checked) write(own) },
          }
        },
      }
    },
    get error() { return { id: `${id}-error`, hidden: !message.value } },
    clear() {
      written.value = null
      // What the browser can't make a number of is still in the field, but not in its value.
      const input = document.getElementById(id)
      if (input?.validity?.badInput) input.value = ''
    },
  }
  return field
}

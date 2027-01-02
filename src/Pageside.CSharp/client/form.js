// Forms: what is in the fields, whether it is right, sending it, and what the server says about it. Forms.cs writes the same
// attributes on the server, and FieldRules.cs tells which rules the fields have.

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
  const scope = new Scope({ id, signal }, '', () => start.value)

  /**
   * The field or list that an error is about. The path begins with the name of an argument, unless the method itself made the error.
   * @param parts Those that there were when the form was sent, and their paths then. A row can have been removed after that.
   */
  const find = (path, parts) => {
    for (const name of [path, path.replace(/^[^.[]+\./, '')].map(n => n.toLowerCase())) {
      const found = parts.find(([path, part]) => path.toLowerCase() === name && hasPlace(part))
      if (found) return found[1]
    }
  }

  /** Shows errors at their fields, and the others together. */
  const show = (errors, parts) => {
    const texts = new Map(parts.map(([, part]) => [part, []]))
    const others = []
    for (const [path, messages] of Object.entries(errors)) (texts.get(find(path, parts)) ?? others).push(...messages)
    texts.forEach((messages, part) => { part.message = messages.join(' ') })
    message.value = others.join(' ')
  }

  const replace = value => batch(() => {
    start.value = value
    message.value = ''
    scope.clear()
  })

  async function send(run, element) {
    const parts = scope.all('')
    const isWrong = () => parts.some(([, part]) => part.message)
    show({}, parts)
    for (const [, part] of parts) part.check()
    // The browser tells in its own way about fields that aren't the form's, and those that have no place for an error.
    if (!isWrong() && !element.reportValidity()) return
    for (const [, part] of parts) {
      try {
        part.read?.()
      } catch {
        part.message ||= failure
      }
    }
    let problem
    if (!isWrong()) {
      isSending.value = true
      try {
        await run(scope.value)
      } catch (error) {
        problem = error
      }
      batch(() => {
        isSending.value = false
        if (problem) show(problem.errors ?? {}, parts)
        if (problem && !message.value && !isWrong()) message.value = failure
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
    get value() { return scope.value },
    set value(value) { replace(value) },
    get isSending() { return isSending.value },
    get message() { return message.value },
    get error() { return { role: 'alert', hidden: !message.value } },
    element: run => ({
      id,
      method: 'post',
      novalidate: true,
      onsubmit(event) {
        event.preventDefault()
        if (!isSending.value) send(run, event.currentTarget)
      },
      onreset(event) {
        event.preventDefault()
        replace(start.value)
      },
    }),
    field: (path, type, rules) => scope.field(path, type, rules),
    list: (path, rules) => scope.list(path, rules),
    reset: () => replace(start.value),
  }
}

/** Whether the page shows the errors of a field or a list. Otherwise it is left to the server to find them. */
const hasPlace = part => document.getElementById(part.error.id)

/** Whether something on the page is pressed now, and what waits for that to be over. */
let isPressed = false
const waiting = []
// Some browsers don't tell when the button is released in the list of a <select>. The next key tells that it is.
for (const type of ['pointerdown', 'pointerup', 'pointercancel', 'keydown']) {
  addEventListener(type, () => {
    isPressed = type === 'pointerdown'
    if (!isPressed) waiting.splice(0).forEach(run => setTimeout(run))
  }, true)
}

/** Does something after the click that is going on. An error that is shown before that could move the button away from the pointer. */
const afterClick = run => isPressed ? waiting.push(run) : setTimeout(run)

/**
 * What the rules say about a value, or an empty string. It must be the same as on the server.
 * @param rules From FieldRules.cs: the name of each rule, its text and its limits.
 * @param text The value as it is written in the field, or null if there is none.
 * @param other Gives another field in the same object.
 */
function wrongWith(rules, value, text, other) {
  const files = [value ?? []].flat()
  // Most of them have nothing to say about a field that is empty.
  const follows = {
    required: allowsEmpty => value != null && (allowsEmpty || typeof value !== 'string' || value.trim() !== ''),
    length: (least, most) => value == null || (value.length >= least && value.length <= (most ?? Infinity)),
    email: () => value == null || /^[^@\r\n]+@[^@\r\n]+$/.test(value),
    range(least, most, isAbove, isBelow) {
      // A decimal is an object.
      const number = Number(typeof value === 'object' ? text : value)
      return value == null || ((least === null || (isAbove ? number > least : number >= least))
        && (most === null || (isBelow ? number < most : number <= most)))
    },
    allowed: texts => texts.includes(text),
    denied: texts => !texts.includes(text),
    same: name => !other(name) || other(name).value === value,
    size: bytes => files.every(file => file.size <= bytes),
    types: types => files.every(file => types.some(type => isOfType(file, type.toLowerCase()))),
  }
  const texts = []
  for (const [name, text, ...limits] of rules) {
    if (follows[name](...limits)) continue
    texts.push(text)
    if (name === 'required') break
  }
  return texts.join(' ')
}

/** @param type The end of a name, such as .pdf, or a type, such as image/*. */
function isOfType(file, type) {
  if (type.startsWith('.')) return file.name.toLowerCase().endsWith(type)
  // This is what the browser sends for a file that it doesn't know.
  const own = (file.type || 'application/octet-stream').split(';')[0].trim().toLowerCase()
  return type.endsWith('/*') ? own.startsWith(type.slice(0, -1)) : own === type
}

/** What has fields: what the form fills in, an object in it, or a row in a list. */
class Scope {
  /** The fields, lists and objects in it, by their names. The name is empty for a field that is all of a row, such as a text. */
  #parts = new Map()

  /**
   * @param form The id of the form, and how a signal is made.
   * @param name What the names of its parts begin with.
   * @param start Gives what it began with.
   */
  constructor(form, name, start) {
    Object.assign(this, { form, name, start })
  }

  /** The part that a path such as Address.City leads to. The first time, it is made of its full name and what gives its start. */
  #at(path, make) {
    const [own, ...inner] = path.split('.')
    if (!this.#parts.has(own)) {
      const name = this.name + own
      const start = () => own ? this.start()[own] : this.start()
      this.#parts.set(own, inner.length > 0 ? new Scope(this.form, `${name}.`, start) : make(name, start, this))
    }
    const part = this.#parts.get(own)
    return inner.length > 0 ? part.#at(inner.join('.'), make) : part
  }

  field(path, type, rules = []) {
    return this.#at(path, (name, start, scope) => createField(`${this.form.id}-${name}`, name, type, start, rules, scope, this.form.signal))
  }

  list(path, rules = []) {
    return this.#at(path, (name, start) => new List(this.form, name, start, rules))
  }

  /** A field, a list or an object that is right in this one. */
  part(name) {
    return this.#parts.get(name)
  }

  /** Checks those again that have been compared to a field that has changed, if they were wrong. */
  recheck(name) {
    for (const part of this.#parts.values()) if (part.message && part.isComparedTo?.(name)) part.check()
  }

  /** What is in it now. What has no field is as it began. */
  get value() {
    return this.#parts.has('') ? this.#parts.get('').value
      : Object.assign({ ...this.start() }, ...[...this.#parts].map(([name, part]) => ({ [name]: part.value })))
  }

  /** The fields and lists in it that can have an error, and their paths as the server writes them. */
  all(path) {
    return [...this.#parts].flatMap(([name, part]) => part.all(name && path ? `${path}.${name}` : path + name))
  }

  clear() {
    this.#parts.forEach(part => part.clear())
  }
}

class List {
  #start
  #rows
  #message
  #rules
  /** How many rows there have been. */
  #count = 0

  constructor(form, name, start, rules) {
    this.form = form
    this.name = name
    this.id = `${form.id}-${name}`
    this.#start = start
    this.#rules = rules
    this.#rows = form.signal(this.#first())
    this.#message = form.signal('')
  }

  #first() {
    return [...this.#start() ?? []].map(item => this.#row(item))
  }

  /** A row has a number that stays the same when others are removed. Otherwise the browser would mix up its fields with theirs. */
  #row(item) {
    return new Row(this, `${this.name}.${this.#count++}`, item)
  }

  get rows() { return this.#rows.value }
  set rows(rows) {
    this.#rows.value = rows
    if (this.message) this.check()
  }
  get value() { return this.rows.map(row => row.value) }
  get message() { return this.#message.value }
  set message(text) { this.#message.value = text }
  get error() { return { role: 'alert', id: `${this.id}-error`, hidden: !this.message } }

  check() {
    this.message = hasPlace(this) ? wrongWith(this.#rules, this.rows) : ''
  }

  all(path) {
    return [[path, this], ...this.rows.flatMap((row, i) => row.all(`${path}[${i}]`))]
  }

  clear() {
    this.message = ''
    this.rows = this.#first()
  }

  add(item) {
    const row = this.#row(item)
    this.rows = [...this.rows, row]
    return row
  }

  addButton(make) {
    return {
      type: 'button',
      id: `${this.id}-add`,
      onclick: async () => {
        const row = this.add(make())
        // The page has been updated when this is done.
        await null
        row.firstField?.focus()
      },
    }
  }
}

class Row extends Scope {
  #list

  constructor(list, name, item) {
    super(list.form, `${name}.`, () => item)
    this.#list = list
    this.id = `${list.form.id}-${name}`
  }

  get index() { return this.#list.rows.indexOf(this) }
  get firstField() { return document.querySelector(`:is(input, select, textarea)[id^="${this.id}."]`) }
  get removeButton() { return { type: 'button', id: `${this.id}-remove`, onclick: () => this.remove() } }

  async remove() {
    const { rows, id } = this.#list
    const i = rows.indexOf(this)
    if (i < 0) return
    this.#list.rows = rows.filter(row => row !== this)
    // The page has been updated when this is done.
    await null
    // The button has gone with the row, and the one who used it would have to start from the top of the page.
    if (document.activeElement && document.activeElement !== document.body) return
    const next = rows[i + 1] ?? rows[i - 1]
    ;((next && (document.getElementById(`${next.id}-remove`) ?? next.firstField)) ?? document.getElementById(`${id}-add`))?.focus()
  }
}

/**
 * @param start Gives what it began with.
 * @param type How a value is read and written as text, what an empty field and one that can't be read are, and attributes.
 * The generator makes it.
 * @param rules From FieldRules.cs.
 * @param scope What it is in.
 */
function createField(id, name, type, start, rules, scope, signal) {
  const isFile = type.input?.type === 'file'
  /** Where the element has what the user has written, checked or chosen. */
  const property = type.input?.type === 'checkbox' ? 'checked' : isFile ? 'files' : 'value'
  const message = signal('')
  /** What the user has written or checked, or null as long as it is as the form began. */
  const written = signal(null)
  const contentOf = value => isFile ? fileList(value) : value == null ? '' : type.write ? type.write(value) : value
  const content = () => written.value ?? contentOf(start())
  /** Whether the user has changed it since it was checked. One that the user only goes through isn't wrong yet. */
  let isChanged = false
  const ownName = name.split('.').at(-1)
  const write = content => {
    written.value = content
    message.value = ''
    isChanged = false
    scope.recheck(ownName)
  }
  /** What the user does. What was wrong may still be, but otherwise the user is left alone until the field is done. */
  const change = content => {
    const wasWrong = message.value !== ''
    write(content)
    isChanged = true
    // Files are chosen all at once.
    if (wasWrong || isFile) field.check()
  }
  const onblur = () => afterClick(() => { if (isChanged) field.check() })
  const wrong = () => {
    const isWrong = message.value !== ''
    return { 'aria-invalid': isWrong ? 'true' : null, 'aria-describedby': isWrong ? `${id}-error` : null }
  }
  const read = () => {
    const content = written.value
    return content === null ? start()
      : isFile ? type.input.multiple ? [...content] : content[0] ?? null
      : content === '' && 'empty' in type ? type.empty
      : type.read ? type.read(content) : content
  }
  /** What the rules say about what is in it now. */
  const problem = () => {
    let value = null
    try {
      value = read()
    } catch {
      // It is empty, or something that only the user understands. That isn't a value to have a rule about.
      if (written.value) return ''
    }
    return wrongWith(rules, value, value == null ? null : String(type.write ? type.write(value) : value), name => scope.part(name))
  }
  const field = {
    read,
    get value() {
      try {
        return read()
      } catch {
        return type.otherwise
      }
    },
    set value(value) {
      const wasWrong = message.value !== ''
      write(contentOf(value))
      // The element doesn't have it yet, so the browser can't tell anything about it.
      if (wasWrong) field.message = problem()
    },
    get message() { return message.value },
    set message(text) {
      message.value = text
      isChanged = false
    },
    isComparedTo: name => rules.some(([rule, , other]) => rule === 'same' && other === name),
    /** Shows what is wrong with what is in it now, as far as the browser can tell. */
    check() {
      const input = document.getElementById(id) ?? document.querySelector(`[type=radio][id^="${id}-"]`)
      // What the browser says itself, such as that it isn't a number, or about attributes that the page has.
      const own = input?.validationMessage ?? ''
      field.message = !hasPlace(field) ? '' : own && input.validity.badInput ? own : problem() || own
    },
    label: { for: id },
    get input() {
      return {
        ...type.input,
        id,
        name,
        [property]: content(),
        ...wrong(),
        [property === 'checked' ? 'onchange' : 'oninput']: ({ currentTarget: input }) => change(input[property]),
        onblur,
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
            onchange: ({ currentTarget: button }) => { if (button.checked) change(own) },
            onblur,
          }
        },
      }
    },
    get error() { return { id: `${id}-error`, hidden: !message.value } },
    all: path => [[path, field]],
    clear() {
      written.value = null
      field.message = ''
      // What the browser can't make a number of is still in the field, but not in its value.
      const input = document.getElementById(id)
      if (input?.validity?.badInput) input.value = ''
    },
  }
  return field
}

/** Files as an element has them. There is no other way to make such a list. */
function fileList(files) {
  const list = new DataTransfer()
  for (const file of [files ?? []].flat()) list.items.add(file)
  return list.files
}

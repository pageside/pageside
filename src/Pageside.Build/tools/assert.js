// Babel uses these parts of Node, which V8 doesn't have.
module.exports = (isTrue, message) => {
  if (!isTrue) throw new Error(message)
}

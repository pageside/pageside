// Babel uses these parts of Node, which Pageside's engine doesn't have.
module.exports = (isTrue, message) => {
  if (!isTrue) throw new Error(message)
}

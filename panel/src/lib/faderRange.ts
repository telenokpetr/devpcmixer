/** Keeps the console fader's filled rail in sync with both local input and agent updates. */
export function faderRange(node: HTMLInputElement, value: number) {
  function paint(next: number) {
    const min = Number(node.min || 0)
    const max = Number(node.max || 100)
    const position = max > min ? Math.min(100, Math.max(0, (next - min) / (max - min) * 100)) : 0
    node.style.setProperty('--fader-position', `${position}%`)
  }

  const input = () => paint(node.valueAsNumber)
  paint(value)
  node.addEventListener('input', input)
  return {
    update: paint,
    destroy: () => node.removeEventListener('input', input),
  }
}

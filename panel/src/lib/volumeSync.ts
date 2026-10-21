/** Keep the latest user value until the agent confirms it, including after release. */
export class VolumeSync {
  private held = new Set<string>()
  private pending = new Map<string, { target: string; value: number; until: number }>()

  begin(target: string) { this.held.add(target) }
  end(target: string) {
    this.held.delete(target)
    for (const entry of this.pending.values()) if (entry.target === target) entry.until = Date.now() + 2000
  }
  set(key: string, target: string, value: number) {
    this.pending.set(key, { target, value, until: Date.now() + 2000 })
  }
  resolve(key: string, actual: number): number {
    const entry = this.pending.get(key)
    if (!entry) return actual
    if (this.held.has(entry.target)) return entry.value
    // A bounded wait also allows rejected changes and external controls to recover.
    if (Math.abs(actual - entry.value) < .01 || Date.now() >= entry.until) {
      this.pending.delete(key)
      return actual
    }
    return entry.value
  }
  forget(key: string) { this.pending.delete(key) }
  clear() { this.held.clear(); this.pending.clear() }
}

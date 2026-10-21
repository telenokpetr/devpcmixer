export interface RadioSchedule { enabled: boolean; start: string; station?: string; stopEnabled?: boolean; stop?: string }
export interface RadioState {
  ready: boolean; wanted: boolean; playing: boolean; waiting: boolean; speaking: boolean; error: string; schedule: RadioSchedule
}
interface RadioEngine {
  toggle(): void
  configure(value: RadioSchedule): boolean
  setSpeaking(value: boolean): void
  destroy(): void
}
declare global {
  interface Window {
    DeckPanelRadio?: { create(options: { onChange(state: RadioState): void }): RadioEngine; stations?: [string, string][] }
    DeckPanelRadioActions?: { toggle(): void; configure(value: RadioSchedule): boolean }
  }
}
let engine: RadioEngine | null = null
class DeviceRadio {
  state = $state<RadioState>({ ready: false, wanted: false, playing: false, waiting: false, speaking: false, error: '', schedule: { enabled: true, start: '08:00', station: 'sputnik' } })
  mount() {
    engine = window.DeckPanelRadio?.create({ onChange: state => { this.state = state } }) ?? null
    window.DeckPanelRadioActions = { toggle: () => engine?.toggle(), configure: value => engine?.configure(value) ?? false }
    return () => { engine?.destroy(); engine = null; delete window.DeckPanelRadioActions }
  }
  setSpeaking(value: boolean) { engine?.setSpeaking(value) }
  toggle() { engine?.toggle() }
  configure(value: RadioSchedule) { return engine?.configure(value) ?? false }
}
export const deviceRadio = new DeviceRadio()

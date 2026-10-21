import type { WeatherMsg } from './protocol'

export interface VoiceState { enabled: boolean; ready: boolean; speaking: boolean; error: string }
interface VoiceEngine {
  toggle(): void
  preview(): void
  setWeather(weather: WeatherMsg | null): void
  destroy(): void
}
declare global {
  interface Window {
    DeckPanelSpeakingClock?: { create(options: { onChange(state: VoiceState): void }): VoiceEngine }
    DeckPanelClockActions?: { toggle(): void; preview(): void }
  }
}
let engine: VoiceEngine | null = null
class SpokenClock {
  state = $state<VoiceState>({ enabled: true, ready: false, speaking: false, error: '' })
  mount() {
    engine = window.DeckPanelSpeakingClock?.create({ onChange: state => { spokenClock.state = state } }) ?? null
    window.DeckPanelClockActions = { toggle: () => spokenClock.toggle(), preview: () => spokenClock.preview() }
    return () => { engine?.destroy(); engine = null; delete window.DeckPanelClockActions }
  }
  toggle() { engine?.toggle() }
  preview() { engine?.preview() }
  setWeather(weather: WeatherMsg | null) { engine?.setWeather(weather) }
}
export const spokenClock = new SpokenClock()

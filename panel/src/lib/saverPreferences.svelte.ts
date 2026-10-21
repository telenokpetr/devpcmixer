export interface SaverPreferences { automatic: boolean; delaySeconds: number; locked: boolean }
declare global { interface Window { DeckPanelSaverSettings: { get(): SaverPreferences; set(value: SaverPreferences): SaverPreferences } } }
declare global { interface Window { DeckPanelIdle?: { create(options: { timeout: number; enabled(): boolean; ignore(): boolean; show(): void; hide(): void }): { wake(): void; isActive(): boolean; destroy(): void } } } }
class SaverPreferencesState {
  value = $state<SaverPreferences>(window.DeckPanelSaverSettings.get())
  constructor() {
    const refresh = () => { this.value = window.DeckPanelSaverSettings.get() }
    window.addEventListener('storage', refresh)
    window.addEventListener('deckpanel:saver-settings', refresh)
  }
  update(patch: Partial<SaverPreferences>) { this.value = window.DeckPanelSaverSettings.set({ ...this.value, ...patch }) }
}
export const saverPreferences = new SaverPreferencesState()

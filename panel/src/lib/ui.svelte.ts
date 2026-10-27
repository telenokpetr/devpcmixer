export type SettingsSection = 'general' | 'audio' | 'mic' | 'monitors' | 'clock' | 'voice' | 'weather' | 'radio' | 'keys' | 'design' | 'profiles' | 'obs' | 'connect' | 'assistant' | 'schedule'
export type View = 'deck' | 'apps' | 'mic' | 'monitors' | 'tools' | 'system' | 'settings'

const VIEW_KEY = 'deckpanel.view'
const VIEWS: readonly View[] = ['deck', 'apps', 'mic', 'monitors', 'tools', 'system', 'settings']

function loadView(): View {
  if (new URLSearchParams(location.search).get('view') === 'settings') return 'settings'
  try {
    const saved = localStorage.getItem(VIEW_KEY)
    return VIEWS.includes(saved as View) ? (saved as View) : 'deck'
  } catch {
    return 'deck' // приватный режим: localStorage может быть недоступен
  }
}

/** Общее состояние интерфейса: какой экран открыт. Из любого компонента можно переключить экран без глобальных переменных. */
class UiState {
  view = $state<View>(loadView())
  /** Режим правки раскладки главного экрана (не сохраняется) */
  editLayout = $state(false)
  /** Общая заставка; представление панели под ней сохраняется. */
  saverActive = $state(false)
  settingsSection = $state<SettingsSection>(new URLSearchParams(location.search).get('section') === 'clock' ? 'clock' : 'general')
  openSettings(section: SettingsSection = 'general') { this.settingsSection = section; this.setView('settings') }

  setView(view: View) {
    this.view = view
    try { localStorage.setItem(VIEW_KEY, view) } catch { /* ничего страшного: экран просто не запомнится */ }
  }
}

export const ui = new UiState()

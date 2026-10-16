export type View = 'deck' | 'apps' | 'mic' | 'monitors' | 'tools' | 'system'

const VIEW_KEY = 'deckpanel.view'
const VIEWS: readonly View[] = ['deck', 'apps', 'mic', 'monitors', 'tools', 'system']

function loadView(): View {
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

  setView(view: View) {
    this.view = view
    try { localStorage.setItem(VIEW_KEY, view) } catch { /* ничего страшного: экран просто не запомнится */ }
  }
}

export const ui = new UiState()

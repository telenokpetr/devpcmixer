/** Готовые кнопки запуска: игры и программы. Запускаются по ссылкам-протоколам, поэтому путь к файлу искать не нужно. */
export interface LaunchPreset { name: string; icon: string; target: string; group: 'Игры' | 'Программы' | 'Сайты' | 'Windows' }

export const LAUNCH_PRESETS: LaunchPreset[] = [
  { group: 'Игры', name: 'Counter-Strike 2', icon: '🔫', target: 'steam://rungameid/730' },
  { group: 'Игры', name: 'Dota 2', icon: '🛡️', target: 'steam://rungameid/570' },
  { group: 'Игры', name: 'Apex Legends', icon: '🎯', target: 'steam://rungameid/1172470' },
  { group: 'Игры', name: 'PUBG', icon: '🪂', target: 'steam://rungameid/578080' },
  { group: 'Игры', name: 'GTA V', icon: '🚗', target: 'steam://rungameid/271590' },
  { group: 'Игры', name: 'Rust', icon: '🪓', target: 'steam://rungameid/252490' },
  { group: 'Игры', name: 'Rainbow Six Siege', icon: '🪖', target: 'steam://rungameid/359550' },
  { group: 'Игры', name: 'Battlefield', icon: '💥', target: 'steam://rungameid/1517290' },
  { group: 'Программы', name: 'Steam', icon: '🎮', target: 'steam://open/main' },
  { group: 'Программы', name: 'Epic Games', icon: '🕹️', target: 'com.epicgames.launcher://' },
  { group: 'Программы', name: 'Battle.net', icon: '⚔️', target: 'battlenet://' },
  { group: 'Программы', name: 'Discord', icon: '💬', target: 'discord://' },
  { group: 'Программы', name: 'Telegram', icon: '✈️', target: 'tg://' },
  { group: 'Программы', name: 'Spotify', icon: '🎵', target: 'spotify:' },
  { group: 'Сайты', name: 'YouTube', icon: '▶️', target: 'https://www.youtube.com' },
  { group: 'Сайты', name: 'Twitch', icon: '📺', target: 'https://www.twitch.tv' },
  { group: 'Сайты', name: 'Twitch: панель стрима', icon: '🎙️', target: 'https://dashboard.twitch.tv' },
  { group: 'Windows', name: 'Проводник', icon: '📁', target: 'explorer' },
  { group: 'Windows', name: 'Диспетчер задач', icon: '📈', target: 'taskmgr' },
  { group: 'Windows', name: 'Калькулятор', icon: '🧮', target: 'calc' },
  { group: 'Windows', name: 'Блокнот', icon: '📝', target: 'notepad' },
]

export const LAUNCH_GROUPS = ['Игры', 'Программы', 'Сайты', 'Windows'] as const

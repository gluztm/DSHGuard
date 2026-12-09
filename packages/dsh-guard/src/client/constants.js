export const SIDE_ID = 'dsh-guard'
export const API_BASE = 'api/dsh-guard'
export const STYLE_ID = 'dsh-guard-panel-styles-v280'
export const VERSION = '2.8.0'
export const DESKTOP_VERSION = '2.5.0'
export const REPO_FALLBACK = 'https://github.com/gluztm/DSHGuard'
export const RELEASES_ALL_URL = 'https://github.com/gluztm/DSHGuard/releases'
export const RELEASE_FALLBACK = `https://github.com/gluztm/DSHGuard/releases/tag/${DESKTOP_VERSION}`
export const INSTALLER_FALLBACK = `https://github.com/gluztm/DSHGuard/releases/download/${DESKTOP_VERSION}/DSHGuard-Setup-${DESKTOP_VERSION}.exe`

export const ENV_KEY_PRESETS = [
  { id: 'deepseek', label: 'DeepSeek 官方', envKey: 'DEEPSEEK_API_KEY' },
  { id: 'openai', label: 'OpenAI / 通用中继', envKey: 'OPENAI_API_KEY' },
  { id: 'anthropic', label: 'Anthropic Claude', envKey: 'ANTHROPIC_API_KEY' },
  { id: 'gemini', label: 'Google Gemini', envKey: 'GEMINI_API_KEY' },
  { id: 'openrouter', label: 'OpenRouter', envKey: 'OPENROUTER_API_KEY' },
  { id: 'siliconflow', label: '硅基流动 SiliconFlow', envKey: 'SILICONFLOW_API_KEY' },
  { id: 'stepfun', label: '阶跃星辰 StepFun', envKey: 'STEPFUN_API_KEY' },
]

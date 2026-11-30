import { zhTW } from './locales/zh-TW';

export const LANGUAGES = ['en', 'zh-TW'] as const;
export type Language = (typeof LANGUAGES)[number];

let current: Language = 'en';

export function setLanguage(language: Language) {
  current = language;
}

export function getLanguage(): Language {
  return current;
}

/** The browser's preference, used until the user chooses a language. */
export function detectLanguage(preferred: readonly string[]): Language {
  return preferred[0]?.toLowerCase().startsWith('zh') ? 'zh-TW' : 'en';
}

/** The locale for formatting dates and numbers. English keeps the browser's own regional format. */
export function formatLocale(): string | undefined {
  return current === 'en' ? undefined : current;
}

/**
 * Translates an English UI string, which doubles as the key. A string without a translation is shown in English.
 * Placeholders are written as {name}.
 */
export function t(text: string, values?: Record<string, unknown>): string {
  const template = current === 'zh-TW' ? (zhTW[text] ?? text) : text;
  return values ? template.replace(/\{(\w+)\}/g, (match, name: string) => (name in values ? String(values[name]) : match)) : template;
}

/**
 * Marks a string defined outside a component, to be passed to t() when it is rendered. The marker lets the
 * completeness test find it.
 */
export const msg = (text: string) => text;

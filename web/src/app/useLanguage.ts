import dayjs from 'dayjs';
import 'dayjs/locale/zh-tw';
import { useCallback, useEffect, useState } from 'react';
import { detectLanguage, LANGUAGES, setLanguage } from '../lib/i18n';
import type { Language } from '../lib/i18n';
import { preference, remember } from './preferences';

const KEY = 'nexuswatch.language';

function apply(language: Language) {
  setLanguage(language);
  dayjs.locale(language === 'zh-TW' ? 'zh-tw' : 'en'); // date pickers
}

/**
 * The chosen language. It is applied before React renders with it, so the caller only has to remount the
 * translated part of the tree, which it does by using the language as a key.
 */
export function useLanguage(): [Language, (next: Language) => void] {
  const [language, setState] = useState<Language>(() => {
    const saved = preference<string>(KEY, '');
    const initial = LANGUAGES.find((l) => l === saved) ?? detectLanguage(navigator.languages);
    apply(initial);
    return initial;
  });
  useEffect(() => { document.documentElement.lang = language; }, [language]);
  const change = useCallback((next: Language) => {
    apply(next);
    remember(KEY, next);
    setState(next);
  }, []);
  return [language, change];
}

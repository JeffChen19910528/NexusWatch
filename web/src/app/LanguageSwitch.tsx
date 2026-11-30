import { Segmented } from 'antd';
import { getLanguage } from '../lib/i18n';
import type { Language } from '../lib/i18n';

/** Each language is named in itself, so it can be found whichever language is showing. */
export function LanguageSwitch({ onChange }: { onChange: (language: Language) => void }) {
  return (
    <Segmented aria-label="Language / 語言" size="small" value={getLanguage()} onChange={(v) => onChange(v as Language)}
      options={[{ value: 'en', label: 'EN' }, { value: 'zh-TW', label: '中文' }]} />
  );
}

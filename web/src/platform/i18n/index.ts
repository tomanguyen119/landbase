import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import en from './en.json';
import vi from './vi.json';

/**
 * react-i18next (08 §8.4): Vietnamese is the default and the fallback; English is selectable (LanguageSwitcher) and remembered per browser.
 * Status labels and server messages come from the API catalogue and stay in the language the server returns.
 */
export const LANGUAGES = ['vi', 'en'] as const;
export type Language = (typeof LANGUAGES)[number];
export const LANGUAGE_STORAGE_KEY = 'landcore-lang';

export const isLanguage = (v: unknown): v is Language => v === 'vi' || v === 'en';

function storedLanguage(): Language {
  try {
    const v = typeof localStorage !== 'undefined' ? localStorage.getItem(LANGUAGE_STORAGE_KEY) : null;
    return isLanguage(v) ? v : 'vi';
  } catch {
    return 'vi';
  }
}

const syncDocument = (lng: string) => {
  if (typeof document !== 'undefined') document.documentElement.lang = isLanguage(lng) ? lng : 'vi';
};

void i18n.use(initReactI18next).init({
  resources: { vi: { translation: vi }, en: { translation: en } },
  lng: storedLanguage(),
  fallbackLng: 'vi',
  supportedLngs: [...LANGUAGES],
  interpolation: { escapeValue: false },
});
syncDocument(i18n.language);

i18n.on('languageChanged', (lng) => {
  syncDocument(lng);
  try {
    if (isLanguage(lng)) localStorage.setItem(LANGUAGE_STORAGE_KEY, lng);
  } catch {
    /* private mode: the choice lasts for this page only */
  }
});

export function setLanguage(lng: Language) {
  void i18n.changeLanguage(lng);
}

export default i18n;

import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import vi from './vi.json';

/** react-i18next (08 §8.4): Vietnamese default; English comes later. Status labels come from the API catalogue, never from here. */
void i18n.use(initReactI18next).init({
  resources: { vi: { translation: vi } },
  lng: 'vi',
  fallbackLng: 'vi',
  interpolation: { escapeValue: false },
});

export default i18n;

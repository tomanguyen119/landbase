import i18n from '../i18n';
import { isHttpError } from './errors';

/** error.code → i18n message, falling back to the server's own (already localised) message (08 §8.3). */
export function errorMessage(e: unknown): string {
  if (isHttpError(e)) {
    const key = `errors.${e.code}`;
    return i18n.exists(key) ? i18n.t(key) : e.message || i18n.t('errors.UNKNOWN');
  }
  if (e instanceof TypeError) return i18n.t('errors.NETWORK');
  return i18n.t('errors.UNKNOWN');
}

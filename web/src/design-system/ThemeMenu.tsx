import { Monitor, Moon, Sun } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useTheme, type ThemePreference } from '../platform/theme';
import { SegmentedControl } from './SegmentedControl';

/** Theme choice: Sáng / Tối / Theo hệ thống (ADR-108). The shell places it (user menu / settings). */
export function ThemeMenu({ size = 'sm', iconOnly = false, className }: { size?: 'sm' | 'md'; iconOnly?: boolean; className?: string }) {
  const { t } = useTranslation();
  const preference = useTheme((s) => s.preference);
  const setPreference = useTheme((s) => s.setPreference);
  const opt = (value: ThemePreference, icon: JSX.Element, label: string) => ({ value, icon, label: iconOnly ? '' : label, ariaLabel: iconOnly ? label : undefined });
  return (
    <SegmentedControl
      label={t('ds.theme.label')}
      size={size}
      className={className}
      value={preference}
      onChange={setPreference}
      options={[
        opt('light', <Sun />, t('ds.theme.light')),
        opt('dark', <Moon />, t('ds.theme.dark')),
        opt('system', <Monitor />, t('ds.theme.system')),
      ]}
    />
  );
}

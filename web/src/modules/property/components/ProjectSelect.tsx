import { useTranslation } from 'react-i18next';
import { Select } from '../../../design-system';
import { useProjectOptions } from '../api';

/** The project chooser every property screen starts with (code · name), as a design-system Select with a hidden label. */
export function ProjectSelect({ value, onChange, className, label, disabled, required }: {
  value: string; onChange: (projectId: string) => void; className?: string; label?: string; disabled?: boolean; required?: boolean;
}) {
  const { t } = useTranslation();
  const projects = useProjectOptions();
  return (
    <Select
      label={label ?? t('property.chooseProject')}
      hideLabel={!label}
      className={className ?? 'w-full min-w-0 max-w-full sm:w-80'}
      value={value}
      disabled={disabled}
      required={required}
      onChange={(e) => onChange(e.target.value)}
      placeholder={t('property.chooseProject')}
      options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))}
    />
  );
}

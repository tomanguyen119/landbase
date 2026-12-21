import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../../../design-system';
import { LcHold } from '../../../design-system/icons';
import { useCan } from '../../../platform/permissions/useCan';
import type { SlotProps } from '../../../platform/extensions/slots';
import { PlaceHoldDialog } from './HoldsPage';

/** "Giữ chỗ" on the inventory board's unit panel (slot property.unit.actions): only for an AVAILABLE unit and a user with sal.transaction.hold. */
export function UnitHoldAction({ propertyId, propertyCode, salesStatus }: SlotProps['property.unit.actions']) {
  const { t } = useTranslation();
  const canHold = useCan('sal.transaction.hold');
  const [open, setOpen] = useState(false);
  if (!canHold || salesStatus !== 'AVAILABLE') return null;
  return (
    <>
      <Button icon={<LcHold />} onClick={() => setOpen(true)} className="w-full justify-center">{t('property.panel.hold')}</Button>
      {open && <PlaceHoldDialog onClose={() => setOpen(false)} initialProperty={{ id: propertyId, code: propertyCode }} />}
    </>
  );
}

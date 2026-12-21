import { Suspense, type ComponentType } from 'react';

/**
 * Extension points (08 §8.1): a module page offers a named slot; another module's panel is plugged in by the app shell, so modules never import
 * each other. Each slot names the props its panels receive.
 */
export type SlotProps = {
  /** Panels under a sales transaction (M12 payment schedule and receipts, M11 contracts). */
  'sales.transaction.detail': { transactionId: number; isActive: boolean; status?: string; projectId?: number };
  /** Actions on a unit picked on the inventory board (M09 hold); each panel checks its own permission and the unit's status. */
  'property.unit.actions': { propertyId: number; propertyCode: string; salesStatus?: string };
};
export type SlotName = keyof SlotProps;

const registry: { [K in SlotName]?: ComponentType<SlotProps[K]>[] } = {};

export function registerSlot<K extends SlotName>(name: K, panel: ComponentType<SlotProps[K]>) {
  const list = (registry[name] ??= []) as ComponentType<SlotProps[K]>[];
  if (!list.includes(panel)) list.push(panel);
}

export function slotPanels<K extends SlotName>(name: K): ComponentType<SlotProps[K]>[] {
  return (registry[name] ?? []) as ComponentType<SlotProps[K]>[];
}

export function Slot<K extends SlotName>({ name, props }: { name: K; props: SlotProps[K] }) {
  return (
    <>
      {slotPanels(name).map((Panel, i) => (
        <Suspense key={i} fallback={null}><Panel {...props} /></Suspense>
      ))}
    </>
  );
}

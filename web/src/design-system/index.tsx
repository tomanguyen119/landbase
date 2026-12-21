/**
 * LandCore design system (08 §3, ADR-108). Every export that existed before ADR-108 keeps its name and props
 * (Button, Card, Loading, EmptyState, ErrorState, Field, Dialog, PageHeader, dialogOverlayCls, cx); the rest is additive.
 * Charts live in ./charts (import from 'design-system/charts'); the searchable picker in ./Combobox.
 */
export { cx, focusRing, initials } from './utils';
export { Button, IconButton, type ButtonProps, type ButtonSize, type ButtonVariant, type IconButtonProps } from './Button';
export { Card, type CardProps } from './Card';
export { EmptyState, ErrorState, Loading, Skeleton, type EmptyStateProps } from './Feedback';
export {
  Checkbox, controlCls, DatePicker, Field, FormField, Input, SearchInput, Select, Switch, Textarea,
  type DatePickerProps, type InputProps, type SearchInputProps, type SelectOption, type SelectProps, type TextareaProps,
} from './Field';
export { Dialog, dialogOverlayCls, Drawer, Sheet, type DrawerProps, type DrawerSide } from './Dialog';
export { PageHeader, type PageHeaderProps } from './PageHeader';
export { Avatar, Badge, type Tone } from './Badge';
export { Tabs, type TabItem } from './Tabs';
export { SegmentedControl, type Segment } from './SegmentedControl';
export { Popover } from './Popover';
export { Tooltip } from './Tooltip';
export { Toolbar, ToolbarSeparator } from './Toolbar';
export { FilterBar, type ActiveFilter } from './FilterBar';
export { Pagination, pageList } from './Pagination';
export { DataTable, sortRows, type DataColumn, type DataTableProps, type SortDir, type SortState } from './DataTable';
export { ToastProvider, useToast, type ToastInput, type ToastTone } from './Toast';
export { DashboardWidget, Delta, NotificationItem, Stat } from './Widgets';
export { ThemeMenu } from './ThemeMenu';
export { ConfirmProvider, useConfirm, type ConfirmOptions, type PromptOptions } from './Confirm';
export { useFocusTrap, useOutsidePointer } from './useFocusTrap';
// Wave 3 (a01-consolidation): components promoted from module-local copies.
export { ActionBar } from './ActionBar';
export { ButtonLink, type ButtonLinkVariant } from './ButtonLink';
export { ChartCard, chartCardCls, ChartCardHeader } from './ChartCard';
export { ContactCard, PersonCell, type ContactLine } from './ContactCard';
export { DetailRows, DetailSection, SourceNote } from './DetailSection';
export { LedgerTable, type LedgerColumn, type LedgerGroup, type LedgerSummary, type LedgerTableProps } from './LedgerTable';
export { PhotoPicker } from './PhotoPicker';
export { Timeline, type TimelineItem, type TimelineTone } from './Timeline';
export { ToggleGroup, type ToggleOption } from './ToggleGroup';
// ui-polish 2026-12 (merged on top of ADR-108): detail-page and phone-list building blocks.
export { KeyFigures, type KeyFigure } from './KeyFigures';
export { MobileCardList, type MobileCard } from './MobileCardList';
export { DateField, DateInput, MonthInput } from './DateInput';
export { AddInDialog, OverflowMenu, type OverflowItem } from './actions';
export { EdgeScroll } from './EdgeScroll';

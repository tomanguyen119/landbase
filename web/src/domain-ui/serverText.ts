import { useQuery } from '@tanstack/react-query';
import { useCallback } from 'react';
import { formatVnd } from '../platform/format';
import { http } from '../platform/http/client';

type RuleName = { ruleCode: string; name: string };

/**
 * Display names of business rules (GET /core/rules/definitions), cached; empty when the viewer may not read the rule catalogue – the code then
 * stays as it is. Used to humanise server-written messages that cite a rule ("… theo quy tắc COL_PAYMENT_CAPS").
 */
export function useRuleNames(): Record<string, string> {
  const q = useQuery({
    queryKey: ['core', 'rule-names'], staleTime: 3600_000, retry: false,
    queryFn: ({ signal }) => http.get<RuleName[]>('/core/rules/definitions', undefined, signal),
    select: (rows) => Object.fromEntries(rows.map((r) => [r.ruleCode, r.name])) as Record<string, string>,
  });
  return q.data ?? {};
}

/**
 * A message written by the server, made readable: rule codes become their names ("Trần thu tiền theo tiến độ") and en-US amounts
 * ("432,000,000 đ") the one vi-VN money format ("432.000.000 ₫"). Anything else is left untouched.
 */
export function humaniseServerText(text: string, ruleNames: Record<string, string>): string {
  return text
    .replace(/\b[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+\b/g, (code) => (ruleNames[code] ? `“${ruleNames[code]}”` : code))
    .replace(/\b(\d{1,3}(?:,\d{3})+)\s?(?:đ|₫|VND)(?![\p{L}])/gu, (_, n: string) => formatVnd(Number(n.replace(/,/g, ''))));
}

/** {@link humaniseServerText} bound to the cached rule names. */
export function useServerText() {
  const names = useRuleNames();
  return useCallback((text: string | null | undefined) => (text ? humaniseServerText(text, names) : ''), [names]);
}

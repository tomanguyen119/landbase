import { describe, expect, it } from 'vitest';
import i18n from '../../../platform/i18n';
import type { LegalDocument } from '../api';
import { timelineEvents } from './DocumentTimeline';
import { expiryState } from './LegalBadges';

const doc: LegalDocument = {
  id: 1, legalEntityId: 1, projectId: 7, subdivisionId: null, typeId: 3, typeCode: 'GPXD', typeName: 'GPXD', category: 'CONSTRUCTION', documentNo: 'GP-01',
  issuedBy: 'Sở', issuedDate: '2025-01-10', effectiveFrom: null, expiryDate: null, summary: null, documentId: null, status: 'REVOKED', verifiedBy: null,
  verifiedAt: null, supersededById: null, createdBy: 2, createdAt: '2025-01-11T08:00:00Z', isExpired: false, daysToExpiry: null, masked: false, rowVersion: 'AA==',
};

describe('DocumentTimeline', () => {
  it('uses only dates the API returns; revoke has no stored date and comes last, undated', () => {
    const ev = timelineEvents(doc, i18n.t);
    expect(ev.map((e) => e.key)).toEqual(['issued', 'created', 'revoked']);
    expect(ev[2]!.at).toBeNull();
  });
  it('sorts dated events and adds expiry only when an expiry date exists', () => {
    const ev = timelineEvents({ ...doc, status: 'VERIFIED', effectiveFrom: '2025-02-01', verifiedAt: '2025-01-12T00:00:00Z', expiryDate: '2030-01-01',
      daysToExpiry: 1000 }, i18n.t);
    expect(ev.map((e) => e.key)).toEqual(['issued', 'created', 'verified', 'effective', 'expiry']);
  });
});

describe('expiryState', () => {
  it('is null without an expiry date, whatever the other fields say', () => {
    expect(expiryState({ expiryDate: null, isExpired: true, daysToExpiry: 1 })).toBeNull();
  });
  it('expired / soon (≤ 30 days) / null', () => {
    expect(expiryState({ expiryDate: '2026-01-01', isExpired: true, daysToExpiry: null })).toBe('expired');
    expect(expiryState({ expiryDate: '2027-01-01', isExpired: false, daysToExpiry: 30 })).toBe('soon');
    expect(expiryState({ expiryDate: '2027-06-01', isExpired: false, daysToExpiry: 160 })).toBeNull();
  });
});

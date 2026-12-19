import { existsSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { navigation } from '../../shells/internal/navigation';
import { GUIDES, ROUTE_GUIDES, guideFor, helpBase, isGuide } from './guides';
import { linkTarget, parseMarkdown, slugify } from './markdown';

const docs = resolve(__dirname, '../../../../docs/user-guide');

describe('route → guide mapping (ADR-098)', () => {
  it.each([
    ['/app', '02-bang-dieu-hanh'],
    ['/app/', '02-bang-dieu-hanh'],
    ['/app/contracts', '12-hop-dong'],
    ['/app/contracts/42', '12-hop-dong'],
    ['/app/agency', '11-dai-ly-hoa-hong'],
    ['/app/agency-commission', '11-dai-ly-hoa-hong'],
    ['/app/agency-contracts/7', '11-dai-ly-hoa-hong'],
    ['/app/admin/users', '25-quan-tri-he-thong'],
    ['/app/admin/ai', '26-tro-ly-ai'],
    ['/app/admin/formulas', '22-cong-thuc'],
    ['/app/admin/legal-entities', '03-to-chuc-nhan-su'],
    ['/app/gl/entries/5', '19-ke-toan'],
    ['/app/price-list-versions/3', '07-san-pham-bang-gia'],
    ['/app/help/12-hop-dong', 'index'],
    ['/portal/tickets/1', '27-cong-khach-hang'],
    ['/agency/deals', '28-cong-dai-ly'],
    ['/vendor/invoices/new', '17-mua-sam-nha-cung-cap'],
    ['/auth/login', 'index'],
  ])('%s → %s', (path, slug) => expect(guideFor(path)).toBe(slug));

  it('every menu item of the internal app has its own guide', () => {
    for (const g of navigation) for (const i of g.items) {
      const slug = guideFor(i.to);
      expect(slug, i.to).not.toBe('index');
      expect(isGuide(slug), i.to).toBe(true);
    }
  });

  it('maps only to declared guides, and every guide has its file', () => {
    for (const [prefix, slug] of ROUTE_GUIDES) expect(isGuide(slug), prefix).toBe(true);
    for (const g of GUIDES) expect(existsSync(resolve(docs, `${g.slug}.md`)), g.slug).toBe(true);
  });

  it('opens help inside the shell of the user', () => {
    expect(helpBase('/app/contracts')).toBe('/app/help');
    expect(helpBase('/portal')).toBe('/portal/help');
    expect(helpBase('/agency/commission')).toBe('/agency/help');
    expect(helpBase('/vendor/orders/2')).toBe('/vendor/help');
    expect(helpBase('/portalx')).toBe('/app/help');
  });
});

describe('guide Markdown renderer', () => {
  it('parses headings, lists, tables and quotes', () => {
    const blocks = parseMarkdown('# Tiêu đề\n\nĐoạn một\ndòng hai\n\n- a\n  - b\n1. c\n\n| A | B |\n|---|---|\n| `X` | y \\| z |\n\n> ghi chú');
    expect(blocks.map((b) => b.kind)).toEqual(['heading', 'paragraph', 'list', 'list', 'table', 'quote']);
    expect(blocks[1]).toEqual({ kind: 'paragraph', text: 'Đoạn một dòng hai' });
    expect(blocks[2]).toEqual({ kind: 'list', ordered: false, items: [{ text: 'a', depth: 0 }, { text: 'b', depth: 1 }] });
    expect(blocks[4]).toEqual({ kind: 'table', header: ['A', 'B'], rows: [['`X`', 'y | z']] });
  });

  it('builds Vietnamese anchors and keeps links inside the help screen', () => {
    expect(slugify('Lỗi thường gặp')).toBe('loi-thuong-gap');
    expect(linkTarget('12-hop-dong.md#loi-thuong-gap', '/app/help')).toEqual({ internal: true, to: '/app/help/12-hop-dong#loi-thuong-gap' });
    expect(linkTarget('https://example.org', '/app/help')).toEqual({ internal: false, to: 'https://example.org' });
    expect(linkTarget('../design/00-ADR.md', '/app/help')).toEqual({ internal: false, to: '' });
    expect(linkTarget('javascript:alert(1)', '/app/help')).toEqual({ internal: false, to: '' });
  });
});

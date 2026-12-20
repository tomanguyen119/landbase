import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import '../platform/i18n';
import { AiDraftNotices, AiDraftTextarea } from './AiDraft';

describe('AI drafts carry "AI đề xuất – cần người xác minh"', () => {
  afterEach(cleanup);

  it('labels the draft box, describes it with the verification mark and lists the notices', () => {
    render(<AiDraftTextarea id="d" value="Kính gửi" onChange={() => {}} notices={['Đã che số điện thoại']} />);
    const box = screen.getByLabelText('Bản nháp do AI gợi ý – kiểm tra trước khi gửi');
    expect(box.getAttribute('aria-describedby')).toBe('d-verify');
    expect(document.getElementById('d-verify')?.textContent).toBe('AI đề xuất – cần người xác minh');
    expect(screen.getByRole('status').textContent).toContain('Đã che số điện thoại');
  });

  it('shows the mark even when the draft has no notices', () => {
    render(<AiDraftNotices notices={[]} />);
    expect(screen.getByText('AI đề xuất – cần người xác minh')).toBeTruthy();
    expect(screen.queryByRole('status')).toBeNull();
  });
});

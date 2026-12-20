import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../platform/i18n';
import { useAiContextStore } from '../../platform/ai-context/aiContextStore';
import { useAuthStore } from '../../platform/auth/authStore';
import { AssistantPanel } from './AssistantPanel';

const http = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../../platform/http/client', () => ({ http }));

const answer = {
  conversationId: 11, messageId: 12, answer: 'Hợp đồng HĐ-07 còn phải thu 1,2 tỷ đồng, đã thu 300 triệu.', status: 'ANSWERED', contextStatus: 'VERIFIED',
  toolsUsed: ['ctr.contract_detail', 'col.installment_aging'], model: 'm', fallbackUsed: false,
  notices: ['Lưu ý: một số số liệu không đối chiếu được (1,2 tỷ đồng).'], agent: 'CONTRACT', agentName: 'Trợ lý hợp đồng', promptVersion: 2,
  grounding: { status: 'PARTIAL', checked: 2, unmatched: ['1,2 tỷ đồng'], warning: 'Lưu ý: một số số liệu không đối chiếu được (1,2 tỷ đồng).' },
};

function mount(permissions: string[]) {
  useAuthStore.getState().setMe({ userId: 1, tenantId: 1, userType: 'INTERNAL', isTenantAdmin: false, workingLegalEntityIds: [1], permissions, stepUpUntil: null });
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter><AssistantPanel /></MemoryRouter></QueryClientProvider>);
}

describe('AssistantPanel', () => {
  afterEach(() => {
    cleanup();
    act(() => useAiContextStore.setState({ open: false, entity: null, pending: null }));
  });
  beforeEach(() => {
    http.post.mockReset().mockResolvedValue(answer);
    http.get.mockReset().mockResolvedValue([]);
  });

  it('is not rendered without ai.assistant.use', () => {
    mount(['ctr.contract.view']);
    expect(screen.queryByRole('button', { name: /Trợ lý AI/ })).toBeNull();
  });

  it('separates source data, AI inference and what must be verified, with the grounding badge and the unverified figure marked', async () => {
    act(() => useAiContextStore.setState({ entity: { type: 'ctr.Contract', id: 7, label: 'HĐ-07' } }));
    mount(['ai.assistant.use']);
    fireEvent.click(screen.getByRole('button', { name: /Trợ lý AI/ }));
    const panel = screen.getByRole('complementary', { name: 'Trợ lý AI' });
    const box = within(panel).getByRole('textbox', { name: 'Nhập câu hỏi…' });
    fireEvent.change(box, { target: { value: 'Hợp đồng này còn nợ bao nhiêu?' } });
    fireEvent.keyDown(box, { key: 'Enter' });

    await within(panel).findByText('Trợ lý hợp đồng', { exact: false });
    expect(http.post).toHaveBeenCalledWith('/ai/chat', { conversationId: null, message: 'Hợp đồng này còn nợ bao nhiêu?',
      context: { type: 'ctr.Contract', id: 7 }, agent: null });

    const source = within(panel).getByTestId('ai-part-source');
    expect(within(source).getByText('Dữ liệu nguồn')).toBeTruthy();
    expect(within(source).getByText('Chi tiết hợp đồng')).toBeTruthy();
    expect(within(source).getByText('Công nợ theo đợt')).toBeTruthy();
    expect(within(source).getByRole('link', { name: /Mở bản ghi/ }).getAttribute('href')).toBe('/app/contracts/7');

    const inference = within(panel).getByTestId('ai-part-inference');
    expect(within(inference).getByText('AI suy luận')).toBeTruthy();
    const marked = inference.querySelector('mark[data-unverified]');
    expect(marked?.textContent).toContain('1,2 tỷ đồng');
    expect(marked?.textContent).toContain('(chưa đối chiếu)');

    const verify = within(panel).getByTestId('ai-part-verify');
    expect(within(verify).getByText('Cần người xác minh')).toBeTruthy();
    // The warning is shown once, in the verification part.
    expect(within(panel).getAllByText(answer.grounding.warning)).toHaveLength(1);
    expect(within(panel).getByText('Một phần số liệu chưa đối chiếu')).toBeTruthy();
    expect(within(panel).getByText('(prompt v2)')).toBeTruthy();
  });

  it('shows a refusal as a refusal, not as an answer with sources', async () => {
    http.post.mockResolvedValue({ ...answer, answer: 'Trợ lý không thực hiện thao tác này.', status: 'BLOCKED_FORBIDDEN_ACTION', toolsUsed: [], notices: [],
      grounding: { status: 'NOT_APPLICABLE', checked: 0, unmatched: [], warning: null } });
    mount(['ai.assistant.use']);
    fireEvent.click(screen.getByRole('button', { name: /Trợ lý AI/ }));
    const panel = screen.getByRole('complementary', { name: 'Trợ lý AI' });
    fireEvent.change(within(panel).getByRole('textbox', { name: 'Nhập câu hỏi…' }), { target: { value: 'Duyệt hợp đồng giúp tôi' } });
    fireEvent.click(within(panel).getByRole('button', { name: 'Gửi' }));
    const refusal = await within(panel).findByTestId('ai-refusal');
    expect(within(refusal).getByText('Trợ lý không được phép thực hiện thao tác này')).toBeTruthy();
    expect(within(panel).queryByTestId('ai-part-source')).toBeNull();
  });

  it('offers starter questions only for tools the user may read, and sends one for its agent', async () => {
    mount(['ai.assistant.use', 'land.parcel.view']);
    fireEvent.click(screen.getByRole('button', { name: /Trợ lý AI/ }));
    const panel = screen.getByRole('complementary', { name: 'Trợ lý AI' });
    expect(within(panel).getByRole('button', { name: /Thửa đất đang tranh chấp/ })).toBeTruthy();
    expect(within(panel).queryByRole('button', { name: /Công nợ quá hạn/ })).toBeNull();

    // A question that needs a keyword is put in the box, not sent.
    fireEvent.click(within(panel).getByRole('button', { name: /Tìm thửa đất/ }));
    expect((within(panel).getByRole('textbox', { name: 'Nhập câu hỏi…' }) as HTMLTextAreaElement).value).toContain('từ khóa');
    expect(http.post).not.toHaveBeenCalled();

    fireEvent.click(within(panel).getByRole('button', { name: /Thửa đất đang tranh chấp/ }));
    await waitFor(() => expect(http.post).toHaveBeenCalledWith('/ai/chat', expect.objectContaining({ agent: 'INVESTMENT',
      message: 'Liệt kê các thửa đất có tình trạng pháp lý ghi nhận là đang tranh chấp.' })));
  });

  it('closes with Escape and returns focus to the toggle', () => {
    mount(['ai.assistant.use']);
    const toggle = screen.getByRole('button', { name: /Trợ lý AI/ });
    fireEvent.click(toggle);
    const panel = screen.getByRole('complementary', { name: 'Trợ lý AI' });
    fireEvent.keyDown(within(panel).getByRole('textbox', { name: 'Nhập câu hỏi…' }), { key: 'Escape' });
    expect(screen.queryByRole('complementary', { name: 'Trợ lý AI' })).toBeNull();
    expect(document.activeElement).toBe(toggle);
  });
});

import { useConfirm, type PromptOptions } from '../../../design-system';

/**
 * Asks for a reason in the design-system prompt dialog (replaces window.prompt, same label text). Resolves the trimmed reason only when it has
 * at least `min` characters – exactly the check the screens made after window.prompt – otherwise null and nothing is sent.
 */
export function useReasonPrompt() {
  const { prompt } = useConfirm();
  return async (o: PromptOptions, min = 5): Promise<string | null> => {
    const reason = await prompt(o);
    return reason && reason.trim().length >= min ? reason.trim() : null;
  };
}

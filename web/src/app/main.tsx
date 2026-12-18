import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode, useEffect } from 'react';
import { createRoot } from 'react-dom/client';
import { RouterProvider } from 'react-router';
import { applyTokens } from '../design-system/tokens';
import { isHttpError } from '../platform/http/errors';
import '../platform/i18n';
import { syncThemeClass, useTheme } from '../platform/theme';
import '@fontsource-variable/inter';
import '@fontsource-variable/sora';
import './index.css';
import { router } from './router';

applyTokens();

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      // Do not retry what the server refused on purpose (4xx): permissions, validation, not found.
      retry: (count, e) => !(isHttpError(e) && e.status < 500) && count < 2,
      refetchOnWindowFocus: false,
    },
  },
});

function App() {
  const mode = useTheme((s) => s.mode);
  useEffect(() => syncThemeClass(mode), [mode]);
  return (
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  );
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);

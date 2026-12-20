import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StrictMode, useLayoutEffect } from 'react';
import { createRoot } from 'react-dom/client';
import { RouterProvider } from 'react-router';
import { isHttpError } from '../platform/http/errors';
import '../platform/i18n';
import { syncThemeClass, useTheme } from '../platform/theme';
import '@fontsource-variable/inter';
import './index.css';
import { router } from './router';
import { ConfirmProvider, ToastProvider } from '../design-system';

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
  // Layout effect: the class must be on <html> before any child's passive effect reads the CSS variables (the map re-reads its colours in one).
  useLayoutEffect(() => syncThemeClass(mode), [mode]);
  return (
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <ConfirmProvider>
          <RouterProvider router={router} />
        </ConfirmProvider>
      </ToastProvider>
    </QueryClientProvider>
  );
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);

import { Link } from 'react-router';
import { EmptyState } from '../design-system';

export function NotFoundPage() {
  return (
    <EmptyState>
      404 · <Link className="text-primary hover:underline" to="/app">LANDBASE</Link>
    </EmptyState>
  );
}

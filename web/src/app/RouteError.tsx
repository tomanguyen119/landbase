import { useRouteError } from 'react-router';
import { ErrorState } from '../design-system';

export function RouteError() {
  const error = useRouteError();
  return (
    <div className="p-6">
      <ErrorState error={error} onRetry={() => window.location.reload()} />
    </div>
  );
}

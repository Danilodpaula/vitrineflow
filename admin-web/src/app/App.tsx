import { ApiProvider } from '../shared/api/ApiContext';
import { AuthLoading, LoginScreen, useAdminSession } from '../features/auth/auth';
import { DashboardPage } from '../features/dashboard/DashboardPage';

export function App() {
  const session = useAdminSession();

  if (session.authState === 'checking') {
    return <AuthLoading />;
  }

  if (session.authState === 'anonymous' || session.authState === 'unconfigured') {
    return (
      <LoginScreen
        configured={session.authState !== 'unconfigured'}
        csrfToken={session.csrfToken}
        onAuthenticated={session.refreshSession}
      />
    );
  }

  return (
    <ApiProvider value={session.apiFetch}>
      <DashboardPage adminUser={session.adminUser} onLogout={session.logout} />
    </ApiProvider>
  );
}

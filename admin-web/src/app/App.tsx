import { ApiProvider } from '../shared/api/ApiContext';
import { AuthLoading, LoginScreen, useAdminSession } from '../features/auth/auth';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { RelationshipsPage } from '../features/contact-operations/RelationshipsPage';
import { DashboardDataProvider } from '../features/dashboard/DashboardDataContext';
import { DashboardLayout } from '../features/dashboard/DashboardLayout';
import { OverviewPage } from '../features/dashboard/OverviewPage';
import { ApprovalsPage } from '../features/human-decisions/ApprovalsPage';
import { OpportunitiesPage } from '../features/qualification/OpportunitiesPage';
import { SourcesPage } from '../features/sources/SourcesPage';
import { PresencePage } from '../features/website-presence/PresencePage';

export function App() {
  return (
    <BrowserRouter>
      <AppContent />
    </BrowserRouter>
  );
}

function AppContent() {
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
      <DashboardDataProvider>
        <Routes>
          <Route element={<DashboardLayout adminUser={session.adminUser} onLogout={session.logout} />}>
            <Route index element={<Navigate to="/overview" replace />} />
            <Route path="overview" element={<OverviewPage />} />
            <Route path="sources" element={<SourcesPage />} />
            <Route path="approvals" element={<ApprovalsPage />} />
            <Route path="relationships" element={<RelationshipsPage authenticatedUser={session.adminUser ?? ''} />} />
            <Route path="presence" element={<PresencePage />} />
            <Route path="opportunities" element={<OpportunitiesPage />} />
            <Route path="*" element={<Navigate to="/overview" replace />} />
          </Route>
        </Routes>
      </DashboardDataProvider>
    </ApiProvider>
  );
}

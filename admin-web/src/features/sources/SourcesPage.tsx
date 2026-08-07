import { PageHeader } from '../dashboard/PageHeader';
import { useDashboardData } from '../dashboard/DashboardDataContext';
import { SourceDiscoveryPanel } from './SourceDiscoveryPanel';

export function SourcesPage() {
  const { loadData, realSourceStatus } = useDashboardData();

  return (
    <>
      <PageHeader
        current="Fontes"
        title="Fontes permitidas"
        description="Consulte dados externos rastreáveis e confirme cada associação antes de incorporá-la à operação."
        action={<button className="button button--secondary" type="button" onClick={() => void loadData()}>Atualizar status</button>}
      />
      <SourceDiscoveryPanel status={realSourceStatus} />
    </>
  );
}

import { PageHeader } from './PageHeader';
import { useDashboardData } from './DashboardDataContext';

export function OverviewPage() {
  const { loadData, metrics, previewQueue } = useDashboardData();

  return (
    <>
      <PageHeader
        current="Visão geral"
        title="Visão geral da operação"
        description="Priorize negócios, revise evidências e controle cada ação externa."
        action={<button className="button button--secondary" type="button" onClick={() => void loadData()}>Atualizar dados</button>}
      />

      <section className="content-section section-intro" aria-labelledby="overview-title">
        <div className="section-heading">
          <div>
            <p className="eyebrow eyebrow--dark">Visão geral</p>
            <h2 id="overview-title">Decisões em foco</h2>
          </div>
          <p>Um retrato objetivo do funil, com contexto suficiente para priorizar sem perder a dimensão humana de cada negócio.</p>
        </div>

        <div className="metrics-grid" aria-label="Resumo de qualificação">
          <Metric label="Leads avaliados" value={metrics.total} note="base analisada" />
          <Metric label="Prioridade alta" value={metrics.highPriority} note="ação recomendada" />
          <Metric label="Revisão pendente" value={metrics.pendingReview} note="decisão humana" />
          <Metric label="Fila de preview" value={metrics.previewQueue} note="prontos para avançar" />
        </div>

        <div className="queue-card" aria-label="Fila de geração de preview">
          <div className="queue-icon" aria-hidden="true">↗</div>
          <div>
            <p className="eyebrow eyebrow--dark">Próximo movimento</p>
            <h3>Fila de preview</h3>
            <p>
              {previewQueue.length === 0
                ? 'Nenhum lead liberado. As aprovações aparecerão aqui quando estiverem prontas.'
                : previewQueue.map((lead) => lead.businessName).join(' · ')}
            </p>
          </div>
        </div>
      </section>
    </>
  );
}

function Metric({ label, value, note }: { label: string; value: number; note: string }) {
  return (
    <article className="metric-card">
      <span>{label}</span>
      <strong>{value}</strong>
      <small>{note}</small>
    </article>
  );
}

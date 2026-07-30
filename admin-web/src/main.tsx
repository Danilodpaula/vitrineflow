import React, { useEffect, useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';

const apiUrl = import.meta.env.VITE_API_URL ?? '/api';

type QualificationCriterionScore = {
  criterion: string;
  points: number;
  maxPoints: number;
  source: string;
  justification: string;
};

type QualificationDimension = {
  id: string;
  name: string;
  score: number;
  maxScore: number;
  criteria: QualificationCriterionScore[];
};

type QualificationEvidence = {
  label: string;
  source: string;
  details: string;
};

type QualificationDecision = {
  priority: string;
  action: string;
  requiresHumanReview: boolean;
  canEnterPreviewQueue: boolean;
  reasons: string[];
};

type LeadQualificationResult = {
  leadId: string;
  businessName: string;
  segment: string;
  evaluatedAt: string;
  investmentCapacity: QualificationDimension;
  digitalNeed: QualificationDimension;
  salesEase: QualificationDimension;
  finalScore: number;
  decision: QualificationDecision;
  automaticSignals: QualificationEvidence[];
  manualConfirmations: QualificationEvidence[];
  ignoredSignals: QualificationEvidence[];
};

type LoadState = 'loading' | 'connected' | 'unavailable';

const sourceLabels: Record<string, string> = {
  automatic_signal: 'Automático',
  manual_confirmation: 'Manual',
  ignored_signal: 'Ignorado',
};

const actionLabels: Record<string, string> = {
  enter_preview_queue: 'Fila de preview',
  human_review_before_preview: 'Revisar antes do preview',
  manual_review_before_investment: 'Revisão manual',
  do_not_generate_preview: 'Sem preview',
  do_not_approach: 'Não abordar',
  archive: 'Arquivar',
};

const priorityLabels: Record<string, string> = {
  high: 'Alta',
  manual_review: 'Revisão',
  blocked: 'Bloqueado',
  archive: 'Arquivo',
};

function App() {
  const [leads, setLeads] = useState<LeadQualificationResult[]>([]);
  const [previewQueue, setPreviewQueue] = useState<LeadQualificationResult[]>([]);
  const [loadState, setLoadState] = useState<LoadState>('loading');

  useEffect(() => {
    Promise.all([
      fetch(`${apiUrl}/leads/qualification`),
      fetch(`${apiUrl}/preview-queue`),
    ])
      .then(async ([leadsResponse, queueResponse]) => {
        if (!leadsResponse.ok || !queueResponse.ok) {
          throw new Error('API indisponivel');
        }

        const [qualifiedLeads, queuedLeads] = await Promise.all([
          leadsResponse.json(),
          queueResponse.json(),
        ]);

        setLeads(qualifiedLeads);
        setPreviewQueue(queuedLeads);
        setLoadState('connected');
      })
      .catch(() => setLoadState('unavailable'));
  }, []);

  const metrics = useMemo(() => {
    return {
      total: leads.length,
      highPriority: leads.filter((lead) => lead.decision.priority === 'high').length,
      pendingReview: leads.filter((lead) => lead.decision.requiresHumanReview).length,
      previewQueue: previewQueue.length,
    };
  }, [leads, previewQueue]);

  return (
    <main style={styles.shell}>
      <header style={styles.header}>
        <div>
          <p style={styles.product}>VitrineFlow</p>
          <h1 style={styles.title}>Qualificação de leads</h1>
        </div>
        <span style={{ ...styles.status, ...statusStyle(loadState) }}>
          {loadState === 'loading' ? 'Carregando' : loadState === 'connected' ? 'API conectada' : 'API indisponível'}
        </span>
      </header>

      <section style={styles.metrics} aria-label="Resumo de qualificação">
        <Metric label="Leads avaliados" value={metrics.total} />
        <Metric label="Prioridade alta" value={metrics.highPriority} />
        <Metric label="Revisão pendente" value={metrics.pendingReview} />
        <Metric label="Fila de preview" value={metrics.previewQueue} />
      </section>

      <section style={styles.queue} aria-label="Fila de geração de preview">
        <div>
          <h2 style={styles.sectionTitle}>Fila de preview</h2>
          <p style={styles.muted}>
            {previewQueue.length === 0
              ? 'Nenhum lead liberado.'
              : previewQueue.map((lead) => lead.businessName).join(' · ')}
          </p>
        </div>
      </section>

      <section style={styles.leadList} aria-label="Oportunidades">
        {leads.map((lead, index) => (
          <article key={lead.leadId} style={styles.leadCard}>
            <div style={styles.leadHeader}>
              <div>
                <h2 style={styles.leadTitle}>{lead.businessName}</h2>
                <p style={styles.muted}>{lead.segment}</p>
              </div>
              <div style={styles.badgeGroup}>
                <span style={{ ...styles.badge, ...priorityStyle(lead.decision.priority) }}>
                  {priorityLabels[lead.decision.priority] ?? lead.decision.priority}
                </span>
                <span style={styles.badge}>{actionLabels[lead.decision.action] ?? lead.decision.action}</span>
              </div>
            </div>

            <div style={styles.scoreGrid}>
              <ScoreBlock label="Capacidade" dimension={lead.investmentCapacity} />
              <ScoreBlock label="Necessidade" dimension={lead.digitalNeed} />
              <ScoreBlock label="Venda" dimension={lead.salesEase} />
              <div style={styles.finalScore}>
                <span style={styles.scoreLabel}>Score final</span>
                <strong style={styles.finalScoreValue}>{lead.finalScore}</strong>
                <span style={styles.scoreMax}>/100</span>
              </div>
            </div>

            <div style={styles.reasonList}>
              {lead.decision.reasons.map((reason) => (
                <p key={reason} style={styles.reason}>
                  {reason}
                </p>
              ))}
            </div>

            <details style={styles.details} open={index === 0}>
              <summary style={styles.summary}>Justificativas por critério</summary>
              <div style={styles.dimensionGrid}>
                <DimensionDetails dimension={lead.investmentCapacity} />
                <DimensionDetails dimension={lead.digitalNeed} />
                <DimensionDetails dimension={lead.salesEase} />
              </div>
            </details>

            <div style={styles.evidenceGrid}>
              <EvidenceGroup title="Sinais automáticos" items={lead.automaticSignals} />
              <EvidenceGroup title="Confirmações manuais" items={lead.manualConfirmations} />
              <EvidenceGroup title="Sinais ignorados" items={lead.ignoredSignals} emptyLabel="Nenhum sinal ignorado." />
            </div>
          </article>
        ))}

        {loadState === 'unavailable' && (
          <div style={styles.emptyState}>
            <strong>API indisponível</strong>
            <span>{apiUrl}</span>
          </div>
        )}
      </section>
    </main>
  );
}

function Metric({ label, value }: { label: string; value: number }) {
  return (
    <div style={styles.metric}>
      <span style={styles.metricLabel}>{label}</span>
      <strong style={styles.metricValue}>{value}</strong>
    </div>
  );
}

function ScoreBlock({ label, dimension }: { label: string; dimension: QualificationDimension }) {
  const percent = `${Math.round((dimension.score / dimension.maxScore) * 100)}%`;

  return (
    <div style={styles.scoreBlock}>
      <span style={styles.scoreLabel}>{label}</span>
      <div style={styles.scoreLine}>
        <strong style={styles.scoreValue}>{dimension.score}</strong>
        <span style={styles.scoreMax}>/{dimension.maxScore}</span>
      </div>
      <div style={styles.progressTrack}>
        <span style={{ ...styles.progressFill, width: percent }} />
      </div>
    </div>
  );
}

function DimensionDetails({ dimension }: { dimension: QualificationDimension }) {
  return (
    <div style={styles.dimensionBlock}>
      <h3 style={styles.dimensionTitle}>{dimension.name}</h3>
      <ul style={styles.criteriaList}>
        {dimension.criteria.map((criterion) => (
          <li key={criterion.criterion} style={styles.criterion}>
            <div style={styles.criterionHeader}>
              <strong>{criterion.criterion}</strong>
              <span>
                {criterion.points}/{criterion.maxPoints}
              </span>
            </div>
            <p style={styles.criterionText}>{criterion.justification}</p>
            <span style={styles.source}>{sourceLabels[criterion.source] ?? criterion.source}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

function EvidenceGroup({
  title,
  items,
  emptyLabel = 'Sem registros.',
}: {
  title: string;
  items: QualificationEvidence[];
  emptyLabel?: string;
}) {
  return (
    <div style={styles.evidenceBlock}>
      <h3 style={styles.evidenceTitle}>{title}</h3>
      {items.length === 0 ? (
        <p style={styles.muted}>{emptyLabel}</p>
      ) : (
        items.map((item) => (
          <div key={`${item.label}-${item.details}`} style={styles.evidenceItem}>
            <strong>{item.label}</strong>
            <p>{item.details}</p>
          </div>
        ))
      )}
    </div>
  );
}

function statusStyle(loadState: LoadState): React.CSSProperties {
  if (loadState === 'connected') {
    return { background: '#dcfce7', color: '#166534', borderColor: '#86efac' };
  }

  if (loadState === 'unavailable') {
    return { background: '#fee2e2', color: '#991b1b', borderColor: '#fecaca' };
  }

  return { background: '#e0f2fe', color: '#075985', borderColor: '#bae6fd' };
}

function priorityStyle(priority: string): React.CSSProperties {
  if (priority === 'high') {
    return { background: '#dbeafe', color: '#1d4ed8', borderColor: '#bfdbfe' };
  }

  if (priority === 'manual_review') {
    return { background: '#fef3c7', color: '#92400e', borderColor: '#fde68a' };
  }

  if (priority === 'blocked') {
    return { background: '#fee2e2', color: '#991b1b', borderColor: '#fecaca' };
  }

  return { background: '#f3f4f6', color: '#374151', borderColor: '#d1d5db' };
}

const styles: Record<string, React.CSSProperties> = {
  shell: {
    minHeight: '100vh',
    background: '#f7f7f4',
    color: '#111827',
    fontFamily: 'Inter, ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif',
    padding: '32px 20px 48px',
  },
  header: {
    maxWidth: 1180,
    margin: '0 auto 24px',
    display: 'flex',
    alignItems: 'flex-start',
    justifyContent: 'space-between',
    gap: 16,
    flexWrap: 'wrap',
  },
  product: {
    margin: '0 0 6px',
    color: '#0f766e',
    fontSize: 13,
    fontWeight: 800,
    letterSpacing: 0,
    textTransform: 'uppercase',
  },
  title: {
    margin: 0,
    fontSize: 32,
    lineHeight: 1.15,
    letterSpacing: 0,
  },
  status: {
    border: '1px solid',
    borderRadius: 6,
    fontSize: 13,
    fontWeight: 700,
    padding: '8px 10px',
  },
  metrics: {
    maxWidth: 1180,
    margin: '0 auto 18px',
    display: 'grid',
    gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))',
    gap: 12,
  },
  metric: {
    background: '#ffffff',
    border: '1px solid #e5e7eb',
    borderRadius: 6,
    padding: 16,
  },
  metricLabel: {
    display: 'block',
    color: '#6b7280',
    fontSize: 13,
    marginBottom: 8,
  },
  metricValue: {
    fontSize: 28,
    lineHeight: 1,
  },
  queue: {
    maxWidth: 1180,
    margin: '0 auto 18px',
    background: '#ecfdf5',
    border: '1px solid #a7f3d0',
    borderRadius: 6,
    padding: 16,
  },
  sectionTitle: {
    margin: '0 0 6px',
    fontSize: 18,
  },
  muted: {
    margin: 0,
    color: '#6b7280',
    lineHeight: 1.5,
  },
  leadList: {
    maxWidth: 1180,
    margin: '0 auto',
    display: 'grid',
    gap: 16,
  },
  leadCard: {
    background: '#ffffff',
    border: '1px solid #d9dde3',
    borderRadius: 8,
    padding: 18,
  },
  leadHeader: {
    display: 'flex',
    alignItems: 'flex-start',
    justifyContent: 'space-between',
    gap: 16,
    flexWrap: 'wrap',
    marginBottom: 16,
  },
  leadTitle: {
    margin: '0 0 4px',
    fontSize: 20,
    lineHeight: 1.25,
  },
  badgeGroup: {
    display: 'flex',
    flexWrap: 'wrap',
    gap: 8,
  },
  badge: {
    border: '1px solid #d1d5db',
    borderRadius: 6,
    background: '#f9fafb',
    color: '#374151',
    fontSize: 12,
    fontWeight: 800,
    padding: '6px 8px',
    whiteSpace: 'nowrap',
  },
  scoreGrid: {
    display: 'grid',
    gridTemplateColumns: 'repeat(auto-fit, minmax(145px, 1fr))',
    gap: 10,
    marginBottom: 14,
  },
  scoreBlock: {
    border: '1px solid #e5e7eb',
    borderRadius: 6,
    padding: 12,
    minWidth: 0,
  },
  scoreLabel: {
    display: 'block',
    color: '#6b7280',
    fontSize: 12,
    fontWeight: 800,
    marginBottom: 7,
  },
  scoreLine: {
    display: 'flex',
    alignItems: 'baseline',
    gap: 2,
    marginBottom: 8,
  },
  scoreValue: {
    fontSize: 24,
  },
  scoreMax: {
    color: '#6b7280',
    fontSize: 13,
  },
  progressTrack: {
    height: 7,
    background: '#e5e7eb',
    borderRadius: 999,
    overflow: 'hidden',
  },
  progressFill: {
    display: 'block',
    height: '100%',
    background: '#0f766e',
  },
  finalScore: {
    border: '1px solid #0f766e',
    borderRadius: 6,
    padding: 12,
    background: '#f0fdfa',
    minWidth: 0,
  },
  finalScoreValue: {
    fontSize: 32,
    lineHeight: 1,
    marginRight: 3,
  },
  reasonList: {
    display: 'grid',
    gap: 8,
    marginBottom: 12,
  },
  reason: {
    margin: 0,
    borderLeft: '3px solid #f59e0b',
    background: '#fffbeb',
    color: '#78350f',
    padding: '8px 10px',
    lineHeight: 1.45,
  },
  details: {
    borderTop: '1px solid #e5e7eb',
    borderBottom: '1px solid #e5e7eb',
    padding: '12px 0',
    margin: '12px 0',
  },
  summary: {
    cursor: 'pointer',
    fontWeight: 800,
  },
  dimensionGrid: {
    display: 'grid',
    gridTemplateColumns: 'repeat(auto-fit, minmax(250px, 1fr))',
    gap: 12,
    marginTop: 12,
  },
  dimensionBlock: {
    minWidth: 0,
  },
  dimensionTitle: {
    margin: '0 0 10px',
    fontSize: 15,
  },
  criteriaList: {
    listStyle: 'none',
    padding: 0,
    margin: 0,
    display: 'grid',
    gap: 10,
  },
  criterion: {
    border: '1px solid #e5e7eb',
    borderRadius: 6,
    padding: 10,
  },
  criterionHeader: {
    display: 'flex',
    justifyContent: 'space-between',
    gap: 12,
    fontSize: 13,
  },
  criterionText: {
    margin: '7px 0',
    color: '#4b5563',
    lineHeight: 1.45,
  },
  source: {
    color: '#0f766e',
    fontSize: 12,
    fontWeight: 800,
  },
  evidenceGrid: {
    display: 'grid',
    gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))',
    gap: 12,
  },
  evidenceBlock: {
    minWidth: 0,
  },
  evidenceTitle: {
    margin: '0 0 8px',
    fontSize: 15,
  },
  evidenceItem: {
    border: '1px solid #e5e7eb',
    borderRadius: 6,
    padding: 10,
    marginBottom: 8,
  },
  emptyState: {
    background: '#fff',
    border: '1px solid #fecaca',
    borderRadius: 6,
    color: '#991b1b',
    display: 'flex',
    flexDirection: 'column',
    gap: 4,
    padding: 16,
  },
};

createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <App />
  </React.StrictMode>,
);

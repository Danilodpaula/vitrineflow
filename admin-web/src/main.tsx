import React, { useEffect, useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';
import './earth-tokens.css';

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
  high: 'Alta prioridade',
  manual_review: 'Revisão necessária',
  blocked: 'Bloqueado',
  archive: 'Arquivo',
};

const statusLabels: Record<LoadState, string> = {
  loading: 'Conectando à API',
  connected: 'API conectada',
  unavailable: 'API indisponível',
};

function App() {
  const [leads, setLeads] = useState<LeadQualificationResult[]>([]);
  const [previewQueue, setPreviewQueue] = useState<LeadQualificationResult[]>([]);
  const [loadState, setLoadState] = useState<LoadState>('loading');

  useEffect(() => {
    Promise.all([fetch(`${apiUrl}/leads/qualification`), fetch(`${apiUrl}/preview-queue`)])
      .then(async ([leadsResponse, queueResponse]) => {
        if (!leadsResponse.ok || !queueResponse.ok) {
          throw new Error('API indisponível');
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

  const metrics = useMemo(
    () => ({
      total: leads.length,
      highPriority: leads.filter((lead) => lead.decision.priority === 'high').length,
      pendingReview: leads.filter((lead) => lead.decision.requiresHumanReview).length,
      previewQueue: previewQueue.length,
    }),
    [leads, previewQueue],
  );

  return (
    <div className="site-shell">
      <header className="topbar container">
        <a className="brand" href="#conteudo" aria-label="VitrineFlow — ir para o conteúdo">
          <span className="brand-mark" aria-hidden="true">
            <span />
          </span>
          <span>VitrineFlow</span>
        </a>
        <span className="version-chip">Painel interno · Earth 1.0</span>
      </header>

      <section className="hero container" aria-labelledby="page-title">
        <div className="hero-copy">
          <p className="eyebrow">Inteligência comercial com critério</p>
          <h1 id="page-title">As melhores oportunidades, à vista.</h1>
          <p className="hero-intro">
            Qualifique negócios locais, entenda cada evidência e avance apenas quando a decisão estiver madura.
          </p>
          <span className={`system-status system-status--${loadState}`} role="status" aria-live="polite">
            <span className="status-dot" aria-hidden="true" />
            {statusLabels[loadState]}
          </span>
        </div>

        <aside className="pulse-card" aria-label="Pulso da operação">
          <div className="pulse-banner" aria-hidden="true">
            <span className="orb orb--one" />
            <span className="orb orb--two" />
            <span className="orb orb--three" />
          </div>
          <div className="pulse-content">
            <div className="pulse-icon" aria-hidden="true">
              <span />
            </div>
            <p className="eyebrow eyebrow--dark">Pulso da operação</p>
            <div className="pulse-heading">
              <div>
                <h2>{metrics.total} oportunidades</h2>
                <p>avaliadas neste ciclo</p>
              </div>
              <strong>{metrics.highPriority}</strong>
            </div>
            <div className="pulse-meta">
              <span className="chip">{metrics.pendingReview} para revisar</span>
              <span className="chip">{metrics.previewQueue} em preview</span>
            </div>
          </div>
        </aside>
      </section>

      <main className="content-canvas" id="conteudo">
        <div className="container">
          <section className="content-section section-intro" aria-labelledby="overview-title">
            <div className="section-heading">
              <div>
                <p className="eyebrow eyebrow--dark">Visão geral</p>
                <h2 id="overview-title">Decisões em foco</h2>
              </div>
              <p>
                Um retrato objetivo do funil, com contexto suficiente para priorizar sem perder a dimensão humana de cada negócio.
              </p>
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

          <section className="content-section" aria-labelledby="opportunities-title">
            <div className="section-heading">
              <div>
                <p className="eyebrow eyebrow--dark">Oportunidades</p>
                <h2 id="opportunities-title">Leitura detalhada</h2>
              </div>
              <p>
                Pontuação, justificativas e sinais organizados para uma avaliação transparente e rastreável.
              </p>
            </div>

            <div className="lead-list">
              {leads.map((lead, index) => (
                <LeadCard key={lead.leadId} lead={lead} initiallyOpen={index === 0} />
              ))}

              {loadState === 'loading' && (
                <div className="empty-state empty-state--loading" role="status">
                  <span className="empty-state-mark" aria-hidden="true" />
                  <div>
                    <strong>Preparando a análise</strong>
                    <p>Buscando oportunidades e evidências.</p>
                  </div>
                </div>
              )}

              {loadState === 'connected' && leads.length === 0 && (
                <div className="empty-state">
                  <span className="empty-state-mark" aria-hidden="true" />
                  <div>
                    <strong>Nenhuma oportunidade por enquanto</strong>
                    <p>Novos leads qualificados aparecerão aqui.</p>
                  </div>
                </div>
              )}

              {loadState === 'unavailable' && (
                <div className="empty-state empty-state--danger" role="alert">
                  <span className="empty-state-mark" aria-hidden="true">!</span>
                  <div>
                    <strong>Não foi possível acessar os dados</strong>
                    <p>Verifique a API configurada em {apiUrl} e tente novamente.</p>
                  </div>
                </div>
              )}
            </div>
          </section>
        </div>
      </main>

      <footer className="footer container">
        <p>VitrineFlow</p>
        <span>Decisões cuidadosas constroem relações melhores.</span>
      </footer>
    </div>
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

function LeadCard({ lead, initiallyOpen }: { lead: LeadQualificationResult; initiallyOpen: boolean }) {
  return (
    <article className="lead-card">
      <header className="lead-header">
        <div>
          <p className="eyebrow eyebrow--dark">{lead.segment}</p>
          <h3>{lead.businessName}</h3>
          <p className="lead-date">
            Avaliado em{' '}
            <time dateTime={lead.evaluatedAt}>
              {new Intl.DateTimeFormat('pt-BR', { dateStyle: 'medium' }).format(new Date(lead.evaluatedAt))}
            </time>
          </p>
        </div>
        <div className="badge-group" aria-label="Classificação">
          <span className={`badge badge--${lead.decision.priority}`}>
            {priorityLabels[lead.decision.priority] ?? lead.decision.priority}
          </span>
          <span className="badge badge--neutral">
            {actionLabels[lead.decision.action] ?? lead.decision.action}
          </span>
        </div>
      </header>

      <div className="score-grid">
        <ScoreBlock label="Capacidade" dimension={lead.investmentCapacity} />
        <ScoreBlock label="Necessidade" dimension={lead.digitalNeed} />
        <ScoreBlock label="Facilidade de venda" dimension={lead.salesEase} />
        <div className="final-score">
          <span>Score final</span>
          <div><strong>{lead.finalScore}</strong><small>/100</small></div>
        </div>
      </div>

      <div className="reason-list" aria-label="Razões da decisão">
        {lead.decision.reasons.map((reason) => (
          <p key={reason}>{reason}</p>
        ))}
      </div>

      <details className="detail-disclosure" open={initiallyOpen}>
        <summary>Ver justificativas por critério</summary>
        <div className="dimension-grid">
          <DimensionDetails dimension={lead.investmentCapacity} />
          <DimensionDetails dimension={lead.digitalNeed} />
          <DimensionDetails dimension={lead.salesEase} />
        </div>
      </details>

      <div className="evidence-grid">
        <EvidenceGroup title="Sinais automáticos" items={lead.automaticSignals} />
        <EvidenceGroup title="Confirmações manuais" items={lead.manualConfirmations} />
        <EvidenceGroup title="Sinais ignorados" items={lead.ignoredSignals} emptyLabel="Nenhum sinal ignorado." />
      </div>
    </article>
  );
}

function ScoreBlock({ label, dimension }: { label: string; dimension: QualificationDimension }) {
  const percent = `${Math.round((dimension.score / dimension.maxScore) * 100)}%`;

  return (
    <div className="score-block">
      <span>{label}</span>
      <div><strong>{dimension.score}</strong><small>/{dimension.maxScore}</small></div>
      <div className="progress-track" aria-label={`${label}: ${dimension.score} de ${dimension.maxScore}`}>
        <span style={{ '--score-width': percent } as React.CSSProperties} />
      </div>
    </div>
  );
}

function DimensionDetails({ dimension }: { dimension: QualificationDimension }) {
  return (
    <section className="dimension-block" aria-labelledby={`dimension-${dimension.id}`}>
      <h4 id={`dimension-${dimension.id}`}>{dimension.name}</h4>
      <ul>
        {dimension.criteria.map((criterion) => (
          <li key={criterion.criterion}>
            <div className="criterion-heading">
              <strong>{criterion.criterion}</strong>
              <span>{criterion.points}/{criterion.maxPoints}</span>
            </div>
            <p>{criterion.justification}</p>
            <span className="source-label">{sourceLabels[criterion.source] ?? criterion.source}</span>
          </li>
        ))}
      </ul>
    </section>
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
    <section className="evidence-block">
      <h4>{title}</h4>
      {items.length === 0 ? (
        <p className="evidence-empty">{emptyLabel}</p>
      ) : (
        items.map((item) => (
          <div className="evidence-item" key={`${item.label}-${item.details}`}>
            <strong>{item.label}</strong>
            <p>{item.details}</p>
          </div>
        ))
      )}
    </section>
  );
}

createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <App />
  </React.StrictMode>,
);

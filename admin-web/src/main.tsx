import React, { useCallback, useEffect, useMemo, useState } from 'react';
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

type QualificationReview = {
  decision: 'approved' | 'rejected' | 'deferred';
  reason: string;
  actor: string;
  reviewedAt: string;
};

type PreviewSummary = {
  id: string;
  url: string;
  templateKey: string;
  status: 'active' | 'expired' | 'revoked';
  createdAt: string;
  expiresAt: string;
};

type WebsitePresenceStatus = 'pending' | 'verified' | 'failed' | 'unavailable';
type WebsiteQualityStatus = 'not_checked' | 'good' | 'needs_attention' | 'critical';
type WebsiteMobileStatus = 'not_checked' | 'ready' | 'needs_attention';
type WebsiteQualityCheckStatus = 'passed' | 'warning' | 'failed';

type WebsiteQualityCheck = {
  id: string;
  label: string;
  status: WebsiteQualityCheckStatus;
  points: number;
  maxPoints: number;
  message: string;
};

type WebsitePresenceResult = {
  businessId: string;
  businessName: string;
  websiteUrl: string | null;
  finalUrl: string | null;
  status: WebsitePresenceStatus;
  source: 'provided' | 'imported' | 'not_available';
  httpStatusCode: number | null;
  errorCode: string | null;
  errorMessage: string | null;
  evidence: Record<string, unknown>;
  mobileStatus: WebsiteMobileStatus;
  qualityStatus: WebsiteQualityStatus;
  qualityScore: number | null;
  qualityChecks: WebsiteQualityCheck[];
  durationMs: number | null;
  checkedAt: string | null;
};

type LeadQualificationResult = {
  leadId: string;
  businessName: string;
  segment: string;
  city: string | null;
  state: string | null;
  sourceName: string | null;
  businessStatus: string | null;
  evaluatedAt: string;
  investmentCapacity: QualificationDimension;
  digitalNeed: QualificationDimension;
  salesEase: QualificationDimension;
  finalScore: number;
  decision: QualificationDecision;
  automaticSignals: QualificationEvidence[];
  manualConfirmations: QualificationEvidence[];
  ignoredSignals: QualificationEvidence[];
  review: QualificationReview | null;
  preview: PreviewSummary | null;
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

const reviewLabels: Record<QualificationReview['decision'], string> = {
  approved: 'Aprovado',
  rejected: 'Recusado',
  deferred: 'Adiado',
};

const statusLabels: Record<LoadState, string> = {
  loading: 'Conectando à API',
  connected: 'API conectada',
  unavailable: 'API indisponível',
};

const websiteStatusLabels: Record<WebsitePresenceStatus, string> = {
  pending: 'Pendente',
  verified: 'Verificado',
  failed: 'Falhou',
  unavailable: 'Indisponível',
};

const websiteSourceLabels: Record<WebsitePresenceResult['source'], string> = {
  provided: 'Informado na checagem',
  imported: 'Cadastro importado',
  not_available: 'Não informado',
};

const websiteQualityLabels: Record<WebsiteQualityStatus, string> = {
  not_checked: 'Não diagnosticado',
  good: 'Boa qualidade',
  needs_attention: 'Pede atenção',
  critical: 'Situação crítica',
};

const websiteMobileLabels: Record<WebsiteMobileStatus, string> = {
  not_checked: 'Não avaliado',
  ready: 'Viewport responsivo',
  needs_attention: 'Viewport ausente',
};

const websiteQualityTones: Record<WebsiteQualityStatus, WebsitePresenceStatus> = {
  not_checked: 'pending',
  good: 'verified',
  needs_attention: 'unavailable',
  critical: 'failed',
};

const websiteCheckMarks: Record<WebsiteQualityCheckStatus, string> = {
  passed: '✓',
  warning: '!',
  failed: '×',
};

const websiteErrorLabels: Record<string, string> = {
  website_not_provided: 'Informe uma URL para iniciar a verificação.',
  invalid_url: 'A URL precisa ser um endereço HTTP ou HTTPS válido.',
  url_too_long: 'A URL ultrapassa o limite permitido.',
  credentials_not_allowed: 'URLs com usuário ou senha incorporados não são permitidas.',
  unsafe_destination: 'O destino aponta para uma rede local, privada ou reservada e foi bloqueado.',
  dns_failure: 'O domínio não pôde ser localizado pelo DNS.',
  timeout: 'O site não respondeu dentro do tempo limite.',
  connection_failure: 'Não foi possível estabelecer uma conexão com o site.',
  too_many_redirects: 'O site excedeu o limite seguro de redirecionamentos.',
  http_error: 'O site respondeu com um erro HTTP.',
};

function App() {
  const [leads, setLeads] = useState<LeadQualificationResult[]>([]);
  const [previewQueue, setPreviewQueue] = useState<LeadQualificationResult[]>([]);
  const [websitePresence, setWebsitePresence] = useState<WebsitePresenceResult[]>([]);
  const [loadState, setLoadState] = useState<LoadState>('loading');

  const loadData = useCallback(async () => {
    try {
      const [leadsResponse, queueResponse, websiteResponse] = await Promise.all([
        fetch(`${apiUrl}/leads/qualification`),
        fetch(`${apiUrl}/preview-queue`),
        fetch(`${apiUrl}/website-presence`),
      ]);

      if (!leadsResponse.ok || !queueResponse.ok || !websiteResponse.ok) {
        throw new Error('API indisponível');
      }

      const [qualifiedLeads, queuedLeads, websiteResults] = await Promise.all([
        leadsResponse.json(),
        queueResponse.json(),
        websiteResponse.json(),
      ]);

      setLeads(qualifiedLeads);
      setPreviewQueue(queuedLeads);
      setWebsitePresence(websiteResults);
      setLoadState('connected');
    } catch {
      setLoadState('unavailable');
    }
  }, []);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  const metrics = useMemo(
    () => ({
      total: leads.length,
      highPriority: leads.filter((lead) => lead.decision.priority === 'high').length,
      pendingReview: leads.filter((lead) => lead.decision.requiresHumanReview).length,
      previewQueue: previewQueue.length,
      verifiedWebsites: websitePresence.filter((item) => item.status === 'verified').length,
    }),
    [leads, previewQueue, websitePresence],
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
        <span className="version-chip">Painel interno · Earth 1.3</span>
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
              <span className="chip">{metrics.verifiedWebsites} sites verificados</span>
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

          <section className="content-section" aria-labelledby="presence-title">
            <div className="section-heading">
              <div>
                <p className="eyebrow eyebrow--dark">Presença digital</p>
                <h2 id="presence-title">Evidências do website</h2>
              </div>
              <p>
                Uma amostra limitada do HTML confirma disponibilidade e organiza sinais técnicos sem acessar redes privadas.
              </p>
            </div>

            <div className="presence-list">
              {websitePresence.map((item) => (
                <WebsitePresenceCard key={item.businessId} item={item} onChecked={loadData} />
              ))}

              {loadState === 'connected' && websitePresence.length === 0 && (
                <div className="empty-state">
                  <span className="empty-state-mark" aria-hidden="true" />
                  <div>
                    <strong>Nenhum negócio para verificar</strong>
                    <p>Os registros importados aparecerão aqui.</p>
                  </div>
                </div>
              )}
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
                <LeadCard
                  key={lead.leadId}
                  lead={lead}
                  initiallyOpen={index === 0}
                  onReviewed={loadData}
                />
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

function WebsitePresenceCard({
  item,
  onChecked,
}: {
  item: WebsitePresenceResult;
  onChecked: () => Promise<void>;
}) {
  const [websiteUrl, setWebsiteUrl] = useState(item.websiteUrl ?? '');
  const [checking, setChecking] = useState(false);
  const [feedback, setFeedback] = useState('');

  useEffect(() => {
    setWebsiteUrl(item.websiteUrl ?? '');
  }, [item.websiteUrl]);

  async function checkWebsite() {
    setChecking(true);
    setFeedback('');
    try {
      const response = await fetch(`${apiUrl}/businesses/${item.businessId}/website-checks`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ websiteUrl: websiteUrl.trim() || null }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(result?.message ?? result?.title ?? 'Não foi possível verificar o website.');
      }

      const message = result.errorCode
        ? websiteErrorLabels[result.errorCode] ?? result.errorMessage
        : result.qualityScore === null
          ? 'Website verificado; o formato da resposta não permitiu diagnóstico técnico.'
          : 'Website e diagnóstico técnico registrados.';
      setFeedback(message);
      await onChecked();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível verificar o website.');
    } finally {
      setChecking(false);
    }
  }

  const displayedUrl = item.finalUrl ?? item.websiteUrl;
  const errorLabel = item.errorCode
    ? websiteErrorLabels[item.errorCode] ?? item.errorMessage
    : null;

  return (
    <article className="presence-card">
      <div className="presence-card__heading">
        <div>
          <p className="eyebrow eyebrow--dark">{websiteSourceLabels[item.source]}</p>
          <h3>{item.businessName}</h3>
        </div>
        <div className="presence-status-group">
          <span className={`presence-status presence-status--${item.status}`}>
            {websiteStatusLabels[item.status]}
          </span>
          <span className={`presence-status presence-status--${websiteQualityTones[item.qualityStatus]}`}>
            {websiteQualityLabels[item.qualityStatus]}
          </span>
        </div>
      </div>

      <dl className="presence-meta">
        <div>
          <dt>Destino</dt>
          <dd>
            {displayedUrl && /^https?:\/\//i.test(displayedUrl) ? (
              <a href={displayedUrl} target="_blank" rel="noreferrer">{displayedUrl}</a>
            ) : displayedUrl || 'Não informado'}
          </dd>
        </div>
        <div>
          <dt>Resposta</dt>
          <dd>{item.httpStatusCode ? `HTTP ${item.httpStatusCode}` : 'Sem resposta HTTP'}</dd>
        </div>
        <div>
          <dt>Última checagem</dt>
          <dd>
            {item.checkedAt
              ? new Intl.DateTimeFormat('pt-BR', { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(item.checkedAt))
              : 'Ainda não executada'}
          </dd>
        </div>
        <div>
          <dt>Duração</dt>
          <dd>{item.durationMs === null ? 'Não medida' : `${item.durationMs} ms`}</dd>
        </div>
      </dl>

      {errorLabel && <p className="presence-message presence-message--error">{errorLabel}</p>}

      {item.qualityScore !== null && (
        <WebsiteQualitySummary
          score={item.qualityScore}
          status={item.qualityStatus}
          mobileStatus={item.mobileStatus}
          checks={item.qualityChecks}
        />
      )}

      <div className="presence-action">
        <label className="presence-field">
          <span>URL do website</span>
          <input
            type="url"
            value={websiteUrl}
            onChange={(event) => setWebsiteUrl(event.target.value)}
            placeholder="https://empresa.example"
            maxLength={2048}
            disabled={checking}
          />
        </label>
        <button className="button button--primary" type="button" onClick={() => void checkWebsite()} disabled={checking}>
          {checking ? 'Diagnosticando…' : item.checkedAt ? 'Diagnosticar novamente' : 'Verificar e diagnosticar'}
        </button>
      </div>
      <p className="review-feedback" aria-live="polite">{feedback}</p>
    </article>
  );
}

function WebsiteQualitySummary({
  score,
  status,
  mobileStatus,
  checks,
}: {
  score: number;
  status: WebsiteQualityStatus;
  mobileStatus: WebsiteMobileStatus;
  checks: WebsiteQualityCheck[];
}) {
  const passedChecks = checks.filter((check) => check.status === 'passed').length;

  return (
    <section className="quality-summary" aria-label="Diagnóstico técnico do website">
      <div className="quality-score">
        <span>Qualidade técnica</span>
        <strong>{score}</strong>
        <small>de 100 pontos</small>
      </div>
      <div>
        <dl className="quality-facts">
          <div>
            <dt>Classificação</dt>
            <dd>{websiteQualityLabels[status]}</dd>
          </div>
          <div>
            <dt>Experiência mobile</dt>
            <dd>{websiteMobileLabels[mobileStatus]}</dd>
          </div>
        </dl>
        <details className="quality-details">
          <summary>
            Ver {checks.length} critérios · {passedChecks} atendidos
          </summary>
          <ul className="quality-check-list">
            {checks.map((check) => (
              <li key={check.id}>
                <span
                  className={`quality-check-mark quality-check-mark--${check.status}`}
                  aria-hidden="true"
                >
                  {websiteCheckMarks[check.status]}
                </span>
                <div>
                  <strong>{check.label} · {check.points}/{check.maxPoints}</strong>
                  <p>{check.message}</p>
                </div>
              </li>
            ))}
          </ul>
        </details>
      </div>
    </section>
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

function LeadCard({
  lead,
  initiallyOpen,
  onReviewed,
}: {
  lead: LeadQualificationResult;
  initiallyOpen: boolean;
  onReviewed: () => Promise<void>;
}) {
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
          <dl className="lead-meta" aria-label="Dados do cadastro">
            <div>
              <dt>Cidade</dt>
              <dd>{[lead.city, lead.state].filter(Boolean).join(' · ') || 'Não informada'}</dd>
            </div>
            <div>
              <dt>Fonte</dt>
              <dd>{lead.sourceName || 'Não informada'}</dd>
            </div>
            <div>
              <dt>Status</dt>
              <dd>{lead.businessStatus === 'test_record' ? 'Registro fictício' : (lead.businessStatus || 'Não informado')}</dd>
            </div>
          </dl>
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

      <QualificationReviewPanel lead={lead} onReviewed={onReviewed} />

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

function QualificationReviewPanel({
  lead,
  onReviewed,
}: {
  lead: LeadQualificationResult;
  onReviewed: () => Promise<void>;
}) {
  const [reason, setReason] = useState('');
  const [submitting, setSubmitting] = useState<QualificationReview['decision'] | null>(null);
  const [feedback, setFeedback] = useState('');
  const [generatingPreview, setGeneratingPreview] = useState(false);
  const [previewFeedback, setPreviewFeedback] = useState('');
  const canApprove = lead.finalScore >= 75
    && lead.investmentCapacity.score >= 22
    && lead.digitalNeed.score >= 22;

  async function submitReview(decision: QualificationReview['decision']) {
    const normalizedReason = reason.trim();
    if (!normalizedReason) {
      setFeedback('Registre o motivo antes de tomar uma decisão.');
      return;
    }

    setSubmitting(decision);
    setFeedback('');

    try {
      const response = await fetch(`${apiUrl}/businesses/${lead.leadId}/qualification/review`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ decision, reason: normalizedReason }),
      });

      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        throw new Error(problem?.message ?? problem?.title ?? 'Não foi possível registrar a decisão.');
      }

      setReason('');
      setFeedback('Decisão registrada com auditoria.');
      await onReviewed();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível registrar a decisão.');
    } finally {
      setSubmitting(null);
    }
  }

  async function generatePreview() {
    setGeneratingPreview(true);
    setPreviewFeedback('');
    try {
      const response = await fetch(`${apiUrl}/businesses/${lead.leadId}/previews`, { method: 'POST' });
      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        throw new Error(problem?.message ?? problem?.title ?? 'Não foi possível gerar o preview.');
      }

      setPreviewFeedback('Preview privado gerado com sucesso.');
      await onReviewed();
    } catch (error) {
      setPreviewFeedback(error instanceof Error ? error.message : 'Não foi possível gerar o preview.');
    } finally {
      setGeneratingPreview(false);
    }
  }

  return (
    <section className="review-panel" aria-labelledby={`review-${lead.leadId}`}>
      <div className="review-heading">
        <div>
          <p className="eyebrow eyebrow--dark">Decisão humana</p>
          <h4 id={`review-${lead.leadId}`}>Revisar qualificação</h4>
        </div>
        {lead.review && (
          <span className={`review-status review-status--${lead.review.decision}`}>
            {reviewLabels[lead.review.decision]}
          </span>
        )}
      </div>

      {lead.review && (
        <p className="review-history">
          Última decisão por {lead.review.actor}: {lead.review.reason}
        </p>
      )}

      <label className="review-field">
        <span>Motivo da decisão</span>
        <textarea
          value={reason}
          onChange={(event) => setReason(event.target.value)}
          maxLength={500}
          placeholder="Descreva a evidência ou o motivo comercial."
          disabled={submitting !== null}
        />
      </label>

      <div className="review-actions">
        <button
          className="button button--primary"
          type="button"
          onClick={() => void submitReview('approved')}
          disabled={!canApprove || submitting !== null}
          title={canApprove ? undefined : 'O lead não atingiu os limites mínimos para preview.'}
        >
          {submitting === 'approved' ? 'Aprovando…' : 'Aprovar preview'}
        </button>
        <button
          className="button button--secondary"
          type="button"
          onClick={() => void submitReview('deferred')}
          disabled={submitting !== null}
        >
          {submitting === 'deferred' ? 'Adiando…' : 'Adiar'}
        </button>
        <button
          className="button button--danger"
          type="button"
          onClick={() => void submitReview('rejected')}
          disabled={submitting !== null}
        >
          {submitting === 'rejected' ? 'Recusando…' : 'Recusar'}
        </button>
      </div>

      <p className="review-feedback" aria-live="polite">{feedback}</p>

      {lead.review?.decision === 'approved' && (
        <section className="preview-control" aria-label="Preview privado">
          <div>
            <p className="eyebrow eyebrow--dark">Demonstração privada</p>
            <h5>{lead.preview?.status === 'active' ? 'Preview disponível' : 'Gerar preview de climatização'}</h5>
            <p>
              {lead.preview?.status === 'active'
                ? `Válido até ${new Intl.DateTimeFormat('pt-BR', { dateStyle: 'medium' }).format(new Date(lead.preview.expiresAt))}.`
                : 'Conteúdo provisório, não indexável e com formulário desativado.'}
            </p>
          </div>
          {lead.preview?.status === 'active' ? (
            <a className="button button--primary" href={lead.preview.url} target="_blank" rel="noreferrer">
              Abrir preview
            </a>
          ) : (
            <button
              className="button button--primary"
              type="button"
              onClick={() => void generatePreview()}
              disabled={generatingPreview}
            >
              {generatingPreview ? 'Gerando…' : 'Gerar preview'}
            </button>
          )}
          <p className="review-feedback" aria-live="polite">{previewFeedback}</p>
        </section>
      )}
    </section>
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

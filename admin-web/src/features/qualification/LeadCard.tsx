import React, { useState } from 'react';
import { CaretDown } from '@phosphor-icons/react';
import { useApi } from '../../shared/api/ApiContext';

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
  status: 'draft' | 'ready' | 'approved' | 'rejected' | 'expired' | 'superseded';
  createdAt: string;
  expiresAt: string;
  enrichmentRunId?: string | null;
};

export type LeadQualificationResult = {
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

const previewStatusLabels: Record<PreviewSummary['status'], string> = {
  draft: 'Rascunho',
  ready: 'Pronto',
  approved: 'Aprovado',
  rejected: 'Recusado',
  expired: 'Expirado',
  superseded: 'Substituído',
};

const dateTimeFormatter = new Intl.DateTimeFormat('pt-BR', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

export function LeadCard({
  lead,
  initiallyOpen,
  onReviewed,
}: {
  lead: LeadQualificationResult;
  initiallyOpen: boolean;
  onReviewed: () => Promise<void>;
}) {
  const [expanded, setExpanded] = useState(initiallyOpen);
  return (
    <details className="lead-card collapsible-card" open={expanded} onToggle={(event) => setExpanded(event.currentTarget.open)}>
      <summary className="lead-header collapsible-card__summary">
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
        <span className="collapsible-card__aside">
          <span className="badge-group" aria-label="Classificação">
            <span className={`badge badge--${lead.decision.priority}`}>
              {priorityLabels[lead.decision.priority] ?? lead.decision.priority}
            </span>
            <span className="badge badge--neutral">
              Score {lead.finalScore}/100
            </span>
            <span className="badge badge--neutral">
              {lead.review
                ? `Revisão: ${reviewLabels[lead.review.decision]}`
                : lead.decision.requiresHumanReview
                  ? 'Revisão pendente'
                  : (actionLabels[lead.decision.action] ?? lead.decision.action)}
            </span>
          </span>
          <CaretDown className="collapsible-card__caret" size={18} aria-hidden="true" />
        </span>
      </summary>

      <div className="collapsible-card__body lead-card__body">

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

      <details className="detail-disclosure">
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
      </div>
    </details>
  );
}
function QualificationReviewPanel({
  lead,
  onReviewed,
}: {
  lead: LeadQualificationResult;
  onReviewed: () => Promise<void>;
}) {
  const apiFetch = useApi();
  const [reason, setReason] = useState('');
  const [submitting, setSubmitting] = useState<QualificationReview['decision'] | null>(null);
  const [feedback, setFeedback] = useState('');
  const [generatingPreview, setGeneratingPreview] = useState(false);
  const [previewFeedback, setPreviewFeedback] = useState('');
  const [previewReason, setPreviewReason] = useState('');
  const [reviewingPreview, setReviewingPreview] = useState<'approved' | 'rejected' | null>(null);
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
      const response = await apiFetch(`/businesses/${lead.leadId}/qualification/review`, {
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
      const response = await apiFetch(`/businesses/${lead.leadId}/previews`, { method: 'POST' });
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

  async function reviewPreview(decision: 'approved' | 'rejected') {
    if (!lead.preview) return;

    const normalizedReason = previewReason.trim();
    if (normalizedReason.length < 3) {
      setPreviewFeedback('Registre um motivo com pelo menos 3 caracteres.');
      return;
    }

    setReviewingPreview(decision);
    setPreviewFeedback('');
    try {
      const response = await apiFetch(`/previews/${lead.preview.id}/review`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ decision, reason: normalizedReason }),
      });
      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        throw new Error(problem?.message ?? problem?.title ?? 'Não foi possível atualizar o preview.');
      }

      setPreviewReason('');
      setPreviewFeedback(decision === 'approved'
        ? 'Preview aprovado e mantido em acesso privado.'
        : 'Preview recusado e link revogado imediatamente.');
      await onReviewed();
    } catch (error) {
      setPreviewFeedback(error instanceof Error ? error.message : 'Não foi possível atualizar o preview.');
    } finally {
      setReviewingPreview(null);
    }
  }

  const previewStatus = lead.preview?.status;
  const previewReasonIsValid = previewReason.trim().length >= 3;
  const previewIsAccessible = previewStatus === 'ready' || previewStatus === 'approved';
  const previewCanRegenerate = !previewStatus
    || previewStatus === 'rejected'
    || previewStatus === 'expired'
    || previewStatus === 'superseded';
  const previewDescription = !lead.preview
    ? 'Conteúdo provisório, não indexável e com formulário desativado.'
    : previewStatus === 'draft'
      ? 'A geração ainda está sendo preparada.'
      : previewStatus === 'rejected'
        ? 'Acesso encerrado. O link anterior não entrega mais o conteúdo.'
        : previewStatus === 'superseded'
          ? 'Esta versão foi substituída e o link anterior foi encerrado.'
        : previewStatus === 'expired'
          ? 'A validade terminou. Gere um novo link para continuar.'
          : `Link privado válido até ${new Intl.DateTimeFormat('pt-BR', { dateStyle: 'medium' }).format(new Date(lead.preview.expiresAt))}.${lead.preview.enrichmentRunId ? ' Composto com enriquecimento rastreável.' : ''}`;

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
          <div className="preview-control__summary">
            <p className="eyebrow eyebrow--dark">Demonstração privada</p>
            <div className="preview-control__title">
              <h5>{lead.preview ? 'Preview do segmento' : 'Gerar preview do segmento'}</h5>
              {previewStatus && (
                <span className={`review-status review-status--preview-${previewStatus}`}>
                  {previewStatusLabels[previewStatus]}
                </span>
              )}
            </div>
            <p>{previewDescription}</p>
          </div>
          <div className="preview-control__actions">
            {previewIsAccessible && lead.preview && (
              <a className="button button--primary" href={lead.preview.url} target="_blank" rel="noreferrer">
                Abrir preview
              </a>
            )}
            {previewStatus === 'ready' && (
              <button
                className="button button--secondary"
                type="button"
                onClick={() => void reviewPreview('approved')}
                disabled={reviewingPreview !== null || !previewReasonIsValid}
              >
                {reviewingPreview === 'approved' ? 'Aprovando…' : 'Aprovar'}
              </button>
            )}
            {previewIsAccessible && (
              <button
                className="button button--danger"
                type="button"
                onClick={() => void reviewPreview('rejected')}
                disabled={reviewingPreview !== null || !previewReasonIsValid}
              >
                {reviewingPreview === 'rejected' ? 'Revogando…' : 'Recusar e revogar'}
              </button>
            )}
          </div>
          {previewCanRegenerate && (
            <button
              className="button button--primary"
              type="button"
              onClick={() => void generatePreview()}
              disabled={generatingPreview}
            >
              {generatingPreview ? 'Gerando…' : 'Gerar preview'}
            </button>
          )}
          {previewIsAccessible && (
            <label className="preview-review-field">
              <span>
                {previewStatus === 'approved' ? 'Motivo para revogar o acesso' : 'Motivo da decisão'}
                {' '}(mínimo de 3 caracteres)
              </span>
              <textarea
                value={previewReason}
                onChange={(event) => setPreviewReason(event.target.value)}
                minLength={3}
                maxLength={500}
                placeholder="Registre a evidência ou o ajuste necessário."
                disabled={reviewingPreview !== null}
                required
              />
            </label>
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

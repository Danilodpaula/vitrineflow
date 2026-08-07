import { useState } from 'react';
import { CaretDown } from '@phosphor-icons/react';
import { useApi } from '../../shared/api/ApiContext';

export type CriticalAction = 'contact' | 'proposal' | 'publication' | 'billing';
type HumanDecisionValue = 'approved' | 'rejected' | 'deferred';

type HumanDecision = {
  id: string;
  actionType: CriticalAction;
  decision: HumanDecisionValue;
  reason: string;
  actor: string;
  decidedAt: string;
};

export type BusinessHumanDecisions = {
  businessId: string;
  businessName: string;
  segment: string;
  city: string | null;
  state: string | null;
  isBlocked: boolean;
  decisions: HumanDecision[];
};

export type HumanDecisions = {
  requiredActions: CriticalAction[];
  businesses: BusinessHumanDecisions[];
};

const criticalActionLabels: Record<CriticalAction, string> = {
  contact: 'Primeiro contato',
  proposal: 'Envio de proposta',
  publication: 'Publicação',
  billing: 'Cobrança',
};

const criticalActionDescriptions: Record<CriticalAction, string> = {
  contact: 'Libera abordagens, acompanhamentos e reuniões registradas.',
  proposal: 'Autoriza o envio de uma proposta comercial.',
  publication: 'Autoriza tornar a versão aprovada publicamente acessível.',
  billing: 'Autoriza iniciar qualquer cobrança ao negócio.',
};

const humanDecisionLabels: Record<HumanDecisionValue | 'pending', string> = {
  approved: 'Aprovado',
  rejected: 'Recusado',
  deferred: 'Adiado',
  pending: 'Pendente',
};

const dateTimeFormatter = new Intl.DateTimeFormat('pt-BR', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

export function HumanDecisionCard({
  item,
  requiredActions,
  onChanged,
  initiallyOpen = false,
}: {
  item: BusinessHumanDecisions;
  requiredActions: CriticalAction[];
  onChanged: () => Promise<void>;
  initiallyOpen?: boolean;
}) {
  const [expanded, setExpanded] = useState(initiallyOpen);
  const currentStates = requiredActions.map((action) =>
    item.decisions.find((decision) => decision.actionType === action)?.decision ?? 'pending');
  const approvedCount = currentStates.filter((decision) => decision === 'approved').length;
  const attentionCount = currentStates.filter((decision) => decision !== 'approved').length;
  const rejectedCount = currentStates.filter((decision) => decision === 'rejected').length;
  const latestDecision = item.decisions.reduce<HumanDecision | null>((latest, decision) =>
    !latest || Date.parse(decision.decidedAt) > Date.parse(latest.decidedAt) ? decision : latest, null);

  return (
    <details className="human-decision-card collapsible-card" open={expanded} onToggle={(event) => setExpanded(event.currentTarget.open)}>
      <summary className="human-decision-card__header collapsible-card__summary">
        <div>
          <p className="eyebrow eyebrow--dark">{item.segment}</p>
          <h3>{item.businessName}</h3>
          <p className="human-decision-location">{[item.city, item.state].filter(Boolean).join(' · ') || 'Localidade não informada'}</p>
          <p className="collapsible-card__meta">
            {latestDecision ? `Última decisão em ${dateTimeFormatter.format(new Date(latestDecision.decidedAt))}` : 'Nenhuma decisão registrada'}
          </p>
        </div>
        <span className="collapsible-card__aside">
          <span className={`decision-progress${item.isBlocked ? ' decision-progress--blocked' : ''}`}>
            {item.isBlocked
              ? 'Operação bloqueada'
              : `${approvedCount} aprovadas · ${attentionCount} exigem ação${rejectedCount ? ` · ${rejectedCount} recusadas` : ''}`}
          </span>
          <CaretDown className="collapsible-card__caret" size={18} aria-hidden="true" />
        </span>
      </summary>

      <div className="collapsible-card__body">
        <div className="human-action-grid">
          {requiredActions.map((action) => (
            <HumanDecisionAction
              key={action}
              businessId={item.businessId}
              actionType={action}
              decisions={item.decisions.filter((decision) => decision.actionType === action)}
              isBlocked={item.isBlocked}
              onChanged={onChanged}
            />
          ))}
        </div>
      </div>
    </details>
  );
}

function HumanDecisionAction({
  businessId,
  actionType,
  decisions,
  isBlocked,
  onChanged,
}: {
  businessId: string;
  actionType: CriticalAction;
  decisions: HumanDecision[];
  isBlocked: boolean;
  onChanged: () => Promise<void>;
}) {
  const apiFetch = useApi();
  const [reason, setReason] = useState('');
  const [submitting, setSubmitting] = useState<HumanDecisionValue | null>(null);
  const [feedback, setFeedback] = useState('');
  const latest = decisions[0];
  const status = latest?.decision ?? 'pending';

  async function recordDecision(decision: HumanDecisionValue) {
    const normalizedReason = reason.trim();
    if (normalizedReason.length < 5) {
      setFeedback('Registre um motivo com pelo menos 5 caracteres.');
      return;
    }

    if (!window.confirm(`${humanDecisionLabels[decision]} — ${criticalActionLabels[actionType]}?`)) {
      return;
    }

    setSubmitting(decision);
    setFeedback('');
    try {
      const response = await apiFetch(`/businesses/${businessId}/human-decisions/${actionType}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ decision, reason: normalizedReason }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(result?.message ?? result?.title ?? 'Não foi possível registrar a decisão.');
      }

      setReason('');
      setFeedback('Decisão persistida e auditada.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível registrar a decisão.');
    } finally {
      setSubmitting(null);
    }
  }

  return (
    <details className={`human-action human-action--${status}`}>
      <summary>
        <span>
          <strong>{criticalActionLabels[actionType]}</strong>
          <small>{criticalActionDescriptions[actionType]}</small>
        </span>
        <span className={`human-action-status human-action-status--${status}`}>
          {humanDecisionLabels[status]}
        </span>
      </summary>

      <div className="human-action__content">
        {latest ? (
          <p className="human-decision-latest">
            <strong>{latest.actor}</strong> · {dateTimeFormatter.format(new Date(latest.decidedAt))}<br />
            {latest.reason}
          </p>
        ) : (
          <p className="human-decision-latest">Nenhuma decisão persistida.</p>
        )}

        {!isBlocked && (
          <>
            <label className="operation-field">
              <span>Motivo da nova decisão</span>
              <textarea
                value={reason}
                onChange={(event) => setReason(event.target.value)}
                minLength={5}
                maxLength={500}
                placeholder="Registre evidências, limites e contexto."
                disabled={submitting !== null}
              />
            </label>
            <div className="human-decision-actions">
              <button
                className="button button--primary"
                type="button"
                onClick={() => void recordDecision('approved')}
                disabled={submitting !== null}
              >
                {submitting === 'approved' ? 'Aprovando…' : 'Aprovar'}
              </button>
              <button
                className="button button--secondary"
                type="button"
                onClick={() => void recordDecision('deferred')}
                disabled={submitting !== null}
              >
                {submitting === 'deferred' ? 'Adiando…' : 'Adiar'}
              </button>
              <button
                className="button button--danger"
                type="button"
                onClick={() => void recordDecision('rejected')}
                disabled={submitting !== null}
              >
                {submitting === 'rejected' ? 'Recusando…' : 'Recusar'}
              </button>
            </div>
          </>
        )}

        {decisions.length > 1 && (
          <details className="human-decision-history">
            <summary>Ver {decisions.length - 1} decisões anteriores</summary>
            <ol>
              {decisions.slice(1).map((decision) => (
                <li key={decision.id}>
                  <strong>{humanDecisionLabels[decision.decision]}</strong>
                  <span>{decision.reason}</span>
                  <time dateTime={decision.decidedAt}>{dateTimeFormatter.format(new Date(decision.decidedAt))}</time>
                </li>
              ))}
            </ol>
          </details>
        )}

        <p className="review-feedback" aria-live="polite">{feedback}</p>
      </div>
    </details>
  );
}

import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { CaretDown } from '@phosphor-icons/react';
import { useApi } from '../../shared/api/ApiContext';
import type { BusinessContact } from './ContactOperationsCard';

export type CommercialPipelineEvent = {
  id: string;
  status: string;
  reason: string;
  source: string;
  actor: string;
  humanDecisionId: string | null;
  occurredAt: string;
  sequenceNumber: number;
};

export type CommercialPipelineBusiness = {
  businessId: string;
  businessName: string;
  segment: string;
  city: string;
  state: string;
  currentStatus: string;
  isBlocked: boolean;
  history: CommercialPipelineEvent[];
};

export type CommercialPipeline = {
  statuses: string[];
  businesses: CommercialPipelineBusiness[];
};

export type CommercialResponse = {
  id: string;
  businessId: string;
  responseType: string;
  channel: string;
  summary: string;
  actor: string;
  occurredAt: string;
  pipelineStatus: string | null;
  globalBlockApplied: boolean;
  externallySent: boolean;
};

export type CommercialResponses = {
  businesses: Array<{
    businessId: string;
    responses: CommercialResponse[];
  }>;
};

export type CommunicationConsentEvent = {
  id: string;
  channel: string;
  eventType: string;
  origin: string;
  categories: string[];
  evidence: string | null;
  actor: string;
  occurredAt: string;
  expiresAt: string | null;
  sequenceNumber: number;
};

export type CommunicationConsentBusiness = {
  businessId: string;
  active: Array<{
    channel: string;
    category: string;
    origin: string;
    consentedAt: string;
    expiresAt: string | null;
  }>;
  history: CommunicationConsentEvent[];
};

export type CommunicationConsentOperations = {
  businesses: CommunicationConsentBusiness[];
};

type CommercialTemplateReview = {
  id: string;
  decision: string;
  reason: string;
  actor: string;
  reviewedAt: string;
};

export type CommercialTemplate = {
  id: string;
  templateType: string;
  version: number;
  subjectTemplate: string;
  bodyTemplate: string;
  actor: string;
  createdAt: string;
  latestReview: CommercialTemplateReview | null;
};

type RenderedTemplate = {
  subject: string;
  body: string;
  previewOnly: boolean;
  externallySent: boolean;
};

const statusLabels: Record<string, string> = {
  approved: 'Aprovado para abordagem',
  contacted: 'Contatado',
  interested: 'Interessado',
  refused: 'Recusou',
  no_response: 'Sem resposta',
  removed: 'Removido',
  converted: 'Convertido',
};

const responseLabels: Record<string, string> = {
  positive: 'Resposta positiva',
  negative: 'Resposta negativa',
  no_response: 'Sem resposta',
  opt_out: 'Pedido de remoção',
};

const responsePipelineStatus: Record<string, string> = {
  positive: 'interested',
  negative: 'refused',
  no_response: 'no_response',
  opt_out: 'removed',
};

const templateLabels: Record<string, string> = {
  initial_email: 'E-mail inicial',
  follow_up: 'Acompanhamento',
  proposal: 'Proposta inicial',
};

const channelLabels: Record<string, string> = {
  email: 'E-mail',
  phone: 'Telefone',
  whatsapp: 'WhatsApp',
  in_person: 'Presencial',
  other: 'Outro',
};

const allowedTransitions: Record<string, string[]> = {
  approved: ['contacted', 'removed'],
  contacted: ['interested', 'refused', 'no_response', 'removed'],
  interested: ['contacted', 'refused', 'no_response', 'removed', 'converted'],
  refused: ['removed'],
  no_response: ['contacted', 'interested', 'refused', 'removed'],
  removed: [],
  converted: ['removed'],
};

const dateTimeFormatter = new Intl.DateTimeFormat('pt-BR', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

function errorMessage(result: unknown, fallback: string) {
  if (!result || typeof result !== 'object') return fallback;
  const value = result as { message?: string; title?: string; errors?: string[] };
  return value.message ?? value.title ?? value.errors?.join(' ') ?? fallback;
}

export function CommercialPipelinePanel({
  businesses,
  pipeline,
  responses,
  onChanged,
}: {
  businesses: BusinessContact[];
  pipeline: CommercialPipeline;
  responses: CommercialResponses;
  onChanged: () => Promise<void>;
}) {
  const projectionByBusiness = useMemo(
    () => new Map(pipeline.businesses.map((item) => [item.businessId, item])),
    [pipeline.businesses],
  );
  const responsesByBusiness = useMemo(
    () => new Map(responses.businesses.map((item) => [item.businessId, item.responses])),
    [responses.businesses],
  );

  return (
    <section className="commercial-panel" aria-labelledby="commercial-pipeline-title">
      <div className="operation-heading commercial-panel__heading">
        <div>
          <p className="eyebrow eyebrow--dark">Pipeline comercial</p>
          <h3 id="commercial-pipeline-title">Estado atual e histórico auditável</h3>
          <p>Cada mudança exige registro humano. Nenhuma ação desta área envia mensagens.</p>
        </div>
        <span>{businesses.length}</span>
      </div>

      <div className="commercial-pipeline-list">
        {businesses.map((business, index) => (
          <CommercialPipelineCard
            key={business.businessId}
            business={business}
            projection={projectionByBusiness.get(business.businessId) ?? null}
            responses={responsesByBusiness.get(business.businessId) ?? []}
            onChanged={onChanged}
            initiallyOpen={index === 0}
          />
        ))}
      </div>
    </section>
  );
}

function CommercialPipelineCard({
  business,
  projection,
  responses,
  onChanged,
  initiallyOpen,
}: {
  business: BusinessContact;
  projection: CommercialPipelineBusiness | null;
  responses: CommercialResponse[];
  onChanged: () => Promise<void>;
  initiallyOpen: boolean;
}) {
  const apiFetch = useApi();
  const currentStatus = projection?.currentStatus ?? '';
  const nextStatuses = currentStatus ? allowedTransitions[currentStatus] ?? [] : ['approved'];
  const isBlocked = Boolean(business.isBlocked || projection?.isBlocked);
  const responseOptions = useMemo(() => Object.keys(responseLabels).filter((responseType) => {
    if (responseType === 'opt_out') return !isBlocked;
    if (!currentStatus) return false;
    const targetStatus = responsePipelineStatus[responseType];
    return targetStatus === currentStatus
      || (allowedTransitions[currentStatus] ?? []).includes(targetStatus);
  }), [currentStatus, isBlocked]);
  const [nextStatus, setNextStatus] = useState(nextStatuses[0] ?? '');
  const [reason, setReason] = useState('');
  const [responseType, setResponseType] = useState(responseOptions[0] ?? '');
  const [responseChannel, setResponseChannel] = useState('email');
  const [responseSummary, setResponseSummary] = useState('');
  const [submitting, setSubmitting] = useState<'pipeline' | 'response' | null>(null);
  const [feedback, setFeedback] = useState('');

  useEffect(() => {
    setNextStatus(nextStatuses[0] ?? '');
  }, [currentStatus]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!responseOptions.includes(responseType)) {
      setResponseType(responseOptions[0] ?? '');
    }
  }, [currentStatus, isBlocked, responseOptions, responseType]);

  async function recordPipeline(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSubmitting('pipeline');
    setFeedback('');
    try {
      const response = await apiFetch(`/businesses/${business.businessId}/commercial-pipeline`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ status: nextStatus, reason: reason.trim() }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) throw new Error(errorMessage(result, 'Não foi possível atualizar o pipeline.'));
      setReason('');
      setFeedback('Estado comercial registrado no histórico. Nenhuma mensagem foi enviada.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível atualizar o pipeline.');
    } finally {
      setSubmitting(null);
    }
  }

  async function recordResponse(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (responseType === 'opt_out' && !window.confirm(
      `Registrar o pedido de remoção de ${business.businessName} e bloquear novas ações?`,
    )) return;

    setSubmitting('response');
    setFeedback('');
    try {
      const response = await apiFetch(`/businesses/${business.businessId}/commercial-responses`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          responseType,
          channel: responseChannel,
          summary: responseSummary.trim(),
        }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) throw new Error(errorMessage(result, 'Não foi possível registrar a resposta.'));
      setResponseSummary('');
      setFeedback(responseType === 'opt_out'
        ? 'Opt-out registrado e bloqueio global aplicado.'
        : responseType === 'negative'
          ? 'Recusa registrada e caminho comercial encerrado, sem aplicar opt-out global.'
          : 'Resposta registrada e pipeline atualizado.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível registrar a resposta.');
    } finally {
      setSubmitting(null);
    }
  }

  return (
    <details className="commercial-card collapsible-card" open={initiallyOpen}>
      <summary className="commercial-card__summary collapsible-card__summary">
        <div>
          <strong>{business.businessName}</strong>
          <small>{business.segment} · {[business.city, business.state].filter(Boolean).join(' · ')}</small>
        </div>
        <span className="collapsible-card__aside">
          <span className={`contact-status ${isBlocked || ['removed', 'refused'].includes(currentStatus) ? 'contact-status--blocked' : currentStatus ? '' : 'contact-status--pending'}`}>
            {isBlocked ? 'Bloqueado' : statusLabels[currentStatus] ?? 'Pipeline não iniciado'}
          </span>
          <CaretDown className="collapsible-card__caret" size={18} aria-hidden="true" />
        </span>
      </summary>

      <div className="contact-workspace commercial-card__body">
        <section className="contact-history" aria-label={`Histórico comercial de ${business.businessName}`}>
          <div className="operation-heading">
            <h4>Linha do tempo comercial</h4>
            <span>{projection?.history.length ?? 0}</span>
          </div>
          {!projection?.history.length ? (
            <p className="contact-history__empty">O pipeline começa somente após a aprovação humana do primeiro contato.</p>
          ) : (
            <ol className="contact-timeline">
              {projection.history.map((item) => (
                <li className="contact-event" key={item.id}>
                  <div className="contact-event__meta">
                    <strong>{statusLabels[item.status] ?? item.status}</strong>
                    <time dateTime={item.occurredAt}>{dateTimeFormatter.format(new Date(item.occurredAt))}</time>
                  </div>
                  <p>{item.reason}</p>
                  <small>{item.actor} · {item.source}</small>
                </li>
              ))}
            </ol>
          )}

          <div className="commercial-response-history">
            <div className="operation-heading">
              <h4>Respostas registradas</h4>
              <span>{responses.length}</span>
            </div>
            {responses.length === 0 ? (
              <p className="contact-history__empty">Nenhuma resposta comercial registrada.</p>
            ) : (
              <ol className="contact-timeline">
                {responses.map((item) => (
                  <li className="contact-event" key={item.id}>
                    <div className="contact-event__meta">
                      <strong>{responseLabels[item.responseType] ?? item.responseType}</strong>
                      <time dateTime={item.occurredAt}>{dateTimeFormatter.format(new Date(item.occurredAt))}</time>
                    </div>
                    <p>{item.summary}</p>
                    <small>
                      {channelLabels[item.channel] ?? item.channel} · {item.actor}
                      {item.globalBlockApplied ? ' · supressão global aplicada' : ''}
                    </small>
                  </li>
                ))}
              </ol>
            )}
          </div>
        </section>

        <div className="operation-panel">
          {!isBlocked && nextStatuses.length > 0 && (
            <form className="operation-form" onSubmit={(event) => void recordPipeline(event)}>
              <div className="operation-heading"><h4>Atualizar estado</h4></div>
              <label className="operation-field operation-field--wide">
                <span>Próximo estado</span>
                <select value={nextStatus} onChange={(event) => setNextStatus(event.target.value)} disabled={submitting !== null}>
                  {nextStatuses.map((status) => <option key={status} value={status}>{statusLabels[status]}</option>)}
                </select>
              </label>
              <label className="operation-field operation-field--wide">
                <span>Motivo e evidência</span>
                <textarea value={reason} onChange={(event) => setReason(event.target.value)} minLength={3} maxLength={500} required disabled={submitting !== null} />
              </label>
              <button className="button button--primary operation-field--wide" type="submit" disabled={submitting !== null || !nextStatus}>
                {submitting === 'pipeline' ? 'Registrando…' : 'Registrar mudança'}
              </button>
            </form>
          )}

          {!isBlocked && responseOptions.length > 0 && (
            <form className="operation-form" onSubmit={(event) => void recordResponse(event)}>
              <div className="operation-heading"><h4>Registrar resposta</h4></div>
              <label className="operation-field">
                <span>Resultado</span>
                <select value={responseType} onChange={(event) => setResponseType(event.target.value)} disabled={submitting !== null}>
                  {responseOptions.map((value) => <option key={value} value={value}>{responseLabels[value]}</option>)}
                </select>
              </label>
              <label className="operation-field">
                <span>Canal</span>
                <select value={responseChannel} onChange={(event) => setResponseChannel(event.target.value)} disabled={submitting !== null}>
                  {Object.entries(channelLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
                </select>
              </label>
              <label className="operation-field operation-field--wide">
                <span>Resumo objetivo</span>
                <textarea value={responseSummary} onChange={(event) => setResponseSummary(event.target.value)} minLength={3} maxLength={500} required disabled={submitting !== null} />
              </label>
              <button className={`button ${responseType === 'opt_out' ? 'button--danger' : 'button--primary'} operation-field--wide`} type="submit" disabled={submitting !== null}>
                {submitting === 'response' ? 'Registrando…' : 'Registrar resposta'}
              </button>
            </form>
          )}
          <p className="source-feedback" aria-live="polite">{feedback}</p>
        </div>
      </div>
    </details>
  );
}

export function CommercialTemplateLibrary({
  templates,
  businesses,
  pipeline,
  senderName,
  onChanged,
}: {
  templates: CommercialTemplate[];
  businesses: BusinessContact[];
  pipeline: CommercialPipeline;
  senderName: string;
  onChanged: () => Promise<void>;
}) {
  const closedBusinessIds = useMemo(
    () => new Set(pipeline.businesses
      .filter((business) => ['refused', 'removed'].includes(business.currentStatus))
      .map((business) => business.businessId)),
    [pipeline.businesses],
  );

  return (
    <section className="commercial-panel" aria-labelledby="commercial-templates-title">
      <div className="operation-heading commercial-panel__heading">
        <div>
          <p className="eyebrow eyebrow--dark">Biblioteca comercial</p>
          <h3 id="commercial-templates-title">Templates versionados e revisáveis</h3>
          <p>A renderização cria somente uma prévia de texto e nunca realiza envio externo.</p>
        </div>
        <span>{templates.length}</span>
      </div>
      <div className="commercial-template-list">
        {templates.map((template) => (
          <CommercialTemplateCard
            key={template.id}
            template={template}
            businesses={businesses}
            closedBusinessIds={closedBusinessIds}
            senderName={senderName}
            onChanged={onChanged}
          />
        ))}
      </div>
    </section>
  );
}

function CommercialTemplateCard({
  template,
  businesses,
  closedBusinessIds,
  senderName,
  onChanged,
}: {
  template: CommercialTemplate;
  businesses: BusinessContact[];
  closedBusinessIds: Set<string>;
  senderName: string;
  onChanged: () => Promise<void>;
}) {
  const apiFetch = useApi();
  const availableBusinesses = useMemo(() => businesses.filter((business) =>
    !business.isBlocked && !closedBusinessIds.has(business.businessId)), [businesses, closedBusinessIds]);
  const [reviewReason, setReviewReason] = useState('');
  const [businessId, setBusinessId] = useState(availableBusinesses[0]?.businessId ?? '');
  const [contactReason, setContactReason] = useState('identificamos uma oportunidade de organizar melhor sua presença digital');
  const [proposalSummary, setProposalSummary] = useState('Escopo e condições sujeitos à confirmação em conversa com a empresa.');
  const [whatsAppInvitation, setWhatsAppInvitation] = useState('');
  const [rendered, setRendered] = useState<RenderedTemplate | null>(null);
  const [busy, setBusy] = useState<'review' | 'render' | null>(null);
  const [feedback, setFeedback] = useState('');

  useEffect(() => {
    if (!availableBusinesses.some((business) => business.businessId === businessId)) {
      setBusinessId(availableBusinesses[0]?.businessId ?? '');
    }
  }, [availableBusinesses, businessId]);

  useEffect(() => {
    setRendered(null);
  }, [businessId, template.id, template.latestReview?.id]);

  async function review(decision: 'approved' | 'rejected') {
    setRendered(null);
    setBusy('review');
    setFeedback('');
    try {
      const response = await apiFetch(`/commercial-templates/${template.id}/reviews`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ decision, reason: reviewReason.trim() }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) throw new Error(errorMessage(result, 'Não foi possível revisar o template.'));
      setReviewReason('');
      setFeedback(decision === 'approved' ? 'Template aprovado para composição manual.' : 'Template rejeitado.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível revisar o template.');
    } finally {
      setBusy(null);
    }
  }

  async function render(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setRendered(null);
    setBusy('render');
    setFeedback('');
    try {
      const response = await apiFetch(`/businesses/${businessId}/commercial-templates/${template.id}/preview`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          senderName: senderName.trim(),
          senderCompany: 'VitrineFlow',
          contactReason: contactReason.trim(),
          optOutInstructions: 'basta responder pedindo para não receber novos contatos e faremos a remoção',
          proposalSummary: template.templateType === 'proposal' ? proposalSummary.trim() : null,
          whatsAppInvitation: whatsAppInvitation.trim(),
        }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) throw new Error(errorMessage(result, 'Não foi possível compor a prévia.'));
      setRendered(result);
      setFeedback('Prévia composta para revisão. Nenhuma mensagem foi enviada.');
    } catch (error) {
      setRendered(null);
      setFeedback(error instanceof Error ? error.message : 'Não foi possível compor a prévia.');
    } finally {
      setBusy(null);
    }
  }

  const approved = template.latestReview?.decision === 'approved';
  return (
    <details className="commercial-card collapsible-card">
      <summary className="commercial-card__summary collapsible-card__summary">
        <div>
          <strong>{templateLabels[template.templateType] ?? template.templateType} · versão {template.version}</strong>
          <small>{template.subjectTemplate}</small>
        </div>
        <span className="collapsible-card__aside">
          <span className={`contact-status ${approved ? '' : template.latestReview?.decision === 'rejected' ? 'contact-status--blocked' : 'contact-status--pending'}`}>
            {approved ? 'Aprovado' : template.latestReview?.decision === 'rejected' ? 'Rejeitado' : 'Revisão pendente'}
          </span>
          <CaretDown className="collapsible-card__caret" size={18} aria-hidden="true" />
        </span>
      </summary>
      <div className="commercial-template-body">
        <div className="message-template-copy">
          <strong>Assunto</strong>
          <p>{template.subjectTemplate}</p>
          <strong>Corpo</strong>
          <pre>{template.bodyTemplate}</pre>
        </div>
        <div className="operation-panel">
          <div className="operation-form">
            <div className="operation-heading"><h4>Revisão humana</h4></div>
            <label className="operation-field operation-field--wide">
              <span>Motivo da decisão</span>
              <textarea value={reviewReason} onChange={(event) => setReviewReason(event.target.value)} minLength={5} maxLength={500} disabled={busy !== null} />
            </label>
            <button className="button button--primary" type="button" onClick={() => void review('approved')} disabled={busy !== null || reviewReason.trim().length < 5}>Aprovar</button>
            <button className="button button--danger" type="button" onClick={() => void review('rejected')} disabled={busy !== null || reviewReason.trim().length < 5}>Rejeitar</button>
          </div>

          {approved && availableBusinesses.length > 0 && (
            <form className="operation-form" onSubmit={(event) => void render(event)}>
              <div className="operation-heading"><h4>Compor prévia</h4></div>
              <label className="operation-field operation-field--wide">
                <span>Negócio</span>
                <select
                  value={businessId}
                  onChange={(event) => {
                    setRendered(null);
                    setBusinessId(event.target.value);
                  }}
                  disabled={busy !== null}
                >
                  {availableBusinesses.map((business) => <option key={business.businessId} value={business.businessId}>{business.businessName}</option>)}
                </select>
              </label>
              <label className="operation-field operation-field--wide">
                <span>Motivo confirmado do contato</span>
                <textarea value={contactReason} onChange={(event) => setContactReason(event.target.value)} minLength={5} maxLength={500} required disabled={busy !== null} />
              </label>
              {template.templateType === 'proposal' && (
                <label className="operation-field operation-field--wide">
                  <span>Resumo da proposta</span>
                  <textarea value={proposalSummary} onChange={(event) => setProposalSummary(event.target.value)} minLength={5} maxLength={2000} required disabled={busy !== null} />
                </label>
              )}
              {template.bodyTemplate.includes('{{whatsapp_invitation}}') && (
                <label className="operation-field operation-field--wide">
                  <span>Convite para WhatsApp (opcional)</span>
                  <textarea
                    value={whatsAppInvitation}
                    onChange={(event) => setWhatsAppInvitation(event.target.value)}
                    minLength={5}
                    maxLength={300}
                    disabled={busy !== null}
                    placeholder="Ex.: se preferir, responda com seu WhatsApp para continuar por lá."
                  />
                </label>
              )}
              <button className="button button--secondary operation-field--wide" type="submit" disabled={busy !== null || !businessId || !senderName.trim()}>
                {busy === 'render' ? 'Compondo…' : 'Gerar prévia sem enviar'}
              </button>
            </form>
          )}

          {rendered && (
            <div className="message-preview" role="status">
              <strong>{rendered.subject}</strong>
              <pre>{rendered.body}</pre>
              <small>Somente prévia · envio externo: {rendered.externallySent ? 'sim' : 'não'}</small>
            </div>
          )}
          <p className="source-feedback" aria-live="polite">{feedback}</p>
        </div>
      </div>
    </details>
  );
}

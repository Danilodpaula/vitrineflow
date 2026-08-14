import React, { useEffect, useState } from 'react';
import { CaretDown } from '@phosphor-icons/react';
import { Link } from 'react-router-dom';
import { useApi } from '../../shared/api/ApiContext';
import { matchesCollectionSearch } from '../../shared/ui/CollectionToolbar';
import type { CommunicationConsentBusiness } from './CommercialOperationsPanel';

type ContactEvent = {
  id: string;
  contactType: string;
  channel: string;
  status: string;
  occurredAt: string;
  summary: string;
  actor: string;
  whatsAppOptIn: boolean;
};

export type BusinessContact = {
  businessId: string;
  businessName: string;
  segment: string;
  city: string | null;
  state: string | null;
  businessStatus: string;
  isBlocked: boolean;
  blockedAt: string | null;
  blockReason: string | null;
  contacts: ContactEvent[];
};

export type SuppressionEntry = {
  id: string;
  identifier: string;
  reason: string;
  source: string;
  blockedAt: string;
  hasBusinessDetails: boolean;
};

export type ContactOperations = {
  businesses: BusinessContact[];
  suppressionList: SuppressionEntry[];
};

const contactTypeLabels: Record<string, string> = {
  outreach: 'Abordagem',
  follow_up: 'Acompanhamento',
  inbound: 'Contato recebido',
  meeting: 'Reunião',
  note: 'Nota operacional',
  block: 'Bloqueio',
};

const contactChannelLabels: Record<string, string> = {
  email: 'E-mail',
  phone: 'Telefone',
  whatsapp: 'WhatsApp',
  in_person: 'Presencial',
  other: 'Outro',
  internal: 'Interno',
};

const contactStatusLabels: Record<string, string> = {
  attempted: 'Tentativa',
  sent: 'Enviado',
  delivered: 'Entregue',
  follow_up_sent: 'Acompanhamento enviado',
  no_response: 'Sem resposta',
  responded: 'Respondeu',
  interested: 'Interessado',
  opportunity: 'Oportunidade',
  opportunity_interested: 'Oportunidade interessada',
  scheduled: 'Agendado',
  note: 'Nota',
  do_not_contact: 'Não contatar',
};

const suppressionSourceLabels: Record<string, string> = {
  manual_admin: 'Bloqueio manual',
  retention_policy: 'Política de retenção',
};

const consentEventLabels: Record<string, string> = {
  granted: 'Consentimento concedido',
  revoked: 'Consentimento revogado',
  inbound_initiated: 'Conversa iniciada pelo negócio',
};

const dateTimeFormatter = new Intl.DateTimeFormat('pt-BR', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

export function ContactOperationsCard({
  item,
  contactAuthorized,
  commercialStatus,
  consents,
  onChanged,
  initiallyOpen = false,
}: {
  item: BusinessContact;
  contactAuthorized: boolean;
  commercialStatus: string | null;
  consents: CommunicationConsentBusiness;
  onChanged: () => Promise<void>;
  initiallyOpen?: boolean;
}) {
  const apiFetch = useApi();
  const [expanded, setExpanded] = useState(initiallyOpen);
  const [contactType, setContactType] = useState('outreach');
  const [channel, setChannel] = useState('email');
  const [status, setStatus] = useState('attempted');
  const [summary, setSummary] = useState('');
  const [whatsAppOptIn, setWhatsAppOptIn] = useState(false);
  const [consentOrigin, setConsentOrigin] = useState('');
  const [consentEvidence, setConsentEvidence] = useState('');
  const [grantingConsent, setGrantingConsent] = useState(false);
  const [revocationReason, setRevocationReason] = useState('');
  const [revokingConsent, setRevokingConsent] = useState<string | null>(null);
  const [blockReason, setBlockReason] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [blocking, setBlocking] = useState(false);
  const [feedback, setFeedback] = useState('');
  const latestContact = item.contacts.reduce<ContactEvent | null>((latest, contact) =>
    !latest || Date.parse(contact.occurredAt) > Date.parse(latest.occurredAt) ? contact : latest, null);

  const requiresWhatsAppOptIn = channel === 'whatsapp' && contactType !== 'inbound';
  const requiresHumanApproval = ['outreach', 'follow_up', 'meeting'].includes(contactType);
  const commercialClosed = ['refused', 'removed'].includes(commercialStatus ?? '');
  const outboundCommercialClosed = commercialClosed && requiresHumanApproval;
  const contactGateOpen = (!requiresHumanApproval || contactAuthorized) && !outboundCommercialClosed;
  const consentCategory = contactType === 'outreach'
    ? 'initial_contact'
    : ['follow_up', 'meeting'].includes(contactType)
      ? 'follow_up'
      : contactType === 'inbound'
        ? 'inbound_reply'
        : 'commercial_contact';
  const initialOutreachAt = item.contacts
    .filter((contact) => contact.contactType === 'outreach')
    .map((contact) => Date.parse(contact.occurredAt))
    .filter(Number.isFinite)
    .reduce<number | null>((earliest, timestamp) => earliest === null || timestamp < earliest ? timestamp : earliest, null);
  const existingFollowUps = item.contacts.filter((contact) => contact.contactType === 'follow_up').length;
  const now = Date.now();
  const followUpEligible = initialOutreachAt !== null
    && existingFollowUps === 0
    && now >= initialOutreachAt + 7 * 24 * 60 * 60 * 1000
    && now <= initialOutreachAt + 10 * 24 * 60 * 60 * 1000;
  const hasPersistedWhatsAppConsent = consents.active.some((consent) =>
    consent.channel === 'whatsapp'
    && consent.category === consentCategory
    && (!consent.expiresAt || Date.parse(consent.expiresAt) > now));
  const whatsAppConsentVerified = hasPersistedWhatsAppConsent || whatsAppOptIn;

  useEffect(() => {
    if (commercialClosed && ['outreach', 'follow_up', 'meeting'].includes(contactType)) {
      setContactType('inbound');
      setWhatsAppOptIn(false);
    } else if (contactType === 'follow_up' && !followUpEligible) {
      setContactType('outreach');
      setWhatsAppOptIn(false);
    }
  }, [commercialClosed, contactType, followUpEligible]);

  useEffect(() => {
    if (contactType !== 'follow_up' && status === 'follow_up_sent') {
      setStatus('attempted');
    }
  }, [contactType, status]);

  async function grantWhatsAppConsent() {
    if (consentOrigin.trim().length < 3 || consentEvidence.trim().length < 3) {
      setFeedback('Informe a origem e a evidência do consentimento antes de registrá-lo.');
      return;
    }

    setGrantingConsent(true);
    setFeedback('');
    try {
      const response = await apiFetch(`/businesses/${item.businessId}/communication-consents`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          channel: 'whatsapp',
          origin: consentOrigin.trim(),
          categories: [consentCategory],
          evidence: consentEvidence.trim(),
        }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(result?.message ?? result?.title ?? 'Não foi possível registrar o consentimento.');
      }

      setWhatsAppOptIn(true);
      setFeedback('Consentimento persistido com origem, data e categoria. O registro do contato ainda é manual.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível registrar o consentimento.');
    } finally {
      setGrantingConsent(false);
    }
  }

  async function revokeConsent(channelToRevoke: string, category: string) {
    const reasonToPersist = revocationReason.trim();
    if (reasonToPersist.length < 3) {
      setFeedback('Informe o motivo da revogação com pelo menos 3 caracteres.');
      return;
    }

    if (!window.confirm(`Revogar o consentimento ${channelToRevoke}/${category} de ${item.businessName}?`)) {
      return;
    }

    const revocationKey = `${channelToRevoke}:${category}`;
    setRevokingConsent(revocationKey);
    setFeedback('');
    try {
      const response = await apiFetch(
        `/businesses/${item.businessId}/communication-consents/${channelToRevoke}/revoke`,
        {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ reason: reasonToPersist, categories: [category] }),
        },
      );
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(result?.message ?? result?.title ?? 'Não foi possível revogar o consentimento.');
      }

      if (channelToRevoke === 'whatsapp' && category === consentCategory) {
        setWhatsAppOptIn(false);
      }
      setRevocationReason('');
      setFeedback('Revogação registrada no histórico imutável.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível revogar o consentimento.');
    } finally {
      setRevokingConsent(null);
    }
  }

  async function recordContact(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSubmitting(true);
    setFeedback('');

    try {
      const response = await apiFetch(`/businesses/${item.businessId}/contacts`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          contactType,
          channel,
          status,
          summary: summary.trim(),
          whatsAppOptIn: whatsAppConsentVerified,
          consentCategory,
        }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(result?.message ?? result?.title ?? 'Não foi possível registrar o contato.');
      }

      setSummary('');
      setWhatsAppOptIn(false);
      setFeedback('Interação registrada no histórico. Nenhuma mensagem foi enviada pelo VitrineFlow.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível registrar o contato.');
    } finally {
      setSubmitting(false);
    }
  }

  async function blockBusiness() {
    const reason = blockReason.trim();
    if (reason.length < 5) {
      setFeedback('Descreva o motivo do bloqueio com pelo menos 5 caracteres.');
      return;
    }

    if (!window.confirm(`Bloquear ${item.businessName} e interromper qualificação, preview e novos contatos?`)) {
      return;
    }

    setBlocking(true);
    setFeedback('');
    try {
      const response = await apiFetch(`/businesses/${item.businessId}/block`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ reason }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(result?.message ?? result?.title ?? 'Não foi possível bloquear o negócio.');
      }

      setBlockReason('');
      setFeedback('Bloqueio aplicado e preview ativo revogado.');
      await onChanged();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível bloquear o negócio.');
    } finally {
      setBlocking(false);
    }
  }

  return (
    <details className="contact-card collapsible-card" open={expanded} onToggle={(event) => setExpanded(event.currentTarget.open)}>
      <summary className="contact-card__header collapsible-card__summary">
        <div>
          <p className="eyebrow eyebrow--dark">{item.segment}</p>
          <h3>{item.businessName}</h3>
          <p className="contact-location">
            {[item.city, item.state].filter(Boolean).join(' · ') || 'Localidade não informada'}
          </p>
          <p className="collapsible-card__meta">
            {item.contacts.length} {item.contacts.length === 1 ? 'interação' : 'interações'}
            {latestContact ? ` · última em ${dateTimeFormatter.format(new Date(latestContact.occurredAt))}` : ' · sem histórico'}
          </p>
        </div>
        <span className="collapsible-card__aside">
          <span className={`contact-status contact-status--${item.isBlocked || commercialClosed ? 'blocked' : 'allowed'}`}>
            {item.isBlocked
              ? 'Contato bloqueado'
              : commercialClosed
                ? commercialStatus === 'refused' ? 'Recusa registrada' : 'Fluxo comercial removido'
                : contactAuthorized ? 'Contato autorizado' : 'Aprovação pendente'}
          </span>
          <CaretDown className="collapsible-card__caret" size={18} aria-hidden="true" />
        </span>
      </summary>

      <div className="collapsible-card__body">
        {item.isBlocked && (
        <div className="operation-lock" role="status">
          <strong>Proteção operacional ativa</strong>
          <p>{item.blockReason || 'Bloqueio registrado sem detalhes disponíveis.'}</p>
          {item.blockedAt && <time dateTime={item.blockedAt}>{dateTimeFormatter.format(new Date(item.blockedAt))}</time>}
        </div>
        )}
        {commercialClosed && !item.isBlocked && (
          <div className="operation-lock" role="status">
            <strong>Caminho comercial encerrado</strong>
            <p>
              {commercialStatus === 'refused'
                ? 'A recusa bloqueia imediatamente novas ações comerciais, mas não representa opt-out global.'
                : 'O negócio foi removido do fluxo comercial. Registros recebidos e notas continuam disponíveis.'}
            </p>
          </div>
        )}

      <div className="contact-workspace">
        <section className="contact-history" aria-labelledby={`history-${item.businessId}`}>
          <div className="operation-heading">
            <div>
              <p className="eyebrow eyebrow--dark">Linha do tempo</p>
              <h4 id={`history-${item.businessId}`}>Interações registradas</h4>
            </div>
            <span>{item.contacts.length}</span>
          </div>

          {item.contacts.length === 0 ? (
            <p className="contact-history__empty">Nenhuma interação registrada.</p>
          ) : (
            <ol className="contact-timeline">
              {item.contacts.map((contact) => (
                <li key={contact.id} className="contact-event">
                  <div className="contact-event__meta">
                    <strong>{contactStatusLabels[contact.status] ?? contact.status}</strong>
                    <time dateTime={contact.occurredAt}>{dateTimeFormatter.format(new Date(contact.occurredAt))}</time>
                  </div>
                  <p>{contact.summary}</p>
                  <small>
                    {contactTypeLabels[contact.contactType] ?? contact.contactType}
                    {' · '}
                    {contactChannelLabels[contact.channel] ?? contact.channel}
                    {' · '}
                    {contact.actor}
                  </small>
                </li>
              ))}
            </ol>
          )}
        </section>

        <div className="operation-panel">
          <section className="persisted-consent consent-ledger" aria-labelledby={`consents-${item.businessId}`}>
            <div className="operation-heading">
              <div>
                <p className="eyebrow eyebrow--dark">Consentimento</p>
                <h4 id={`consents-${item.businessId}`}>Permissões por canal e categoria</h4>
              </div>
              <span>{consents.active.length}</span>
            </div>

            {consents.active.length === 0 ? (
              <p>Nenhum consentimento de saída está ativo.</p>
            ) : (
              <ul className="consent-ledger__active">
                {consents.active.map((consent) => {
                  const revocationKey = `${consent.channel}:${consent.category}`;
                  return (
                    <li key={revocationKey}>
                      <div>
                        <strong>{contactChannelLabels[consent.channel] ?? consent.channel} · <code>{consent.category}</code></strong>
                        <small>
                          {consent.origin} · desde {dateTimeFormatter.format(new Date(consent.consentedAt))}
                          {consent.expiresAt ? ` · expira ${dateTimeFormatter.format(new Date(consent.expiresAt))}` : ''}
                        </small>
                      </div>
                      <button
                        className="button button--danger"
                        type="button"
                        onClick={() => void revokeConsent(consent.channel, consent.category)}
                        disabled={revokingConsent !== null || submitting}
                      >
                        {revokingConsent === revocationKey ? 'Revogando…' : 'Revogar'}
                      </button>
                    </li>
                  );
                })}
              </ul>
            )}

            {consents.active.length > 0 && (
              <label className="operation-field">
                <span>Motivo da revogação</span>
                <input
                  type="text"
                  value={revocationReason}
                  onChange={(event) => setRevocationReason(event.target.value)}
                  minLength={3}
                  maxLength={500}
                  disabled={revokingConsent !== null}
                />
              </label>
            )}

            <details className="consent-ledger__history">
              <summary>Histórico de consentimento · {consents.history.length}</summary>
              {consents.history.length === 0 ? (
                <p>Nenhum evento registrado.</p>
              ) : (
                <ol className="contact-timeline">
                  {consents.history.map((event) => (
                    <li className="contact-event" key={event.id}>
                      <div className="contact-event__meta">
                        <strong>{consentEventLabels[event.eventType] ?? event.eventType}</strong>
                        <time dateTime={event.occurredAt}>{dateTimeFormatter.format(new Date(event.occurredAt))}</time>
                      </div>
                      <p>{contactChannelLabels[event.channel] ?? event.channel} · {event.categories.join(', ')}</p>
                      <small>{event.origin} · {event.actor}{event.evidence ? ` · ${event.evidence}` : ''}</small>
                    </li>
                  ))}
                </ol>
              )}
            </details>
          </section>

          {!item.isBlocked && (
            <form className="operation-form" onSubmit={(event) => void recordContact(event)}>
              <div className="operation-heading">
                <div>
                  <p className="eyebrow eyebrow--dark">Registro manual</p>
                  <h4>Adicionar interação</h4>
                </div>
              </div>

              <label className="operation-field">
                <span>Tipo</span>
                <select value={contactType} onChange={(event) => { setContactType(event.target.value); setWhatsAppOptIn(false); }} disabled={submitting}>
                  <option value="outreach" disabled={commercialClosed}>Abordagem</option>
                  <option value="follow_up" disabled={commercialClosed || !followUpEligible}>Acompanhamento</option>
                  <option value="inbound">Contato recebido</option>
                  <option value="meeting" disabled={commercialClosed}>Reunião</option>
                  <option value="note">Nota operacional</option>
                </select>
                {!followUpEligible && !commercialClosed && (
                  <small>Um único acompanhamento fica disponível do 7º ao 10º dia após a abordagem inicial.</small>
                )}
              </label>

              <label className="operation-field">
                <span>Canal</span>
                <select value={channel} onChange={(event) => { setChannel(event.target.value); setWhatsAppOptIn(false); }} disabled={submitting}>
                  <option value="email">E-mail</option>
                  <option value="phone">Telefone</option>
                  <option value="whatsapp">WhatsApp</option>
                  <option value="in_person">Presencial</option>
                  <option value="other">Outro</option>
                </select>
              </label>

              <label className="operation-field">
                <span>Resultado</span>
                <select value={status} onChange={(event) => setStatus(event.target.value)} disabled={submitting}>
                  <option value="attempted">Tentativa</option>
                  <option value="sent">Enviado</option>
                  <option value="delivered">Entregue</option>
                  {contactType === 'follow_up' && (
                    <option value="follow_up_sent">Acompanhamento enviado</option>
                  )}
                  <option value="no_response">Sem resposta</option>
                  <option value="responded">Respondeu</option>
                  <option value="interested">Interessado</option>
                  <option value="opportunity">Oportunidade</option>
                  <option value="scheduled">Agendado</option>
                  <option value="note">Nota</option>
                </select>
              </label>

              <label className="operation-field operation-field--wide">
                <span>Resumo</span>
                <textarea
                  value={summary}
                  onChange={(event) => setSummary(event.target.value)}
                  minLength={3}
                  maxLength={500}
                  required
                  disabled={submitting}
                  placeholder="Registre contexto e próximo passo."
                />
              </label>

              {requiresWhatsAppOptIn && (
                <div className="persisted-consent operation-field--wide">
                  <strong>Consentimento persistido obrigatório</strong>
                  <p>WhatsApp frio não é permitido. Registre somente opt-in verificável para a categoria <code>{consentCategory}</code>.</p>
                  <label className="operation-field">
                    <span>Origem do consentimento</span>
                    <input
                      type="text"
                      value={consentOrigin}
                      onChange={(event) => { setConsentOrigin(event.target.value); setWhatsAppOptIn(false); }}
                      minLength={3}
                      maxLength={120}
                      placeholder="Ex.: formulário assinado ou conversa iniciada"
                      disabled={submitting || grantingConsent}
                    />
                  </label>
                  <label className="operation-field">
                    <span>Evidência resumida</span>
                    <textarea
                      value={consentEvidence}
                      onChange={(event) => { setConsentEvidence(event.target.value); setWhatsAppOptIn(false); }}
                      minLength={3}
                      maxLength={1000}
                      disabled={submitting || grantingConsent}
                    />
                  </label>
                  <button className="button button--secondary" type="button" onClick={() => void grantWhatsAppConsent()} disabled={submitting || grantingConsent || whatsAppConsentVerified || commercialClosed}>
                    {grantingConsent ? 'Registrando…' : whatsAppConsentVerified ? 'Consentimento registrado' : 'Registrar consentimento'}
                  </button>
                </div>
              )}

              {!contactGateOpen && (
                <p className="approval-required operation-field--wide" role="status">
                  {outboundCommercialClosed
                    ? 'O caminho comercial está encerrado para novas ações de saída.'
                    : (
                      <>
                        Uma aprovação humana persistida para primeiro contato é obrigatória.
                        {' '}<Link to="/approvals">Revisar aprovação</Link>
                      </>
                    )}
                </p>
              )}

              <button
                className="button button--primary operation-field--wide"
                type="submit"
                disabled={submitting || !contactGateOpen || (requiresWhatsAppOptIn && !whatsAppConsentVerified)}
                title={!contactGateOpen
                  ? 'Aprovação humana de contato pendente.'
                  : requiresWhatsAppOptIn && !whatsAppConsentVerified
                    ? 'Registre o consentimento persistido antes da interação por WhatsApp.'
                    : undefined}
              >
                {submitting ? 'Registrando…' : 'Registrar interação'}
              </button>
            </form>
          )}

          {!item.isBlocked && (
            <details className="block-control">
              <summary>Bloqueio operacional</summary>
              <p>Interrompe novos contatos, qualificação e previews deste negócio.</p>
              <label className="operation-field">
                <span>Motivo obrigatório</span>
                <textarea
                  value={blockReason}
                  onChange={(event) => setBlockReason(event.target.value)}
                  minLength={5}
                  maxLength={500}
                  disabled={blocking}
                />
              </label>
              <button className="button button--danger" type="button" onClick={() => void blockBusiness()} disabled={blocking}>
                {blocking ? 'Bloqueando…' : 'Confirmar bloqueio'}
              </button>
            </details>
          )}
        </div>
      </div>

        <p className="review-feedback contact-feedback" aria-live="polite">{feedback}</p>
      </div>
    </details>
  );
}
export function SuppressionList({ entries }: { entries: SuppressionEntry[] }) {
  const [search, setSearch] = useState('');
  const filteredEntries = entries.filter((entry) => matchesCollectionSearch(search, [
    entry.identifier,
    entry.reason,
    suppressionSourceLabels[entry.source] ?? entry.source,
  ]));

  return (
    <details className="suppression-panel">
      <summary>Lista de supressão · {entries.length} {entries.length === 1 ? 'registro' : 'registros'}</summary>
      <p>
        Identificadores irreversíveis impedem reimportação e preservam o bloqueio mesmo após a remoção dos dados detalhados.
      </p>
      {entries.length > 0 && (
        <label className="suppression-search">
          <span>Buscar na lista de supressão</span>
          <input
            type="search"
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Motivo, origem ou identificador"
          />
          <small>{filteredEntries.length} de {entries.length} registros</small>
        </label>
      )}
      {filteredEntries.length > 0 && (
        <ul className="suppression-list">
          {filteredEntries.map((entry) => (
            <li key={entry.id}>
              <div>
                <strong>{suppressionSourceLabels[entry.source] ?? entry.source}</strong>
                <span>{entry.reason}</span>
              </div>
              <code title={entry.identifier}>{entry.identifier}</code>
              <time dateTime={entry.blockedAt}>{dateTimeFormatter.format(new Date(entry.blockedAt))}</time>
            </li>
          ))}
        </ul>
      )}
      {entries.length > 0 && filteredEntries.length === 0 && (
        <p className="suppression-empty">Nenhum registro corresponde à busca.</p>
      )}
    </details>
  );
}

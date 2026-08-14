import { useRef, useState } from 'react';
import { CaretDown } from '@phosphor-icons/react';
import { useApi } from '../../shared/api/ApiContext';

type EnrichmentProvenance = {
  evidenceId: string;
  sourceType: string;
  sourceReference: string;
  observedAt: string;
  extractorVersion: string;
  attribution: string | null;
  licenseReference: string | null;
};

type EnrichedField = {
  field: string;
  confidence: string | number;
  isAssertion: boolean;
  hasConflict: boolean;
  decision: string;
  provenance: EnrichmentProvenance[];
};

type EnrichmentDraft = {
  heroTitle: string;
  services: string[];
  omittedSections: string[];
  canComposeAutomatically: boolean;
};

type EnrichmentRun = {
  runId: string;
  idempotencyKey: string;
  contentFingerprint: string;
  status: string;
  actor: string;
  completedAt: string;
  wasReused: boolean;
  fields: EnrichedField[];
  conflicts: string[];
  draft: EnrichmentDraft;
};

export type LatestBusinessEnrichment = {
  businessId: string;
  businessName: string;
  latestRun: EnrichmentRun | null;
};

const sourceLabels: Record<string, string> = {
  cnpj_open_data: 'Dados Abertos do CNPJ',
  official_website: 'Site oficial verificado',
  openstreetmap: 'OpenStreetMap',
  client_authorized: 'Conteúdo autorizado',
  google_places: 'Google Places · metadados de correspondência',
};

const fieldLabels: Record<string, string> = {
  business_name: 'Nome empresarial',
  legal_name: 'Razão social',
  segment: 'Segmento',
  location: 'Localidade',
  city: 'Cidade',
  state: 'UF',
  website: 'Website',
  services: 'Serviços',
  google_place_match: 'Correspondência de identidade',
};

const confidenceLabels: Record<string, string> = {
  high: 'Alta',
  medium: 'Média',
  low: 'Baixa',
  blocked: 'Bloqueada',
  '0': 'Alta',
  '1': 'Média',
  '2': 'Baixa',
  '3': 'Bloqueada',
};

const dateTimeFormatter = new Intl.DateTimeFormat('pt-BR', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

function normalizeConfidence(value: string | number) {
  return String(value).toLowerCase();
}

export function TrustedEnrichmentPanel({
  businesses,
  onChanged,
}: {
  businesses: LatestBusinessEnrichment[];
  onChanged: () => Promise<void>;
}) {
  const apiFetch = useApi();
  const keys = useRef(new Map<string, string>());
  const [running, setRunning] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<Record<string, string>>({});

  function idempotencyKey(businessId: string) {
    const existing = keys.current.get(businessId);
    if (existing) return existing;
    const next = `admin-${businessId}-${crypto.randomUUID()}`;
    keys.current.set(businessId, next);
    return next;
  }

  async function runAutomatic(businessId: string) {
    setRunning(businessId);
    setFeedback((current) => ({ ...current, [businessId]: '' }));
    try {
      const response = await apiFetch(`/businesses/${businessId}/enrichment/automatic`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          idempotencyKey: idempotencyKey(businessId),
          includeGooglePlaces: true,
        }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(result?.message ?? result?.title ?? result?.errors?.join(' ') ?? 'Não foi possível executar o enriquecimento.');
      }

      const warning = response.headers.get('X-VitrineFlow-Enrichment-Warnings');
      keys.current.delete(businessId);
      setFeedback((current) => ({
        ...current,
        [businessId]: warning
          ? `Enriquecimento concluído com aviso: ${warning}`
          : response.status === 202
            ? 'Evidências registradas, mas conflitos ou identidade incompleta impediram a composição automática.'
            : 'Evidências registradas e preview privado recomposto para revisão. Nada foi publicado.',
      }));
      await onChanged();
    } catch (error) {
      setFeedback((current) => ({
        ...current,
        [businessId]: error instanceof Error ? error.message : 'Não foi possível executar o enriquecimento.',
      }));
    } finally {
      setRunning(null);
    }
  }

  return (
    <section className="content-section enrichment-panel" aria-labelledby="enrichment-title">
      <div className="section-heading">
        <div>
          <p className="eyebrow eyebrow--dark">Composição confiável</p>
          <h2 id="enrichment-title">Enriquecimento e proveniência</h2>
        </div>
        <p>Somente campos permitidos e rastreáveis viram afirmações. Conflitos e baixa confiança permanecem omitidos do preview.</p>
      </div>

      <div className="enrichment-list">
        {businesses.map((business, index) => {
          const run = business.latestRun;
          return (
            <details className="enrichment-card collapsible-card" key={business.businessId} open={index === 0}>
              <summary className="enrichment-card__summary collapsible-card__summary">
                <div>
                  <strong>{business.businessName}</strong>
                  <small>
                    {run
                      ? `Última execução em ${dateTimeFormatter.format(new Date(run.completedAt))}`
                      : 'Sem enriquecimento registrado'}
                  </small>
                </div>
                <span className="collapsible-card__aside">
                  <span className={`contact-status ${!run || !run.draft.canComposeAutomatically ? 'contact-status--pending' : ''}`}>
                    {!run ? 'Pendente' : run.draft.canComposeAutomatically ? 'Composição segura' : 'Revisão necessária'}
                  </span>
                  <CaretDown className="collapsible-card__caret" size={18} aria-hidden="true" />
                </span>
              </summary>

              <div className="enrichment-card__body">
                <div className="enrichment-run-summary">
                  <div>
                    <strong>{run?.fields.filter((field) => field.isAssertion).length ?? 0}</strong>
                    <span>afirmações permitidas</span>
                  </div>
                  <div>
                    <strong>{run?.fields.filter((field) => !field.isAssertion).length ?? 0}</strong>
                    <span>campos omitidos</span>
                  </div>
                  <div>
                    <strong>{run?.conflicts.length ?? 0}</strong>
                    <span>conflitos</span>
                  </div>
                </div>

                {run && run.fields.length > 0 && (
                  <ul className="enrichment-field-list">
                    {run.fields.map((field) => {
                      const confidence = normalizeConfidence(field.confidence);
                      return (
                        <li key={field.field}>
                          <div className="enrichment-field__heading">
                            <strong>{fieldLabels[field.field] ?? field.field}</strong>
                            <span className={`evidence-confidence evidence-confidence--${confidence}`}>
                              Confiança {confidenceLabels[confidence] ?? confidence}
                            </span>
                          </div>
                          <p>{field.isAssertion ? 'Pode compor o preview.' : field.hasConflict ? 'Conflito bloqueou a afirmação.' : 'Mantido fora do preview.'}</p>
                          <ul className="enrichment-provenance">
                            {field.provenance.map((source) => (
                              <li key={source.evidenceId}>
                                <span>{sourceLabels[source.sourceType] ?? source.sourceType}</span>
                                <time dateTime={source.observedAt}>{dateTimeFormatter.format(new Date(source.observedAt))}</time>
                              </li>
                            ))}
                          </ul>
                        </li>
                      );
                    })}
                  </ul>
                )}

                {run && run.draft.omittedSections.length > 0 && (
                  <p className="enrichment-omissions">
                    <strong>Omissões seguras:</strong> {run.draft.omittedSections.join(' · ')}
                  </p>
                )}

                <div className="enrichment-action">
                  <p>O pipeline cruza as fontes já armazenadas e, se configurado, guarda do Google somente Place ID e metadados da correspondência.</p>
                  <button className="button button--primary" type="button" onClick={() => void runAutomatic(business.businessId)} disabled={running !== null}>
                    {running === business.businessId ? 'Enriquecendo…' : run ? 'Executar novamente' : 'Executar enriquecimento'}
                  </button>
                </div>
                <p className="source-feedback" aria-live="polite">{feedback[business.businessId]}</p>
              </div>
            </details>
          );
        })}
        {businesses.length === 0 && (
          <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>Nenhum negócio disponível</strong><p>Importe uma fonte permitida antes de executar o enriquecimento.</p></div></div>
        )}
      </div>
    </section>
  );
}

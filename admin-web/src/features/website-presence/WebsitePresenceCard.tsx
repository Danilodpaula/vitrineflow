import { useEffect, useState } from 'react';
import { CaretDown } from '@phosphor-icons/react';
import { useApi } from '../../shared/api/ApiContext';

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

export type WebsitePresenceResult = {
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

const dateTimeFormatter = new Intl.DateTimeFormat('pt-BR', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

export function WebsitePresenceCard({
  item,
  onChecked,
  initiallyOpen = false,
}: {
  item: WebsitePresenceResult;
  onChecked: () => Promise<void>;
  initiallyOpen?: boolean;
}) {
  const apiFetch = useApi();
  const [expanded, setExpanded] = useState(initiallyOpen);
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
      const response = await apiFetch(`/businesses/${item.businessId}/website-checks`, {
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
    <details className="presence-card collapsible-card" open={expanded} onToggle={(event) => setExpanded(event.currentTarget.open)}>
      <summary className="presence-card__heading collapsible-card__summary">
        <div>
          <p className="eyebrow eyebrow--dark">{websiteSourceLabels[item.source]}</p>
          <h3>{item.businessName}</h3>
          <p className="collapsible-card__meta">
            {item.qualityScore === null ? 'Diagnóstico sem nota' : `Nota técnica ${item.qualityScore}/100`}
            {item.checkedAt ? ` · verificado em ${dateTimeFormatter.format(new Date(item.checkedAt))}` : ' · ainda não verificado'}
          </p>
        </div>
        <span className="collapsible-card__aside">
          <span className="presence-status-group">
            <span className={`presence-status presence-status--${item.status}`}>
              {websiteStatusLabels[item.status]}
            </span>
            <span className={`presence-status presence-status--${websiteQualityTones[item.qualityStatus]}`}>
              {websiteQualityLabels[item.qualityStatus]}
            </span>
          </span>
          <CaretDown className="collapsible-card__caret" size={18} aria-hidden="true" />
        </span>
      </summary>

      <div className="collapsible-card__body">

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
      </div>
    </details>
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

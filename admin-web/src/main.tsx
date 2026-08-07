import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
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

type BusinessContact = {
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

type SuppressionEntry = {
  id: string;
  identifier: string;
  reason: string;
  source: string;
  blockedAt: string;
  hasBusinessDetails: boolean;
};

type ContactOperations = {
  businesses: BusinessContact[];
  suppressionList: SuppressionEntry[];
};

type CriticalAction = 'contact' | 'proposal' | 'publication' | 'billing';
type HumanDecisionValue = 'approved' | 'rejected' | 'deferred';

type HumanDecision = {
  id: string;
  actionType: CriticalAction;
  decision: HumanDecisionValue;
  reason: string;
  actor: string;
  decidedAt: string;
};

type BusinessHumanDecisions = {
  businessId: string;
  businessName: string;
  segment: string;
  city: string | null;
  state: string | null;
  isBlocked: boolean;
  decisions: HumanDecision[];
};

type HumanDecisions = {
  requiredActions: CriticalAction[];
  businesses: BusinessHumanDecisions[];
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

type RealSourceStatus = {
  enabled: boolean;
  cnpjOpenDataReady: boolean;
  openStreetMapReady: boolean;
  licensedSearchReady: boolean;
  licensedSearchProvider: string;
};

type OpenStreetMapCandidate = {
  placeId: number;
  osmType: string;
  osmId: number;
  displayName: string;
  latitude: number;
  longitude: number;
  category: string;
  type: string;
  sourceUrl: string;
};

type DomainCandidate = {
  title: string;
  url: string;
  domain: string;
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

type AuthState = 'checking' | 'authenticated' | 'anonymous' | 'unconfigured';

type AdminSession = {
  authenticated: boolean;
  user: string | null;
  csrfToken: string;
  authenticationConfigured: boolean;
};

type ApiFetch = (path: string, init?: RequestInit) => Promise<Response>;

const ApiContext = createContext<ApiFetch | null>(null);

function useApi() {
  const apiFetch = useContext(ApiContext);
  if (!apiFetch) {
    throw new Error('A API autenticada não está disponível neste contexto.');
  }

  return apiFetch;
}

function Brand({ linked = false }: { linked?: boolean }) {
  const content = (
    <>
      <span className="brand-mark" aria-hidden="true"><span /></span>
      <span>VitrineFlow</span>
    </>
  );

  return linked
    ? <a className="brand" href="#conteudo" aria-label="VitrineFlow — ir para o conteúdo">{content}</a>
    : <div className="brand" aria-label="VitrineFlow">{content}</div>;
}

function AuthLoading() {
  return (
    <main className="auth-shell auth-shell--loading">
      <div className="auth-loading" role="status" aria-live="polite">
        <Brand />
        <span className="auth-loading__indicator" aria-hidden="true" />
        <p>Verificando a sessão protegida…</p>
      </div>
    </main>
  );
}

function LoginScreen({
  configured,
  csrfToken,
  onAuthenticated,
}: {
  configured: boolean;
  csrfToken: string;
  onAuthenticated: () => Promise<void>;
}) {
  const [username, setUsername] = useState('danilo');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [feedback, setFeedback] = useState('');

  async function login(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSubmitting(true);
    setFeedback('');

    try {
      const response = await fetch(`${apiUrl}/auth/login`, {
        method: 'POST',
        credentials: 'include',
        headers: {
          'Content-Type': 'application/json',
          'X-VitrineFlow-CSRF': csrfToken,
        },
        body: JSON.stringify({ username, password }),
      });

      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        const fallback = response.status === 429
          ? 'Muitas tentativas. Aguarde cinco minutos antes de tentar novamente.'
          : response.status === 503
            ? 'A autenticação ainda não foi configurada no servidor.'
            : 'Usuário ou senha inválidos.';
        throw new Error(problem?.message ?? problem?.title ?? fallback);
      }

      setPassword('');
      await onAuthenticated();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível entrar no painel.');
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <main className="auth-shell">
      <div className="auth-layout">
        <section className="auth-story" aria-labelledby="auth-title">
          <Brand />
          <p className="eyebrow">Painel interno protegido</p>
          <h1 id="auth-title">Decisões comerciais ficam entre pessoas autorizadas.</h1>
          <p>Entre para acessar oportunidades, históricos, previews e aprovações humanas.</p>
        </section>

        <section className="auth-card" aria-labelledby="login-title">
          <p className="eyebrow eyebrow--dark">Acesso administrativo</p>
          <h2 id="login-title">Entrar no painel</h2>
          {!configured ? (
            <div className="auth-setup" role="alert">
              <strong>Autenticação ainda não configurada</strong>
              <p>Defina <code>ADMIN_PASSWORD</code> com pelo menos 16 caracteres e reinicie o backend.</p>
            </div>
          ) : (
            <form className="auth-form" onSubmit={login}>
              <label className="auth-field">
                <span>Usuário</span>
                <input
                  type="text"
                  value={username}
                  onChange={(event) => setUsername(event.target.value)}
                  autoComplete="username"
                  required
                />
              </label>
              <label className="auth-field">
                <span>Senha</span>
                <input
                  type="password"
                  value={password}
                  onChange={(event) => setPassword(event.target.value)}
                  autoComplete="current-password"
                  required
                />
              </label>
              <button className="button button--primary auth-submit" type="submit" disabled={submitting}>
                {submitting ? 'Entrando…' : 'Entrar com segurança'}
              </button>
              <p className="auth-feedback" role="alert" aria-live="polite">{feedback}</p>
            </form>
          )}
          <p className="auth-privacy">A sessão expira automaticamente e a senha não é armazenada no navegador.</p>
        </section>
      </div>
    </main>
  );
}

function App() {
  const [leads, setLeads] = useState<LeadQualificationResult[]>([]);
  const [previewQueue, setPreviewQueue] = useState<LeadQualificationResult[]>([]);
  const [websitePresence, setWebsitePresence] = useState<WebsitePresenceResult[]>([]);
  const [contactOperations, setContactOperations] = useState<ContactOperations>({
    businesses: [],
    suppressionList: [],
  });
  const [humanDecisions, setHumanDecisions] = useState<HumanDecisions>({
    requiredActions: ['contact', 'proposal', 'publication', 'billing'],
    businesses: [],
  });
  const [loadState, setLoadState] = useState<LoadState>('loading');
  const [realSourceStatus, setRealSourceStatus] = useState<RealSourceStatus>({
    enabled: false,
    cnpjOpenDataReady: false,
    openStreetMapReady: false,
    licensedSearchReady: false,
    licensedSearchProvider: '',
  });
  const [authState, setAuthState] = useState<AuthState>('checking');
  const [adminUser, setAdminUser] = useState<string | null>(null);
  const [csrfToken, setCsrfToken] = useState('');

  const refreshSession = useCallback(async () => {
    try {
      const response = await fetch(`${apiUrl}/auth/session`, {
        credentials: 'include',
        headers: { Accept: 'application/json' },
      });
      if (!response.ok) {
        throw new Error('Sessão indisponível');
      }

      const session = await response.json() as AdminSession;
      setCsrfToken(session.csrfToken);
      setAdminUser(session.user);
      setAuthState(
        !session.authenticationConfigured
          ? 'unconfigured'
          : session.authenticated
            ? 'authenticated'
            : 'anonymous',
      );
    } catch {
      setAdminUser(null);
      setAuthState('anonymous');
    }
  }, []);

  const apiFetch = useCallback<ApiFetch>(async (path, init = {}) => {
    const method = (init.method ?? 'GET').toUpperCase();
    const headers = new Headers(init.headers);
    if (!['GET', 'HEAD', 'OPTIONS', 'TRACE'].includes(method) && csrfToken) {
      headers.set('X-VitrineFlow-CSRF', csrfToken);
    }

    const response = await fetch(`${apiUrl}${path}`, {
      ...init,
      credentials: 'include',
      headers,
    });
    if (response.status === 401) {
      setAdminUser(null);
      setAuthState('anonymous');
    }

    return response;
  }, [csrfToken]);

  const loadData = useCallback(async () => {
    try {
      const [leadsResponse, queueResponse, websiteResponse, contactResponse, decisionsResponse, sourcesResponse] = await Promise.all([
        apiFetch('/leads/qualification'),
        apiFetch('/preview-queue'),
        apiFetch('/website-presence'),
        apiFetch('/contact-operations'),
        apiFetch('/human-decisions'),
        apiFetch('/sources/status'),
      ]);

      if (!leadsResponse.ok || !queueResponse.ok || !websiteResponse.ok || !contactResponse.ok || !decisionsResponse.ok || !sourcesResponse.ok) {
        throw new Error('API indisponível');
      }

      const [qualifiedLeads, queuedLeads, websiteResults, contactResults, decisionResults, sourceStatus] = await Promise.all([
        leadsResponse.json(),
        queueResponse.json(),
        websiteResponse.json(),
        contactResponse.json(),
        decisionsResponse.json(),
        sourcesResponse.json(),
      ]);

      setLeads(qualifiedLeads);
      setPreviewQueue(queuedLeads);
      setWebsitePresence(websiteResults);
      setContactOperations(contactResults);
      setHumanDecisions(decisionResults);
      setRealSourceStatus(sourceStatus);
      setLoadState('connected');
    } catch {
      setLoadState('unavailable');
    }
  }, [apiFetch]);

  useEffect(() => {
    void refreshSession();
  }, [refreshSession]);

  useEffect(() => {
    if (authState === 'authenticated') {
      setLoadState('loading');
      void loadData();
    }
  }, [authState, loadData]);

  async function logout() {
    await apiFetch('/auth/logout', { method: 'POST' });
    await refreshSession();
  }

  const metrics = useMemo(
    () => ({
      total: leads.length,
      highPriority: leads.filter((lead) => lead.decision.priority === 'high').length,
      pendingReview: leads.filter((lead) => lead.decision.requiresHumanReview).length,
      previewQueue: previewQueue.length,
      verifiedWebsites: websitePresence.filter((item) => item.status === 'verified').length,
      blockedBusinesses: contactOperations.businesses.filter((item) => item.isBlocked).length,
      authorizedActions: humanDecisions.businesses.reduce(
        (total, business) => total + humanDecisions.requiredActions.filter((action) =>
          business.decisions.find((decision) => decision.actionType === action)?.decision === 'approved').length,
        0,
      ),
    }),
    [contactOperations, humanDecisions, leads, previewQueue, websitePresence],
  );

  if (authState === 'checking') {
    return <AuthLoading />;
  }

  if (authState === 'anonymous' || authState === 'unconfigured') {
    return (
      <LoginScreen
        configured={authState !== 'unconfigured'}
        csrfToken={csrfToken}
        onAuthenticated={refreshSession}
      />
    );
  }

  return (
    <ApiContext.Provider value={apiFetch}>
    <div className="site-shell">
      <header className="topbar container">
        <Brand linked />
        <div className="topbar-actions">
          <span className="version-chip">Painel interno · Earth 1.3</span>
          <span className="admin-user" title="Sessão autenticada">{adminUser}</span>
          <button className="button button--topbar" type="button" onClick={() => void logout()}>
            Sair
          </button>
        </div>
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
              <span className="chip">{metrics.blockedBusinesses} bloqueios ativos</span>
              <span className="chip">{metrics.authorizedActions} ações autorizadas</span>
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

          <SourceDiscoveryPanel status={realSourceStatus} />

          <section className="content-section" aria-labelledby="human-decisions-title">
            <div className="section-heading">
              <div>
                <p className="eyebrow eyebrow--dark">Controle humano</p>
                <h2 id="human-decisions-title">Aprovações antes da ação</h2>
              </div>
              <p>
                Cada decisão é permanente no histórico. A aprovação mais recente controla contato, proposta, publicação e cobrança.
              </p>
            </div>

            <div className="human-decision-list">
              {humanDecisions.businesses.map((item) => (
                <HumanDecisionCard
                  key={item.businessId}
                  item={item}
                  requiredActions={humanDecisions.requiredActions}
                  onChanged={loadData}
                />
              ))}

              {loadState === 'connected' && humanDecisions.businesses.length === 0 && (
                <div className="empty-state">
                  <span className="empty-state-mark" aria-hidden="true" />
                  <div>
                    <strong>Nenhum negócio aguardando decisão</strong>
                    <p>Os negócios fictícios importados aparecerão aqui.</p>
                  </div>
                </div>
              )}
            </div>
          </section>

          <section className="content-section" aria-labelledby="contacts-title">
            <div className="section-heading">
              <div>
                <p className="eyebrow eyebrow--dark">Relacionamento</p>
                <h2 id="contacts-title">Histórico e proteção operacional</h2>
              </div>
              <p>
                Registre interações sem disparar mensagens e interrompa toda a operação quando um negócio não puder ser contatado.
              </p>
            </div>

            <div className="contact-operations-list">
              {contactOperations.businesses.map((item) => {
                const decisionBusiness = humanDecisions.businesses.find(
                  (business) => business.businessId === item.businessId,
                );
                const latestContactDecision = decisionBusiness?.decisions.find(
                  (decision) => decision.actionType === 'contact',
                );
                return (
                  <ContactOperationsCard
                    key={item.businessId}
                    item={item}
                    contactAuthorized={latestContactDecision?.decision === 'approved'}
                    onChanged={loadData}
                  />
                );
              })}

              {loadState === 'connected' && contactOperations.businesses.length === 0 && (
                <div className="empty-state">
                  <span className="empty-state-mark" aria-hidden="true" />
                  <div>
                    <strong>Nenhum relacionamento para acompanhar</strong>
                    <p>Os negócios fictícios importados aparecerão aqui.</p>
                  </div>
                </div>
              )}
            </div>

            <SuppressionList entries={contactOperations.suppressionList} />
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
    </ApiContext.Provider>
  );
}

function SourceDiscoveryPanel({ status }: { status: RealSourceStatus }) {
  const apiFetch = useApi();
  const [businessName, setBusinessName] = useState('');
  const [city, setCity] = useState('Manaus');
  const [state, setState] = useState('AM');
  const [osmCandidates, setOsmCandidates] = useState<OpenStreetMapCandidate[]>([]);
  const [domainCandidates, setDomainCandidates] = useState<DomainCandidate[]>([]);
  const [searching, setSearching] = useState<'osm' | 'domains' | null>(null);
  const [feedback, setFeedback] = useState('');

  async function search(kind: 'osm' | 'domains') {
    if (!businessName.trim() || !city.trim() || state.trim().length !== 2) {
      setFeedback('Informe nome do negócio, cidade e UF com duas letras.');
      return;
    }

    setSearching(kind);
    setFeedback('');
    try {
      const path = kind === 'osm'
        ? '/sources/openstreetmap/search'
        : '/sources/licensed-search/domains';
      const response = await apiFetch(path, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ businessName: businessName.trim(), city: city.trim(), state: state.trim() }),
      });
      const result = await response.json().catch(() => null);
      if (!response.ok) {
        const message = response.status === 429
          ? 'Limite temporário da fonte atingido. Aguarde antes de repetir.'
          : result?.message ?? result?.title ?? 'A fonte não respondeu à consulta.';
        throw new Error(message);
      }

      if (kind === 'osm') {
        setOsmCandidates(result.candidates ?? []);
        setFeedback(result.cached
          ? 'Resultado do OpenStreetMap recuperado do cache seguro.'
          : 'OpenStreetMap consultado. Confirme manualmente antes de usar.');
      } else {
        setDomainCandidates(result.candidates ?? []);
        setFeedback('Domínios candidatos encontrados. Nenhum resultado foi persistido.');
      }
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'A fonte não respondeu à consulta.');
    } finally {
      setSearching(null);
    }
  }

  return (
    <section className="content-section" aria-labelledby="sources-title">
      <div className="section-heading">
        <div>
          <p className="eyebrow eyebrow--dark">Fontes permitidas</p>
          <h2 id="sources-title">Descoberta com procedência</h2>
        </div>
        <p>
          Consulte complementos rastreáveis sem transformar resultados externos em verdade automática.
          Toda associação continua exigindo confirmação humana.
        </p>
      </div>

      <div className="source-status-grid" aria-label="Estado das integrações">
        <SourceStatus label="CNPJ aberto" ready={status.cnpjOpenDataReady} note="Importação por ETL autorizado" />
        <SourceStatus label="OpenStreetMap" ready={status.openStreetMapReady} note="Consulta humana com cache" />
        <SourceStatus
          label="Busca licenciada"
          ready={status.licensedSearchReady}
          note={status.licensedSearchProvider || 'Provedor não configurado'}
        />
      </div>

      {!status.enabled ? (
        <div className="source-setup" role="status">
          <strong>Fontes reais permanecem desativadas</strong>
          <p>Revise a governança e defina <code>REAL_SOURCES_ENABLED=true</code> somente quando estiver pronto para operar dados reais.</p>
        </div>
      ) : (
        <div className="source-workbench">
          <div className="source-form" role="group" aria-label="Identificação do negócio para consulta">
            <label className="source-field source-field--wide">
              <span>Nome do negócio</span>
              <input value={businessName} onChange={(event) => setBusinessName(event.target.value)} maxLength={120} />
            </label>
            <label className="source-field">
              <span>Cidade</span>
              <input value={city} onChange={(event) => setCity(event.target.value)} maxLength={80} />
            </label>
            <label className="source-field source-field--state">
              <span>UF</span>
              <input
                value={state}
                onChange={(event) => setState(event.target.value.toUpperCase())}
                maxLength={2}
                aria-label="Unidade federativa"
              />
            </label>
          </div>

          <div className="source-actions">
            <button
              className="button button--secondary"
              type="button"
              disabled={!status.openStreetMapReady || searching !== null}
              onClick={() => void search('osm')}
            >
              {searching === 'osm' ? 'Consultando…' : 'Consultar OpenStreetMap'}
            </button>
            <button
              className="button button--primary"
              type="button"
              disabled={!status.licensedSearchReady || searching !== null}
              onClick={() => void search('domains')}
            >
              {searching === 'domains' ? 'Buscando…' : 'Buscar domínios licenciados'}
            </button>
          </div>

          <p className="source-feedback" aria-live="polite">{feedback}</p>

          {(osmCandidates.length > 0 || domainCandidates.length > 0) && (
            <div className="source-results">
              {osmCandidates.length > 0 && (
                <div className="source-result-group">
                  <h3>Correspondências geográficas</h3>
                  <ul>
                    {osmCandidates.map((candidate) => (
                      <li key={`${candidate.osmType}-${candidate.osmId}`}>
                        <div>
                          <strong>{candidate.displayName}</strong>
                          <span>{candidate.category} · {candidate.type}</span>
                        </div>
                        <a href={candidate.sourceUrl} target="_blank" rel="noreferrer">Ver fonte</a>
                      </li>
                    ))}
                  </ul>
                  <p className="source-attribution">
                    © OpenStreetMap contributors · <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noreferrer">ODbL</a>
                  </p>
                </div>
              )}

              {domainCandidates.length > 0 && (
                <div className="source-result-group">
                  <h3>Domínios candidatos</h3>
                  <ul>
                    {domainCandidates.map((candidate) => (
                      <li key={candidate.domain}>
                        <div>
                          <strong>{candidate.title || candidate.domain}</strong>
                          <span>{candidate.domain}</span>
                        </div>
                        <a href={candidate.url} target="_blank" rel="noreferrer">Abrir</a>
                      </li>
                    ))}
                  </ul>
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </section>
  );
}

function SourceStatus({ label, ready, note }: { label: string; ready: boolean; note: string }) {
  return (
    <article className={`source-status source-status--${ready ? 'ready' : 'off'}`}>
      <span aria-hidden="true" />
      <div>
        <strong>{label}</strong>
        <p>{ready ? 'Pronta' : 'Desativada'} · {note}</p>
      </div>
    </article>
  );
}

function HumanDecisionCard({
  item,
  requiredActions,
  onChanged,
}: {
  item: BusinessHumanDecisions;
  requiredActions: CriticalAction[];
  onChanged: () => Promise<void>;
}) {
  const approvedCount = requiredActions.filter((action) =>
    item.decisions.find((decision) => decision.actionType === action)?.decision === 'approved').length;

  return (
    <article className="human-decision-card">
      <header className="human-decision-card__header">
        <div>
          <p className="eyebrow eyebrow--dark">{item.segment}</p>
          <h3>{item.businessName}</h3>
          <p>{[item.city, item.state].filter(Boolean).join(' · ') || 'Localidade não informada'}</p>
        </div>
        <span className={`decision-progress${item.isBlocked ? ' decision-progress--blocked' : ''}`}>
          {item.isBlocked ? 'Operação bloqueada' : `${approvedCount} de ${requiredActions.length} aprovadas`}
        </span>
      </header>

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
    </article>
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

function ContactOperationsCard({
  item,
  contactAuthorized,
  onChanged,
}: {
  item: BusinessContact;
  contactAuthorized: boolean;
  onChanged: () => Promise<void>;
}) {
  const apiFetch = useApi();
  const [contactType, setContactType] = useState('outreach');
  const [channel, setChannel] = useState('email');
  const [status, setStatus] = useState('attempted');
  const [summary, setSummary] = useState('');
  const [whatsAppOptIn, setWhatsAppOptIn] = useState(false);
  const [blockReason, setBlockReason] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [blocking, setBlocking] = useState(false);
  const [feedback, setFeedback] = useState('');

  const requiresWhatsAppOptIn = channel === 'whatsapp' && contactType !== 'inbound';
  const requiresHumanApproval = ['outreach', 'follow_up', 'meeting'].includes(contactType);
  const contactGateOpen = !requiresHumanApproval || contactAuthorized;

  async function recordContact(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSubmitting(true);
    setFeedback('');

    try {
      const response = await apiFetch(`/businesses/${item.businessId}/contacts`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ contactType, channel, status, summary: summary.trim(), whatsAppOptIn }),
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
    <article className="contact-card">
      <header className="contact-card__header">
        <div>
          <p className="eyebrow eyebrow--dark">{item.segment}</p>
          <h3>{item.businessName}</h3>
          <p className="contact-location">
            {[item.city, item.state].filter(Boolean).join(' · ') || 'Localidade não informada'}
          </p>
        </div>
        <span className={`contact-status contact-status--${item.isBlocked ? 'blocked' : 'allowed'}`}>
          {item.isBlocked ? 'Contato bloqueado' : 'Contato permitido'}
        </span>
      </header>

      {item.isBlocked && (
        <div className="operation-lock" role="status">
          <strong>Proteção operacional ativa</strong>
          <p>{item.blockReason || 'Bloqueio registrado sem detalhes disponíveis.'}</p>
          {item.blockedAt && <time dateTime={item.blockedAt}>{dateTimeFormatter.format(new Date(item.blockedAt))}</time>}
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
                <select value={contactType} onChange={(event) => setContactType(event.target.value)} disabled={submitting}>
                  <option value="outreach">Abordagem</option>
                  <option value="follow_up">Acompanhamento</option>
                  <option value="inbound">Contato recebido</option>
                  <option value="meeting">Reunião</option>
                  <option value="note">Nota operacional</option>
                </select>
              </label>

              <label className="operation-field">
                <span>Canal</span>
                <select value={channel} onChange={(event) => setChannel(event.target.value)} disabled={submitting}>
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
                  <option value="follow_up_sent">Acompanhamento enviado</option>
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
                <label className="operation-consent operation-field--wide">
                  <input
                    type="checkbox"
                    checked={whatsAppOptIn}
                    onChange={(event) => setWhatsAppOptIn(event.target.checked)}
                    required
                    disabled={submitting}
                  />
                  <span>Confirmo que há consentimento para contato por WhatsApp.</span>
                </label>
              )}

              {!contactGateOpen && (
                <p className="approval-required operation-field--wide" role="status">
                  Uma aprovação humana persistida para primeiro contato é obrigatória.
                  {' '}<a href="#human-decisions-title">Revisar aprovação</a>
                </p>
              )}

              <button
                className="button button--primary operation-field--wide"
                type="submit"
                disabled={submitting || !contactGateOpen}
                title={contactGateOpen ? undefined : 'Aprovação humana de contato pendente.'}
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
    </article>
  );
}

function SuppressionList({ entries }: { entries: SuppressionEntry[] }) {
  return (
    <details className="suppression-panel">
      <summary>Lista de supressão · {entries.length} {entries.length === 1 ? 'registro' : 'registros'}</summary>
      <p>
        Identificadores irreversíveis impedem reimportação e preservam o bloqueio mesmo após a remoção dos dados detalhados.
      </p>
      {entries.length > 0 && (
        <ul className="suppression-list">
          {entries.map((entry) => (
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
    </details>
  );
}

function WebsitePresenceCard({
  item,
  onChecked,
}: {
  item: WebsitePresenceResult;
  onChecked: () => Promise<void>;
}) {
  const apiFetch = useApi();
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
  const apiFetch = useApi();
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

import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Buildings,
  CaretRight,
  ChatCircle,
  Database,
  Globe,
  List,
  MagnifyingGlass,
  ShieldCheck,
  SignOut,
  SidebarSimple,
  SquaresFour,
  Target,
  X,
} from '@phosphor-icons/react';
import { useApi } from '../../shared/api/ApiContext';
import { Brand } from '../../shared/ui/Brand';
import {
  ContactOperationsCard,
  SuppressionList,
  type ContactOperations,
} from '../contact-operations/ContactOperationsCard';
import { HumanDecisionCard, type HumanDecisions } from '../human-decisions/HumanDecisionCard';
import { LeadCard, type LeadQualificationResult } from '../qualification/LeadCard';
import { SourceDiscoveryPanel, type RealSourceStatus } from '../sources/SourceDiscoveryPanel';
import { WebsitePresenceCard, type WebsitePresenceResult } from '../website-presence/WebsitePresenceCard';
import './dashboard.css';

const apiUrl = import.meta.env.VITE_API_URL ?? '/api';


type LoadState = 'loading' | 'connected' | 'unavailable';


const statusLabels: Record<LoadState, string> = {
  loading: 'Conectando à API',
  connected: 'API conectada',
  unavailable: 'API indisponível',
};


export function DashboardPage({
  adminUser,
  onLogout,
}: {
  adminUser: string | null;
  onLogout: () => Promise<void>;
}) {
  const apiFetch = useApi();
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);
  const [sidebarOpen, setSidebarOpen] = useState(false);
  const [isMobile, setIsMobile] = useState(() => window.matchMedia('(max-width: 780px)').matches);
  const [activeSection, setActiveSection] = useState('overview-title');
  const menuButtonRef = useRef<HTMLButtonElement>(null);
  const firstNavigationRef = useRef<HTMLAnchorElement>(null);
  const searchNavigationRef = useRef<HTMLAnchorElement>(null);

  const openSidebar = useCallback(() => {
    setSidebarOpen(true);
    window.requestAnimationFrame(() => firstNavigationRef.current?.focus());
  }, []);

  const closeSidebar = useCallback(() => {
    setSidebarOpen(false);
    if (isMobile) {
      window.requestAnimationFrame(() => menuButtonRef.current?.focus());
    }
  }, [isMobile]);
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
    setLoadState('loading');
    void loadData();
  }, [loadData]);

  useEffect(() => {
    function closeDrawer(event: KeyboardEvent) {
      if (event.key === 'Escape' && sidebarOpen) {
        closeSidebar();
      }
      if (event.key === '/' && !['INPUT', 'TEXTAREA', 'SELECT'].includes((event.target as HTMLElement).tagName)) {
        event.preventDefault();
        searchNavigationRef.current?.focus();
      }
    }

    window.addEventListener('keydown', closeDrawer);
    return () => window.removeEventListener('keydown', closeDrawer);
  }, [closeSidebar, sidebarOpen]);

  useEffect(() => {
    const media = window.matchMedia('(max-width: 780px)');
    const updateMode = (event: MediaQueryListEvent) => {
      setIsMobile(event.matches);
      if (!event.matches) {
        setSidebarOpen(false);
      }
    };

    media.addEventListener('change', updateMode);
    return () => media.removeEventListener('change', updateMode);
  }, []);

  useEffect(() => {
    const sectionIds = [
      'overview-title',
      'sources-title',
      'human-decisions-title',
      'contacts-title',
      'presence-title',
      'opportunities-title',
    ];
    const observer = new IntersectionObserver((entries) => {
      const visible = entries
        .filter((entry) => entry.isIntersecting)
        .sort((left, right) => right.intersectionRatio - left.intersectionRatio)[0];
      if (visible?.target.id) {
        setActiveSection(visible.target.id);
      }
    }, { root: document.querySelector('.app-main'), rootMargin: '-12% 0px -72%', threshold: [0, 1] });

    sectionIds.forEach((id) => {
      const element = document.getElementById(id);
      if (element) observer.observe(element);
    });
    return () => observer.disconnect();
  }, []);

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

  return (
    <div className={`app-shell${sidebarCollapsed ? ' app-shell--collapsed' : ''}${sidebarOpen ? ' app-shell--drawer-open' : ''}`}>
      <header className="app-account-header">
        <Brand compact={sidebarCollapsed} linked />
        <button
          className="icon-button account-collapse"
          type="button"
          aria-label={sidebarCollapsed ? 'Expandir navegação' : 'Recolher navegação'}
          aria-expanded={!sidebarCollapsed}
          onClick={() => setSidebarCollapsed((current) => !current)}
        >
          <SidebarSimple size={18} aria-hidden="true" />
        </button>
      </header>

      <header className="app-topbar">
        <button
          ref={menuButtonRef}
          className="icon-button mobile-menu-trigger"
          type="button"
          aria-label="Abrir navegação"
          aria-controls="primary-navigation"
          aria-expanded={sidebarOpen}
          onClick={openSidebar}
        >
          <List size={20} aria-hidden="true" />
        </button>
        <div className="topbar-context">
          <span>Gerenciamento</span>
          <small>Operação comercial</small>
        </div>
        <div className="topbar-actions">
          <span className={`system-status system-status--${loadState}`} role="status" aria-live="polite">
            <span className="status-dot" aria-hidden="true" />
            {statusLabels[loadState]}
          </span>
          <span className="admin-user" title="Sessão autenticada">{adminUser}</span>
          <button className="button button--ghost" type="button" onClick={() => void onLogout()}>
            <SignOut size={16} aria-hidden="true" />
            Sair
          </button>
        </div>
      </header>

      <aside
        className="app-sidebar"
        id="primary-navigation"
        aria-label="Navegação principal"
        aria-hidden={isMobile && !sidebarOpen}
        inert={isMobile && !sidebarOpen ? true : undefined}
      >
        <a ref={searchNavigationRef} className="sidebar-search" href="#opportunities-title" title="Buscar oportunidades" onClick={closeSidebar}>
          <MagnifyingGlass size={16} aria-hidden="true" />
          <span>Buscar oportunidades</span>
          <kbd>/</kbd>
        </a>
        <nav className="sidebar-nav">
          <a ref={firstNavigationRef} className="sidebar-item" href="#overview-title" title="Visão geral" aria-current={activeSection === 'overview-title' ? 'page' : undefined} onClick={closeSidebar}>
            <SquaresFour size={17} aria-hidden="true" /><span>Visão geral</span>
          </a>
          <p className="sidebar-group-label">Operação</p>
          <a className="sidebar-item" href="#sources-title" title="Fontes" aria-current={activeSection === 'sources-title' ? 'page' : undefined} onClick={closeSidebar}>
            <Database size={17} aria-hidden="true" /><span>Fontes</span>
          </a>
          <a className="sidebar-item" href="#human-decisions-title" title="Aprovações" aria-current={activeSection === 'human-decisions-title' ? 'page' : undefined} onClick={closeSidebar}>
            <ShieldCheck size={17} aria-hidden="true" /><span>Aprovações</span>
          </a>
          <a className="sidebar-item" href="#contacts-title" title="Relacionamento" aria-current={activeSection === 'contacts-title' ? 'page' : undefined} onClick={closeSidebar}>
            <ChatCircle size={17} aria-hidden="true" /><span>Relacionamento</span>
          </a>
          <p className="sidebar-group-label">Análise</p>
          <a className="sidebar-item" href="#presence-title" title="Presença digital" aria-current={activeSection === 'presence-title' ? 'page' : undefined} onClick={closeSidebar}>
            <Globe size={17} aria-hidden="true" /><span>Presença digital</span>
          </a>
          <a className="sidebar-item" href="#opportunities-title" title="Oportunidades" aria-current={activeSection === 'opportunities-title' ? 'page' : undefined} onClick={closeSidebar}>
            <Target size={17} aria-hidden="true" /><span>Oportunidades</span>
          </a>
        </nav>
        <div className="sidebar-footer">
          <Buildings size={16} aria-hidden="true" />
          <span>Ambiente interno</span>
        </div>
      </aside>

      <button
        className="sidebar-backdrop"
        type="button"
        aria-label="Fechar navegação"
        tabIndex={sidebarOpen ? 0 : -1}
        onClick={closeSidebar}
      />

      <main className="app-main" id="conteudo">
        <div className="page-container">
          <header className="page-header" aria-labelledby="page-title">
            <nav className="breadcrumbs" aria-label="Breadcrumb">
              <span>VitrineFlow</span><CaretRight size={13} aria-hidden="true" /><strong>Visão geral</strong>
            </nav>
            <div className="page-heading">
              <div>
                <h1 id="page-title">Visão geral da operação</h1>
                <p>Priorize negócios, revise evidências e controle cada ação externa.</p>
              </div>
              <button className="button button--secondary" type="button" onClick={() => void loadData()}>
                Atualizar dados
              </button>
            </div>
          </header>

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

import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import {
  Buildings,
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
} from '@phosphor-icons/react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { Brand } from '../../shared/ui/Brand';
import { useDashboardData, type LoadState } from './DashboardDataContext';
import './dashboard.css';

const statusLabels: Record<LoadState, string> = {
  loading: 'Conectando à API',
  refreshing: 'Atualizando dados',
  connected: 'API conectada',
  unavailable: 'API indisponível',
};

const routeContext: Record<string, string> = {
  '/overview': 'Visão geral',
  '/sources': 'Fontes',
  '/approvals': 'Aprovações',
  '/relationships': 'Relacionamento',
  '/presence': 'Presença digital',
  '/opportunities': 'Oportunidades',
};

export function DashboardLayout({
  adminUser,
  onLogout,
}: {
  adminUser: string | null;
  onLogout: () => Promise<void>;
}) {
  const {
    contactOperations,
    humanDecisions,
    leads,
    loadState,
    realSourceStatus,
    websitePresence,
  } = useDashboardData();
  const location = useLocation();
  const navigate = useNavigate();
  const currentPath = location.pathname.replace(/\/+$/, '') || '/overview';
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);
  const [sidebarOpen, setSidebarOpen] = useState(false);
  const [sidebarSearch, setSidebarSearch] = useState('');
  const [isMobile, setIsMobile] = useState(() => window.matchMedia('(max-width: 780px)').matches);
  const menuButtonRef = useRef<HTMLButtonElement>(null);
  const firstNavigationRef = useRef<HTMLAnchorElement>(null);
  const searchInputRef = useRef<HTMLInputElement>(null);

  const notifications = useMemo(() => {
    const sources = realSourceStatus.enabled
      ? [realSourceStatus.cnpjOpenDataReady, realSourceStatus.openStreetMapReady, realSourceStatus.licensedSearchReady]
        .filter((ready) => !ready).length
      : 0;
    const approvals = humanDecisions.businesses.filter((business) => business.isBlocked
      || humanDecisions.requiredActions.some((action) =>
        business.decisions.find((decision) => decision.actionType === action)?.decision !== 'approved')).length;
    const relationships = contactOperations.businesses.filter((business) => business.isBlocked
      || humanDecisions.businesses.find((decisionBusiness) => decisionBusiness.businessId === business.businessId)
        ?.decisions.find((decision) => decision.actionType === 'contact')?.decision !== 'approved').length;
    const presence = websitePresence.filter((item) => item.status !== 'verified'
      || ['not_checked', 'needs_attention', 'critical'].includes(item.qualityStatus)).length;
    const opportunities = leads.filter((lead) =>
      (lead.decision.requiresHumanReview && !lead.review)
      || (lead.decision.priority === 'high'
        && !['ready', 'approved'].includes(lead.preview?.status ?? ''))).length;
    return { sources, approvals, relationships, presence, opportunities };
  }, [contactOperations.businesses, humanDecisions, leads, realSourceStatus, websitePresence]);

  const openSidebar = useCallback(() => {
    setSidebarOpen(true);
    window.requestAnimationFrame(() => firstNavigationRef.current?.focus());
  }, []);

  const closeSidebar = useCallback((restoreFocus = true) => {
    setSidebarOpen(false);
    if (isMobile && restoreFocus) {
      window.requestAnimationFrame(() => menuButtonRef.current?.focus());
    }
  }, [isMobile]);

  useEffect(() => {
    function handleKeyboard(event: KeyboardEvent) {
      if (event.key === 'Escape' && sidebarOpen) {
        closeSidebar();
      }
      if (event.key === '/' && !['INPUT', 'TEXTAREA', 'SELECT'].includes((event.target as HTMLElement).tagName)) {
        event.preventDefault();
        if (isMobile && !sidebarOpen) setSidebarOpen(true);
        if (sidebarCollapsed && !isMobile) setSidebarCollapsed(false);
        window.requestAnimationFrame(() => searchInputRef.current?.focus());
      }
    }

    window.addEventListener('keydown', handleKeyboard);
    return () => window.removeEventListener('keydown', handleKeyboard);
  }, [closeSidebar, isMobile, sidebarCollapsed, sidebarOpen]);

  useEffect(() => {
    const media = window.matchMedia('(max-width: 780px)');
    const updateMode = (event: MediaQueryListEvent) => {
      setIsMobile(event.matches);
      if (!event.matches) setSidebarOpen(false);
    };

    media.addEventListener('change', updateMode);
    return () => media.removeEventListener('change', updateMode);
  }, []);

  useEffect(() => {
    setSidebarOpen(false);
    document.querySelector<HTMLElement>('.app-main')?.scrollTo({ top: 0 });
    document.title = `${routeContext[currentPath] ?? 'Gerenciamento'} — VitrineFlow`;
  }, [currentPath]);

  useEffect(() => {
    const params = new URLSearchParams(location.search);
    setSidebarSearch(currentPath === '/opportunities' ? params.get('q') ?? '' : '');
  }, [currentPath, location.search]);

  function submitSidebarSearch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const query = sidebarSearch.trim();
    const params = currentPath === '/opportunities'
      ? new URLSearchParams(location.search)
      : new URLSearchParams();
    if (query) params.set('q', query);
    else params.delete('q');
    navigate({ pathname: '/opportunities', search: params.size ? `?${params.toString()}` : '' });
    closeSidebar(false);
  }

  function activateSearchButton() {
    if (sidebarCollapsed && !isMobile) {
      setSidebarCollapsed(false);
      window.requestAnimationFrame(() => searchInputRef.current?.focus());
    }
  }

  const navClassName = ({ isActive }: { isActive: boolean }) =>
    `sidebar-item${isActive ? ' sidebar-item--active' : ''}`;
  const dismissOnNavigate = () => closeSidebar(false);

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
          <span>{routeContext[currentPath] ?? 'Gerenciamento'}</span>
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
        <form className="sidebar-search" role="search" onSubmit={submitSidebarSearch}>
          <button
            className="sidebar-search__submit"
            type={sidebarCollapsed && !isMobile ? 'button' : 'submit'}
            aria-label={sidebarCollapsed && !isMobile ? 'Abrir busca de oportunidades' : 'Buscar oportunidades'}
            onClick={activateSearchButton}
          >
            <MagnifyingGlass size={17} aria-hidden="true" />
          </button>
          <input
            ref={searchInputRef}
            type="search"
            value={sidebarSearch}
            onChange={(event) => setSidebarSearch(event.target.value)}
            placeholder="Buscar oportunidades"
            aria-label="Buscar oportunidades"
          />
          <kbd>/</kbd>
        </form>
        <nav className="sidebar-nav">
          <NavLink ref={firstNavigationRef} className={navClassName} to="/overview" title="Visão geral" onClick={dismissOnNavigate}>
            <SquaresFour size={17} aria-hidden="true" /><span className="sidebar-label">Visão geral</span>
          </NavLink>
          <p className="sidebar-group-label">Operação</p>
          <NavLink className={navClassName} to="/sources" title="Fontes" onClick={dismissOnNavigate}>
            <Database size={17} aria-hidden="true" /><span className="sidebar-label">Fontes</span>
            <NavigationBadge count={notifications.sources} label="integrações exigem configuração" />
          </NavLink>
          <NavLink className={navClassName} to="/approvals" title="Aprovações" onClick={dismissOnNavigate}>
            <ShieldCheck size={17} aria-hidden="true" /><span className="sidebar-label">Aprovações</span>
            <NavigationBadge count={notifications.approvals} label="negócios exigem aprovação" />
          </NavLink>
          <NavLink className={navClassName} to="/relationships" title="Relacionamento" onClick={dismissOnNavigate}>
            <ChatCircle size={17} aria-hidden="true" /><span className="sidebar-label">Relacionamento</span>
            <NavigationBadge count={notifications.relationships} label="relacionamentos exigem atenção" />
          </NavLink>
          <p className="sidebar-group-label">Análise</p>
          <NavLink className={navClassName} to="/presence" title="Presença digital" onClick={dismissOnNavigate}>
            <Globe size={17} aria-hidden="true" /><span className="sidebar-label">Presença digital</span>
            <NavigationBadge count={notifications.presence} label="diagnósticos exigem atenção" />
          </NavLink>
          <NavLink className={navClassName} to="/opportunities" title="Oportunidades" onClick={dismissOnNavigate}>
            <Target size={17} aria-hidden="true" /><span className="sidebar-label">Oportunidades</span>
            <NavigationBadge count={notifications.opportunities} label="oportunidades exigem ação" />
          </NavLink>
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
        onClick={() => closeSidebar()}
      />

      <main className="app-main" id="conteudo">
        <div className="page-container">
          <Outlet />
        </div>
      </main>
    </div>
  );
}

function NavigationBadge({ count, label }: { count: number; label: string }) {
  if (count === 0) return null;
  const displayedCount = count > 99 ? '99+' : String(count);
  const description = `${count} ${label}`;
  return <span className="sidebar-notification" aria-label={description} title={description}>{displayedCount}</span>;
}

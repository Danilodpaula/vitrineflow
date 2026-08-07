import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useApi } from '../../shared/api/ApiContext';
import type { ContactOperations } from '../contact-operations/ContactOperationsCard';
import type { HumanDecisions } from '../human-decisions/HumanDecisionCard';
import type { LeadQualificationResult } from '../qualification/LeadCard';
import type { RealSourceStatus } from '../sources/SourceDiscoveryPanel';
import type { WebsitePresenceResult } from '../website-presence/WebsitePresenceCard';

export type LoadState = 'loading' | 'refreshing' | 'connected' | 'unavailable';

type DashboardMetrics = {
  total: number;
  highPriority: number;
  pendingReview: number;
  previewQueue: number;
  verifiedWebsites: number;
  blockedBusinesses: number;
  authorizedActions: number;
};

type DashboardData = {
  leads: LeadQualificationResult[];
  previewQueue: LeadQualificationResult[];
  websitePresence: WebsitePresenceResult[];
  contactOperations: ContactOperations;
  humanDecisions: HumanDecisions;
  realSourceStatus: RealSourceStatus;
  loadState: LoadState;
  metrics: DashboardMetrics;
  loadData: () => Promise<void>;
};

const DashboardDataContext = createContext<DashboardData | null>(null);

export function DashboardDataProvider({ children }: { children: ReactNode }) {
  const apiFetch = useApi();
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
  const [realSourceStatus, setRealSourceStatus] = useState<RealSourceStatus>({
    enabled: false,
    cnpjOpenDataReady: false,
    openStreetMapReady: false,
    licensedSearchReady: false,
    licensedSearchProvider: '',
  });
  const [loadState, setLoadState] = useState<LoadState>('loading');
  const hasConnected = useRef(false);

  const loadData = useCallback(async () => {
    setLoadState(hasConnected.current ? 'refreshing' : 'loading');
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
      hasConnected.current = true;
      setLoadState('connected');
    } catch {
      setLoadState('unavailable');
    }
  }, [apiFetch]);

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
    <DashboardDataContext.Provider value={{
      leads,
      previewQueue,
      websitePresence,
      contactOperations,
      humanDecisions,
      realSourceStatus,
      loadState,
      metrics,
      loadData,
    }}>
      {children}
    </DashboardDataContext.Provider>
  );
}

export function useDashboardData() {
  const context = useContext(DashboardDataContext);
  if (!context) {
    throw new Error('useDashboardData must be used within DashboardDataProvider');
  }
  return context;
}

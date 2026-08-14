import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useApi } from '../../shared/api/ApiContext';
import type { ContactOperations } from '../contact-operations/ContactOperationsCard';
import type {
  CommercialPipeline,
  CommercialResponses,
  CommercialTemplate,
  CommunicationConsentOperations,
} from '../contact-operations/CommercialOperationsPanel';
import type { HumanDecisions } from '../human-decisions/HumanDecisionCard';
import type { LeadQualificationResult } from '../qualification/LeadCard';
import type { RealSourceStatus } from '../sources/SourceDiscoveryPanel';
import type { LatestBusinessEnrichment } from '../sources/TrustedEnrichmentPanel';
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
  commercialPipeline: CommercialPipeline;
  commercialResponses: CommercialResponses;
  communicationConsents: CommunicationConsentOperations;
  commercialTemplates: CommercialTemplate[];
  humanDecisions: HumanDecisions;
  realSourceStatus: RealSourceStatus;
  enrichments: LatestBusinessEnrichment[];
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
    googlePlacesReady: false,
  });
  const [commercialPipeline, setCommercialPipeline] = useState<CommercialPipeline>({
    statuses: ['approved', 'contacted', 'interested', 'refused', 'no_response', 'removed', 'converted'],
    businesses: [],
  });
  const [commercialResponses, setCommercialResponses] = useState<CommercialResponses>({ businesses: [] });
  const [communicationConsents, setCommunicationConsents] = useState<CommunicationConsentOperations>({ businesses: [] });
  const [commercialTemplates, setCommercialTemplates] = useState<CommercialTemplate[]>([]);
  const [enrichments, setEnrichments] = useState<LatestBusinessEnrichment[]>([]);
  const [loadState, setLoadState] = useState<LoadState>('loading');
  const hasConnected = useRef(false);

  const loadData = useCallback(async () => {
    setLoadState(hasConnected.current ? 'refreshing' : 'loading');
    try {
      const [leadsResponse, queueResponse, websiteResponse, contactResponse, decisionsResponse, sourcesResponse, pipelineResponse, responsesResponse, consentsResponse, templatesResponse, enrichmentResponse] = await Promise.all([
        apiFetch('/leads/qualification'),
        apiFetch('/preview-queue'),
        apiFetch('/website-presence'),
        apiFetch('/contact-operations'),
        apiFetch('/human-decisions'),
        apiFetch('/sources/status'),
        apiFetch('/commercial-pipeline'),
        apiFetch('/commercial-responses'),
        apiFetch('/communication-consents'),
        apiFetch('/commercial-templates'),
        apiFetch('/enrichment-runs'),
      ]);

      if (!leadsResponse.ok || !queueResponse.ok || !websiteResponse.ok || !contactResponse.ok || !decisionsResponse.ok || !sourcesResponse.ok || !pipelineResponse.ok || !responsesResponse.ok || !consentsResponse.ok || !templatesResponse.ok || !enrichmentResponse.ok) {
        throw new Error('API indisponível');
      }

      const [qualifiedLeads, queuedLeads, websiteResults, contactResults, decisionResults, sourceStatus, pipelineResults, responseResults, consentResults, templateResults, enrichmentResults] = await Promise.all([
        leadsResponse.json(),
        queueResponse.json(),
        websiteResponse.json(),
        contactResponse.json(),
        decisionsResponse.json(),
        sourcesResponse.json(),
        pipelineResponse.json(),
        responsesResponse.json(),
        consentsResponse.json(),
        templatesResponse.json(),
        enrichmentResponse.json(),
      ]);

      setLeads(qualifiedLeads);
      setPreviewQueue(queuedLeads);
      setWebsitePresence(websiteResults);
      setContactOperations(contactResults);
      setHumanDecisions(decisionResults);
      setRealSourceStatus(sourceStatus);
      setCommercialPipeline(pipelineResults);
      setCommercialResponses(responseResults);
      setCommunicationConsents(consentResults);
      setCommercialTemplates(templateResults);
      setEnrichments(enrichmentResults);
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
      commercialPipeline,
      commercialResponses,
      communicationConsents,
      commercialTemplates,
      humanDecisions,
      realSourceStatus,
      enrichments,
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

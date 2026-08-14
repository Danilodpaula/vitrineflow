import { useState } from 'react';
import { useApi } from '../../shared/api/ApiContext';

export type RealSourceStatus = {
  enabled: boolean;
  cnpjOpenDataReady: boolean;
  openStreetMapReady: boolean;
  licensedSearchReady: boolean;
  licensedSearchProvider: string;
  googlePlacesReady: boolean;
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

type GooglePlaceCandidate = {
  placeId: string;
  displayName: string;
  formattedAddress: string;
  websiteUri: string | null;
  googleMapsUri: string;
  businessStatus: string;
  identityConfidence: 'high' | 'medium' | 'low';
  nameSimilarity: number;
};

export function SourceDiscoveryPanel({ status }: { status: RealSourceStatus }) {
  const apiFetch = useApi();
  const [businessName, setBusinessName] = useState('');
  const [city, setCity] = useState('Manaus');
  const [state, setState] = useState('AM');
  const [osmCandidates, setOsmCandidates] = useState<OpenStreetMapCandidate[]>([]);
  const [domainCandidates, setDomainCandidates] = useState<DomainCandidate[]>([]);
  const [googleCandidates, setGoogleCandidates] = useState<GooglePlaceCandidate[]>([]);
  const [searching, setSearching] = useState<'osm' | 'domains' | 'google' | null>(null);
  const [feedback, setFeedback] = useState('');

  async function search(kind: 'osm' | 'domains' | 'google') {
    if (!businessName.trim() || !city.trim() || state.trim().length !== 2) {
      setFeedback('Informe nome do negócio, cidade e UF com duas letras.');
      return;
    }

    setSearching(kind);
    setFeedback('');
    try {
      const path = kind === 'osm'
        ? '/sources/openstreetmap/search'
        : kind === 'google'
          ? '/sources/google-places/match'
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
      } else if (kind === 'google') {
        setGoogleCandidates(result.candidates ?? []);
        setFeedback('Google Places consultado ao vivo. O conteúdo retornado não foi persistido.');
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
        <SourceStatus label="Google Places" ready={status.googlePlacesReady} note="Correspondência ao vivo" />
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
              className="button button--secondary"
              type="button"
              disabled={!status.googlePlacesReady || searching !== null}
              onClick={() => void search('google')}
            >
              {searching === 'google' ? 'Comparando…' : 'Comparar no Google Places'}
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

          {(osmCandidates.length > 0 || domainCandidates.length > 0 || googleCandidates.length > 0) && (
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

              {googleCandidates.length > 0 && (
                <div className="source-result-group">
                  <h3>Correspondências ao vivo no Google Places</h3>
                  <ul>
                    {googleCandidates.map((candidate) => (
                      <li key={candidate.placeId}>
                        <div>
                          <strong>{candidate.displayName}</strong>
                          <span>
                            {candidate.formattedAddress || 'Endereço não informado'}
                            {' · confiança '}{candidate.identityConfidence}
                          </span>
                        </div>
                        <a href={candidate.googleMapsUri} target="_blank" rel="noreferrer">Ver no Google Maps</a>
                      </li>
                    ))}
                  </ul>
                  <p className="source-attribution">
                    Google Maps · consulta transitória; somente o identificador e a avaliação de correspondência podem compor a auditoria.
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

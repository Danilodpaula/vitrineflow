import { useMemo } from 'react';
import { CollectionState } from '../../shared/ui/CollectionState';
import { CollectionToolbar, matchesCollectionSearch } from '../../shared/ui/CollectionToolbar';
import { useCollectionControls } from '../../shared/ui/useCollectionControls';
import { PageHeader } from '../dashboard/PageHeader';
import { useDashboardData } from '../dashboard/DashboardDataContext';
import { ContactOperationsCard, SuppressionList } from './ContactOperationsCard';
import { CommercialPipelinePanel, CommercialTemplateLibrary } from './CommercialOperationsPanel';

export function RelationshipsPage({ authenticatedUser }: { authenticatedUser: string }) {
  const {
    contactOperations,
    commercialPipeline,
    commercialResponses,
    communicationConsents,
    commercialTemplates,
    humanDecisions,
    loadData,
    loadState,
  } = useDashboardData();
  const controls = useCollectionControls();
  const contactAuthorized = (businessId: string) => humanDecisions.businesses
    .find((business) => business.businessId === businessId)
    ?.decisions.find((decision) => decision.actionType === 'contact')?.decision === 'approved';
  const commercialStatus = (businessId: string) => commercialPipeline.businesses
    .find((business) => business.businessId === businessId)?.currentStatus ?? null;
  const consentsFor = (businessId: string) => communicationConsents.businesses
    .find((business) => business.businessId === businessId) ?? {
      businessId,
      active: [],
      history: [],
    };
  const filteredBusinesses = useMemo(() => contactOperations.businesses.filter((item) => {
    if (!matchesCollectionSearch(controls.search, [item.businessName, item.segment, item.city, item.state])) return false;
    const authorized = contactAuthorized(item.businessId);
    if (controls.filter === 'attention') return item.isBlocked || !authorized;
    if (controls.filter === 'authorized') return !item.isBlocked && authorized;
    if (controls.filter === 'history') return item.contacts.length > 0;
    if (controls.filter === 'without_history') return item.contacts.length === 0;
    if (controls.filter === 'blocked') return item.isBlocked;
    return true;
  }).sort((left, right) => {
    if (controls.sort === 'latest') {
      const latest = (item: typeof left) => Math.max(0, ...item.contacts.map((contact) => Date.parse(contact.occurredAt)));
      return latest(right) - latest(left);
    }
    if (controls.sort === 'history') return right.contacts.length - left.contacts.length;
    if (controls.sort === 'name') return left.businessName.localeCompare(right.businessName, 'pt-BR');
    const weight = (item: typeof left) => item.isBlocked ? 3 : contactAuthorized(item.businessId) ? 1 : 2;
    return weight(right) - weight(left);
  }), [contactOperations.businesses, controls.filter, controls.search, controls.sort, humanDecisions.businesses]);

  return (
    <>
      <PageHeader
        current="Relacionamento"
        title="Histórico e proteção operacional"
        description="Registre interações e proteja negócios que não podem ser contatados."
        action={<button className="button button--secondary" type="button" onClick={() => void loadData()}>Atualizar histórico</button>}
      />
      <section className="content-section section-intro" aria-labelledby="contacts-title">
        <div className="section-heading">
          <div>
            <p className="eyebrow eyebrow--dark">Relacionamento</p>
            <h2 id="contacts-title">Operações de contato</h2>
          </div>
          <p>Registre interações sem disparar mensagens e interrompa toda a operação quando um negócio não puder ser contatado.</p>
        </div>

        <CommercialPipelinePanel
          businesses={contactOperations.businesses}
          pipeline={commercialPipeline}
          responses={commercialResponses}
          onChanged={loadData}
        />

        <CommercialTemplateLibrary
          templates={commercialTemplates}
          businesses={contactOperations.businesses}
          pipeline={commercialPipeline}
          senderName={authenticatedUser}
          onChanged={loadData}
        />

        <CollectionToolbar
          search={controls.search}
          onSearchChange={controls.setSearch}
          filter={controls.filter}
          onFilterChange={controls.setFilter}
          filterOptions={[
            { value: 'all', label: 'Todos os negócios' },
            { value: 'attention', label: 'Exigem atenção' },
            { value: 'authorized', label: 'Contato autorizado' },
            { value: 'history', label: 'Com histórico' },
            { value: 'without_history', label: 'Sem histórico' },
            { value: 'blocked', label: 'Contato bloqueado' },
          ]}
          sort={controls.sort}
          onSortChange={controls.setSort}
          sortOptions={[
            { value: 'relevance', label: 'Mais críticos primeiro' },
            { value: 'latest', label: 'Contato mais recente' },
            { value: 'history', label: 'Mais interações' },
            { value: 'name', label: 'Nome do negócio' },
          ]}
          resultCount={filteredBusinesses.length}
          totalCount={contactOperations.businesses.length}
          onClear={controls.clear}
          hasActiveControls={controls.hasActiveControls}
        />

        <div className="contact-operations-list">
          {filteredBusinesses.map((item, index) => {
            return (
              <ContactOperationsCard
                key={item.businessId}
                item={item}
                contactAuthorized={contactAuthorized(item.businessId)}
                commercialStatus={commercialStatus(item.businessId)}
                consents={consentsFor(item.businessId)}
                onChanged={loadData}
                initiallyOpen={index === 0}
              />
            );
          })}
          {loadState === 'loading' && contactOperations.businesses.length === 0 && (
            <CollectionState kind="loading" title="Carregando relacionamentos" description="Buscando histórico, autorizações e bloqueios." />
          )}
          {loadState === 'unavailable' && (
            <CollectionState kind="error" title="Não foi possível carregar os relacionamentos" description="Verifique a conexão com a API e tente novamente." onRetry={() => void loadData()} />
          )}
          {loadState === 'connected' && contactOperations.businesses.length === 0 && (
            <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>Nenhum relacionamento para acompanhar</strong><p>Os negócios importados aparecerão aqui.</p></div></div>
          )}
          {loadState === 'connected' && contactOperations.businesses.length > 0 && filteredBusinesses.length === 0 && (
            <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>Nenhum resultado para estes filtros</strong><p>Ajuste a busca ou selecione outro nível de relevância.</p></div></div>
          )}
        </div>

        <SuppressionList entries={contactOperations.suppressionList} />
      </section>
    </>
  );
}

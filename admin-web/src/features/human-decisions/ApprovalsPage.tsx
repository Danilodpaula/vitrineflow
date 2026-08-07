import { useMemo } from 'react';
import { CollectionState } from '../../shared/ui/CollectionState';
import { CollectionToolbar, matchesCollectionSearch } from '../../shared/ui/CollectionToolbar';
import { useCollectionControls } from '../../shared/ui/useCollectionControls';
import { PageHeader } from '../dashboard/PageHeader';
import { useDashboardData } from '../dashboard/DashboardDataContext';
import { HumanDecisionCard } from './HumanDecisionCard';

export function ApprovalsPage() {
  const { humanDecisions, loadData, loadState } = useDashboardData();
  const controls = useCollectionControls();
  const filteredBusinesses = useMemo(() => humanDecisions.businesses.filter((item) => {
    if (!matchesCollectionSearch(controls.search, [item.businessName, item.segment, item.city, item.state])) return false;
    const latestStates = humanDecisions.requiredActions.map((action) =>
      item.decisions.find((decision) => decision.actionType === action)?.decision ?? 'pending');
    if (controls.filter === 'attention') return item.isBlocked || latestStates.some((state) => state !== 'approved');
    if (controls.filter === 'pending') return latestStates.includes('pending');
    if (controls.filter === 'rejected') return latestStates.includes('rejected');
    if (controls.filter === 'approved') return !item.isBlocked && latestStates.every((state) => state === 'approved');
    if (controls.filter === 'blocked') return item.isBlocked;
    return true;
  }).sort((left, right) => {
    const states = (item: typeof left) => humanDecisions.requiredActions.map((action) =>
      item.decisions.find((decision) => decision.actionType === action)?.decision ?? 'pending');
    if (controls.sort === 'latest') {
      const latest = (item: typeof left) => Math.max(0, ...item.decisions.map((decision) => Date.parse(decision.decidedAt)));
      return latest(right) - latest(left);
    }
    if (controls.sort === 'progress') {
      const approved = (item: typeof left) => states(item).filter((state) => state === 'approved').length;
      return approved(right) - approved(left);
    }
    if (controls.sort === 'name') return left.businessName.localeCompare(right.businessName, 'pt-BR');
    const weight = (item: typeof left) => {
      const current = states(item);
      if (item.isBlocked) return 5;
      if (current.includes('rejected')) return 4;
      if (current.includes('pending')) return 3;
      if (current.includes('deferred')) return 2;
      return 1;
    };
    return weight(right) - weight(left);
  }), [controls.filter, controls.search, controls.sort, humanDecisions]);

  return (
    <>
      <PageHeader
        current="Aprovações"
        title="Aprovações antes da ação"
        description="Controle contato, proposta, publicação e cobrança com decisões humanas rastreáveis."
        action={<button className="button button--secondary" type="button" onClick={() => void loadData()}>Atualizar decisões</button>}
      />
      <section className="content-section section-intro" aria-labelledby="human-decisions-title">
        <div className="section-heading">
          <div>
            <p className="eyebrow eyebrow--dark">Controle humano</p>
            <h2 id="human-decisions-title">Negócios aguardando decisão</h2>
          </div>
          <p>Cada decisão é permanente no histórico. A aprovação mais recente controla as ações externas do negócio.</p>
        </div>

        <CollectionToolbar
          search={controls.search}
          onSearchChange={controls.setSearch}
          filter={controls.filter}
          onFilterChange={controls.setFilter}
          filterOptions={[
            { value: 'all', label: 'Todos os negócios' },
            { value: 'attention', label: 'Exigem atenção' },
            { value: 'pending', label: 'Com ações pendentes' },
            { value: 'rejected', label: 'Com ações recusadas' },
            { value: 'approved', label: 'Totalmente aprovados' },
            { value: 'blocked', label: 'Operação bloqueada' },
          ]}
          sort={controls.sort}
          onSortChange={controls.setSort}
          sortOptions={[
            { value: 'relevance', label: 'Mais críticas primeiro' },
            { value: 'latest', label: 'Decisão mais recente' },
            { value: 'progress', label: 'Maior progresso' },
            { value: 'name', label: 'Nome do negócio' },
          ]}
          resultCount={filteredBusinesses.length}
          totalCount={humanDecisions.businesses.length}
          onClear={controls.clear}
          hasActiveControls={controls.hasActiveControls}
        />

        <div className="human-decision-list">
          {filteredBusinesses.map((item, index) => (
            <HumanDecisionCard
              key={item.businessId}
              item={item}
              requiredActions={humanDecisions.requiredActions}
              onChanged={loadData}
              initiallyOpen={index === 0}
            />
          ))}
          {loadState === 'loading' && humanDecisions.businesses.length === 0 && (
            <CollectionState kind="loading" title="Carregando aprovações" description="Buscando decisões e pendências operacionais." />
          )}
          {loadState === 'unavailable' && (
            <CollectionState kind="error" title="Não foi possível carregar as aprovações" description="Verifique a conexão com a API e tente novamente." onRetry={() => void loadData()} />
          )}
          {loadState === 'connected' && humanDecisions.businesses.length === 0 && (
            <EmptyState title="Nenhum negócio aguardando decisão" description="Os negócios importados aparecerão aqui." />
          )}
          {loadState === 'connected' && humanDecisions.businesses.length > 0 && filteredBusinesses.length === 0 && (
            <EmptyState title="Nenhum resultado para estes filtros" description="Ajuste a busca ou selecione outro nível de relevância." />
          )}
        </div>
      </section>
    </>
  );
}

function EmptyState({ title, description }: { title: string; description: string }) {
  return <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>{title}</strong><p>{description}</p></div></div>;
}

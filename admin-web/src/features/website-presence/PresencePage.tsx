import { useMemo } from 'react';
import { CollectionState } from '../../shared/ui/CollectionState';
import { CollectionToolbar, matchesCollectionSearch } from '../../shared/ui/CollectionToolbar';
import { useCollectionControls } from '../../shared/ui/useCollectionControls';
import { PageHeader } from '../dashboard/PageHeader';
import { useDashboardData } from '../dashboard/DashboardDataContext';
import { WebsitePresenceCard } from './WebsitePresenceCard';

export function PresencePage() {
  const { loadData, loadState, websitePresence } = useDashboardData();
  const controls = useCollectionControls();
  const filteredPresence = useMemo(() => websitePresence.filter((item) => {
    if (!matchesCollectionSearch(controls.search, [item.businessName, item.websiteUrl, item.finalUrl])) return false;
    if (controls.filter === 'attention') return item.status !== 'verified' || ['not_checked', 'needs_attention', 'critical'].includes(item.qualityStatus);
    if (controls.filter === 'critical') return ['failed', 'unavailable'].includes(item.status) || item.qualityStatus === 'critical';
    if (controls.filter === 'verified') return item.status === 'verified';
    if (controls.filter === 'good') return item.status === 'verified' && item.qualityStatus === 'good';
    if (controls.filter === 'unchecked') return item.checkedAt === null;
    return true;
  }).sort((left, right) => {
    if (controls.sort === 'latest') return Date.parse(right.checkedAt ?? '1970-01-01') - Date.parse(left.checkedAt ?? '1970-01-01');
    if (controls.sort === 'quality') return (right.qualityScore ?? -1) - (left.qualityScore ?? -1);
    if (controls.sort === 'name') return left.businessName.localeCompare(right.businessName, 'pt-BR');
    const weight = (item: typeof left) => {
      if (['failed', 'unavailable'].includes(item.status)) return 5;
      if (item.qualityStatus === 'critical') return 4;
      if (item.checkedAt === null || item.status === 'pending') return 3;
      if (item.qualityStatus === 'needs_attention') return 2;
      return 1;
    };
    return weight(right) - weight(left);
  }), [controls.filter, controls.search, controls.sort, websitePresence]);

  return (
    <>
      <PageHeader
        current="Presença digital"
        title="Evidências do website"
        description="Verifique disponibilidade, experiência móvel e sinais técnicos dos sites cadastrados."
        action={<button className="button button--secondary" type="button" onClick={() => void loadData()}>Atualizar evidências</button>}
      />
      <section className="content-section section-intro" aria-labelledby="presence-title">
        <div className="section-heading">
          <div>
            <p className="eyebrow eyebrow--dark">Presença digital</p>
            <h2 id="presence-title">Verificações recentes</h2>
          </div>
          <p>Uma amostra limitada do HTML confirma disponibilidade e organiza sinais técnicos sem acessar redes privadas.</p>
        </div>

        <CollectionToolbar
          search={controls.search}
          onSearchChange={controls.setSearch}
          filter={controls.filter}
          onFilterChange={controls.setFilter}
          filterOptions={[
            { value: 'all', label: 'Todos os negócios' },
            { value: 'attention', label: 'Exigem atenção' },
            { value: 'critical', label: 'Estado crítico ou falha' },
            { value: 'verified', label: 'Website verificado' },
            { value: 'good', label: 'Boa qualidade técnica' },
            { value: 'unchecked', label: 'Ainda não verificados' },
          ]}
          sort={controls.sort}
          onSortChange={controls.setSort}
          sortOptions={[
            { value: 'relevance', label: 'Mais críticos primeiro' },
            { value: 'latest', label: 'Verificação mais recente' },
            { value: 'quality', label: 'Maior nota técnica' },
            { value: 'name', label: 'Nome do negócio' },
          ]}
          resultCount={filteredPresence.length}
          totalCount={websitePresence.length}
          onClear={controls.clear}
          hasActiveControls={controls.hasActiveControls}
          searchPlaceholder="Buscar por negócio ou domínio"
        />

        <div className="presence-list">
          {filteredPresence.map((item, index) => <WebsitePresenceCard key={item.businessId} item={item} onChecked={loadData} initiallyOpen={index === 0} />)}
          {loadState === 'loading' && websitePresence.length === 0 && (
            <CollectionState kind="loading" title="Carregando presença digital" description="Buscando verificações e diagnósticos técnicos." />
          )}
          {loadState === 'unavailable' && (
            <CollectionState kind="error" title="Não foi possível carregar a presença digital" description="Verifique a conexão com a API e tente novamente." onRetry={() => void loadData()} />
          )}
          {loadState === 'connected' && websitePresence.length === 0 && (
            <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>Nenhum negócio para verificar</strong><p>Os registros importados aparecerão aqui.</p></div></div>
          )}
          {loadState === 'connected' && websitePresence.length > 0 && filteredPresence.length === 0 && (
            <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>Nenhum resultado para estes filtros</strong><p>Ajuste a busca ou selecione outro nível de relevância.</p></div></div>
          )}
        </div>
      </section>
    </>
  );
}

import { useMemo } from 'react';
import { CollectionState } from '../../shared/ui/CollectionState';
import { CollectionToolbar, matchesCollectionSearch } from '../../shared/ui/CollectionToolbar';
import { useCollectionControls } from '../../shared/ui/useCollectionControls';
import { PageHeader } from '../dashboard/PageHeader';
import { useDashboardData } from '../dashboard/DashboardDataContext';
import { LeadCard } from './LeadCard';

export function OpportunitiesPage() {
  const { leads, loadData, loadState } = useDashboardData();
  const controls = useCollectionControls();
  const filteredLeads = useMemo(() => leads.filter((lead) => {
    if (!matchesCollectionSearch(controls.search, [lead.businessName, lead.segment, lead.city, lead.state, lead.sourceName])) return false;
    if (controls.filter === 'high') return lead.decision.priority === 'high';
    if (controls.filter === 'review') return lead.decision.requiresHumanReview && !lead.review;
    if (controls.filter === 'preview') return lead.decision.canEnterPreviewQueue;
    if (controls.filter === 'reviewed') return lead.review !== null;
    if (controls.filter === 'blocked') return lead.decision.priority === 'blocked';
    if (controls.filter === 'archive') return lead.decision.priority === 'archive';
    return true;
  }).sort((left, right) => {
    if (controls.sort === 'score') return right.finalScore - left.finalScore;
    if (controls.sort === 'latest') return Date.parse(right.evaluatedAt) - Date.parse(left.evaluatedAt);
    if (controls.sort === 'name') return left.businessName.localeCompare(right.businessName, 'pt-BR');
    const weights: Record<string, number> = { high: 5, manual_review: 4, blocked: 3, archive: 1 };
    return (weights[right.decision.priority] ?? 2) - (weights[left.decision.priority] ?? 2) || right.finalScore - left.finalScore;
  }), [controls.filter, controls.search, controls.sort, leads]);

  return (
    <>
      <PageHeader
        current="Oportunidades"
        title="Leitura detalhada"
        description="Avalie pontuação, justificativas e sinais com transparência e rastreabilidade."
        action={<button className="button button--secondary" type="button" onClick={() => void loadData()}>Atualizar análise</button>}
      />
      <section className="content-section section-intro" aria-labelledby="opportunities-title">
        <div className="section-heading">
          <div>
            <p className="eyebrow eyebrow--dark">Oportunidades</p>
            <h2 id="opportunities-title">Negócios qualificados</h2>
          </div>
          <p>Pontuação, justificativas e sinais organizados para uma avaliação transparente e rastreável.</p>
        </div>

        <CollectionToolbar
          search={controls.search}
          onSearchChange={controls.setSearch}
          filter={controls.filter}
          onFilterChange={controls.setFilter}
          filterOptions={[
            { value: 'all', label: 'Todas as oportunidades' },
            { value: 'high', label: 'Alta prioridade' },
            { value: 'review', label: 'Aguardam revisão' },
            { value: 'preview', label: 'Elegíveis para preview' },
            { value: 'reviewed', label: 'Já revisadas' },
            { value: 'blocked', label: 'Bloqueadas' },
            { value: 'archive', label: 'Arquivadas' },
          ]}
          sort={controls.sort}
          onSortChange={controls.setSort}
          sortOptions={[
            { value: 'relevance', label: 'Mais relevantes primeiro' },
            { value: 'score', label: 'Maior score' },
            { value: 'latest', label: 'Avaliação mais recente' },
            { value: 'name', label: 'Nome do negócio' },
          ]}
          resultCount={filteredLeads.length}
          totalCount={leads.length}
          onClear={controls.clear}
          hasActiveControls={controls.hasActiveControls}
          searchPlaceholder="Buscar por negócio, segmento, fonte ou localidade"
        />

        <div className="lead-list">
          {filteredLeads.map((lead, index) => <LeadCard key={lead.leadId} lead={lead} initiallyOpen={index === 0} onReviewed={loadData} />)}
          {loadState === 'loading' && leads.length === 0 && (
            <CollectionState kind="loading" title="Preparando a análise" description="Buscando oportunidades e evidências." />
          )}
          {loadState === 'connected' && leads.length > 0 && filteredLeads.length === 0 && (
            <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>Nenhuma oportunidade para estes filtros</strong><p>Ajuste a busca ou selecione outro nível de relevância.</p></div></div>
          )}
          {loadState === 'connected' && leads.length === 0 && (
            <div className="empty-state"><span className="empty-state-mark" aria-hidden="true" /><div><strong>Nenhuma oportunidade por enquanto</strong><p>Novos leads qualificados aparecerão aqui.</p></div></div>
          )}
          {loadState === 'unavailable' && (
            <CollectionState kind="error" title="Não foi possível acessar os dados" description="Verifique a conexão com a API e tente novamente." onRetry={() => void loadData()} />
          )}
        </div>
      </section>
    </>
  );
}

export type FilterOption = {
  value: string;
  label: string;
};

export function CollectionToolbar({
  search,
  onSearchChange,
  filter,
  onFilterChange,
  filterOptions,
  sort,
  onSortChange,
  sortOptions,
  resultCount,
  totalCount,
  onClear,
  hasActiveControls,
  searchPlaceholder = 'Buscar por nome, segmento ou localidade',
}: {
  search: string;
  onSearchChange: (value: string) => void;
  filter: string;
  onFilterChange: (value: string) => void;
  filterOptions: FilterOption[];
  sort: string;
  onSortChange: (value: string) => void;
  sortOptions: FilterOption[];
  resultCount: number;
  totalCount: number;
  onClear: () => void;
  hasActiveControls: boolean;
  searchPlaceholder?: string;
}) {
  return (
    <div className="collection-toolbar" aria-label="Filtros da lista">
      <label className="collection-toolbar__search">
        <span>Buscar</span>
        <input
          data-collection-search
          type="search"
          value={search}
          onChange={(event) => onSearchChange(event.target.value)}
          placeholder={searchPlaceholder}
        />
      </label>
      <label className="collection-toolbar__filter">
        <span>Situação</span>
        <select value={filter} onChange={(event) => onFilterChange(event.target.value)}>
          {filterOptions.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}
        </select>
      </label>
      <label className="collection-toolbar__sort">
        <span>Ordenar por</span>
        <select value={sort} onChange={(event) => onSortChange(event.target.value)}>
          {sortOptions.map((option) => <option key={option.value} value={option.value}>{option.label}</option>)}
        </select>
      </label>
      <div className="collection-toolbar__summary">
        <p className="collection-toolbar__count" role="status" aria-live="polite">
          {resultCount === totalCount
            ? `${totalCount} ${totalCount === 1 ? 'negócio' : 'negócios'}`
            : `${resultCount} de ${totalCount} negócios`}
        </p>
        {hasActiveControls && <button className="collection-toolbar__clear" type="button" onClick={onClear}>Limpar</button>}
      </div>
    </div>
  );
}

export function matchesCollectionSearch(query: string, values: Array<string | null | undefined>) {
  const normalizedQuery = normalize(query);
  if (!normalizedQuery) return true;
  return normalize(values.filter(Boolean).join(' ')).includes(normalizedQuery);
}

function normalize(value: string) {
  return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLocaleLowerCase('pt-BR').trim();
}

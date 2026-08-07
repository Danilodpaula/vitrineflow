import { useCallback } from 'react';
import { useSearchParams } from 'react-router-dom';

export function useCollectionControls({
  defaultFilter = 'all',
  defaultSort = 'relevance',
}: {
  defaultFilter?: string;
  defaultSort?: string;
} = {}) {
  const [params, setParams] = useSearchParams();
  const search = params.get('q') ?? '';
  const filter = params.get('status') ?? defaultFilter;
  const sort = params.get('sort') ?? defaultSort;

  const update = useCallback((key: string, value: string, defaultValue = '') => {
    setParams((current) => {
      const next = new URLSearchParams(current);
      if (!value || value === defaultValue) next.delete(key);
      else next.set(key, value);
      return next;
    }, { replace: true });
  }, [setParams]);

  const clear = useCallback(() => {
    setParams((current) => {
      const next = new URLSearchParams(current);
      next.delete('q');
      next.delete('status');
      next.delete('sort');
      return next;
    }, { replace: true });
  }, [setParams]);

  return {
    search,
    filter,
    sort,
    setSearch: (value: string) => update('q', value),
    setFilter: (value: string) => update('status', value, defaultFilter),
    setSort: (value: string) => update('sort', value, defaultSort),
    clear,
    hasActiveControls: Boolean(search || filter !== defaultFilter || sort !== defaultSort),
  };
}

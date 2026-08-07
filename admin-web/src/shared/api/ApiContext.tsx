import { createContext, useContext, type ReactNode } from 'react';

export type ApiFetch = (path: string, init?: RequestInit) => Promise<Response>;

const ApiContext = createContext<ApiFetch | null>(null);

export function ApiProvider({ children, value }: { children: ReactNode; value: ApiFetch }) {
  return <ApiContext.Provider value={value}>{children}</ApiContext.Provider>;
}

export function useApi() {
  const apiFetch = useContext(ApiContext);
  if (!apiFetch) {
    throw new Error('A API autenticada não está disponível neste contexto.');
  }

  return apiFetch;
}

import React, { useCallback, useEffect, useState } from 'react';
import type { ApiFetch } from '../../shared/api/ApiContext';
import { Brand } from '../../shared/ui/Brand';

const apiUrl = import.meta.env.VITE_API_URL ?? '/api';

export type AuthState = 'checking' | 'authenticated' | 'anonymous' | 'unconfigured';

type AdminSession = {
  authenticated: boolean;
  user: string | null;
  csrfToken: string;
  authenticationConfigured: boolean;
};

export function useAdminSession() {
  const [authState, setAuthState] = useState<AuthState>('checking');
  const [adminUser, setAdminUser] = useState<string | null>(null);
  const [csrfToken, setCsrfToken] = useState('');

  const refreshSession = useCallback(async () => {
    try {
      const response = await fetch(`${apiUrl}/auth/session`, {
        credentials: 'include',
        headers: { Accept: 'application/json' },
      });
      if (!response.ok) {
        throw new Error('Sessão indisponível');
      }

      const session = await response.json() as AdminSession;
      setCsrfToken(session.csrfToken);
      setAdminUser(session.user);
      setAuthState(
        !session.authenticationConfigured
          ? 'unconfigured'
          : session.authenticated
            ? 'authenticated'
            : 'anonymous',
      );
    } catch {
      setAdminUser(null);
      setAuthState('anonymous');
    }
  }, []);

  const apiFetch = useCallback<ApiFetch>(async (path, init = {}) => {
    const method = (init.method ?? 'GET').toUpperCase();
    const headers = new Headers(init.headers);
    if (!['GET', 'HEAD', 'OPTIONS', 'TRACE'].includes(method) && csrfToken) {
      headers.set('X-VitrineFlow-CSRF', csrfToken);
    }

    const response = await fetch(`${apiUrl}${path}`, {
      ...init,
      credentials: 'include',
      headers,
    });
    if (response.status === 401) {
      setAdminUser(null);
      setAuthState('anonymous');
    }

    return response;
  }, [csrfToken]);

  useEffect(() => {
    void refreshSession();
  }, [refreshSession]);

  const logout = useCallback(async () => {
    await apiFetch('/auth/logout', { method: 'POST' });
    await refreshSession();
  }, [apiFetch, refreshSession]);

  return { adminUser, apiFetch, authState, csrfToken, logout, refreshSession };
}

export function AuthLoading() {
  return (
    <main className="auth-shell auth-shell--loading">
      <div className="auth-loading" role="status" aria-live="polite">
        <Brand />
        <span className="auth-loading__indicator" aria-hidden="true" />
        <p>Verificando a sessão protegida…</p>
      </div>
    </main>
  );
}

export function LoginScreen({
  configured,
  csrfToken,
  onAuthenticated,
}: {
  configured: boolean;
  csrfToken: string;
  onAuthenticated: () => Promise<void>;
}) {
  const [username, setUsername] = useState('danilo');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [feedback, setFeedback] = useState('');

  async function login(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSubmitting(true);
    setFeedback('');

    try {
      const response = await fetch(`${apiUrl}/auth/login`, {
        method: 'POST',
        credentials: 'include',
        headers: {
          'Content-Type': 'application/json',
          'X-VitrineFlow-CSRF': csrfToken,
        },
        body: JSON.stringify({ username, password }),
      });

      if (!response.ok) {
        const problem = await response.json().catch(() => null);
        const fallback = response.status === 429
          ? 'Muitas tentativas. Aguarde cinco minutos antes de tentar novamente.'
          : response.status === 503
            ? 'A autenticação ainda não foi configurada no servidor.'
            : 'Usuário ou senha inválidos.';
        throw new Error(problem?.message ?? problem?.title ?? fallback);
      }

      setPassword('');
      await onAuthenticated();
    } catch (error) {
      setFeedback(error instanceof Error ? error.message : 'Não foi possível entrar no painel.');
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <main className="auth-shell">
      <div className="auth-layout">
        <section className="auth-story" aria-labelledby="auth-title">
          <Brand />
          <p className="eyebrow">Painel interno protegido</p>
          <h1 id="auth-title">Decisões comerciais ficam entre pessoas autorizadas.</h1>
          <p>Entre para acessar oportunidades, históricos, previews e aprovações humanas.</p>
        </section>

        <section className="auth-card" aria-labelledby="login-title">
          <p className="eyebrow eyebrow--dark">Acesso administrativo</p>
          <h2 id="login-title">Entrar no painel</h2>
          {!configured ? (
            <div className="auth-setup" role="alert">
              <strong>Autenticação ainda não configurada</strong>
              <p>Defina <code>ADMIN_PASSWORD</code> com pelo menos 16 caracteres e reinicie o backend.</p>
            </div>
          ) : (
            <form className="auth-form" onSubmit={login}>
              <label className="auth-field">
                <span>Usuário</span>
                <input
                  type="text"
                  value={username}
                  onChange={(event) => setUsername(event.target.value)}
                  autoComplete="username"
                  required
                />
              </label>
              <label className="auth-field">
                <span>Senha</span>
                <input
                  type="password"
                  value={password}
                  onChange={(event) => setPassword(event.target.value)}
                  autoComplete="current-password"
                  required
                />
              </label>
              <button className="button button--primary auth-submit" type="submit" disabled={submitting}>
                {submitting ? 'Entrando…' : 'Entrar com segurança'}
              </button>
              <p className="auth-feedback" role="alert" aria-live="polite">{feedback}</p>
            </form>
          )}
          <p className="auth-privacy">A sessão expira automaticamente e a senha não é armazenada no navegador.</p>
        </section>
      </div>
    </main>
  );
}

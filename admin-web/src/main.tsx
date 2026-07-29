import React, { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';

const apiUrl = import.meta.env.VITE_API_URL ?? 'http://localhost:8080';

function App() {
  const [status, setStatus] = useState('Verificando...');

  useEffect(() => {
    fetch(`${apiUrl}/health`)
      .then((response) => {
        if (!response.ok) throw new Error('API indisponível');
        return response.json();
      })
      .then(() => setStatus('API conectada'))
      .catch(() => setStatus('API indisponível'));
  }, []);

  return (
    <main style={{ fontFamily: 'Inter, system-ui, sans-serif', maxWidth: 960, margin: '0 auto', padding: '64px 24px' }}>
      <p style={{ textTransform: 'uppercase', letterSpacing: 2, fontWeight: 700 }}>VitrineFlow</p>
      <h1 style={{ fontSize: 48, marginBottom: 12 }}>Painel administrativo</h1>
      <p style={{ fontSize: 18, color: '#4b5563' }}>
        Fundação local ativa. As telas de oportunidades e aprovações serão adicionadas nas próximas etapas.
      </p>
      <section style={{ marginTop: 40, padding: 24, border: '1px solid #d1d5db', borderRadius: 16 }}>
        <strong>Status do backend</strong>
        <p>{status}</p>
        <small>{apiUrl}</small>
      </section>
    </main>
  );
}

createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <App />
  </React.StrictMode>,
);

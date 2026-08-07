import React from 'react';
import { createRoot } from 'react-dom/client';
import './earth-tokens.css';
import { App } from './app/App';

createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <App />
  </React.StrictMode>,
);

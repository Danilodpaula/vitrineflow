# Instruções permanentes do VitrineFlow

## Painel da porta 5173

Toda alteração visual ou estrutural em `admin-web` deve obedecer ao Earth Design
System descrito em `design.md` e implementado em
`admin-web/src/earth-tokens.css`.

- Leia `design.md` antes de criar ou alterar interfaces do painel React/Vite.
- Altere cores, espaçamento, tipografia, forma, elevação e movimento primeiro nos
  tokens canônicos; não introduza valores visuais paralelos sem atualizar a
  especificação.
- Preserve o breakpoint estrutural de 780 px, contraste, foco visível, alvos
  interativos mínimos de 44 px e `prefers-reduced-motion`.
- Não reutilize esta identidade no backend, no n8n nem nos templates de sites
  gerados para clientes sem uma instrução explícita.

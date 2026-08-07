export function Brand({ compact = false, linked = false }: { compact?: boolean; linked?: boolean }) {
  const content = (
    <>
      <span className="brand-mark" aria-hidden="true"><span /></span>
      {!compact && <span className="brand-label">VitrineFlow</span>}
    </>
  );

  return linked
    ? <a className="brand" href="#conteudo" aria-label="VitrineFlow — ir para o conteúdo">{content}</a>
    : <div className="brand" aria-label="VitrineFlow">{content}</div>;
}

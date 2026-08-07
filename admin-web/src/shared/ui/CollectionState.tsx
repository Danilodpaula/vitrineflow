export function CollectionState({
  kind,
  title,
  description,
  onRetry,
}: {
  kind: 'loading' | 'error' | 'empty';
  title: string;
  description: string;
  onRetry?: () => void;
}) {
  return (
    <div
      className={`empty-state${kind === 'loading' ? ' empty-state--loading' : ''}${kind === 'error' ? ' empty-state--danger' : ''}`}
      role={kind === 'error' ? 'alert' : 'status'}
    >
      <span className="empty-state-mark" aria-hidden="true">{kind === 'error' ? '!' : ''}</span>
      <div>
        <strong>{title}</strong>
        <p>{description}</p>
        {onRetry && <button className="button button--secondary empty-state__action" type="button" onClick={onRetry}>Tentar novamente</button>}
      </div>
    </div>
  );
}

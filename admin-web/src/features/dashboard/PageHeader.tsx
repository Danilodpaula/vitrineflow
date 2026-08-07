import type { ReactNode } from 'react';
import { CaretRight } from '@phosphor-icons/react';

export function PageHeader({
  current,
  title,
  description,
  action,
}: {
  current: string;
  title: string;
  description: string;
  action?: ReactNode;
}) {
  return (
    <header className="page-header" aria-labelledby="page-title">
      <nav className="breadcrumbs" aria-label="Breadcrumb">
        <span>VitrineFlow</span>
        <CaretRight size={13} aria-hidden="true" />
        <strong>{current}</strong>
      </nav>
      <div className="page-heading">
        <div>
          <h1 id="page-title">{title}</h1>
          <p>{description}</p>
        </div>
        {action}
      </div>
    </header>
  );
}

export function PortalSkeleton() {
  return (
    <main className="portal-main" aria-busy="true" aria-label="正在加载运行状态">
      <section className="metrics-grid" aria-hidden="true">
        {Array.from({ length: 4 }, (_, index) => (
          <div className="metric-card skeleton-panel" key={index}>
            <div className="skeleton skeleton--label" />
            <div className="skeleton skeleton--metric" />
            <div className="skeleton skeleton--copy" />
          </div>
        ))}
      </section>
      <section className="latest-checks-section" aria-hidden="true">
        <div className="skeleton skeleton--section-title" />
        <ol className="latest-check-list skeleton-panel">
          {Array.from({ length: 9 }, (_, index) => (
            <li className="skeleton-history-row" key={index}>
              <div className="skeleton skeleton--copy" />
            </li>
          ))}
        </ol>
      </section>
      <section className="status-history-section" aria-hidden="true">
        <div className="skeleton skeleton--section-title" />
        <div className="status-history-panel skeleton-history-panel">
          <div className="history-bar skeleton-history-bar"><div className="skeleton skeleton--label" /><div className="skeleton skeleton--history-track" /></div>
          <div className="component-history-list">
            {Array.from({ length: 9 }, (_, index) => (
              <div className="skeleton-history-row" key={index}><div className="skeleton skeleton--copy" /></div>
            ))}
          </div>
        </div>
      </section>
    </main>
  );
}

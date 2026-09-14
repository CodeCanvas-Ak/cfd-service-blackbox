export function PortalSkeleton() {
  return (
    <main className="portal-main" aria-busy="true" aria-label="正在加载运行状态">
      <section className="status-hero skeleton-panel">
        <div className="hero-copy skeleton-hero-copy">
          <div className="skeleton skeleton--eyebrow" />
          <div className="skeleton skeleton--label" />
          <div className="skeleton skeleton--title" />
          <div className="skeleton skeleton--copy" />
        </div>
        <div className="freshness-panel skeleton-freshness">
          <div>
            <div className="skeleton skeleton--label" />
            <div className="skeleton skeleton--copy" />
          </div>
          <div>
            <div className="skeleton skeleton--label" />
            <div className="skeleton skeleton--copy" />
          </div>
        </div>
      </section>
      <section className="latest-checks-section" aria-hidden="true">
        <div className="skeleton skeleton--section-title" />
        <div className="latest-check-list skeleton-panel">
          {Array.from({ length: 8 }, (_, index) => (
            <div className="skeleton-history-row" key={index}>
              <div className="skeleton skeleton--copy" />
            </div>
          ))}
        </div>
      </section>
      <section className="metrics-grid" aria-hidden="true">
        {Array.from({ length: 4 }, (_, index) => (
          <div className="metric-card skeleton-panel" key={index}>
            <div className="skeleton skeleton--label" />
            <div className="skeleton skeleton--metric" />
            <div className="skeleton skeleton--copy" />
          </div>
        ))}
      </section>
      <section className="status-history-section" aria-hidden="true">
        <div className="skeleton skeleton--section-title" />
        <div className="status-history-panel skeleton-history-panel">
          <div className="history-bar skeleton-history-bar"><div className="skeleton skeleton--label" /><div className="skeleton skeleton--history-track" /></div>
          <div className="skeleton-history-row"><div className="skeleton skeleton--copy" /></div>
        </div>
      </section>
    </main>
  );
}

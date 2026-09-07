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
      <section className="metrics-grid" aria-hidden="true">
        {Array.from({ length: 4 }, (_, index) => (
          <div className="metric-card skeleton-panel" key={index}>
            <div className="skeleton skeleton--label" />
            <div className="skeleton skeleton--metric" />
            <div className="skeleton skeleton--copy" />
          </div>
        ))}
      </section>
      <section aria-hidden="true">
        <div className="skeleton skeleton--section-title" />
        <div className="checks-grid">
          {Array.from({ length: 7 }, (_, index) => (
            <div className="check-card skeleton-panel" key={index}>
              <div className="skeleton skeleton--label" />
              <div className="skeleton skeleton--copy" />
              <div className="skeleton skeleton--copy-short" />
            </div>
          ))}
        </div>
      </section>
    </main>
  );
}

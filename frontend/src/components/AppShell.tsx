import { useEffect, type ReactNode } from "react";

interface AppShellProps {
  children: ReactNode;
  onRefresh?: () => void;
  refreshing?: boolean;
  lastUpdated?: string;
  activeSection?: string;
  onNavigate?: (section: string) => void;
  onQuickTest?: () => void;
  quickTestDisabled?: boolean;
  quickTestBusy?: boolean;
  quickTestLabel?: string;
}

const links = [["overview", "质量总览"], ["scenarios", "检查场景"], ["schedules", "定时计划"], ["runs", "运行历史"], ["comparison", "回归对比"], ["evidence", "证据索引"]] as const;

export function AppShell({ children, onRefresh, refreshing = false, lastUpdated, activeSection = "overview", onNavigate, onQuickTest, quickTestDisabled = false, quickTestBusy = false, quickTestLabel = "运行一键测试" }: AppShellProps) {
  const activeLabel = links.find(([id]) => id === activeSection)?.[1] || links[0][1];
  useEffect(() => { document.title = `CFD ProofBoard · ${activeLabel}`; }, [activeLabel]);
  return <div className="app-shell"><aside className="sidebar" aria-label="主导航"><div className="brand"><div className="brand-mark" aria-hidden="true">C</div><div><strong>CFD ProofBoard</strong><span>本机验收中心</span></div></div><nav className="nav-list">{links.map(([id, label]) => <a key={id} className={`nav-item ${activeSection === id ? "active" : ""}`} href={`#${id}`} aria-current={activeSection === id ? "page" : undefined} title={label} onClick={onNavigate ? (event) => { event.preventDefault(); onNavigate(id); } : undefined}>{label}</a>)}</nav></aside><div className="content-shell"><header className="topbar"><div><p className="breadcrumb">CFD / ProofBoard / {activeLabel}</p><p className="topbar-caption">证据优先的本机服务验收工作区</p></div><div className="topbar-actions">{onQuickTest ? <button type="button" className="topbar-primary-action" onClick={onQuickTest} disabled={quickTestDisabled} aria-busy={quickTestBusy}>{quickTestLabel}</button> : null}{onRefresh ? <div className="refresh-controls"><button type="button" onClick={onRefresh} disabled={refreshing} aria-busy={refreshing}>{refreshing ? "同步中…" : "刷新数据"}</button>{lastUpdated ? <span className="refresh-feedback neutral" role="status">{lastUpdated}</span> : null}</div> : null}</div></header><main>{children}</main><footer><span>CFD Service Blackbox</span><span>数据来源：当前电脑上的本机服务</span></footer></div></div>;
}

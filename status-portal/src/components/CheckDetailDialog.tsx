import { useCallback, useEffect, useRef, useState } from "react";
import { ChevronDown, RotateCcw, X } from "lucide-react";
import { getCheckDetail, type CheckDetail, type CheckKey } from "../api";
import {
  buildCheckChain,
  CHECK_DESCRIPTIONS,
  CHECK_NAMES,
  checkSourceLabel,
  formatDateTime,
  formatDuration,
} from "../statusPresentation";
import { StateMark } from "./StateMark";

interface CheckDetailDialogProps {
  checkKey: CheckKey;
  onClose: () => void;
}

export function CheckDetailDialog({ checkKey, onClose }: CheckDetailDialogProps) {
  const [detail, setDetail] = useState<CheckDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [requestVersion, setRequestVersion] = useState(0);
  const closeButton = useRef<HTMLButtonElement>(null);

  const retry = useCallback(() => setRequestVersion((version) => version + 1), []);

  useEffect(() => {
    const previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    closeButton.current?.focus();
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") onClose();
    };
    document.body.classList.add("dialog-open");
    document.addEventListener("keydown", onKeyDown);
    return () => {
      document.body.classList.remove("dialog-open");
      document.removeEventListener("keydown", onKeyDown);
      previousFocus?.focus();
    };
  }, [onClose]);

  useEffect(() => {
    const controller = new AbortController();
    setDetail(null);
    setError(null);
    void getCheckDetail(checkKey, controller.signal)
      .then(setDetail)
      .catch((requestError: unknown) => {
        if (requestError instanceof DOMException && requestError.name === "AbortError") return;
        setError(requestError instanceof Error ? requestError.message : "详情暂时无法加载");
      });
    return () => controller.abort();
  }, [checkKey, requestVersion]);

  return (
    <div
      className="dialog-backdrop"
      role="presentation"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose();
      }}
    >
      <section
        aria-labelledby="check-detail-title"
        aria-modal="true"
        className="detail-dialog"
        role="dialog"
      >
        <header className="dialog-header">
          <div>
            <p className="eyebrow">检查详情</p>
            <h2 id="check-detail-title">{CHECK_NAMES[checkKey]}</h2>
            <p className="check-description">{CHECK_DESCRIPTIONS[checkKey]}</p>
          </div>
          <button ref={closeButton} className="icon-button" type="button" onClick={onClose} aria-label="关闭详情">
            <X aria-hidden="true" size={20} />
          </button>
        </header>

        <div className="dialog-body">
          {!detail && !error ? (
            <div className="dialog-loading" aria-busy="true" aria-label="正在加载检查详情">
              <div className="skeleton skeleton--label" />
              <div className="skeleton skeleton--title" />
              <div className="skeleton skeleton--copy" />
              <div className="skeleton skeleton--copy" />
            </div>
          ) : null}

          {error ? (
            <div className="inline-error" role="alert">
              <p>暂时无法查看这项检查的详情。</p>
              <button type="button" className="secondary-button" onClick={retry}>
                <RotateCcw aria-hidden="true" size={16} />
                重新加载
              </button>
            </div>
          ) : null}

          {detail ? (
            <>
              <div className="detail-summary">
                <StateMark state={detail.state} />
                {detail.reason ? <p>{detail.reason}</p> : null}
                <dl className="detail-facts">
                  <div>
                    <dt>检查时间</dt>
                    <dd>{formatDateTime(detail.checked_at_utc)}{checkSourceLabel(detail.source_kind) ? ` · ${checkSourceLabel(detail.source_kind)}` : ""}</dd>
                  </div>
                  <div>
                    <dt>用时</dt>
                    <dd>{formatDuration(detail.duration_ms)}</dd>
                  </div>
                </dl>
              </div>

              <div className="detail-steps">
                <h3>本次检查链路</h3>
                {detail.steps.length === 0 ? (
                  <p className="empty-copy">本次没有可公开的步骤说明。</p>
                ) : (
                  <ol className="check-chain">
                    {buildCheckChain(checkKey, detail.steps).map((item, index) => (
                      <li key={item.label}>
                        <details className="check-chain-item">
                          <summary>
                            <span className="check-chain-index" aria-hidden="true">{index + 1}</span>
                            <span className="check-chain-name">{item.label}</span>
                            <StateMark state={item.state} compact />
                            <ChevronDown className="check-chain-chevron" aria-hidden="true" size={18} />
                          </summary>
                          <div className="check-chain-content">
                            <p>主要检查内容</p>
                            <ul>
                              {item.contents.map((content) => <li key={content}>{content}</li>)}
                            </ul>
                          </div>
                        </details>
                      </li>
                    ))}
                  </ol>
                )}
              </div>
            </>
          ) : null}
        </div>
      </section>
    </div>
  );
}

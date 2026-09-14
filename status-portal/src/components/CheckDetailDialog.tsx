import { useCallback, useEffect, useRef, useState } from "react";
import { RotateCcw, X } from "lucide-react";
import { getCheckDetail, type CheckDetail, type CheckKey } from "../api";
import { CHECK_NAMES, formatDateTime, formatDuration } from "../statusPresentation";
import { HistoryBar } from "./HistoryBar";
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
                    <dd>{formatDateTime(detail.checked_at_utc)}</dd>
                  </div>
                  <div>
                    <dt>用时</dt>
                    <dd>{formatDuration(detail.duration_ms)}</dd>
                  </div>
                </dl>
              </div>

              <div className="detail-history">
                <h3>近 14 天运行情况</h3>
                <HistoryBar days={detail.history_days ?? []} compact label={`${CHECK_NAMES[checkKey]}历史`} />
              </div>

              <div className="detail-steps">
                <h3>测试项与断言</h3>
                {detail.steps.length === 0 ? (
                  <p className="empty-copy">本次没有可公开的步骤说明。</p>
                ) : (
                  <ol>
                    {detail.steps.map((step, index) => (
                      <li key={`${step.name}-${index}`}>
                        <details className="step-details">
                          <summary className="step-heading">
                            <span>{step.name}</span>
                            <StateMark state={step.state} compact />
                          </summary>
                          <p>{step.explanation || "没有可公开的补充说明。"}</p>
                          {(step.assertions ?? []).length > 0 ? (
                            <ul className="assertion-list">
                              {(step.assertions ?? []).map((assertion, assertionIndex) => (
                                <li key={`${assertion.label}-${assertionIndex}`}>
                                  <div className="assertion-heading">
                                    <span>{assertion.label}</span>
                                    <StateMark state={assertion.state} compact />
                                  </div>
                                  <p>{assertion.explanation || "没有可公开的补充说明。"}</p>
                                </li>
                              ))}
                            </ul>
                          ) : null}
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

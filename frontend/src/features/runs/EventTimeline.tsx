import type { BlackboxRunEvent } from "../../api/types";
import { formatDateTime, getStateLabel, normalizeState } from "../../constants/states";
import { StateBadge } from "../../components/StateBadge";

export function EventTimeline({ events }: { events?: BlackboxRunEvent[] }) {
  if (!events?.length) return <p className="muted-note">暂无事件时间线。</p>;

  return <ol className="event-timeline" aria-label="运行事件时间线">
    {events.map((event, index) => {
      const state = normalizeState(event.state);
      return <li key={`${event.timestamp_utc}-${event.type}-${index}`} className="event-timeline-item">
        <span className="event-timeline-marker" aria-hidden="true" />
        <div className="event-timeline-content">
          <div className="event-timeline-head">
            <strong>{event.type || "未命名事件"}</strong>
            {event.state ? <StateBadge state={state} /> : null}
          </div>
          <p>{event.message || event.code || getStateLabel(state)}</p>
          <small>{formatDateTime(event.timestamp_utc)}{event.step_id ? ` · ${event.step_id}` : ""}</small>
        </div>
      </li>;
    })}
  </ol>;
}

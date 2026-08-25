import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { BlackboxRun } from "../../api/types";
import { runFixture } from "../../test/fixtures";
import { EvidenceSummary } from "./EvidenceSummary";

afterEach(cleanup);

describe("EvidenceSummary", () => {
  it("reports incomplete evidence when final.commit is absent", () => {
    const run: BlackboxRun = {
      ...runFixture,
      evidence: {
        result_path: "runtime/run-fixture-001/result.json",
        events_path: "runtime/run-fixture-001/events.jsonl",
      },
      final_commit_id: null,
    };

    render(<EvidenceSummary run={run} />);

    expect(screen.getByLabelText("证据完整性摘要")).toBeInTheDocument();
    expect(screen.getByText("result.json")).toBeInTheDocument();
    expect(screen.getByText("events.jsonl")).toBeInTheDocument();
    expect(screen.getByText("final.commit")).toBeInTheDocument();
    expect(screen.getByText("待确认")).toBeInTheDocument();
    expect(screen.getByText("尚未形成最终提交")).toBeInTheDocument();
  });

  it("requires both the final commit path and commit id for a complete summary", () => {
    const completeRun: BlackboxRun = {
      ...runFixture,
      evidence: {
        result_path: "runtime/run-fixture-001/result.json",
        events_path: "runtime/run-fixture-001/events.jsonl",
        final_commit_path: "runtime/run-fixture-001/final.commit",
      },
      final_commit_id: "commit-fixture-001",
    };

    render(<EvidenceSummary run={completeRun} />);

    expect(screen.getByText("索引齐全")).toBeInTheDocument();
    expect(screen.getByText("提交编号 commit-fixture-001")).toBeInTheDocument();
    expect(screen.getAllByText("已记录")).toHaveLength(3);
  });
});

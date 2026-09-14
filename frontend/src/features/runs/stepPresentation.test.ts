import { describe, expect, it } from "vitest";
import { getStepDefaultSummary, getStepPresentation, getStepTitle } from "./stepPresentation";

const fixedCaseIds = [
  "F3-P001-SHORT-ENTRY",
  "F3-P001-LANDING",
  "F3-P001-FLOATING",
  "F3-P002-LIVE",
  "F3-P002-READY",
  "F3-P003-AGENT-STATE",
  "F3-P004-PING",
  "F3-P004-UNKNOWN-ACTION",
  "F3-P005-JSON-404",
  "R1-P006-COMPAT-PAGE",
  "R1-P006-SETUP-CANONICAL",
  "R1-P006-SETUP-COMPAT",
  "R1-P007-UPDATE-ZIP",
  "R1-P008-OLD-VERSION-404",
  "R1-P008-OLD-UPDATE-404",
  "R1-P008-FUTURE-SETUP-404",
  "R1-P008-FUTURE-VERSION-404",
  "R1-P008-STATIC-BYPASS-404",
  "R1-P008-OTHER-FILE-404",
  "R1-P008-OTHER-UPDATE-FILE-404",
  "R1-P009-UPGRADE",
  "R1-P009-CURRENT",
  "R1-P009-NO-DOWNGRADE",
  "R1-P009-UNKNOWN-CHANNEL",
  "R1-P009-UNSUPPORTED-SOFTWARE",
  "E3-P010-STATUS",
  "E3-P011-REGISTRY",
  "C3-P012-EXECUTE",
  "S2-P014-OPTIONS",
  "S2-P015-EMPTY",
  "S2-P015-INVALID-JSON",
] as const;

const releaseResources = ["SETUP", "COMPAT-SETUP", "UPDATE"] as const;
const rejectedMethods = ["HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"] as const;

describe("step presentation", () => {
  it("provides a user-facing title for every explicit catalog case", () => {
    for (const caseId of fixedCaseIds) {
      const title = getStepTitle(caseId);
      expect(title).not.toBe(caseId);
      expect(title).not.toBe("未命名检查");
    }
    expect(getStepTitle("R1-P009-UNSUPPORTED-SOFTWARE")).toBe("AutoCAD 更新信息隔离");
  });

  it("covers every generated release method case", () => {
    for (const resource of releaseResources) {
      for (const method of rejectedMethods) {
        const caseId = `R1-P008-${resource}-${method}`;
        expect(getStepTitle(caseId)).toContain("不接受");
      }
    }
  });

  it("uses the server message as the title fallback for an unknown step", () => {
    expect(getStepTitle("FUTURE-CASE", "未来检查说明")).toBe("未来检查说明");
    expect(getStepTitle("FUTURE-CASE", " ")).toBe("未命名检查");
  });

  it("provides concise summaries for current and unknown states", () => {
    expect(getStepDefaultSummary("PASSED")).toBe("未发现问题。");
    expect(getStepDefaultSummary("blocked")).toBe("当前条件不足，暂未完成检查。");
    expect(getStepDefaultSummary("FUTURE_STATE")).toBe("结果状态暂未确认。");
  });

  it("combines the readable title and state summary", () => {
    expect(getStepPresentation({
      case_id: "S2-P015-INVALID-JSON",
      state: "PASSED",
      message: "SSE 非法 JSON 返回受控 400",
    })).toEqual({
      title: "错误格式请求处理",
      summary: "未发现问题。",
    });
  });
});

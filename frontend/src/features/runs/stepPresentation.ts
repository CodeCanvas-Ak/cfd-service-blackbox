import type { BlackboxRunStep } from "../../api/types";
import { normalizeState } from "../../constants/states";

export interface StepPresentation {
  title: string;
  summary: string;
}

const knownStepTitles: Readonly<Record<string, string>> = {
  "F3-P001-SHORT-ENTRY": "产品入口一致性",
  "F3-P001-LANDING": "正式入口访问",
  "F3-P001-FLOATING": "客户端页面访问",
  "F3-P002-LIVE": "服务在线状态",
  "F3-P002-READY": "服务就绪状态",
  "F3-P003-AGENT-STATE": "运行服务状态",
  "F3-P004-PING": "基础通信",
  "F3-P004-UNKNOWN-ACTION": "未知操作处理",
  "F3-P005-JSON-404": "未知地址处理",
  "R1-P006-COMPAT-PAGE": "兼容下载页面",
  "R1-P006-SETUP-CANONICAL": "正式安装包下载",
  "R1-P006-SETUP-COMPAT": "兼容安装包下载",
  "R1-P007-UPDATE-ZIP": "更新包下载",
  "R1-P008-OLD-VERSION-404": "旧版安装包拒绝",
  "R1-P008-OLD-UPDATE-404": "旧版更新包拒绝",
  "R1-P008-FUTURE-SETUP-404": "未来版本安装包拒绝",
  "R1-P008-FUTURE-VERSION-404": "未来版本更新包拒绝",
  "R1-P008-STATIC-BYPASS-404": "非公开下载路径拒绝",
  "R1-P008-OTHER-FILE-404": "错误安装包文件名拒绝",
  "R1-P008-OTHER-UPDATE-FILE-404": "错误更新包文件名拒绝",
  "R1-P009-UPGRADE": "可用更新",
  "R1-P009-CURRENT": "当前版本无需更新",
  "R1-P009-NO-DOWNGRADE": "阻止版本降级",
  "R1-P009-UNKNOWN-CHANNEL": "未知更新通道处理",
  "R1-P009-UNSUPPORTED-SOFTWARE": "AutoCAD 更新信息隔离",
  "E3-P010-STATUS": "Revit 客户端状态",
  "E3-P011-REGISTRY": "Revit 可用功能列表",
  "C3-P012-EXECUTE": "当前文档信息读取",
  "S2-P014-OPTIONS": "请求通道预检",
  "S2-P015-EMPTY": "空请求处理",
  "S2-P015-INVALID-JSON": "错误格式请求处理",
};

const requestMethodLabels: Readonly<Record<string, string>> = {
  HEAD: "读取文件信息",
  POST: "提交内容",
  PUT: "替换内容",
  PATCH: "修改内容",
  DELETE: "删除内容",
  OPTIONS: "请求预检",
};

const releaseResourceLabels: Readonly<Record<string, string>> = {
  SETUP: "安装包",
  "COMPAT-SETUP": "兼容安装包",
  UPDATE: "更新包",
};

const defaultSummaries: Readonly<Record<string, string>> = {
  PASSED: "未发现问题。",
  FAILED: "检查未通过，请查看详情。",
  BLOCKED: "当前条件不足，暂未完成检查。",
  INCONCLUSIVE: "结果待确认，请查看详情。",
  ERROR: "检查时发生异常，请查看详情。",
  RUNNING: "正在检查…",
  PENDING: "等待检查。",
  CANCELLED: "检查已停止。",
  INTERRUPTED: "检查意外中断，请查看详情。",
  UNKNOWN: "结果状态暂未确认。",
};

function getReleaseMethodTitle(caseId: string): string | undefined {
  const match = /^R1-P008-(SETUP|COMPAT-SETUP|UPDATE)-(HEAD|POST|PUT|PATCH|DELETE|OPTIONS)$/.exec(caseId);
  if (!match) return undefined;

  const resource = releaseResourceLabels[match[1]];
  const method = requestMethodLabels[match[2]];
  return `${resource}不接受${method}`;
}

export function getStepTitle(caseId: string | null | undefined, fallbackMessage?: string | null): string {
  const normalizedCaseId = caseId?.trim().toUpperCase() || "";
  return knownStepTitles[normalizedCaseId]
    || getReleaseMethodTitle(normalizedCaseId)
    || fallbackMessage?.trim()
    || "未命名检查";
}

export function getStepDefaultSummary(state: string | null | undefined): string {
  return defaultSummaries[normalizeState(state)] || defaultSummaries.UNKNOWN;
}

type StepPresentationSource = Pick<BlackboxRunStep, "case_id" | "step_id" | "message" | "state">;

export function getStepPresentation(step: StepPresentationSource): StepPresentation {
  return {
    title: getStepTitle(step.case_id || step.step_id, step.message),
    summary: getStepDefaultSummary(step.state),
  };
}

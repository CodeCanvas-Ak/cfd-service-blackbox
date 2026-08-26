const stepTitles: Record<string, string> = {
  "F2-01": "正式入口页",
  "F2-02": "Floating 页面",
  "F2-03": "Executor 2.0.3 下载页",
  "F2-04": "固定安装包响应元数据",
  "F2-05": "未知版本拒绝",
  "F2-06": "未知文件拒绝",
  "F2-07": "下载页方法拒绝",
  "F2-08": "安装包方法拒绝",
  "F2-09": "Agent Runtime 状态",
  "F2-10": "系统连通性",
  "F2-11": "未知 endpoint 安全失败",
  "F2-12": "非法 JSON 安全失败",
  "E2-01": "Executor 与 Revit 状态",
  "E2-02": "在线 Command Registry",
  "C2-01": "Command 列表",
  "C2-02": "固定 Command schema",
  "C2-03": "固定只读 Command 执行",
  "S1-01": "SSE OPTIONS",
  "S1-02": "SSE 空请求",
  "S1-03": "SSE 非法 JSON",
};

const assertionLabels: Record<string, string> = {
  http_200: "服务返回 HTTP 200",
  http_204: "服务返回 HTTP 204",
  http_200_or_400: "服务按约定返回 HTTP 200 或 400",
  http_400: "服务返回 HTTP 400",
  http_404: "未知资源或操作返回 HTTP 404",
  http_405: "不允许的方法返回 HTTP 405",
  content_type_html: "返回有效网页内容",
  content_type_executable: "安装包类型正确",
  content_type_sse: "返回 SSE 事件流",
  body_non_empty: "页面内容不为空",
  error_page_heuristic_clear: "未识别为错误页面",
  revit_2019_present: "下载页说明 Revit 2019",
  executor_2_0_3_present: "下载页说明 Executor 2.0.3",
  setup_filename_present: "下载页包含固定安装包文件名",
  response_size_non_zero: "安装包大小有效",
  content_disposition_attachment: "安装包使用 attachment 响应",
  filename_expected: "安装包文件名正确",
  x_content_type_options_nosniff: "响应禁止类型嗅探",
  referrer_policy_no_referrer: "响应不发送 referrer",
  cache_control_immutable: "固定版本使用 immutable 缓存",
  runtime_status_present: "Agent Runtime 状态存在",
  active_agents_non_negative_integer: "活动 Agent 数量有效",
  sensitive_fields_empty: "响应不包含秘密值",
  ok_true: "请求结果成功",
  endpoint_system_ping: "系统连通性入口正确",
  status_ok: "连通性结果正常",
  ok_false_or_absent: "未知操作未被误判为成功",
  unknown_endpoint_error: "正确识别未知操作",
  invalid_json_error: "正确识别非法 JSON",
  error_sanitized: "错误信息已脱敏",
  software_revit: "软件列表包含 Revit",
  executors_array_non_empty: "Executor 列表不为空",
  executor_online: "Executor 在线",
  revit_version_expected: "Revit 版本为 2019",
  executor_version_expected: "Executor 版本为 2.0.3",
  last_seen_at_valid: "最后连接时间有效",
  commands_version_positive: "Command 版本号有效",
  total_positive: "Registry 总数大于零",
  commands_array_non_empty: "Command 列表不为空",
  online_revit_command_present: "存在在线 Revit Command",
  online_descriptors_complete: "Command 描述字段完整",
  fixed_readonly_command_online: "固定只读 Command 在线",
  fixed_readonly_command_registered: "固定只读 Command 已登记",
  fixed_readonly_command_non_destructive: "固定只读 Command 标记为非破坏性",
  endpoint_command_list: "Command 列表入口正确",
  commands_have_id_and_name: "Command 包含 ID 和名称",
  fixed_readonly_command_listed: "Command 列表包含固定只读 Command",
  endpoint_command_schema: "Command schema 入口正确",
  command_available: "固定只读 Command 可用",
  input_schema_object: "输入 schema 是对象",
  output_schema_object: "输出 schema 是对象",
  request_id_present: "返回 request_id",
  status_completed: "返回 completed 终态",
  result_structured_object: "结果是结构化对象",
  object_object_absent: "未出现 Object Object 渲染错误",
  validation_error: "返回 validation 错误",
  error_event: "返回错误事件",
  terminal_event: "返回终止事件",
  json_object: "响应是可解析的 JSON 对象",
};

const riskLabels: Record<string, string> = {
  ACCEPTANCE_SUITE_FIXED_READ_ONLY: "固定主线批次",
  FOUNDATION_V2_READ_ONLY: "安全 HTTP",
  EXECUTOR_V2_READ_ONLY: "只读观察",
  COMMAND_V2_FIXED_READ_ONLY: "固定只读 Command",
  SSE_NEGATIVE_NO_PROMPT: "无 Prompt 负例",
};

export function getStepTitle(caseId: string | null | undefined): string {
  if (!caseId) return "未命名步骤";
  return stepTitles[caseId] ?? "检查项";
}

export function getAssertionLabel(name: string | null | undefined): string {
  if (!name) return "未命名断言";
  return assertionLabels[name] ?? name;
}

export function getRiskLabel(risk: string | null | undefined): string {
  if (!risk) return "固定场景";
  return riskLabels[risk] ?? "固定场景";
}

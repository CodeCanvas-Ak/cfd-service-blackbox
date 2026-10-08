import { describe, expect, it } from "vitest";
import { buildCheckChain, CHECK_NAMES, STATE_PRESENTATION, formatDuration } from "./statusPresentation";

describe("status presentation", () => {
  it.each([
    ["HEALTHY", "最近检查未发现异常"],
    ["CHECKING", "正在检查"],
    ["ATTENTION", "有项目需要关注"],
    ["UNKNOWN", "当前状态未知"],
  ] as const)("maps %s to plain language", (state, label) => {
    expect(STATE_PRESENTATION[state].label).toBe(label);
  });

  it("formats short and longer durations", () => {
    expect(formatDuration(420)).toBe("420 毫秒");
    expect(formatDuration(2_400)).toBe("2.4 秒");
    expect(formatDuration(65_000)).toBe("1 分 5 秒");
    expect(formatDuration(null)).toBe("暂无");
  });

  it("uses plain language for concurrent-operation isolation", () => {
    expect(CHECK_NAMES["command-isolation"]).toBe("操作结果彼此独立");
  });

  it("condenses installation checks into a short business chain", () => {
    const steps = [
      "兼容下载页面",
      "正式安装包下载",
      "兼容安装包下载",
      "更新包下载",
      "可用更新检查",
      "当前版本检查",
      "版本降级保护",
      "旧版安装包拒绝",
      "正式安装包不接受提交内容",
      "更新包不接受删除内容",
      "证据校验",
    ].map((name) => ({ name, state: "HEALTHY" as const, explanation: "技术说明" }));

    expect(buildCheckChain("install-update", steps)).toEqual([
      { label: "下载页面可访问", state: "HEALTHY", contents: ["检查兼容下载页面能否正常打开。"] },
      { label: "安装包可下载", state: "HEALTHY", contents: ["检查正式入口和兼容入口能否下载登记的安装包。"] },
      { label: "更新包可下载", state: "HEALTHY", contents: ["检查更新包能否正常下载。"] },
      {
        label: "版本检查与保护正常",
        state: "HEALTHY",
        contents: ["检查有更新时能否给出正确结果。", "检查当前版本不会重复提示、较新版本不会被降级。", "检查未知通道和其他软件的更新不会混入 Revit。"],
      },
      {
        label: "异常下载请求已拦截",
        state: "HEALTHY",
        contents: ["检查旧版、未来版本、错误文件名和非公开路径是否不可用。", "检查下载地址是否不接受写入、修改或删除。"],
      },
    ]);
  });

  it("keeps release download protection failures out of version and artifact checks", () => {
    const steps = [
      ...[
        "兼容下载页面",
        "正式安装包下载",
        "AutoCAD 正式安装包下载",
        "Revit 历史安装包保持不变",
        "AutoCAD 历史安装包保持不变",
        "AutoCAD 旧下载链接指向当前安装包",
        "更新包下载",
        "AutoCAD 更新包下载",
        "Revit 历史更新包保持不变",
        "可用更新检查",
        "AutoCAD 更新信息隔离",
        "AutoCAD 旧版更新可用",
        "AutoCAD 当前版本无需更新",
        "AutoCAD 不进行版本降级",
      ].map((name) => ({ name, state: "HEALTHY" as const, explanation: "" })),
      ...[
        "AutoCAD 正式安装包下载：仅允许下载",
        "AutoCAD 更新包下载：仅允许下载",
        "AutoCAD 旧下载链接指向当前安装包：仅允许下载",
        "Revit 历史安装包保持不变：仅允许下载",
        "Revit 历史更新包保持不变：仅允许下载",
      ].map((name) => ({ name, state: "ATTENTION" as const, explanation: "" })),
    ];

    expect(buildCheckChain("install-update", steps).map(({ label, state }) => ({ label, state }))).toEqual([
      { label: "下载页面可访问", state: "HEALTHY" },
      { label: "安装包可下载", state: "HEALTHY" },
      { label: "更新包可下载", state: "HEALTHY" },
      { label: "版本检查与保护正常", state: "HEALTHY" },
      { label: "异常下载请求已拦截", state: "ATTENTION" },
    ]);
  });

  it.each([
    "AutoCAD 旧版更新可用",
    "AutoCAD 当前版本无需更新",
    "AutoCAD 不进行版本降级",
  ])("still attributes a genuine %s failure to version protection", (name) => {
    const chain = buildCheckChain("install-update", [
      { name, state: "ATTENTION", explanation: "" },
      { name: "AutoCAD 更新包下载：仅允许下载", state: "HEALTHY", explanation: "" },
    ]);

    expect(chain.map(({ label, state }) => ({ label, state }))).toEqual([
      { label: "版本检查与保护正常", state: "ATTENTION" },
      { label: "异常下载请求已拦截", state: "HEALTHY" },
    ]);
  });

  it("keeps an unmapped problem visible after condensing the chain", () => {
    const steps = [
      { name: "正式安装包下载", state: "HEALTHY" as const, explanation: "" },
      { name: "新增安全环节", state: "ATTENTION" as const, explanation: "" },
    ];

    expect(buildCheckChain("install-update", steps)).toContainEqual({
      label: "安装与更新检查",
      state: "ATTENTION",
      contents: ["还有一项检查需要关注，请联系维护人员查看后台详情。"],
    });
  });

  it("describes the business checks behind the AI session chain", () => {
    const [item] = buildCheckChain("ai-session", [{
      name: "AI 只读命令编排",
      state: "ATTENTION",
      explanation: "技术说明",
    }]);

    expect(item).toEqual({
      label: "AI 完成只读命令调用",
      state: "ATTENTION",
      contents: [
        "检查 AI 请求能否进入处理流程。",
        "检查 AI 是否只调用已登记的只读命令。",
        "检查命令调用次数和先后顺序是否符合预期。",
        "检查是否形成助手文字和结束结果，且没有自动重试或敏感信息泄露。",
      ],
    });
  });

  it("groups alternate run sources without falling back to raw step names", () => {
    const agent = buildCheckChain("agent-command", [
      { name: "可用命令读取", state: "HEALTHY", explanation: "" },
      { name: "命令参数说明读取", state: "HEALTHY", explanation: "" },
      { name: "兼容下载页面写入拒绝", state: "HEALTHY", explanation: "" },
    ]);
    const isolation = buildCheckChain("command-isolation", [
      { name: "运行前客户端状态", state: "HEALTHY", explanation: "" },
      { name: "运行前命令能力", state: "HEALTHY", explanation: "" },
      { name: "第一项只读操作", state: "HEALTHY", explanation: "" },
      { name: "第二项只读操作", state: "HEALTHY", explanation: "" },
    ]);
    const ai = buildCheckChain("ai-session", [
      { name: "运行前会话记录", state: "HEALTHY", explanation: "" },
      { name: "新会话绑定", state: "HEALTHY", explanation: "" },
      { name: "会话消息确认", state: "HEALTHY", explanation: "" },
    ]);

    expect(agent.map((item) => item.label)).toEqual(["命令能力可读取", "异常访问已拦截"]);
    expect(isolation.map((item) => item.label)).toEqual(["执行前条件已确认", "操作结果隔离检查"]);
    expect(ai.map((item) => item.label)).toEqual(["会话关联正确", "会话消息可确认"]);
    expect(JSON.stringify([agent, isolation, ai])).not.toMatch(/兼容下载页面写入拒绝|第一项只读操作|运行前会话记录/);
  });

  it("does not describe a generic isolation result as concurrent execution", () => {
    const chain = buildCheckChain("command-isolation", [{
      name: "检查结果",
      state: "HEALTHY",
      explanation: "",
    }]);

    expect(chain).toEqual([{
      label: "只读操作已完成",
      state: "HEALTHY",
      contents: ["检查登记的只读操作能否完成并返回自身结果。"],
    }]);
    expect(JSON.stringify(chain)).not.toMatch(/并行|同时|两项/);
  });

  it("names the condensed isolation step instead of showing a generic remainder", () => {
    expect(buildCheckChain("command-isolation", [{ name: "检查执行", state: "ATTENTION", explanation: "" }])).toEqual([{
      label: "操作结果隔离检查",
      state: "ATTENTION",
      contents: ["检查第一项和第二项只读操作是否都能完成。", "检查每项操作是否返回自己的请求编号和结果。", "检查两项结果是否不会串用或互相覆盖。"],
    }]);
  });

  it.each([
    ["service-entry", ["正式入口访问", "客户端页面访问", "服务就绪状态", "未知地址处理"], ["正式入口可访问", "客户端页面可访问", "服务状态与通信正常", "异常请求已拦截"]],
    ["executor", ["Revit 客户端状态", "Revit 可用功能列表"], ["Revit 客户端已连接", "可用功能已登记"]],
    ["ai-service-connectivity", ["AI 服务连通性"], ["AI 服务连接并返回结果"]],
    ["skill-package", ["技能包下载", "技能包额外访问方式拒绝", "旧技能包入口拒绝"], ["技能包可下载", "异常和旧入口已拦截"]],
  ] as const)("maps %s safe steps to fixed business nodes", (checkKey, names, labels) => {
    const chain = buildCheckChain(checkKey, names.map((name) => ({
      name,
      state: "HEALTHY",
      explanation: "",
    })));

    expect(chain.map((item) => item.label)).toEqual(labels);
    for (const name of names) expect(JSON.stringify(chain)).not.toContain(name);
  });

  it("shows each AI model result separately in the connectivity detail", () => {
    const chain = buildCheckChain("ai-service-connectivity", [
      { name: "AI 服务连通性 · GPT-5.5", state: "HEALTHY", explanation: "" },
      { name: "AI 服务连通性 · GPT-5.6 Sol", state: "HEALTHY", explanation: "" },
      { name: "AI 服务连通性 · GPT-5.6 Terra", state: "ATTENTION", explanation: "" },
      { name: "AI 服务连通性 · GPT-5.6 Luna", state: "UNKNOWN", explanation: "" },
      { name: "AI 服务连通性 · GPT-6 Astra", state: "UNKNOWN", explanation: "" },
      { name: "AI 服务连通性 · DeepSeek V4.1 Flash", state: "HEALTHY", explanation: "" },
    ]);
    expect(chain.map(({ label, state }) => [label, state])).toEqual([
      ["GPT-5.5", "HEALTHY"], ["GPT-5.6 Sol", "HEALTHY"], ["GPT-5.6 Terra", "ATTENTION"],
      ["GPT-5.6 Luna", "UNKNOWN"], ["GPT-6 Astra", "UNKNOWN"], ["DeepSeek V4.1 Flash", "HEALTHY"],
    ]);
  });

  it("keeps failed evidence visible even when every AI model returned normally", () => {
    const chain = buildCheckChain("ai-service-connectivity", [
      { name: "AI 服务连通性 · GPT-5.5", state: "HEALTHY", explanation: "" },
      { name: "AI 服务连通性 · GPT-5.6 Sol", state: "HEALTHY", explanation: "" },
      { name: "证据校验", state: "ATTENTION", explanation: "" },
    ]);
    expect(chain.map(({ label, state }) => [label, state])).toEqual([
      ["GPT-5.5", "HEALTHY"], ["GPT-5.6 Sol", "HEALTHY"], ["证据校验", "ATTENTION"],
    ]);
  });
});

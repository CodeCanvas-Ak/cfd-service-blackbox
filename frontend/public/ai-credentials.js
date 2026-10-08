(function () {
  "use strict";

  var form = document.getElementById("credentials-form");
  var input = document.getElementById("api-key");
  var button = document.getElementById("save-button");
  var status = document.getElementById("status");
  var deepSeekForm = document.getElementById("deepseek-credentials-form");
  var deepSeekInput = document.getElementById("deepseek-api-key");
  var deepSeekButton = document.getElementById("deepseek-save-button");
  var deepSeekStatus = document.getElementById("deepseek-status");
  var configured = document.getElementById("configured-status");

  function setStatus(message, isError) {
    status.textContent = message;
    status.classList.toggle("error", Boolean(isError));
  }

  function readJson(response) {
    return response.text().then(function (raw) {
      if (!raw) return null;
      try { return JSON.parse(raw); } catch (_) { return null; }
    });
  }

  function errorMessage(payload, fallback) {
    return payload && typeof payload.message === "string" ? payload.message : fallback;
  }

  function acquireCapability() {
    return fetch("/api/control-capability", {
      method: "GET",
      credentials: "same-origin",
      cache: "no-store",
      headers: { Accept: "application/json" }
    }).then(function (response) {
      if (!response.ok && response.status !== 204) {
        throw new Error("无法取得本机写入能力，请从 127.0.0.1:43120 重新打开此页面。");
      }
    });
  }

  function refreshConfiguredState() {
    return fetch("/api/ai-credentials/status", {
      method: "GET",
      credentials: "same-origin",
      cache: "no-store",
      headers: { Accept: "application/json" }
    }).then(function (response) {
      return readJson(response).then(function (payload) {
        if (!response.ok || !payload || typeof payload.configured !== "boolean") {
          throw new Error(errorMessage(payload, "无法读取当前 Key 配置状态。"));
        }
        var openAiConfigured = payload.openai_configured === true || payload.configured === true;
        var deepSeekConfigured = payload.deepseek_configured === true;
        configured.textContent = "GPT Key：" + (openAiConfigured ? "已配置" : "未配置") +
          "；DeepSeek Key：" + (deepSeekConfigured ? "已配置" : "未配置") +
          "（不会显示 Key 内容）。";
      });
    }).catch(function (error) {
      configured.textContent = error instanceof Error ? error.message : "无法读取当前 Key 配置状态。";
    });
  }

  function saveCredential(event, provider, valueInput, valueButton, valueStatus, label) {
    event.preventDefault();
    var value = valueInput.value.trim();
    if (!value) {
      valueStatus.textContent = "请输入 " + label + "。";
      valueStatus.classList.add("error");
      valueInput.focus();
      return;
    }
    valueButton.disabled = true;
    valueStatus.textContent = "正在保存…";
    valueStatus.classList.remove("error");
    acquireCapability()
      .then(function () {
        return fetch("/api/ai-credentials", {
          method: "PUT",
          credentials: "same-origin",
          cache: "no-store",
          headers: { Accept: "application/json", "Content-Type": "application/json" },
          body: JSON.stringify({ api_key: value, provider: provider })
        });
      })
      .then(function (response) {
        return readJson(response).then(function (payload) {
          if (!response.ok) throw new Error(errorMessage(payload, "保存 " + label + " 失败。"));
          valueInput.value = "";
          valueStatus.textContent = label + " 已保存。";
          valueStatus.classList.remove("error");
          return refreshConfiguredState();
        });
      })
      .catch(function (error) {
        valueStatus.textContent = error instanceof Error ? error.message : "保存 " + label + " 失败。";
        valueStatus.classList.add("error");
      })
      .finally(function () { valueButton.disabled = false; });
  }

  form.addEventListener("submit", function (event) {
    saveCredential(event, "openai", input, button, status, "GPT API Key");
  });

  deepSeekForm.addEventListener("submit", function (event) {
    saveCredential(event, "deepseek", deepSeekInput, deepSeekButton, deepSeekStatus, "DeepSeek API Key");
  });

  void refreshConfiguredState();
}());

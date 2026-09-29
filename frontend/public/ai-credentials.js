(function () {
  "use strict";

  var form = document.getElementById("credentials-form");
  var input = document.getElementById("api-key");
  var button = document.getElementById("save-button");
  var status = document.getElementById("status");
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
        configured.textContent = payload.configured ? "当前状态：已配置（不会显示 Key 内容）。" : "当前状态：尚未配置。";
      });
    }).catch(function (error) {
      configured.textContent = error instanceof Error ? error.message : "无法读取当前 Key 配置状态。";
    });
  }

  form.addEventListener("submit", function (event) {
    event.preventDefault();
    var value = input.value.trim();
    if (!value) {
      setStatus("请输入 API Key。", true);
      input.focus();
      return;
    }
    button.disabled = true;
    setStatus("正在保存…", false);
    acquireCapability()
      .then(function () {
        return fetch("/api/ai-credentials", {
          method: "PUT",
          credentials: "same-origin",
          cache: "no-store",
          headers: { Accept: "application/json", "Content-Type": "application/json" },
          body: JSON.stringify({ api_key: value })
        });
      })
      .then(function (response) {
        return readJson(response).then(function (payload) {
          if (!response.ok) throw new Error(errorMessage(payload, "保存 API Key 失败。"));
          input.value = "";
          setStatus("API Key 已保存。", false);
          configured.textContent = "当前状态：已配置（不会显示 Key 内容）。";
        });
      })
      .catch(function (error) {
        setStatus(error instanceof Error ? error.message : "保存 API Key 失败。", true);
      })
      .finally(function () { button.disabled = false; });
  });

  void refreshConfiguredState();
}());

(() => {
  if (window !== window.top) return;
  const emit = name => window.chrome.webview.postMessage(name);
  // The panel runs these commands itself. Wait for the native check BEFORE it
  // stops an existing match, including a restart triggered by deploying bots.
  const send = window.fetch.bind(window);
  const needsProtocol = new Set(["Start", "Restart", "RestartGame"]);
  window.fetch = async (url, options) => {
    if (options?.method === "POST" && (url === "/api/bots" ||
        (url === "/api/control" && needsProtocol.has(JSON.parse(options.body).action)))) {
      const check = await send("/bf4-ba/check-protocol", {method: "POST"});
      if (!check.ok || (await check.text()) !== "OK")
        throw Error("开服协议检查未通过，未发送开服请求。请查看 BF4_BA 提示。");
    }
    return send(url, options);
  };
  document.addEventListener("DOMContentLoaded", () => {
    const title = document.getElementById("page-title");
    if (!title) return;
    const observePage = () => {
      const name = document.querySelector(".nav.active")?.dataset.page;
      if (name) emit("page:" + name);
    };
    new MutationObserver(observePage).observe(title, { subtree: true, childList: true });
    const client = document.querySelector(".client-card");
    // One launch path for both entry points, including existing 0.8.6 installs.
    const action = document.createElement("button");
    action.textContent = "游戏启动设置";
    action.type = "button";
    action.className = "button secondary";
    action.addEventListener("click", () => emit("client"));
    client?.querySelector(".material-section")?.append(action);
    const edit = document.createElement("button");
    edit.type = "button";
    edit.textContent = "编辑轮换";
    edit.className = "button primary";
    edit.addEventListener("click", () => {
      document.querySelector(".nav[data-page=settings]")?.click();
      requestAnimationFrame(() => document.getElementById("rotation-editor")?.scrollIntoView({block:"center"}));
    });
    document.querySelector("#page-maps .header-actions")?.append(edit);
    document.getElementById("client-start")?.addEventListener("click", event => {
      event.preventDefault();event.stopImmediatePropagation();emit("client");
    }, true);
    const battlelog = document.getElementById("battlelog");
    battlelog?.addEventListener("click", event => {event.preventDefault();emit("battlelog");});
  });
})();

(function (snapshot, systemLanguage, appVersion) {
  const values = new Map(Object.entries(snapshot));
  const events = new EventTarget();
  const postMessage = message => window.webkit.messageHandlers.checklist.postMessage(message);

  window.checklistSystemLanguage = systemLanguage;
  window.checklistAppVersion = appVersion;
  window.checklistDesktopHost = Object.freeze({
    platform: "macos",
    postMessage,
    addEventListener: events.addEventListener.bind(events)
  });
  window.checklistStorage = Object.freeze({
    getItem: key => values.get(key) ?? null,
    setItem(key, value) {
      postMessage({ type: "store", key, value });
      values.set(key, value);
    }
  });
  window.checklistMacReceive = data => {
    if (data.type === "backupFilesReady" && typeof data.data === "string") {
      values.set("checklist-graphite-prototype-v1", data.data);
    }
    events.dispatchEvent(new MessageEvent("message", { data }));
  };
})

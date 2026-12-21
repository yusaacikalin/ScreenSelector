// No content scripts, page access, history, cookies or form data.
async function signal(timestamp) {
  let ok = false;
  try {
    ok = await chrome.runtime.sendNativeMessage("app.screenselector.login", timestamp);
  } catch {
    // The desktop app may be stopped or disabled.
  }
  await chrome.action.setBadgeBackgroundColor({ color: ok ? "#16755D" : "#B43E33" });
  await chrome.action.setBadgeText({ text: ok ? "OK" : "!" });
}

chrome.action.onClicked.addListener(() => signal(0));
chrome.tabs.onUpdated.addListener((_id, change, tab) => {
  if (change.status !== "complete" || !tab.active || tab.incognito || !tab.url) return;
  const url = new URL(tab.url);
  if (url.origin === "https://giris.turkiye.gov.tr" && !url.username && !url.password &&
      /^\/Giris(?:\/|$)/i.test(url.pathname)) {
    return signal(Date.now());
  }
});

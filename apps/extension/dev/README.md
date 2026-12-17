# Development preview

`preview.html` renders the extension popup in an ordinary browser tab. It exists
because the packaged extension cannot be installed by automated tooling: Chrome
refuses programmatic navigation to `chrome://extensions`, so screenshots of the
popup in the toolbar must be taken by hand.

What is real in the preview: `popup.html`, `popup.css`, `popup.js`, `api.js`, every
network call, and the extracted terms. What is stubbed: `chrome.storage.local`
(backed by `localStorage`), `chrome.tabs.query`, and `chrome.runtime.sendMessage`,
which serves a page from `captures/` instead of injecting `capture.js` into a live
tab.

`captures/` holds pages fetched from the public web, used so extraction runs on real
HTML rather than a fixture. They are development inputs only and are not part of the
published extension.

## Installing the real extension

1. Open `chrome://extensions`
2. Enable **Developer mode**
3. **Load unpacked** → select `apps/extension`
4. Pin VoX, open any article, click the icon

Set your identifier and create a collection under Settings on first use.

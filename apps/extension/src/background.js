/**
 * Service worker.
 *
 * MV3 service workers are stopped whenever they are idle, so this holds no state. It
 * exists for one job the popup cannot do itself: injecting the capture script into
 * the active tab. The popup asks, the worker injects, the result goes straight back.
 */

chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
  if (message?.type !== 'VOX_CAPTURE') return false;

  captureTab(message.tabId)
    .then((result) => sendResponse({ ok: true, result }))
    .catch((error) => sendResponse({ ok: false, error: String(error?.message || error) }));

  // Keeps the message channel open for the asynchronous reply.
  return true;
});

async function captureTab(tabId) {
  const injection = await chrome.scripting.executeScript({
    target: { tabId },
    files: ['src/capture.js'],
  });

  const result = injection?.[0]?.result;
  if (!result) {
    throw new Error(
      'Nothing could be captured from this tab. Chrome blocks extensions on its own ' +
        'pages (chrome://, the Web Store); try an ordinary web page.',
    );
  }

  return result;
}

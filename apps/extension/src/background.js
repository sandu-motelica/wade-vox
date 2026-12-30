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
    .catch((error) => {
      // Chrome's own reason is English; the popup gets a code and words it itself.
      console.warn(error);
      sendResponse({ ok: false, code: 'client.nothing_captured' });
    });

  // Keeps the message channel open for the asynchronous reply.
  return true;
});

async function captureTab(tabId) {
  const injection = await chrome.scripting.executeScript({
    target: { tabId },
    files: ['src/capture.js'],
  });

  const result = injection?.[0]?.result;
  if (!result) throw new Error('The capture script returned nothing.');

  return result;
}

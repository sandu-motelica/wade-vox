/**
 * Content capture, injected into the active tab on demand.
 *
 * This runs in the page, so it is the one piece of VoX that touches untrusted
 * territory. It therefore does as little as possible: it reads markup and returns a
 * string. It does not evaluate anything from the page, does not follow links, and
 * does not send anything anywhere -- the popup receives the result and decides.
 *
 * Injected via chrome.scripting on an explicit click (activeTab), not declared as a
 * content script. The extension consequently has no standing access to any site:
 * permission is granted by the user's click, for that tab, at that moment.
 */

/**
 * Captures either the user's selection or the whole document.
 *
 * A selection is captured as its own HTML fragment with the surrounding structure
 * discarded, which is what makes "extract from just this paragraph" mean it.
 */
function captureActivePage() {
  const selection = window.getSelection();
  const hasSelection =
    selection && !selection.isCollapsed && selection.toString().trim().length > 20;

  const htmlLang = document.documentElement.getAttribute('lang') || null;
  const title = document.title || null;

  if (hasSelection) {
    const container = document.createElement('div');
    for (let i = 0; i < selection.rangeCount; i++) {
      container.appendChild(selection.getRangeAt(i).cloneContents());
    }

    return {
      html: container.innerHTML,
      url: location.href,
      title,
      language: htmlLang,
      isSelection: true,
      selectionLength: selection.toString().trim().length,
    };
  }

  // documentElement.outerHTML is the DOM as it stands now, which is what the reader
  // actually sees. innerHTML of body would lose <html lang>, and the raw response
  // body would lose everything a script rendered after load.
  return {
    html: document.documentElement.outerHTML,
    url: location.href,
    title,
    language: htmlLang,
    isSelection: false,
    selectionLength: 0,
  };
}

captureActivePage();

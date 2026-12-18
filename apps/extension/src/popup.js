/**
 * The review interface.
 *
 * The point of this screen is judgement, not display: a user looks at proposed terms,
 * sees why each was proposed and what sentence it came from, and decides which to
 * keep. So every term shows its score, the two signals that produced it, and the
 * actual quoted context -- without those a checkbox list is just a guess with a
 * tick-box.
 *
 * All rendering is done with DOM methods and textContent. Nothing from a captured
 * page, and nothing from the API, is ever assigned to innerHTML: the terms and
 * contexts come from pages VoX does not control, and the one place they are displayed
 * is the one place an injection would land.
 */

import { api, getSettings, isSignedIn, saveSettings, signIn, signOut, VoxError } from './api.js';
import { apply as applyTranslations, loadLanguage, setLanguage, t } from './i18n.js';

const el = (id) => document.getElementById(id);

const ui = {
  statusDot: el('status-dot'),
  settingsToggle: el('settings-toggle'),
  settings: el('settings'),
  baseUrl: el('base-url'),
  userIdentifier: el('user-identifier'),
  userPassword: el('user-password'),
  signIn: el('sign-in'),
  register: el('register'),
  signOut: el('sign-out'),
  collectionSelect: el('collection-select'),
  refreshCollections: el('refresh-collections'),
  newCollectionTitle: el('new-collection-title'),
  createCollection: el('create-collection'),
  saveSettings: el('save-settings'),
  uiLanguage: el('ui-language'),
  settingsMessage: el('settings-message'),
  language: el('language'),
  minScore: el('min-score'),
  extract: el('extract'),
  feedback: el('feedback'),
  feedbackTitle: el('feedback-title'),
  feedbackDetail: el('feedback-detail'),
  results: el('results'),
  pageTitle: el('page-title'),
  pageMeta: el('page-meta'),
  parsingReport: el('parsing-report'),
  termList: el('term-list'),
  selectAll: el('select-all'),
  selectNone: el('select-none'),
  selectionCount: el('selection-count'),
  saveTerms: el('save-terms'),
};

/** The last extraction, and which of its terms are ticked. */
let current = { preview: null, selected: new Set() };

// --- start-up ---------------------------------------------------------------

document.addEventListener('DOMContentLoaded', async () => {
  // Before anything is rendered, so the popup never flashes English at a Romanian
  // user on the way to being translated.
  ui.uiLanguage.value = await loadLanguage();
  applyTranslations();
  ui.uiLanguage.addEventListener('change', () => void setLanguage(ui.uiLanguage.value));

  const settings = await getSettings();
  ui.baseUrl.value = settings.baseUrl;
  ui.userIdentifier.value = settings.userIdentifier;

  const signedIn = await isSignedIn();
  reflectSignIn(signedIn);

  if (!signedIn) {
    openSettings();
    showFeedback(t('auth.signInToBegin'), t('auth.signInExplain'));
  }

  checkHealth();
  if (signedIn) loadCollections(settings.collectionId);
});

/** Shows the sign-out button instead of the sign-in pair, and vice versa. */
function reflectSignIn(signedIn) {
  ui.signIn.hidden = signedIn;
  ui.register.hidden = signedIn;
  ui.signOut.hidden = !signedIn;
  ui.userPassword.hidden = signedIn;
  ui.userPassword.value = '';
}

async function authenticate(register) {
  const identifier = ui.userIdentifier.value.trim();
  const password = ui.userPassword.value;

  if (!identifier) return settingsMessage(t('auth.identifierRequired'), false);
  if (identifier.includes('@')) {
    // Refused rather than hashed: an email address is personal data, and VoX stores
    // pseudonyms. The API refuses it too; saying so here avoids a confusing 400.
    return settingsMessage(t('auth.notAnEmail'), false);
  }
  if (!password) return settingsMessage(t('auth.passwordRequired'), false);

  // Persist the address first, so the sign-in request goes to the API the user
  // just typed rather than the previous one.
  await saveSettings({ baseUrl: ui.baseUrl.value.trim() || 'http://127.0.0.1:8081' });

  try {
    const who = await signIn(identifier, password, register);
    reflectSignIn(true);
    settingsMessage(`Signed in as ${who}.`, true);
    checkHealth();
    loadCollections(ui.collectionSelect.value);
  } catch (error) {
    settingsMessage(error instanceof VoxError ? error.detail : String(error), false);
  }
}

ui.signIn.addEventListener('click', () => authenticate(false));
ui.register.addEventListener('click', () => authenticate(true));

ui.signOut.addEventListener('click', async () => {
  await signOut();
  reflectSignIn(false);
  settingsMessage(t('auth.signedOut'), true);
});

async function checkHealth() {
  try {
    const health = await api.health();
    const ok = health.status === 'healthy';
    ui.statusDot.className = `dot ${ok ? 'dot-ok' : 'dot-degraded'}`;

    // The tooltip names which dependency is unhappy. "Degraded" alone sends people
    // to the wrong logs.
    const parts = [`API ${health.status}`];
    if (health.tripleStore) {
      parts.push(health.tripleStore.reachable
        ? `store ${health.tripleStore.tripleCount ?? '?'} triples`
        : `store unreachable: ${health.tripleStore.error || 'unknown'}`);
    }
    if (health.nlp) {
      parts.push(health.nlp.reachable
        ? `NLP ${(health.nlp.languages || []).join(', ') || 'no models'}`
        : `NLP unreachable: ${health.nlp.error || 'unknown'}`);
    }
    ui.statusDot.title = parts.join(' · ');
  } catch (error) {
    ui.statusDot.className = 'dot dot-bad';
    ui.statusDot.title = error instanceof VoxError ? error.detail : String(error);
  }
}

// --- settings ---------------------------------------------------------------

ui.settingsToggle.addEventListener('click', () => {
  ui.settings.hidden ? openSettings() : closeSettings();
});

function openSettings() {
  ui.settings.hidden = false;
  ui.settingsToggle.setAttribute('aria-expanded', 'true');
}

function closeSettings() {
  ui.settings.hidden = true;
  ui.settingsToggle.setAttribute('aria-expanded', 'false');
}

ui.saveSettings.addEventListener('click', async () => {
  // The identifier is no longer saved here: it comes back from the API when you
  // sign in, so that what the extension displays is what the token actually
  // authenticates as, rather than what someone last typed into the box.
  await saveSettings({
    baseUrl: ui.baseUrl.value.trim() || 'http://127.0.0.1:8081',
    collectionId: ui.collectionSelect.value,
  });

  settingsMessage('Saved.', true);
  checkHealth();
  if (await isSignedIn()) loadCollections(ui.collectionSelect.value);
});

ui.refreshCollections.addEventListener('click', () => loadCollections(ui.collectionSelect.value));

async function loadCollections(preferredId) {
  try {
    const collections = await api.listCollections();
    ui.collectionSelect.replaceChildren();

    if (collections.length === 0) {
      ui.collectionSelect.append(new Option('(none yet — create one below)', ''));
      return;
    }

    for (const collection of collections) {
      const id = collection.uri.split('/').pop();
      // Collection titles are not returned by the catalog listing, which holds only
      // ownership. The identifier is shown instead of inventing a label for it.
      const option = new Option(id, id);
      ui.collectionSelect.append(option);
    }

    if (preferredId) ui.collectionSelect.value = preferredId;
  } catch (error) {
    settingsMessage(error instanceof VoxError ? error.detail : String(error), false);
  }
}

ui.createCollection.addEventListener('click', async () => {
  const title = ui.newCollectionTitle.value.trim();
  if (!title) return settingsMessage(t('collection.nameRequired'), false);

  ui.createCollection.disabled = true;
  try {
    const created = await api.createCollection(title, null);
    await saveSettings({ collectionId: created.id });
    ui.newCollectionTitle.value = '';
    await loadCollections(created.id);
    settingsMessage(`Created "${title}".`, true);
  } catch (error) {
    settingsMessage(error instanceof VoxError ? error.detail : String(error), false);
  } finally {
    ui.createCollection.disabled = false;
  }
});

function settingsMessage(text, ok) {
  ui.settingsMessage.textContent = text;
  ui.settingsMessage.className = `message ${ok ? 'ok' : 'bad'}`;
  ui.settingsMessage.hidden = false;
}

// --- extraction -------------------------------------------------------------

ui.extract.addEventListener('click', async () => {
  hideFeedback();
  ui.results.hidden = true;
  ui.extract.disabled = true;
  ui.extract.textContent = t('extract.capturing');

  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (!tab?.id) throw new Error(t('extract.noActiveTab'));

    const capture = await captureVia(tab.id);

    ui.extract.textContent = capture.isSelection
      ? `Analysing selection (${capture.selectionLength} chars)…`
      : t('extract.analysing');

    const preview = await api.extract(
      capture,
      ui.language.value || null,
      40,
      Number(ui.minScore.value) || 0,
    );

    preview.capturedTitle = capture.title;
    preview.isSelection = capture.isSelection;
    renderPreview(preview);
  } catch (error) {
    if (error instanceof VoxError) showFeedback(error.title, error.detail, true);
    else showFeedback(t('extract.failed'), String(error?.message || error), true);
  } finally {
    ui.extract.disabled = false;
    ui.extract.textContent = t('controls.extract');
  }
});

function captureVia(tabId) {
  return new Promise((resolve, reject) => {
    chrome.runtime.sendMessage({ type: 'VOX_CAPTURE', tabId }, (response) => {
      if (chrome.runtime.lastError) return reject(new Error(chrome.runtime.lastError.message));
      if (!response?.ok) return reject(new Error(response?.error || t('extract.captureFailed')));
      resolve(response.result);
    });
  });
}

// --- rendering --------------------------------------------------------------

function renderPreview(preview) {
  current = { preview, selected: new Set() };

  ui.pageTitle.textContent = preview.title || preview.capturedTitle || preview.url;

  const detection = preview.languageDetection;
  const metaParts = [
    t(preview.isSelection ? 'report.selection' : 'report.wholePage'),
    t('report.language', { language: preview.language }),
  ];
  if (detection && !detection.confident) {
    // An unconfident detection is surfaced, not hidden: it is the most likely reason
    // for a page of odd-looking terms, and the user can override it and re-run.
    metaParts.push(t('report.detectionUncertain'));
  }
  ui.pageMeta.textContent = metaParts.join(' · ');

  const parsing = preview.parsing;
  const stats = preview.statistics;
  if (parsing) {
    const bits = [
      t('report.contentFrom', { selector: parsing.contentSelector }),
      t('report.removed', { count: parsing.removedElements }),
      t('report.kept', { percent: parsing.keptPercentage }),
      t('report.blocks', { count: parsing.blocks }),
    ];
    if (stats) {
      bits.push(t('report.dedup', {
        before: stats.candidatesBeforeDeduplication,
        after: stats.termsAfterDeduplication,
      }));
    }
    ui.parsingReport.textContent = bits.join(' · ');
  }

  ui.termList.replaceChildren();

  if (!preview.terms || preview.terms.length === 0) {
    ui.results.hidden = true;
    showFeedback(
      t('extract.noTerms'),
      preview.note || t('extract.noTermsExplain'),
    );
    return;
  }

  preview.terms.forEach((term, index) => ui.termList.append(renderTerm(term, index)));

  // Everything above the default threshold starts ticked: the common case is
  // "keep most of these", and the user removes rather than re-picks.
  preview.terms.forEach((term, index) => {
    if (term.score >= 0.35) current.selected.add(index);
  });
  syncSelection();

  ui.results.hidden = false;
}

function renderTerm(term, index) {
  const item = document.createElement('li');
  item.className = 'term';
  item.dataset.index = String(index);

  const head = document.createElement('div');
  head.className = 'term-head';

  const checkbox = document.createElement('input');
  checkbox.type = 'checkbox';
  checkbox.id = `term-${index}`;
  checkbox.addEventListener('change', () => {
    checkbox.checked ? current.selected.add(index) : current.selected.delete(index);
    syncSelection();
  });

  const label = document.createElement('label');
  label.className = 'term-label';
  label.htmlFor = checkbox.id;
  label.textContent = term.label;          // textContent, never innerHTML

  const score = document.createElement('div');
  score.className = 'score';
  const scoreValue = document.createElement('div');
  scoreValue.className = 'score-value';
  scoreValue.textContent = term.score.toFixed(2);
  const bar = document.createElement('div');
  bar.className = 'score-bar';
  const fill = document.createElement('div');
  fill.className = 'score-fill';
  fill.style.width = `${Math.round(term.score * 100)}%`;
  bar.append(fill);
  score.append(scoreValue, bar);

  head.append(checkbox, label, score);

  const why = document.createElement('p');
  why.className = 'term-why';
  why.textContent = term.explanation;

  const tags = document.createElement('div');
  tags.className = 'term-tags';
  tags.append(tag(term.language, 'lang'));
  tags.append(tag(`${term.frequency}×`));
  if (term.inTitle) tags.append(tag('in title'));
  if (term.inHeading) tags.append(tag('in heading'));
  if (term.lemma && term.lemma !== term.label.toLowerCase()) tags.append(tag(`lemma: ${term.lemma}`));
  for (const form of (term.surfaceForms || []).slice(1, 3)) tags.append(tag(`also: ${form}`));

  item.append(head, why, tags);

  if (term.contexts?.length) {
    const details = document.createElement('details');
    details.className = 'more';
    const summary = document.createElement('summary');
    summary.textContent = `${term.contexts.length} context${term.contexts.length > 1 ? 's' : ''}`;
    const list = document.createElement('ul');
    list.className = 'contexts';

    for (const context of term.contexts) {
      list.append(renderContext(context));
    }

    details.append(summary, list);
    item.append(details);
  }

  return item;
}

/**
 * One quoted sentence with the term highlighted.
 *
 * The highlight is built by splitting the text and appending a <mark> element, never
 * by string-replacing into innerHTML: the context is page text, and a page containing
 * "<img onerror=...>" must be shown as those characters, not run as markup.
 */
function renderContext(context) {
  const row = document.createElement('li');
  const text = context.context || '';
  const needle = context.surfaceForm || '';
  const at = needle ? text.toLowerCase().indexOf(needle.toLowerCase()) : -1;

  if (at < 0) {
    row.textContent = text;
  } else {
    const mark = document.createElement('mark');
    mark.textContent = text.slice(at, at + needle.length);
    row.append(
      document.createTextNode(text.slice(0, at)),
      mark,
      document.createTextNode(text.slice(at + needle.length)),
    );
  }

  const kind = document.createElement('span');
  kind.className = 'tag';
  kind.textContent = context.blockKind;
  row.append(' ', kind);
  return row;
}

function tag(text, extra) {
  const span = document.createElement('span');
  span.className = extra ? `tag ${extra}` : 'tag';
  span.textContent = text;
  return span;
}

function syncSelection() {
  for (const item of ui.termList.children) {
    const index = Number(item.dataset.index);
    const checked = current.selected.has(index);
    item.classList.toggle('selected', checked);
    item.querySelector('input[type=checkbox]').checked = checked;
  }

  const count = current.selected.size;
  ui.selectionCount.textContent = `${count} of ${current.preview?.terms.length ?? 0} selected`;
  ui.saveTerms.disabled = count === 0;
  ui.saveTerms.textContent = count === 0
    ? t('save.selectTerms')
    : `Save ${count} term${count > 1 ? 's' : ''}`;
}

ui.selectAll.addEventListener('click', () => {
  current.preview?.terms.forEach((_, index) => current.selected.add(index));
  syncSelection();
});

ui.selectNone.addEventListener('click', () => {
  current.selected.clear();
  syncSelection();
});

// --- saving -----------------------------------------------------------------

ui.saveTerms.addEventListener('click', async () => {
  const settings = await getSettings();
  if (!settings.collectionId) {
    openSettings();
    return settingsMessage(t('collection.chooseFirst'), false);
  }

  const chosen = [...current.selected]
    .sort((a, b) => a - b)
    .map((index) => current.preview.terms[index]);

  ui.saveTerms.disabled = true;
  ui.saveTerms.textContent = 'Saving…';

  try {
    const result = await api.saveTerms(settings.collectionId, {
      url: current.preview.url,
      title: current.preview.title || current.preview.capturedTitle || null,
      language: current.preview.language,
      terms: chosen,
    });

    showFeedback(
      `Saved ${result.concepts.length} term(s)`,
      `${result.triplesWritten} triples written, with provenance back to this page.`,
    );
    ui.results.hidden = true;
  } catch (error) {
    if (error instanceof VoxError) showFeedback(error.title, error.detail, true);
    else showFeedback(t('save.failed'), String(error?.message || error), true);
  } finally {
    ui.saveTerms.disabled = false;
    syncSelection();
  }
});

// --- feedback ---------------------------------------------------------------

function showFeedback(title, detail, isError = false) {
  ui.feedbackTitle.textContent = title;
  ui.feedbackDetail.textContent = detail;
  ui.feedback.className = isError ? 'panel error' : 'panel';
  ui.feedback.hidden = false;
}

function hideFeedback() {
  ui.feedback.hidden = true;
}

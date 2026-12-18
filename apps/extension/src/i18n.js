/**
 * Romanian and English interface localization for the popup.
 *
 * Why this exists alongside `_locales/`. Chrome's own `chrome.i18n` follows the
 * *browser's* UI language and cannot be changed from inside an extension, so a user
 * reading Romanian pages in an English Chrome has no way to get a Romanian popup.
 * `_locales/` therefore carries the strings Chrome itself renders -- the extension's
 * name, description and toolbar tooltip, which this code never sees -- and the
 * dictionary below carries the popup's own, with a switch beside it.
 *
 * The choice is stored in chrome.storage.sync, so it follows the user to their other
 * machines along with the rest of the extension's settings.
 *
 * Translation is applied by walking `data-i18n` attributes rather than by templating:
 * the popup's markup is static HTML, and a build step to compile it would be the only
 * build step the extension has.
 */

const dictionaries = {
  en: {
    'settings.toggle': 'Settings',
    'settings.apiAddress': 'API address',
    'settings.identifier': 'Your identifier',
    'settings.identifierHint':
      'A pseudonym, not an email address. It decides which collections you can read and write.',
    'settings.password': 'Password',
    'settings.passwordHint':
      'Used to sign in and then discarded. The extension keeps only the token the API issues, never the password.',
    'settings.signIn': 'Sign in',
    'settings.register': 'Create account',
    'settings.signOut': 'Sign out',
    'settings.collection': 'Collection',
    'settings.reload': 'Reload',
    'settings.newCollection': 'New collection name',
    'settings.create': 'Create',
    'settings.save': 'Save settings',
    'settings.language': 'Interface language',
    'controls.language': 'Language',
    'controls.detect': 'Detect',
    'controls.minScore': 'Min. score',
    'controls.extract': 'Extract from this page',
    'controls.selectionHint': 'Select text on the page first to extract from just that part.',
    'results.selectAll': 'Select all',
    'results.clear': 'Clear',
    'results.save': 'Save selected terms',
    'status.checking': 'Checking the API\u2026',

    // -- popup status and report (P6.1: these were hard-coded English) --------
    'auth.signInToBegin': 'Sign in to begin',
    'auth.signInExplain':
      'VoX needs to know who you are before it can read or write a collection.',
    'auth.identifierRequired': 'An identifier is required.',
    'auth.notAnEmail': 'Use a pseudonym, not an email address.',
    'auth.passwordRequired': 'A password is required.',
    'auth.signedOut': 'Signed out.',
    'collection.nameRequired': 'Give the collection a name.',
    'collection.chooseFirst': 'Choose or create a collection first.',
    'extract.capturing': 'Capturing\u2026',
    'extract.analysing': 'Analysing page\u2026',
    'extract.noActiveTab': 'No active tab.',
    'extract.captureFailed': 'Capture failed.',
    'extract.failed': 'Extraction failed',
    'extract.noTerms': 'No terms found',
    'extract.noTermsExplain': 'Nothing passed the minimum score. Lower it and try again.',
    'save.selectTerms': 'Select terms to save',
    'save.failed': 'Save failed',

    // The extraction report. Placeholders are filled by the popup, so a translation
    // can put the number where its own grammar wants it.
    'report.wholePage': 'whole page',
    'report.selection': 'selection',
    'report.language': 'language: {language}',
    'report.detectionUncertain': 'detection uncertain \u2014 set the language above and re-extract',
    'report.contentFrom': 'content from <{selector}>',
    'report.removed': '{count} element(s) removed',
    'report.kept': '{percent}% of the HTML kept as text',
    'report.blocks': '{count} block(s)',
    'report.dedup': '{before}\u2192{after} after dedup',
  },
  ro: {
    'settings.toggle': 'Setări',
    'settings.apiAddress': 'Adresa API',
    'settings.identifier': 'Identificatorul tău',
    'settings.identifierHint':
      'Un pseudonim, nu o adresă de e-mail. Decide ce colecții poți citi și modifica.',
    'settings.password': 'Parolă',
    'settings.passwordHint':
      'Folosită pentru autentificare, apoi eliminată. Extensia păstrează doar tokenul emis de API, niciodată parola.',
    'settings.signIn': 'Autentificare',
    'settings.register': 'Creează cont',
    'settings.signOut': 'Deconectare',
    'settings.collection': 'Colecție',
    'settings.reload': 'Reîncarcă',
    'settings.newCollection': 'Numele noii colecții',
    'settings.create': 'Creează',
    'settings.save': 'Salvează setările',
    'settings.language': 'Limba interfeței',
    'controls.language': 'Limbă',
    'controls.detect': 'Detectează',
    'controls.minScore': 'Scor minim',
    'controls.extract': 'Extrage din această pagină',
    'controls.selectionHint':
      'Selectează mai întâi text în pagină pentru a extrage doar din acea parte.',
    'results.selectAll': 'Selectează tot',
    'results.clear': 'Golește',
    'results.save': 'Salvează termenii selectați',
    'status.checking': 'Se verific\u0103 API-ul\u2026',

    // -- stare \u0219i raport (P6.1) -------------------------------------------
    'auth.signInToBegin': 'Autentific\u0103-te pentru a \u00eencepe',
    'auth.signInExplain':
      'VoX trebuie s\u0103 \u0219tie cine e\u0219ti \u00eenainte de a citi sau scrie \u00eentr-o colec\u021bie.',
    'auth.identifierRequired': 'Identificatorul este obligatoriu.',
    'auth.notAnEmail': 'Folose\u0219te un pseudonim, nu o adres\u0103 de e-mail.',
    'auth.passwordRequired': 'Parola este obligatorie.',
    'auth.signedOut': 'Te-ai deconectat.',
    'collection.nameRequired': 'D\u0103 un nume colec\u021biei.',
    'collection.chooseFirst': 'Alege sau creeaz\u0103 mai \u00eent\u00e2i o colec\u021bie.',
    'extract.capturing': 'Se capteaz\u0103\u2026',
    'extract.analysing': 'Se analizeaz\u0103 pagina\u2026',
    'extract.noActiveTab': 'Nicio fil\u0103 activ\u0103.',
    'extract.captureFailed': 'Captura a e\u0219uat.',
    'extract.failed': 'Extragerea a e\u0219uat',
    'extract.noTerms': 'Niciun termen g\u0103sit',
    'extract.noTermsExplain':
      'Nimic nu a trecut de scorul minim. Coboar\u0103-l \u0219i \u00eencearc\u0103 din nou.',
    'save.selectTerms': 'Selecteaz\u0103 termenii de salvat',
    'save.failed': 'Salvarea a e\u0219uat',

    'report.wholePage': 'toat\u0103 pagina',
    'report.selection': 'selec\u021bie',
    'report.language': 'limb\u0103: {language}',
    'report.detectionUncertain':
      'detec\u021bie nesigur\u0103 \u2014 alege limba mai sus \u0219i extrage din nou',
    'report.contentFrom': 'con\u021binut din <{selector}>',
    'report.removed': '{count} element(e) eliminate',
    'report.kept': '{percent}% din HTML p\u0103strat ca text',
    'report.blocks': '{count} bloc(uri)',
    'report.dedup': '{before}\u2192{after} dup\u0103 deduplicare',
  },
};

const STORAGE_KEY = 'uiLanguage';

let current = 'en';

/** The stored choice, else the browser's language, else English. */
export async function loadLanguage() {
  try {
    const stored = await chrome.storage.sync.get(STORAGE_KEY);
    if (stored[STORAGE_KEY] === 'en' || stored[STORAGE_KEY] === 'ro') {
      current = stored[STORAGE_KEY];
      return current;
    }
  } catch {
    // Storage unavailable; fall through to the browser's language.
  }

  const uiLanguage = (chrome.i18n?.getUILanguage?.() ?? 'en').split('-')[0];
  current = uiLanguage === 'ro' ? 'ro' : 'en';
  return current;
}

export async function setLanguage(language) {
  current = language === 'ro' ? 'ro' : 'en';
  try {
    await chrome.storage.sync.set({ [STORAGE_KEY]: current });
  } catch {
    // A failed write only costs the preference on the next open.
  }
  apply();
  return current;
}

export function language() {
  return current;
}

export function t(key, values) {
  // Falls back to the key rather than to English: a key rendered raw is a missing
  // translation somebody notices, where silent English is one nobody does.
  const message = dictionaries[current][key] ?? key;
  if (!values) return message;

  // Named placeholders, so a translation can put the number where its own grammar
  // wants it rather than where English happens to put it.
  return message.replace(/\{(\w+)\}/g, (whole, name) =>
    name in values ? String(values[name]) : whole);
}

/**
 * Translates the document in place.
 *
 * `data-i18n` sets textContent; `data-i18n-placeholder` and `data-i18n-title` set the
 * matching attribute, because a placeholder and a tooltip are interface text too.
 */
export function apply(root = document) {
  for (const node of root.querySelectorAll('[data-i18n]')) {
    node.textContent = t(node.dataset.i18n);
  }
  for (const node of root.querySelectorAll('[data-i18n-placeholder]')) {
    node.placeholder = t(node.dataset.i18nPlaceholder);
  }
  for (const node of root.querySelectorAll('[data-i18n-title]')) {
    node.title = t(node.dataset.i18nTitle);
  }
  document.documentElement.lang = current;
}

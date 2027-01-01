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
    "bar.dashboard": "Dashboard",
    "settings.toggle": "Settings",
    "settings.identifier": "Your identifier",
    "settings.identifierHint": "A pseudonym, not an email address.",
    "settings.password": "Password",
    "settings.signIn": "Sign in",
    "settings.register": "Create account",
    "settings.signOut": "Sign out",
    "settings.collection": "Collection",
    "settings.reload": "Reload",
    "settings.newCollection": "New collection name",
    "settings.create": "Create",
    "settings.save": "Save settings",
    "settings.language": "Interface language",
    "controls.language": "Language",
    "controls.detect": "Detect",
    "controls.minScore": "Min. score",
    "controls.extract": "Extract from this page",
    "controls.selectionHint":
      "Select text on the page first to extract from just that part.",
    "results.selectAll": "Select all",
    "results.clear": "Clear",
    "results.save": "Save selected terms",
    "status.checking": "Checking the API\u2026",

    // -- popup status and report ---------------------------------------------
    "auth.signInToBegin": "Sign in to begin",
    "auth.signInExplain":
      "VoX needs to know who you are before it can read or write a collection.",
    "auth.identifierRequired": "An identifier is required.",
    "auth.notAnEmail": "Use a pseudonym, not an email address.",
    "auth.passwordRequired": "A password is required.",
    "auth.signedOut": "Signed out.",
    "collection.nameRequired": "Give the collection a name.",
    "collection.chooseFirst": "Choose or create a collection first.",
    "extract.capturing": "Capturing\u2026",
    "extract.analysing": "Analysing page\u2026",
    "extract.failed": "Extraction failed",
    "extract.noTerms": "No terms found",
    "extract.noTermsExplain":
      "Nothing passed the minimum score. Lower it and try again.",
    "save.selectTerms": "Select terms to save",
    "save.failed": "Save failed",

    // The extraction report. Placeholders are filled by the popup, so a translation
    // can put the number where its own grammar wants it.
    "report.wholePage": "whole page",
    "report.selection": "selection",
    "report.language": "language: {language}",
    "report.detectionUncertain":
      "detection uncertain, set the language above and re-extract",
    "report.contentFrom": "content from <{selector}>",
    "report.removedOne": "{count} element removed",
    "report.removedFew": "{count} elements removed",
    "report.removedMany": "{count} elements removed",
    "report.kept": "{percent}% of the HTML kept as text",
    "report.blocksOne": "{count} block",
    "report.blocksFew": "{count} blocks",
    "report.blocksMany": "{count} blocks",
    "report.dedup": "{before}\u2192{after} after dedup",

    // -- generated text ------------------------------------------------------
    "popup.title": "VoX - Extract vocabulary",
    "settings.identifierPlaceholder": "e.g. student-01",
    "settings.passwordPlaceholder": "at least 12 characters",
    "settings.saved": "Saved.",
    "auth.signedInAs": "Signed in as {who}.",
    "collection.none": "(none yet)",
    "collection.noneYet": "(none yet, create one below)",
    "collection.created": 'Created "{title}".',
    "extract.analysingSelectionOne": "Analysing selection ({count} char)…",
    "extract.analysingSelectionFew": "Analysing selection ({count} chars)…",
    "extract.analysingSelectionMany": "Analysing selection ({count} chars)…",
    "term.inTitle": "in title",
    "term.inHeading": "in heading",
    "term.lemma": "lemma: {lemma}",
    "term.also": "also: {form}",
    "term.contextsOne": "{count} context",
    "term.contextsFew": "{count} contexts",
    "term.contextsMany": "{count} contexts",
    "blockKind.Paragraph": "Paragraph",
    "blockKind.Heading": "Heading",
    "blockKind.ListItem": "List item",
    "blockKind.TableCell": "Table cell",
    "blockKind.Quote": "Quote",
    "blockKind.Code": "Code",
    "selection.count": "{count} of {total} selected",
    "save.buttonOne": "Save {count} term",
    "save.buttonFew": "Save {count} terms",
    "save.buttonMany": "Save {count} terms",
    "save.saving": "Saving…",
    "save.savedOne": "Saved {count} term",
    "save.savedFew": "Saved {count} terms",
    "save.savedMany": "Saved {count} terms",
    "save.triplesOne":
      "{count} triple written, with provenance back to this page.",
    "save.triplesFew":
      "{count} triples written, with provenance back to this page.",
    "save.triplesMany":
      "{count} triples written, with provenance back to this page.",
    "health.healthy": "API healthy",
    "health.degraded": "API degraded",
    "health.triplesOne": "store {count} triple",
    "health.triplesFew": "store {count} triples",
    "health.triplesMany": "store {count} triples",
    "health.storeReachable": "store reachable",
    "health.storeUnreachable": "store unreachable: {error}",
    "health.nlp": "NLP {languages}",
    "health.nlpNoModels": "NLP no models",
    "health.nlpUnreachable": "NLP unreachable: {error}",
    "health.unknownError": "unknown",

    // -- failures noticed by the extension itself ----------------------------
    "client.unreachable.title": "Cannot reach VoX",
    "client.unreachable":
      "Check your connection and try again.",
    "client.not_signed_in.title": "Not signed in",
    "client.not_signed_in":
      "Open Settings and sign in before extracting. Your identifier is a pseudonym, and it decides which collections you can write to.",
    "client.session_expired.title": "Session expired",
    "client.session_expired":
      "Your sign-in has expired. Open Settings and sign in again.",
    "client.nothing_captured":
      "Nothing could be captured from this tab. Chrome blocks extensions on its own pages (chrome://, the Web Store); try an ordinary web page.",
    "client.no_active_tab": "No active tab.",

    // -- API error codes, worded as in apps/web/src/i18n.tsx -----------------
    "error.unknown": "The request could not be completed.",
    "error.not_authenticated": "Please sign in to continue.",
    "error.session_expired": "Your session has expired. Please sign in again.",
    "error.invalid_credentials":
      "That identifier and password were not recognised.",
    "error.identifier_unavailable": "That identifier is already taken.",
    "error.too_many_attempts":
      "Too many failed attempts. Try again in {seconds} seconds.",
    "error.collection_not_found": "That collection is not available.",
    "error.concept_not_found": "That term is not available.",
    "error.relation_not_found": "These terms do not have this relation.",
    "error.relation_conflict": "This relation contradicts the existing ones, so it was not added.",
    "error.mapping_not_found": "This decision no longer exists.",
    "error.source_already_linked":
      "This term already has a link in this source. Unlink it to choose another one.",
    "error.invalid_request": "The request was not valid.",
    "error.malformed_request": "The request could not be read.",
    "error.unsupported_language": "That language is not supported.",
    "error.search_text_too_long": "The search text is too long.",
    "error.unknown_filter": "That filter is not recognised.",
    "error.unknown_decision": "That decision is not recognised.",
    "error.unknown_source": "That source is not recognised.",
    "error.nothing_to_change": "There was nothing to change.",
    "error.no_label": "A term needs at least one label.",
    "error.invalid_capture": "The captured page could not be read.",
    "error.invalid_save_request": "The terms could not be saved as sent.",
    "error.unusable_topic": "That topic cannot be used.",
    "error.shacl_violation":
      "The data does not fit the vocabulary model, so nothing was stored.",
    "error.analysis_unavailable":
      "The analysis service is unavailable. Please try again shortly.",
    "error.knowledge_source_unavailable":
      "Wikidata does not respond, so nothing was saved. Please try again shortly.",
    "error.unexpected_error": "Something went wrong at the server.",
    violationsOne: "{count} validation violation",
    violationsFew: "{count} validation violations",
    violationsMany: "{count} validation violations",
  },
  ro: {
    "bar.dashboard": "Panou",
    "settings.toggle": "Setări",
    "settings.identifier": "Identificatorul tău",
    "settings.identifierHint":
      "Un pseudonim, nu o adresă de e-mail. Decide ce colecții poți citi și modifica.",
    "settings.password": "Parolă",
    "settings.signIn": "Autentificare",
    "settings.register": "Creează cont",
    "settings.signOut": "Deconectare",
    "settings.collection": "Colecție",
    "settings.reload": "Reîncarcă",
    "settings.newCollection": "Numele noii colecții",
    "settings.create": "Creează",
    "settings.save": "Salvează setările",
    "settings.language": "Limba interfeței",
    "controls.language": "Limbă",
    "controls.detect": "Detectează",
    "controls.minScore": "Scor minim",
    "controls.extract": "Extrage din această pagină",
    "controls.selectionHint":
      "Selectează mai întâi text în pagină pentru a extrage doar din acea parte.",
    "results.selectAll": "Selectează tot",
    "results.clear": "Golește",
    "results.save": "Salvează termenii selectați",
    "status.checking": "Se verific\u0103 API-ul\u2026",

    // -- stare \u0219i raport -------------------------------------------
    "auth.signInToBegin": "Autentific\u0103-te pentru a \u00eencepe",
    "auth.signInExplain":
      "VoX trebuie s\u0103 \u0219tie cine e\u0219ti \u00eenainte de a citi sau scrie \u00eentr-o colec\u021bie.",
    "auth.identifierRequired": "Identificatorul este obligatoriu.",
    "auth.notAnEmail":
      "Folose\u0219te un pseudonim, nu o adres\u0103 de e-mail.",
    "auth.passwordRequired": "Parola este obligatorie.",
    "auth.signedOut": "Te-ai deconectat.",
    "collection.nameRequired": "D\u0103 un nume colec\u021biei.",
    "collection.chooseFirst":
      "Alege sau creeaz\u0103 mai \u00eent\u00e2i o colec\u021bie.",
    "extract.capturing": "Se capteaz\u0103\u2026",
    "extract.analysing": "Se analizeaz\u0103 pagina\u2026",
    "extract.failed": "Extragerea a e\u0219uat",
    "extract.noTerms": "Niciun termen g\u0103sit",
    "extract.noTermsExplain":
      "Nimic nu a trecut de scorul minim. Coboar\u0103-l \u0219i \u00eencearc\u0103 din nou.",
    "save.selectTerms": "Selecteaz\u0103 termenii de salvat",
    "save.failed": "Salvarea a e\u0219uat",

    "report.wholePage": "toat\u0103 pagina",
    "report.selection": "selec\u021bie",
    "report.language": "limb\u0103: {language}",
    "report.detectionUncertain":
      "detec\u021bie nesigur\u0103, alege limba mai sus \u0219i extrage din nou",
    "report.contentFrom": "con\u021binut din <{selector}>",
    "report.removedOne": "{count} element eliminat",
    "report.removedFew": "{count} elemente eliminate",
    "report.removedMany": "{count} de elemente eliminate",
    "report.kept": "{percent}% din HTML p\u0103strat ca text",
    "report.blocksOne": "{count} bloc",
    "report.blocksFew": "{count} blocuri",
    "report.blocksMany": "{count} de blocuri",
    "report.dedup": "{before}\u2192{after} dup\u0103 deduplicare",

    // -- text generat --------------------------------------------------------
    "popup.title": "VoX - Extrage vocabular",
    "settings.identifierPlaceholder": "de ex. student-01",
    "settings.passwordPlaceholder": "cel puțin 12 caractere",
    "settings.saved": "Salvat.",
    "auth.signedInAs": "Autentificat ca {who}.",
    "collection.none": "(niciuna încă)",
    "collection.noneYet": "(niciuna încă, creează una mai jos)",
    "collection.created": "Colecția „{title}” a fost creată.",
    "extract.analysingSelectionOne":
      "Se analizează selecția ({count} caracter)…",
    "extract.analysingSelectionFew":
      "Se analizează selecția ({count} caractere)…",
    "extract.analysingSelectionMany":
      "Se analizează selecția ({count} de caractere)…",
    "term.inTitle": "în titlu",
    "term.inHeading": "în subtitlu",
    "term.lemma": "lemă: {lemma}",
    "term.also": "și: {form}",
    "term.contextsOne": "{count} context",
    "term.contextsFew": "{count} contexte",
    "term.contextsMany": "{count} de contexte",
    "blockKind.Paragraph": "Paragraf",
    "blockKind.Heading": "Titlu",
    "blockKind.ListItem": "Element de listă",
    "blockKind.TableCell": "Celulă de tabel",
    "blockKind.Quote": "Citat",
    "blockKind.Code": "Cod",
    "selection.count": "{count} din {total} selectați",
    "save.buttonOne": "Salvează {count} termen",
    "save.buttonFew": "Salvează {count} termeni",
    "save.buttonMany": "Salvează {count} de termeni",
    "save.saving": "Se salvează…",
    "save.savedOne": "S-a salvat {count} termen",
    "save.savedFew": "S-au salvat {count} termeni",
    "save.savedMany": "S-au salvat {count} de termeni",
    "save.triplesOne":
      "{count} triplet scris, cu proveniență către această pagină.",
    "save.triplesFew":
      "{count} triplete scrise, cu proveniență către această pagină.",
    "save.triplesMany":
      "{count} de triplete scrise, cu proveniență către această pagină.",
    "health.healthy": "API funcțional",
    "health.degraded": "API degradat",
    "health.triplesOne": "depozit: {count} triplet",
    "health.triplesFew": "depozit: {count} triplete",
    "health.triplesMany": "depozit: {count} de triplete",
    "health.storeReachable": "depozit accesibil",
    "health.storeUnreachable": "depozit inaccesibil: {error}",
    "health.nlp": "NLP {languages}",
    "health.nlpNoModels": "NLP fără modele",
    "health.nlpUnreachable": "NLP inaccesibil: {error}",
    "health.unknownError": "eroare necunoscută",

    // -- erori observate chiar de extensie ------------------------------------
    "client.unreachable.title": "VoX nu poate fi contactat",
    "client.unreachable":
      "Verifică conexiunea și încearcă din nou.",
    "client.not_signed_in.title": "Neautentificat",
    "client.not_signed_in":
      "Deschide Setări și autentifică-te înainte de extragere. Identificatorul tău este un pseudonim și decide în ce colecții poți scrie.",
    "client.session_expired.title": "Sesiune expirată",
    "client.session_expired":
      "Autentificarea a expirat. Deschide Setări și autentifică-te din nou.",
    "client.nothing_captured":
      "Nu s-a putut captura nimic din această filă. Chrome blochează extensiile pe propriile pagini (chrome://, Web Store); încearcă o pagină web obișnuită.",
    "client.no_active_tab": "Nicio filă activă.",

    // -- codurile de eroare ale API-ului, ca în apps/web/src/i18n.tsx --------
    "error.unknown": "Cererea nu a putut fi finalizată.",
    "error.not_authenticated": "Autentifică-te pentru a continua.",
    "error.session_expired": "Sesiunea a expirat. Autentifică-te din nou.",
    "error.invalid_credentials":
      "Identificatorul sau parola nu au fost recunoscute.",
    "error.identifier_unavailable": "Identificatorul este deja folosit.",
    "error.too_many_attempts":
      "Prea multe încercări eșuate. Reîncearcă peste {seconds} secunde.",
    "error.collection_not_found": "Colecția nu este disponibilă.",
    "error.concept_not_found": "Termenul nu este disponibil.",
    "error.relation_not_found": "Acești termeni nu au această relație.",
    "error.relation_conflict": "Relația le contrazice pe cele existente, așa că nu a fost adăugată.",
    "error.mapping_not_found": "Această decizie nu mai există.",
    "error.source_already_linked":
      "Termenul are deja o legătură în această sursă. Dezleag-o ca să alegi alta.",
    "error.invalid_request": "Cererea nu a fost validă.",
    "error.malformed_request": "Cererea nu a putut fi citită.",
    "error.unsupported_language": "Limba nu este acceptată.",
    "error.search_text_too_long": "Textul căutat este prea lung.",
    "error.unknown_filter": "Filtrul nu este recunoscut.",
    "error.unknown_decision": "Decizia nu este recunoscută.",
    "error.unknown_source": "Sursa nu este recunoscută.",
    "error.nothing_to_change": "Nu era nimic de modificat.",
    "error.no_label": "Un termen are nevoie de cel puțin o etichetă.",
    "error.invalid_capture": "Pagina capturată nu a putut fi citită.",
    "error.invalid_save_request":
      "Termenii nu au putut fi salvați așa cum au fost trimiși.",
    "error.unusable_topic": "Subiectul nu poate fi folosit.",
    "error.shacl_violation":
      "Datele nu respectă modelul vocabularului, așa că nu s-a stocat nimic.",
    "error.analysis_unavailable":
      "Serviciul de analiză nu este disponibil. Reîncearcă în scurt timp.",
    "error.knowledge_source_unavailable":
      "Wikidata nu răspunde, așa că nu s-a salvat nimic. Reîncearcă în scurt timp.",
    "error.unexpected_error": "A apărut o eroare pe server.",
    violationsOne: "{count} încălcare de validare",
    violationsFew: "{count} încălcări de validare",
    violationsMany: "{count} de încălcări de validare",
  },
};

const STORAGE_KEY = "uiLanguage";

let current = "en";

/** The stored choice, else the browser's language, else English. */
export async function loadLanguage() {
  try {
    const stored = await chrome.storage.sync.get(STORAGE_KEY);
    if (stored[STORAGE_KEY] === "en" || stored[STORAGE_KEY] === "ro") {
      current = stored[STORAGE_KEY];
      return current;
    }
  } catch {
    // Storage unavailable; fall through to the browser's language.
  }

  const uiLanguage = (chrome.i18n?.getUILanguage?.() ?? "en").split("-")[0];
  current = uiLanguage === "ro" ? "ro" : "en";
  return current;
}

export async function setLanguage(language) {
  current = language === "ro" ? "ro" : "en";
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

export function has(key) {
  return Object.hasOwn(dictionaries[current], key);
}

/**
 * A counted message, in the form the count takes: `key` plus One, Few or Many.
 *
 * The same rule as pluralKey in apps/web/src/i18n.tsx. Romanian has three forms
 * (1 termen, 4 termeni, 20 de termeni); English carries the same word in the last two.
 */
export function tn(key, count, values) {
  const lastTwo = Math.abs(count) % 100;
  let form = "Many";
  if (lastTwo !== 11 && Math.abs(count) % 10 === 1) form = "One";
  else if (lastTwo === 0 || (lastTwo >= 2 && lastTwo <= 19)) form = "Few";
  return t(key + form, { count, ...values });
}

/**
 * Writes generated text into a node and remembers how, so that a change of language
 * rewrites it where it stands. Ticked terms and opened details are left alone.
 */
export function live(node, write) {
  node.voxWrite = write;
  write(node);
}

export function t(key, values) {
  // Falls back to the key rather than to English: a key rendered raw is a missing
  // translation somebody notices, where silent English is one nobody does.
  const message = dictionaries[current][key] ?? key;
  if (!values) return message;

  // Named placeholders, so a translation can put the number where its own grammar
  // wants it rather than where English happens to put it.
  return message.replace(/\{(\w+)\}/g, (whole, name) =>
    name in values ? String(values[name]) : whole,
  );
}

/**
 * Translates the document in place.
 *
 * `data-i18n` sets textContent; `data-i18n-placeholder` and `data-i18n-title` set the
 * matching attribute, because a placeholder and a tooltip are interface text too.
 * Generated text goes last, so it wins over the static text the same node started with.
 */
export function apply(root = document) {
  for (const node of root.querySelectorAll("[data-i18n]")) {
    node.textContent = t(node.dataset.i18n);
  }
  for (const node of root.querySelectorAll("[data-i18n-placeholder]")) {
    node.placeholder = t(node.dataset.i18nPlaceholder);
  }
  for (const node of root.querySelectorAll("[data-i18n-title]")) {
    node.title = t(node.dataset.i18nTitle);
  }
  for (const node of root.querySelectorAll("*")) {
    node.voxWrite?.(node);
  }
  document.documentElement.lang = current;
}

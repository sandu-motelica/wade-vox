import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";

/**
 * Romanian and English interface localization.
 *
 * Two deliberate choices.
 *
 * The dictionary is a plain object keyed by a dotted string, not a library. The
 * application has one screenful of strings per view; i18next would add a runtime,
 * a plugin chain and an async loader to express what a record literal says, and the
 * project's rule is no abstraction without a second caller.
 *
 * The type is derived from the English dictionary, so a key that exists in English
 * and not in Romanian fails the build rather than falling back silently at runtime.
 * A missing translation that renders the key is a bug a reviewer sees; one that
 * renders the English is a bug nobody sees.
 *
 * This is the interface language only. It is independent of the *content* language
 * a query asks the API for: a Romanian speaker may well want to read an English
 * vocabulary, so the two are separate choices rather than one.
 */
const en = {
  "signin.signIn": "Sign in",
  "signin.createAccount": "Create an account",
  "signin.createButton": "Create account",
  "signin.haveAccount": "I already have an account",
  "signin.pseudonym":
    "Your identifier is a pseudonym, not an email address. Identifier containing “@” is refused.",
  "signin.identifier": "Identifier",
  "signin.password": "Password",
  "signin.passwordHint":
    "At least 12 characters.",
  "signin.working": "Working…",
  "signin.unreachable": "The API could not be reached. Is the Core API running?",
  "app.signedInAs": "signed in as",
  "app.signOut": "Sign out",
  "nav.collections": "Collections",
  "nav.recommendations": "Recommendations",
  "nav.graph": "Knowledge graph",
  "nav.profile": "Profile",
  "common.back": "Back",
  "common.loading": "Loading…",
  "common.none": "Nothing to show.",
  "common.language": "Interface language",
  "common.contentLanguage": "Content language",
  "common.retry": "Try again",
  "common.close": "Close",
  "profile.title": "Your interests",
  "profile.intro":
    "Weights steer recommendations. A topic at zero is not a dislike, it simply carries no weight.",
  "profile.save": "Save preferences",
  "profile.saved": "Saved.",
  "profile.topicsFromStore": "Topics are read from the triple store, not hard-coded.",
  "profile.conceptCount": "concepts",
  "rec.heading": "Recommendations",
  "rec.coldStart": "Popular starting points",
  "rec.personalized": "Personalized for you",
  "rec.considered": "concept(s) considered",
  "rec.suppressed": "already in your collections or acted on, left out",
  "rec.rankedIn": "ranked in",
  "rec.coldStartHint":
    "Nothing is known about your interests yet, so these are ranked by how many concepts each one connects to. Set your interests under Profile, save terms to a collection, or react to a few of these, and the ranking becomes personal.",
  "rec.ranking": "Ranking…",
  "rec.whyNumbers": "Why these numbers",
  "rec.scoreTitle": "Hybrid score, 0 to 1",
  "rec.add": "Add to collection",
  "rec.chooseCollection": "Choose a collection",
  "rec.noCollections": "You have no collections yet.",
  "rec.createCollection": "Create a collection",
  "rec.moreLikeThis": "More like this",
  "rec.notInterested": "Not interested",
  "rec.added": "“{label}” was added to “{collection}”.",
  "rec.liked": "“{label}” left the list. You will see more concepts related to it.",
  "rec.dismissed": "“{label}” will not be suggested again.",
  "rec.empty": "Nothing left to recommend. You have acted on everything in the candidate pool.",
  "rec.fallback": "fallback",
  "rec.fallbackHint": "No label in the content language; showing another one.",
  "rec.strategyColdStart": "ranked by how many concepts each one connects to",
  "rec.strategyHybrid": "combined from:",
  "rec.weight": "weight",
  "reason.content_no_history":
    "No content signal: nothing has been saved or liked yet, so there is nothing to be similar to.",
  "reason.content_nothing_shared":
    "Shares no neighbour with anything you have engaged with.",
  "reason.content_shared_one":
    "Shares {count} semantic feature with concepts you have engaged with.",
  "reason.content_shared_few":
    "Shares {count} semantic features with concepts you have engaged with.",
  "reason.content_shared_many":
    "Shares {count} semantic features with concepts you have engaged with.",
  "reason.profile_not_declared": "No profile signal: no topics or languages declared yet.",
  "reason.profile_interest": "Matches your declared interest in {topic}.",
  "reason.profile_outside_topics": "Outside the topics you declared.",
  "reason.profile_labelled": "Labelled in {languages}.",
  "reason.profile_not_labelled": "Not labelled in a language you asked for.",
  "reason.profile_nothing_applies": "No declared topic or language applies.",
  "reason.behaviour_no_history": "No behaviour signal: no interactions recorded yet.",
  "reason.behaviour_nothing_shared": "None of its features appear in your history.",
  "reason.behaviour_activity_share":
    "{percent}% of your recorded activity involves one of its features.",
  "reason.cold_start":
    "Ranked by how many concepts it connects to, because nothing is known about you yet.",
  "reason.ranked_low": "Ranked low: none of the available signals support this concept strongly.",
  "signal.sourceScore": "label match",
  "signal.contextOverlap": "page context",
  "signal.sourceAgreement": "both sources",
  "signal.descriptionPresent": "described",
  "signal.content": "similar to yours",
  "signal.profile": "your interests",
  "signal.behaviour": "your activity",
  "signal.coldStart": "connections",
  "signal.contributed": "{name} contributed {value} of a possible {weight}",
  "reason.never": "Reasoning has not been run on this collection.",
  "reason.lastRun": "Last run",
  "reason.present": "derived statements are stored",
  "reason.staleWarning":
    "The data has changed since reasoning last ran, so what is stored may no longer follow from it. Run it again to bring the two back together.",
  "reason.refresh": "Run reasoning again",
  "map.heading": "Links of",
  "map.none": "This term is not linked to any entity yet.",
  "map.confirmedOn": "Confirmed on",
  "map.addedManually": "Added by hand on",
  "map.score": "score",
  "map.unlink": "Unlink",
  "map.relationSuggestions": "Relation suggestions for this term: {count}.",
  "map.sourceLinked": "{source}: you already have a link. Unlink it to choose another one.",
  "map.rejected": "Rejected suggestions",
  "map.restore": "Restore",
  "map.asking": "Asking Wikidata and DBpedia…",
  "map.noCandidates": "There are no suggestions. You can enter an IRI by hand below.",
  "map.bestMatch": "best match",
  "map.open": "Open",
  "map.confirm": "Confirm",
  "map.saving": "Saving…",
  "map.reject": "Reject",
  "map.manualHeading": "Add an IRI by hand",
  "map.manualHint":
    "Enter the IRI of the right entity, or the address of its page. The link is recorded as manual, has no score, and is exported with your decision attached.",
  "map.useIri": "Use this IRI",
  "map.sourceUnavailable": "is unavailable.",
  "map.remainingSource": "Ranking below uses the remaining source only.",
  "map.candidatesIn": "candidate(s) in",
  "map.rankedAgainst": "ranked against",
  "map.otherTerms": "other term(s) in this collection",
  "map.sourcesFailed": "Could not reach the knowledge sources.",
  "map.loadFailed": "Could not load this term's links.",
  "map.saveFailed": "Could not save.",
  "terms.heading": "Terms",
  "terms.search": "Search",
  "terms.searchHint": "Matches labels in both languages",
  "terms.show": "Show",
  "terms.labelsIn": "Labels in",
  "terms.filterAny": "All terms",
  "terms.filterUnmapped": "Not linked",
  "terms.filterMapped": "Linked",
  "terms.filterConfirmed": "Confirmed",
  "terms.filterRejected": "Rejected candidate",
  "terms.colTerm": "Term",
  "terms.colMentions": "Mentions",
  "terms.colLinkedTo": "Linked to",
  "terms.notLinked": "not linked",
  "source.Wikidata": "Wikidata",
  "source.DBpedia": "DBpedia",
  "source.SchemaOrg": "Schema.org",
  "source.LocalTaxonomy": "other source",
  "terms.graph": "Graph",
  "terms.link": "Link",
  "terms.edit": "Edit",
  "terms.delete": "Delete",
  "terms.keep": "Keep",
  "terms.confirmDelete": "Delete this term?",
  "terms.noMatch": "No term matches this search and filter.",
  "terms.emptyCollection":
    "This collection has no terms yet. Capture a page with the browser extension.",
  "terms.loadFailed": "Could not load this collection.",
  "terms.deleteFailed": "Could not delete it.",
  "collections.heading": "Collections",
  "collections.new": "New collection",
  "collections.newHint":
    "The title and the description are saved as English text, because that is the interface language.",
  "collections.title": "Title",
  "collections.description": "Description",
  "collections.create": "Create collection",
  "collections.creating": "Creating…",
  "collections.yours": "Your collections",
  "collections.empty":
    "Nothing here yet. Create a collection above, then capture a page with the browser extension to fill it.",
  "collections.untitled": "Untitled",
  "collections.colCollection": "Collection",
  "collections.colCreated": "Created",
  "collections.loadFailed": "Could not load collections.",
  "collections.createFailed": "Could not create it.",
  "collections.confirmDelete": "Delete this collection and all its terms? This cannot be undone.",
  "profile.heading": "Profile",
  "profile.stored":
    "What you declare here is stored as RDF in your own profile graph and read by the recommendation service. Nothing else reads it, and it holds no personal data, only topics and a language.",
  "profile.notInterested": "not interested",
  "profile.labelLanguage": "Label language",
  "profile.labelLanguageHint":
    "One language, because the semantic model allows one. It selects which labels are shown; where a label is missing in it, the fallback is marked rather than hidden.",
  "profile.saving": "Saving…",
  "profile.savedDetail": "Saved. Your recommendations have changed.",
  "graph.title": "Knowledge graph",
  "graph.intro":
    "One step from the selected concept. Dashed edges were derived by a reasoning rule rather than asserted by a person.",
  "graph.pick": "Choose a concept",
  "graph.asserted": "asserted",
  "graph.inferred": "inferred",
  "graph.page": "source page",
  "graph.empty": "This concept has no neighbours yet.",
  "graph.filter": "Show",
  "graph.filterAll": "Everything",
  "graph.filterConcepts": "Concepts only",
  "graph.filterInferred": "Inferred only",
  "graph.navigateHint": "Select a neighbour to centre the view on it.",
  "share.title": "Sharing and export",
  "share.private": "Private: only you can see this collection.",
  "share.public": "Published: anyone with the link can read these concepts.",
  "share.publish": "Publish",
  "share.withdraw": "Make private",
  "share.publishedAt": "published",
  "share.publicLink": "Public link",
  "share.copy": "Copy link",
  "share.copied": "Copied",
  "share.openPublicPage": "Open the public page",
  "share.viewAs": "Open as:",
  "share.download": "Download the complete vocabulary",
  "share.downloadHint":
    "Works for private collections too. The file also contains the pages where you found the terms and your pseudonymous identifier. To give the vocabulary to others, share the public link instead.",
  "share.warning":
    "Publishing makes every concept in this collection readable by anyone, with no sign-in. Your account name, your reading history and your other collections are never included.",
  "reason.title": "Reasoning",
  "reason.pending": "would be added",
  "reason.run": "Materialize entailments",
  "reason.added": "triples added",
  "reason.rounds": "rounds",
  "reason.none": "Nothing left to infer.",
  "reason.explain":
    "Rules derive what the data already entails: the inverse of a hierarchy edge, the transitive closure of broader, and the symmetry of related.",

  // -- relations between terms ---------------------------------------
  "terms.relations": "Relations",
  "rel.heading": "Relations of",
  "rel.broader": "More general",
  "rel.narrower": "More specific",
  "rel.related": "Related",
  "rel.none": "This term has no relations yet.",
  "rel.fromTaxonomy": "from the public taxonomy",
  "rel.fromWikidata": "from Wikidata",
  "rel.remove": "Remove",
  "rel.addHeading": "Add a relation",
  "rel.kind": "The other term is",
  "rel.term": "Term",
  "rel.choose": "Search for a term…",
  "rel.noMatch": "No term found.",
  "rel.moreTerms": "Type to find the other terms.",
  "rel.add": "Add",
  "rel.suggestions": "Suggestions",
  "rel.tab": "Relation suggestions",
  "rel.empty": "No suggestions right now. Linking terms to Wikidata can bring some.",
  "rel.loadFailed": "Could not load the suggestions.",
  "collection.tools": "Collection tools",
  "rel.suggestionsIntro":
    "Possible relations between the terms of your collection.",
  "rel.isUnder": "has the more general term",
  "rel.isRelated": "is related to",
  "rel.wikidataDown": "Wikidata does not respond, so its suggestions are missing.",
  "rel.byName": "matched by name",
  "rel.byNameHint":
    "A term without a Wikidata link was matched to the taxonomy by its name, so check that the meaning is the same.",
  "rel.accept": "Accept",
  "rel.reject": "Reject",
  "rel.acceptAll": "Accept all",
  "rel.conflicts": "Relations not added because they contradict the existing ones: {count}.",
  "rel.failed": "Could not change the relations.",

  // -- term editor -----------------------
  "editor.labelEn": "Label (English)",
  "editor.labelRo": "Label (Romanian)",
  "editor.definition": "Definition (English, optional)",
  "editor.note":
    "Saving replaces this term's labels. Its mentions and any confirmed mapping are kept.",
  "editor.save": "Save",
  "editor.saving": "Saving\u2026",
  "editor.cancel": "Cancel",

  // -- API failures --------------------------------------------------
  // Keyed by the `code` the API puts on every error body. The server's own prose
  // stays English on purpose -- it carries dynamic content and goes in logs -- so
  // the language the user reads is decided here, where the language is known.
  // tests/integration/check_error_codes.py fails if a code the server can emit has
  // no entry in both languages.
  "error.title": "Something went wrong",
  "error.unknown": "The request could not be completed.",
  "error.not_authenticated": "Please sign in to continue.",
  "error.session_expired": "Your session has expired. Please sign in again.",
  "error.invalid_credentials": "That identifier and password were not recognised.",
  "error.identifier_unavailable": "That identifier is already taken.",
  "error.too_many_attempts": "Too many failed attempts. Try again in {seconds} seconds.",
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
  "error.shacl_violation": "The data does not fit the vocabulary model, so nothing was stored.",
  "error.analysis_unavailable": "The analysis service is unavailable. Please try again shortly.",
  "error.knowledge_source_unavailable":
    "Wikidata does not respond, so nothing was saved. Please try again shortly.",
  "error.unexpected_error": "Something went wrong at the server.",
};

/**
 * The message to show for a failed request, in the reader's language.
 *
 * <p>The API's `code` is the contract; its English `title` is a diagnostic. An unknown
 * code -- an older client against a newer server -- falls back to that diagnostic rather
 * than to nothing, because an English sentence a user can quote in a bug report beats a
 * blank notice.</p>
 */
export function errorMessage(
  t: (key: Key) => string,
  error: { code?: string; title?: string; retryAfterSeconds?: number },
): string {
  const key = error.code ? (`error.${error.code}` as Key) : undefined;
  if (!key || !(key in en)) return error.title ?? t("error.unknown");

  const message = t(key);
  return error.retryAfterSeconds === undefined
    ? message
    : message.replace("{seconds}", String(error.retryAfterSeconds));
}

/**
 * Exported so a component holding a list of strings -- a filter table, say -- can
 * declare them as keys and have a typo caught at build time rather than rendered.
 */
export type MessageKey = keyof typeof en;

/**
 * Which of the three plural message keys a count takes.
 *
 * English has two forms and Romanian has three: one termen, two termeni, but
 * twenty *de* termeni. Writing `n + " term" + (n === 1 ? "" : "s")` in the view, as
 * the term count did, encodes English grammar in a component and leaves Romanian
 * with a form it does not have. The rule here is Romanian's: singular for a count
 * ending in 1 but not 11, the few form for 0 and for counts whose last two digits
 * fall between 2 and 19, the many form otherwise. English maps onto the same three
 * keys with the last two carrying the same word, so the view asks the same question
 * in both languages and neither has grammar built into it.
 */
export function pluralKey(
    count: number, one: MessageKey, few: MessageKey, many: MessageKey): MessageKey {
  const lastTwo = Math.abs(count) % 100;
  if (lastTwo !== 11 && Math.abs(count) % 10 === 1) return one;
  return lastTwo === 0 || (lastTwo >= 2 && lastTwo <= 19) ? few : many;
}

type Key = MessageKey;

const ro: Record<Key, string> = {
  "signin.signIn": "Autentificare",
  "signin.createAccount": "Creează un cont",
  "signin.createButton": "Creează contul",
  "signin.haveAccount": "Am deja un cont",
  "signin.pseudonym":
    "Identificatorul tău este un pseudonim, nu o adresă de e-mail. Identificatorul care conține „@” este refuzat.",
  "signin.identifier": "Identificator",
  "signin.password": "Parolă",
  "signin.passwordHint":
    "Cel puțin 12 caractere.",
  "signin.working": "Se lucrează…",
  "signin.unreachable": "Nu s-a putut contacta API-ul. Rulează Core API?",
  "app.signedInAs": "autentificat ca",
  "app.signOut": "Deconectare",
  "nav.collections": "Colecții",
  "nav.recommendations": "Recomandări",
  "nav.graph": "Graf de cunoștințe",
  "nav.profile": "Profil",
  "common.back": "Înapoi",
  "common.loading": "Se încarcă…",
  "common.none": "Nimic de afișat.",
  "common.language": "Limba interfeței",
  "common.contentLanguage": "Limba conținutului",
  "common.retry": "Încearcă din nou",
  "common.close": "Închide",
  "profile.title": "Interesele tale",
  "profile.intro":
    "Ponderile orientează recomandările. Un subiect cu zero nu înseamnă respingere, pur și simplu nu cântărește.",
  "profile.save": "Salvează preferințele",
  "profile.saved": "Salvat.",
  "profile.topicsFromStore":
    "Subiectele sunt citite din depozitul de triplete, nu sunt scrise în cod.",
  "profile.conceptCount": "concepte",
  "rec.heading": "Recomandări",
  "rec.coldStart": "Puncte de plecare populare",
  "rec.personalized": "Personalizate pentru tine",
  "rec.considered": "concept(e) luate în considerare",
  "rec.suppressed": "deja în colecțiile tale sau tratate, excluse",
  "rec.rankedIn": "ordonate în",
  "rec.coldStartHint":
    "Încă nu se știe nimic despre interesele tale, așa că acestea sunt ordonate după numărul de concepte cu care se leagă fiecare. Stabilește-ți interesele în Profil, salvează termeni într-o colecție sau reacționează la câteva dintre acestea, iar ordonarea devine personală.",
  "rec.ranking": "Se ordonează…",
  "rec.whyNumbers": "De unde vin aceste numere",
  "rec.scoreTitle": "Scor hibrid, de la 0 la 1",
  "rec.add": "Adaugă în colecție",
  "rec.chooseCollection": "Alege colecția",
  "rec.noCollections": "Nu ai încă nicio colecție.",
  "rec.createCollection": "Creează o colecție",
  "rec.moreLikeThis": "Mai multe ca acesta",
  "rec.notInterested": "Nu mă interesează",
  "rec.added": "„{label}” a fost adăugat în „{collection}”.",
  "rec.liked": "„{label}” a fost scos din listă. Vei vedea mai multe concepte apropiate.",
  "rec.dismissed": "„{label}” nu va mai fi sugerat.",
  "rec.empty": "Nu mai e nimic de recomandat. Ai reacționat la toți candidații disponibili.",
  "rec.fallback": "altă limbă",
  "rec.fallbackHint": "Nu există etichetă în limba conținutului; se afișează în altă limbă.",
  "rec.strategyColdStart": "ordonate după numărul de concepte cu care se leagă fiecare",
  "rec.strategyHybrid": "combinație din:",
  "rec.weight": "pondere",
  "reason.content_no_history":
    "Fără semnal de conținut: încă nu ai salvat sau deschis nimic, deci nu există cu ce compara.",
  "reason.content_nothing_shared":
    "Nu are niciun concept vecin în comun cu ceva ce ai folosit.",
  "reason.content_shared_one":
    "Are în comun {count} trăsătură semantică cu concepte pe care le-ai folosit.",
  "reason.content_shared_few":
    "Are în comun {count} trăsături semantice cu concepte pe care le-ai folosit.",
  "reason.content_shared_many":
    "Are în comun {count} de trăsături semantice cu concepte pe care le-ai folosit.",
  "reason.profile_not_declared":
    "Fără semnal de profil: încă nu ai declarat subiecte sau limbi.",
  "reason.profile_interest": "Corespunde interesului tău declarat pentru {topic}.",
  "reason.profile_outside_topics": "În afara subiectelor pe care le-ai declarat.",
  "reason.profile_labelled": "Are etichetă în: {languages}.",
  "reason.profile_not_labelled": "Nu are etichetă într-o limbă cerută de tine.",
  "reason.profile_nothing_applies": "Niciun subiect sau limbă declarată nu se aplică.",
  "reason.behaviour_no_history":
    "Fără semnal de activitate: încă nu s-a înregistrat nicio interacțiune.",
  "reason.behaviour_nothing_shared": "Niciuna dintre trăsăturile sale nu apare în istoricul tău.",
  "reason.behaviour_activity_share":
    "{percent}% din activitatea ta înregistrată implică una dintre trăsăturile sale.",
  "reason.cold_start":
    "Ordonat după numărul de concepte cu care se leagă, pentru că încă nu se știe nimic despre tine.",
  "reason.ranked_low":
    "Ordonat jos: niciunul dintre semnalele disponibile nu susține puternic acest concept.",
  "signal.sourceScore": "potrivirea etichetei",
  "signal.contextOverlap": "contextul paginii",
  "signal.sourceAgreement": "ambele surse",
  "signal.descriptionPresent": "are descriere",
  "signal.content": "similar cu ale tale",
  "signal.profile": "interesele tale",
  "signal.behaviour": "activitatea ta",
  "signal.coldStart": "conexiuni",
  "signal.contributed": "{name} a contribuit cu {value} din maximum {weight}",
  "reason.never": "Raționamentul nu a fost rulat pe această colecție.",
  "reason.lastRun": "Ultima rulare",
  "reason.present": "enunțuri derivate sunt stocate",
  "reason.staleWarning":
    "Datele s-au schimbat de la ultima rulare a raționamentului, așa că ce este stocat s-ar putea să nu mai decurgă din ele. Rulează-l din nou pentru a le pune de acord.",
  "reason.refresh": "Rulează din nou raționamentul",
  "map.heading": "Legăturile termenului",
  "map.none": "Acest termen nu este legat încă de nicio entitate.",
  "map.confirmedOn": "Confirmat pe",
  "map.addedManually": "Adăugat manual pe",
  "map.score": "scor",
  "map.unlink": "Dezleagă",
  "map.relationSuggestions": "Sugestii de relații pentru acest termen: {count}.",
  "map.sourceLinked": "{source}: ai deja o legătură. Dezleag-o ca să alegi alta.",
  "map.rejected": "Sugestii respinse",
  "map.restore": "Restaurează",
  "map.asking": "Se interoghează Wikidata și DBpedia…",
  "map.noCandidates": "Nu sunt sugestii. Poți introduce un IRI manual, mai jos.",
  "map.bestMatch": "cea mai bună potrivire",
  "map.open": "Deschide",
  "map.confirm": "Confirmă",
  "map.saving": "Se salvează…",
  "map.reject": "Respinge",
  "map.manualHeading": "Adaugă un IRI manual",
  "map.manualHint":
    "Introdu IRI-ul entității potrivite sau adresa paginii ei. Legătura este înregistrată ca manuală, nu are scor și este exportată împreună cu decizia ta.",
  "map.useIri": "Folosește acest IRI",
  "map.sourceUnavailable": "nu este disponibilă.",
  "map.remainingSource": "Ordonarea de mai jos folosește doar sursa rămasă.",
  "map.candidatesIn": "candidat(i) în",
  "map.rankedAgainst": "ordonat față de",
  "map.otherTerms": "alți termeni din această colecție",
  "map.sourcesFailed": "Nu s-a putut contacta sursele de cunoștințe.",
  "map.loadFailed": "Legăturile termenului nu au putut fi încărcate.",
  "map.saveFailed": "Nu s-a putut salva.",
  "terms.heading": "Termeni",
  "terms.search": "Caută",
  "terms.searchHint": "Caută în etichetele din ambele limbi",
  "terms.show": "Afișează",
  "terms.labelsIn": "Etichete în",
  "terms.filterAny": "Toți termenii",
  "terms.filterUnmapped": "Nelegați",
  "terms.filterMapped": "Legați",
  "terms.filterConfirmed": "Confirmați",
  "terms.filterRejected": "Candidați respinși",
  "terms.colTerm": "Termen",
  "terms.colMentions": "Apariții",
  "terms.colLinkedTo": "Legat de",
  "terms.notLinked": "nelegat",
  "source.Wikidata": "Wikidata",
  "source.DBpedia": "DBpedia",
  "source.SchemaOrg": "Schema.org",
  "source.LocalTaxonomy": "altă sursă",
  "terms.graph": "Graf",
  "terms.link": "Leagă",
  "terms.edit": "Editează",
  "terms.delete": "Șterge",
  "terms.keep": "Păstrează",
  "terms.confirmDelete": "Ștergi acest termen?",
  "terms.noMatch": "Niciun termen nu corespunde acestei căutări și acestui filtru.",
  "terms.emptyCollection":
    "Această colecție nu are încă termeni. Capturează o pagină cu extensia de browser.",
  "terms.loadFailed": "Această colecție nu a putut fi încărcată.",
  "terms.deleteFailed": "Nu a putut fi șters.",
  "collections.heading": "Colecții",
  "collections.new": "Colecție nouă",
  "collections.newHint":
    "Titlul și descrierea se salvează ca text în română, pentru că aceasta este limba interfeței.",
  "collections.title": "Titlu",
  "collections.description": "Descriere",
  "collections.create": "Creează colecția",
  "collections.creating": "Se creează…",
  "collections.yours": "Colecțiile tale",
  "collections.empty":
    "Încă nimic aici. Creează o colecție mai sus, apoi capturează o pagină cu extensia de browser pentru a o umple.",
  "collections.untitled": "Fără titlu",
  "collections.colCollection": "Colecție",
  "collections.colCreated": "Creată",
  "collections.loadFailed": "Colecțiile nu au putut fi încărcate.",
  "collections.createFailed": "Nu a putut fi creată.",
  "collections.confirmDelete": "Ștergi colecția cu toți termenii ei? Acțiunea nu poate fi anulată.",
  "profile.heading": "Profil",
  "profile.stored":
    "Ceea ce declari aici este stocat ca RDF în propriul tău graf de profil și citit de serviciul de recomandări. Nimic altceva nu îl citește și nu conține date personale, doar subiecte și o limbă.",
  "profile.notInterested": "fără interes",
  "profile.labelLanguage": "Limba etichetelor",
  "profile.labelLanguageHint":
    "O singură limbă, pentru că modelul semantic permite una. Selectează ce etichete sunt afișate; acolo unde lipsește o etichetă în ea, alternativa este marcată, nu ascunsă.",
  "profile.saving": "Se salvează…",
  "profile.savedDetail": "Salvat. Recomandările tale s-au schimbat.",
  "graph.title": "Graf de cunoștințe",
  "graph.intro":
    "Un pas de la conceptul selectat. Muchiile punctate au fost derivate de o regulă de raționament, nu afirmate de o persoană.",
  "graph.pick": "Alege un concept",
  "graph.asserted": "afirmat",
  "graph.inferred": "dedus",
  "graph.page": "pagină sursă",
  "graph.empty": "Acest concept nu are încă vecini.",
  "graph.filter": "Afișează",
  "graph.filterAll": "Tot",
  "graph.filterConcepts": "Doar concepte",
  "graph.filterInferred": "Doar deduse",
  "graph.navigateHint": "Selectează un vecin pentru a centra vizualizarea pe el.",
  "share.title": "Partajare și export",
  "share.private": "Privată: doar tu vezi această colecție.",
  "share.public": "Publicată: oricine are linkul poate citi aceste concepte.",
  "share.publish": "Publică",
  "share.withdraw": "Fă privată",
  "share.publishedAt": "publicată",
  "share.publicLink": "Link public",
  "share.copy": "Copiază linkul",
  "share.copied": "Copiat",
  "share.openPublicPage": "Deschide pagina publică",
  "share.viewAs": "Deschide ca:",
  "share.download": "Descarcă vocabularul complet",
  "share.downloadHint":
    "Funcționează și pentru colecții private. Fișierul conține și paginile în care ai găsit termenii și identificatorul tău pseudonim. Pentru a oferi vocabularul altora, trimite linkul public.",
  "share.warning":
    "Publicarea face fiecare concept din această colecție lizibil pentru oricine, fără autentificare. Numele contului tău, istoricul lecturilor și celelalte colecții nu sunt niciodată incluse.",
  "reason.title": "Raționament",
  "reason.pending": "ar fi adăugate",
  "reason.run": "Materializează deducțiile",
  "reason.added": "triplete adăugate",
  "reason.rounds": "runde",
  "reason.none": "Nu mai e nimic de dedus.",
  "reason.explain":
    "Regulile derivă ceea ce datele implică deja: inversa unei muchii ierarhice, închiderea tranzitivă a lui broader și simetria lui related.",

  // -- relații între termeni -----------------------------------------
  "terms.relations": "Relații",
  "rel.heading": "Relațiile termenului",
  "rel.broader": "Mai general",
  "rel.narrower": "Mai specific",
  "rel.related": "Înrudit",
  "rel.none": "Acest termen nu are încă relații.",
  "rel.fromTaxonomy": "din taxonomia publică",
  "rel.fromWikidata": "din Wikidata",
  "rel.remove": "Elimină",
  "rel.addHeading": "Adaugă o relație",
  "rel.kind": "Celălalt termen este",
  "rel.term": "Termen",
  "rel.choose": "Caută un termen…",
  "rel.noMatch": "Niciun termen găsit.",
  "rel.moreTerms": "Scrie pentru a găsi și ceilalți termeni.",
  "rel.add": "Adaugă",
  "rel.suggestions": "Sugestii",
  "rel.tab": "Sugestii de relații",
  "rel.empty": "Nu sunt sugestii acum. Dacă legi termeni la Wikidata, pot apărea.",
  "rel.loadFailed": "Sugestiile nu au putut fi încărcate.",
  "collection.tools": "Instrumentele colecției",
  "rel.suggestionsIntro":
    "Posibile relații între termenii din colecția ta.",
  "rel.isUnder": "are termenul mai general",
  "rel.isRelated": "este înrudit cu",
  "rel.wikidataDown": "Wikidata nu răspunde, așa că sugestiile de acolo lipsesc.",
  "rel.byName": "potrivire după nume",
  "rel.byNameHint":
    "Un termen fără link la Wikidata a fost găsit în taxonomie după nume, așa că verifică dacă sensul este același.",
  "rel.accept": "Acceptă",
  "rel.reject": "Respinge",
  "rel.acceptAll": "Acceptă toate",
  "rel.conflicts": "Relații neadăugate, pentru că le contrazic pe cele existente: {count}.",
  "rel.failed": "Relațiile nu au putut fi modificate.",

  // -- editor de termeni ---------------------------------------------
  "editor.labelEn": "Etichet\u0103 (englez\u0103)",
  "editor.labelRo": "Etichet\u0103 (rom\u00e2n\u0103)",
  "editor.definition": "Defini\u021bie (englez\u0103, op\u021bional)",
  "editor.note":
    "Salvarea \u00eenlocuie\u0219te etichetele acestui termen. Men\u021biunile \u0219i mapare" +
    "a confirmat\u0103 se p\u0103streaz\u0103.",
  "editor.save": "Salveaz\u0103",
  "editor.saving": "Se salveaz\u0103\u2026",
  "editor.cancel": "Anuleaz\u0103",

  // -- erori de API --------------------------------------------------
  "error.title": "Ceva nu a mers",
  "error.unknown": "Cererea nu a putut fi finalizată.",
  "error.not_authenticated": "Autentifică-te pentru a continua.",
  "error.session_expired": "Sesiunea a expirat. Autentifică-te din nou.",
  "error.invalid_credentials": "Identificatorul sau parola nu au fost recunoscute.",
  "error.identifier_unavailable": "Identificatorul este deja folosit.",
  "error.too_many_attempts": "Prea multe încercări eșuate. Reîncearcă peste {seconds} secunde.",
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
  "error.invalid_save_request": "Termenii nu au putut fi salvați așa cum au fost trimiși.",
  "error.unusable_topic": "Subiectul nu poate fi folosit.",
  "error.shacl_violation": "Datele nu respectă modelul vocabularului, așa că nu s-a stocat nimic.",
  "error.analysis_unavailable": "Serviciul de analiză nu este disponibil. Reîncearcă în scurt timp.",
  "error.knowledge_source_unavailable":
    "Wikidata nu răspunde, așa că nu s-a salvat nimic. Reîncearcă în scurt timp.",
  "error.unexpected_error": "A apărut o eroare pe server.",
};

const dictionaries = { en, ro } satisfies Record<string, Record<Key, string>>;

export type UiLanguage = keyof typeof dictionaries;

export const uiLanguages: UiLanguage[] = ["en", "ro"];

export const languageNames: Record<UiLanguage, string> = {
  en: "English",
  ro: "Română",
};

const STORAGE_KEY = "vox.ui-language";

interface I18n {
  language: UiLanguage;
  setLanguage: (language: UiLanguage) => void;
  t: (key: Key) => string;
}

const I18nContext = createContext<I18n | null>(null);

function initialLanguage(): UiLanguage {
  const stored = localStorage.getItem(STORAGE_KEY);
  if (stored === "en" || stored === "ro") return stored;

  // Fall back to what the browser asks for before defaulting to English, so a
  // Romanian-configured browser gets Romanian on the first visit.
  const preferred = navigator.languages ?? [navigator.language];
  for (const tag of preferred) {
    const primary = tag.split("-")[0];
    if (primary === "ro" || primary === "en") return primary;
  }
  return "en";
}

export function I18nProvider({ children }: { children: ReactNode }) {
  const [language, setLanguageState] = useState<UiLanguage>(initialLanguage);

  // Keeps the document in step, so screen readers and the browser's own
  // translation prompt see the language the interface is actually in.
  //
  // In an effect rather than only in setLanguage, because setLanguage runs only when
  // the user *changes* the language. A returning Romanian user has their choice
  // restored from storage without it, so the page rendered Romanian text under
  // lang="en" and a screen reader read it with English phonetics -- the one case where
  // the attribute matters most, and the only one the old code missed.
  useEffect(() => {
    document.documentElement.lang = language;
  }, [language]);

  const setLanguage = useCallback((next: UiLanguage) => {
    setLanguageState(next);
    localStorage.setItem(STORAGE_KEY, next);
  }, []);

  const value = useMemo<I18n>(
    () => ({
      language,
      setLanguage,
      t: (key: Key) => dictionaries[language][key],
    }),
    [language, setLanguage],
  );

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>;
}

export function useI18n(): I18n {
  const context = useContext(I18nContext);
  if (context === null) throw new Error("useI18n must be used inside an I18nProvider.");
  return context;
}

/** The language switch, small enough to live beside the dictionary it switches. */
export function LanguageSwitch() {
  const { language, setLanguage, t } = useI18n();
  return (
    <label className="language-switch small">
      <span className="visually-hidden">{t("common.language")}</span>
      <select
        value={language}
        aria-label={t("common.language")}
        onChange={(event) => setLanguage(event.target.value as UiLanguage)}
      >
        {uiLanguages.map((code) => (
          <option key={code} value={code}>
            {languageNames[code]}
          </option>
        ))}
      </select>
    </label>
  );
}

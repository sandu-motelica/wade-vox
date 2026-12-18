import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from "react";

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
  "app.tagline": "vocabulary dashboard",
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
    "Weights steer recommendations. A topic at zero is not a dislike — it simply carries no weight.",
  "profile.save": "Save preferences",
  "profile.saved": "Saved.",
  "profile.topicsFromStore": "Topics are read from the triple store, not hard-coded.",
  "profile.conceptCount": "concepts",
  "rec.heading": "Recommendations",
  "rec.coldStart": "Popular starting points",
  "rec.personalized": "Personalized for you",
  "rec.considered": "concept(s) considered",
  "rec.suppressed": "already acted on and left out",
  "rec.rankedIn": "ranked in",
  "rec.coldStartHint":
    "Nothing is known about your interests yet, so these are ranked by how widely attested each concept is. Set your interests under Profile, or save and dismiss a few of these, and the ranking becomes personal.",
  "rec.ranking": "Ranking…",
  "rec.whyNumbers": "Why these numbers",
  "rec.scoreTitle": "Hybrid score, 0 to 1",
  "rec.useful": "Useful",
  "rec.notForMe": "Not for me",
  "rec.markSeen": "Mark as seen",
  "rec.markSeenHint": "Records that you looked at this, a weak positive signal.",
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
    "A collection needs a title in both languages: it becomes a skos:ConceptScheme, and the model requires a label in each.",
  "collections.titleEn": "Title (English)",
  "collections.titleRo": "Title (Romanian)",
  "collections.descriptionEn": "Description (English)",
  "collections.create": "Create collection",
  "collections.creating": "Creating…",
  "collections.yours": "Your collections",
  "collections.empty":
    "Nothing here yet. Create a collection above, then capture a page with the browser extension to fill it.",
  "collections.colCollection": "Collection",
  "collections.colCreated": "Created",
  "collections.open": "Open",
  "collections.loadFailed": "Could not load collections.",
  "collections.createFailed": "Could not create it.",
  "profile.heading": "Profile",
  "profile.stored":
    "What you declare here is stored as RDF in your own profile graph and read by the recommendation service. Nothing else reads it, and it holds no personal data — only topics and a language.",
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
  "share.title": "Sharing",
  "share.private": "Private — only you can see this collection.",
  "share.public": "Published — anyone with the link can read these concepts.",
  "share.publish": "Publish",
  "share.withdraw": "Make private",
  "share.publishedAt": "published",
  "share.openPublicPage": "Open the public page",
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
};

/**
 * Exported so a component holding a list of strings -- a filter table, say -- can
 * declare them as keys and have a typo caught at build time rather than rendered.
 */
export type MessageKey = keyof typeof en;

type Key = MessageKey;

const ro: Record<Key, string> = {
  "app.tagline": "panou de vocabular",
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
    "Ponderile orientează recomandările. Un subiect cu zero nu înseamnă respingere — pur și simplu nu cântărește.",
  "profile.save": "Salvează preferințele",
  "profile.saved": "Salvat.",
  "profile.topicsFromStore":
    "Subiectele sunt citite din depozitul de triplete, nu sunt scrise în cod.",
  "profile.conceptCount": "concepte",
  "rec.heading": "Recomandări",
  "rec.coldStart": "Puncte de plecare populare",
  "rec.personalized": "Personalizate pentru tine",
  "rec.considered": "concept(e) luate în considerare",
  "rec.suppressed": "deja tratate și excluse",
  "rec.rankedIn": "ordonate în",
  "rec.coldStartHint":
    "Încă nu se știe nimic despre interesele tale, așa că acestea sunt ordonate după cât de larg atestat este fiecare concept. Stabilește-ți interesele în Profil, sau salvează și respinge câteva dintre acestea, iar ordonarea devine personală.",
  "rec.ranking": "Se ordonează…",
  "rec.whyNumbers": "De unde vin aceste numere",
  "rec.scoreTitle": "Scor hibrid, de la 0 la 1",
  "rec.useful": "Util",
  "rec.notForMe": "Nu e pentru mine",
  "rec.markSeen": "Marchează ca văzut",
  "rec.markSeenHint": "Înregistrează faptul că ai privit acest lucru, un semnal pozitiv slab.",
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
    "O colecție are nevoie de un titlu în ambele limbi: devine un skos:ConceptScheme, iar modelul cere o etichetă în fiecare.",
  "collections.titleEn": "Titlu (engleză)",
  "collections.titleRo": "Titlu (română)",
  "collections.descriptionEn": "Descriere (engleză)",
  "collections.create": "Creează colecția",
  "collections.creating": "Se creează…",
  "collections.yours": "Colecțiile tale",
  "collections.empty":
    "Încă nimic aici. Creează o colecție mai sus, apoi capturează o pagină cu extensia de browser pentru a o umple.",
  "collections.colCollection": "Colecție",
  "collections.colCreated": "Creată",
  "collections.open": "Deschide",
  "collections.loadFailed": "Colecțiile nu au putut fi încărcate.",
  "collections.createFailed": "Nu a putut fi creată.",
  "profile.heading": "Profil",
  "profile.stored":
    "Ceea ce declari aici este stocat ca RDF în propriul tău graf de profil și citit de serviciul de recomandări. Nimic altceva nu îl citește și nu conține date personale — doar subiecte și o limbă.",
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
  "share.title": "Partajare",
  "share.private": "Privată — doar tu vezi această colecție.",
  "share.public": "Publicată — oricine are linkul poate citi aceste concepte.",
  "share.publish": "Publică",
  "share.withdraw": "Fă privată",
  "share.publishedAt": "publicată",
  "share.openPublicPage": "Deschide pagina publică",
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

  const setLanguage = useCallback((next: UiLanguage) => {
    setLanguageState(next);
    localStorage.setItem(STORAGE_KEY, next);
    // Keep the document in step, so screen readers and the browser's own
    // translation prompt see the language the interface is actually in.
    document.documentElement.lang = next;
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

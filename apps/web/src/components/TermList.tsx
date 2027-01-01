import { Fragment, useCallback, useEffect, useRef, useState } from "react";
import * as api from "../api/client";
import { useI18n, type MessageKey, errorMessage } from "../i18n";
import { SharingPanel } from "./SharingPanel";
import {
  ApiError,
  type RelationSuggestions as SuggestionList,
  type SearchResult,
  type SearchTermRow,
  type SuggestionSource,
} from "../api/types";
import { collectionTitle, type OpenCollection } from "./Collections";
import { ExpandableRow } from "./ExpandableRow";
import { Icon } from "./Icon";
import { Loading } from "./Loading";
import { Reveal } from "./Reveal";
import { MappingReview } from "./MappingReview";
import { RelationSuggestions } from "./RelationSuggestions";
import { RelationsPanel } from "./RelationsPanel";
import { TermEditor } from "./TermEditor";

const NO_SUGGESTIONS: SuggestionList = { available: true, suggestions: [] };

const FILTERS: { value: string; label: MessageKey }[] = [
  { value: "any", label: "terms.filterAny" },
  { value: "unmapped", label: "terms.filterUnmapped" },
  { value: "mapped", label: "terms.filterMapped" },
  { value: "confirmed", label: "terms.filterConfirmed" },
  { value: "rejected", label: "terms.filterRejected" },
];

/** One collection's terms: search, filter, edit, delete and link. */
export function TermList({
  collection,
  onBack,
  onOpenGraph,
}: {
  collection: OpenCollection;
  onBack: () => void;
  /** Opens the knowledge-graph view centred on one concept. */
  onOpenGraph: (concept: { uri: string; label: string }) => void;
}) {
  // `language` below is the language of the term labels, chosen on this screen; the
  // collection's title follows the interface language like the rest of the chrome.
  const { t, language: uiLanguage } = useI18n();
  const collectionId = collection.id;
  const [query, setQuery] = useState("");
  const [language, setLanguage] = useState("en");
  const [status, setStatus] = useState("any");
  const [result, setResult] = useState<SearchResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [linking, setLinking] = useState<string | null>(null);
  const [relating, setRelating] = useState<string | null>(null);
  const [fromTaxonomy, setFromTaxonomy] = useState(NO_SUGGESTIONS);
  const [fromWikidata, setFromWikidata] = useState(NO_SUGGESTIONS);
  const suggestionRequest = useRef(0);
  const [revision, setRevision] = useState(0);
  const [confirmingDelete, setConfirmingDelete] = useState<string | null>(null);

  const reload = useCallback(async () => {
    setError(null);
    try {
      setResult(await api.searchTerms(collectionId, { q: query, lang: language, status }));
    } catch (failure) {
      setResult(null);
      setError(
        failure instanceof ApiError
          ? errorMessage(t, failure)
          : t("terms.loadFailed"),
      );
    }
  }, [collectionId, query, language, status]);

  // Debounced, so typing a search term does not fire a SPARQL query per keystroke.
  useEffect(() => {
    const timer = setTimeout(() => void reload(), 250);
    return () => clearTimeout(timer);
  }, [reload]);

  // Suggestions are an addition to this screen, so a failure to load them hides them
  // instead of replacing the term list with an error.
  // Each source is shown as soon as it answers, because Wikidata is the slower one.
  const loadSuggestions = useCallback(async () => {
    const request = ++suggestionRequest.current;
    const load = async (source: SuggestionSource, show: (list: SuggestionList) => void) => {
      const list = await api
        .suggestRelations(collectionId, language, source)
        .catch(() => ({ available: false, suggestions: [] }));
      if (request === suggestionRequest.current) show(list);
      return list.suggestions;
    };
    const found = await Promise.all([load("taxonomy", setFromTaxonomy), load("wikidata", setFromWikidata)]);
    return found.flat();
  }, [collectionId, language]);

  useEffect(() => {
    void loadSuggestions();
  }, [loadSuggestions]);

  function relationsChanged() {
    setRevision((current) => current + 1);
    void loadSuggestions();
  }

  /** A new link can reveal relations to other terms, so those are offered right away. */
  async function linkDecided(term: SearchTermRow) {
    setLinking(null);
    void reload();
    const found = await loadSuggestions();
    const uri = term.conceptUri;
    // Unless another term was opened while the sources were answering.
    if (found.some((s) => s.subjectUri === uri || s.objectUri === uri))
      setRelating((current) => current ?? uri);
  }

  const suggestions = [...fromTaxonomy.suggestions, ...fromWikidata.suggestions];

  async function remove(term: SearchTermRow) {
    try {
      await api.deleteConcept(collectionId, api.localName(term.conceptUri));
      setConfirmingDelete(null);
      if (linking === term.conceptUri) setLinking(null);
      if (relating === term.conceptUri) setRelating(null);
      relationsChanged();
      await reload();
    } catch (failure) {
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("terms.deleteFailed"));
    }
  }

  return (
    <>
      <div className="row">
        <button className="small" onClick={onBack}>
          ← {t("nav.collections")}
        </button>
        <h1 style={{ margin: 0 }}>{collectionTitle(collection, uiLanguage, t)}</h1>
      </div>
      <p className="muted small">
        {t("terms.heading")} · <code>{collectionId}</code>
      </p>

      {error && <div className="notice error" role="alert">{error}</div>}

      <div className="card">
        <div className="row">
          <label className="stack small" style={{ flex: 2, minWidth: 220 }}>
            {t("terms.search")}
            <span className="search-field">
              <Icon name="search" />
              <input
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder={t("terms.searchHint")}
                maxLength={200}
              />
            </span>
          </label>

          <label className="stack small">
            {t("terms.show")}
            <select value={status} onChange={(e) => setStatus(e.target.value)}>
              {FILTERS.map((f) => (
                <option key={f.value} value={f.value}>
                  {t(f.label)}
                </option>
              ))}
            </select>
          </label>

          <label className="stack small">
            {t("terms.labelsIn")}
            <select value={language} onChange={(e) => setLanguage(e.target.value)}>
              <option value="en">English</option>
              <option value="ro">Română</option>
            </select>
          </label>
        </div>
      </div>

      <SharingPanel collectionId={collectionId} revision={revision} />

      {suggestions.length > 0 && (
        <div className="card">
          <h2>{t("rel.suggestions")}</h2>
          <p className="muted small">{t("rel.suggestionsIntro")}</p>
          <RelationSuggestions
            collectionId={collectionId}
            suggestions={suggestions}
            onChanged={relationsChanged}
          />
        </div>
      )}

      <div className="card terms-card">
        <Reveal loading={result === null && !error}>
          {result === null && !error && <Loading />}

          {result?.total === 0 && (
            <div className="empty">
              {result.query || result.status !== "any"
                ? t("terms.noMatch")
                : t("terms.emptyCollection")}
            </div>
          )}

          {result && result.total > 0 && (
            <table>
              <thead>
                <tr>
                  <th scope="col">{t("terms.colTerm")}</th>
                  <th scope="col">{t("terms.colMentions")}</th>
                  <th scope="col">{t("terms.colLinkedTo")}</th>
                  <th scope="col" />
                </tr>
              </thead>
              <tbody>
                {result.terms.map((term) => {
                  const id = api.localName(term.conceptUri);
                  const isEditing = editing === term.conceptUri;
                  const isConfirming = confirmingDelete === term.conceptUri;
                  const isLinking = linking === term.conceptUri;
                  const isRelating = relating === term.conceptUri;

                  return (
                    <Fragment key={term.conceptUri}>
                      <tr className={isLinking || isRelating ? "expanded" : undefined}>
                        <td style={{ minWidth: 220 }}>
                          {isEditing ? (
                            <TermEditor
                              collectionId={collectionId}
                              term={term}
                              onDone={() => {
                                setEditing(null);
                                relationsChanged();
                                void reload();
                              }}
                              onCancel={() => setEditing(null)}
                            />
                          ) : (
                            <>
                              <strong>{term.label}</strong>{" "}
                              {term.usedFallback && (
                                <span
                                  className="badge fallback"
                                  title={`No ${language === "en" ? "English" : "Romanian"} label; showing ${term.labelLanguage}`}
                                >
                                  {term.labelLanguage}
                                </span>
                              )}
                              <div className="small muted">
                                <code>{id}</code>
                              </div>
                            </>
                          )}
                        </td>

                        <td className="small">{term.mentions}</td>

                        <td className="small">
                          {term.mappingStatus ? (
                            <>
                              <span className={`badge ${term.mappingStatus.toLowerCase()}`}>
                                {t(`status.${term.mappingStatus}`)}
                              </span>
                              <div className="muted" style={{ wordBreak: "break-all" }}>
                                {term.mappingTarget}
                              </div>
                            </>
                          ) : (
                            <span className="badge none">{t("terms.notLinked")}</span>
                          )}
                        </td>

                        <td style={{ textAlign: "right", whiteSpace: "nowrap" }}>
                          {isConfirming ? (
                            <span className="row term-actions">
                              <span className="small">{t("terms.confirmDelete")}</span>
                              <button className="danger small" onClick={() => void remove(term)}>
                                {t("terms.delete")}
                              </button>
                              <button className="small" onClick={() => setConfirmingDelete(null)}>
                                {t("terms.keep")}
                              </button>
                            </span>
                          ) : (
                            <span className="row term-actions">
                              <button
                                className="small"
                                onClick={() => onOpenGraph({ uri: term.conceptUri, label: term.label })}
                              >
                                {t("terms.graph")}
                              </button>
                              <button
                                className="small"
                                aria-expanded={isLinking}
                                onClick={() => {
                                  setRelating(null);
                                  setLinking(isLinking ? null : term.conceptUri);
                                }}
                              >
                                {t("terms.link")}
                              </button>
                              <button
                                className="small"
                                aria-expanded={isRelating}
                                onClick={() => {
                                  setLinking(null);
                                  setRelating(isRelating ? null : term.conceptUri);
                                }}
                              >
                                {t("terms.relations")}
                              </button>
                              <button
                                className="small"
                                onClick={() => setEditing(isEditing ? null : term.conceptUri)}
                              >
                                {isEditing ? t("common.close") : t("terms.edit")}
                              </button>
                              <button
                                className="danger small"
                                onClick={() => setConfirmingDelete(term.conceptUri)}
                              >
                                {t("terms.delete")}
                              </button>
                            </span>
                          )}
                        </td>
                      </tr>
                      <ExpandableRow open={isLinking} columns={4}>
                        <MappingReview
                          collectionId={collectionId}
                          term={term}
                          language={language}
                          onDecided={() => void linkDecided(term)}
                          onClose={() => setLinking(null)}
                        />
                      </ExpandableRow>
                      <ExpandableRow open={isRelating} columns={4}>
                        <RelationsPanel
                          collectionId={collectionId}
                          term={term}
                          language={language}
                          suggestions={suggestions}
                          wikidataDown={!fromWikidata.available}
                          revision={revision}
                          onChanged={relationsChanged}
                          onClose={() => setRelating(null)}
                        />
                      </ExpandableRow>
                    </Fragment>
                  );
                })}
              </tbody>
            </table>
          )}
        </Reveal>
      </div>
    </>
  );
}

import { useCallback, useEffect, useState } from "react";
import * as api from "../api/client";
import { ApiError, type SearchResult, type SearchTermRow } from "../api/types";
import { MappingReview } from "./MappingReview";
import { TermEditor } from "./TermEditor";

const FILTERS = [
  { value: "any", label: "All terms" },
  { value: "unmapped", label: "Not linked" },
  { value: "mapped", label: "Linked" },
  { value: "confirmed", label: "Confirmed" },
  { value: "rejected", label: "Rejected candidate" },
];

/** One collection's terms: search, filter, edit, delete and link. */
export function TermList({ collectionId, onBack }: { collectionId: string; onBack: () => void }) {
  const [query, setQuery] = useState("");
  const [language, setLanguage] = useState("en");
  const [status, setStatus] = useState("any");
  const [result, setResult] = useState<SearchResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [linking, setLinking] = useState<SearchTermRow | null>(null);
  const [confirmingDelete, setConfirmingDelete] = useState<string | null>(null);

  const reload = useCallback(async () => {
    setError(null);
    try {
      setResult(await api.searchTerms(collectionId, { q: query, lang: language, status }));
    } catch (failure) {
      setResult(null);
      setError(
        failure instanceof ApiError
          ? `${failure.title}: ${failure.message}`
          : "Could not load this collection.",
      );
    }
  }, [collectionId, query, language, status]);

  // Debounced, so typing a search term does not fire a SPARQL query per keystroke.
  useEffect(() => {
    const timer = setTimeout(() => void reload(), 250);
    return () => clearTimeout(timer);
  }, [reload]);

  async function remove(term: SearchTermRow) {
    try {
      await api.deleteConcept(collectionId, api.localName(term.conceptUri));
      setConfirmingDelete(null);
      if (linking?.conceptUri === term.conceptUri) setLinking(null);
      await reload();
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : "Could not delete it.");
    }
  }

  return (
    <>
      <div className="row">
        <button className="small" onClick={onBack}>
          ← Collections
        </button>
        <h1 style={{ margin: 0 }}>Terms</h1>
      </div>
      <p className="muted small">
        <code>{collectionId}</code>
      </p>

      {error && <div className="notice error" role="alert">{error}</div>}

      <div className="card">
        <div className="row">
          <label className="stack small" style={{ flex: 2, minWidth: 220 }}>
            Search
            <input
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder="Matches labels in both languages"
              maxLength={200}
            />
          </label>

          <label className="stack small">
            Show
            <select value={status} onChange={(e) => setStatus(e.target.value)}>
              {FILTERS.map((f) => (
                <option key={f.value} value={f.value}>
                  {f.label}
                </option>
              ))}
            </select>
          </label>

          <label className="stack small">
            Labels in
            <select value={language} onChange={(e) => setLanguage(e.target.value)}>
              <option value="en">English</option>
              <option value="ro">Română</option>
            </select>
          </label>
        </div>

        {result && (
          <p className="small muted" style={{ marginBottom: 0 }}>
            {result.total} term{result.total === 1 ? "" : "s"}
            {result.query && ` matching “${result.query}”`}
            {result.status !== "any" && ` · ${FILTERS.find((f) => f.value === result.status)?.label}`}
          </p>
        )}
      </div>

      {linking && (
        <MappingReview
          collectionId={collectionId}
          term={linking}
          language={language}
          onDecided={() => {
            setLinking(null);
            void reload();
          }}
          onClose={() => setLinking(null)}
        />
      )}

      <div className="card">
        {result === null && !error && <p className="muted">Loading…</p>}

        {result?.total === 0 && (
          <div className="empty">
            {result.query || result.status !== "any"
              ? "No term matches this search and filter."
              : "This collection has no terms yet. Capture a page with the browser extension."}
          </div>
        )}

        {result && result.total > 0 && (
          <table>
            <thead>
              <tr>
                <th scope="col">Term</th>
                <th scope="col">Mentions</th>
                <th scope="col">Linked to</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {result.terms.map((term) => {
                const id = api.localName(term.conceptUri);
                const isEditing = editing === term.conceptUri;
                const isConfirming = confirmingDelete === term.conceptUri;

                return (
                  <tr key={term.conceptUri}>
                    <td style={{ minWidth: 220 }}>
                      {isEditing ? (
                        <TermEditor
                          collectionId={collectionId}
                          term={term}
                          onDone={() => {
                            setEditing(null);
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
                            {term.mappingStatus}
                          </span>
                          <div className="muted" style={{ wordBreak: "break-all" }}>
                            {term.mappingTarget}
                          </div>
                        </>
                      ) : (
                        <span className="badge none">not linked</span>
                      )}
                    </td>

                    <td style={{ textAlign: "right", whiteSpace: "nowrap" }}>
                      {isConfirming ? (
                        <span className="row" style={{ justifyContent: "flex-end" }}>
                          <span className="small">Delete this term?</span>
                          <button className="danger small" onClick={() => void remove(term)}>
                            Delete
                          </button>
                          <button className="small" onClick={() => setConfirmingDelete(null)}>
                            Keep
                          </button>
                        </span>
                      ) : (
                        <span className="row" style={{ justifyContent: "flex-end" }}>
                          <button className="small" onClick={() => setLinking(term)}>
                            Link
                          </button>
                          <button
                            className="small"
                            onClick={() => setEditing(isEditing ? null : term.conceptUri)}
                          >
                            {isEditing ? "Close" : "Edit"}
                          </button>
                          <button
                            className="danger small"
                            onClick={() => setConfirmingDelete(term.conceptUri)}
                          >
                            Delete
                          </button>
                        </span>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>
    </>
  );
}

import { useState } from "react";
import * as api from "../api/client";
import { ApiError, type RelationSuggestion } from "../api/types";
import { errorMessage, useI18n } from "../i18n";

/** The API takes at most this many relations at once; the rest stay listed. */
const BATCH = 200;

/**
 * Relations the public taxonomy or Wikidata states between terms of the collection, each
 * waiting for a decision. A refused one is remembered by the server and does not come back.
 */
export function RelationSuggestions({
  collectionId,
  suggestions,
  onChanged,
}: {
  collectionId: string;
  suggestions: RelationSuggestion[];
  onChanged: () => void;
}) {
  const { t } = useI18n();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  async function decide(status: "accepted" | "rejected", chosen: RelationSuggestion[]) {
    setBusy(true);
    setMessage(null);
    try {
      const { conflicts } = await api.decideRelations(collectionId, status, chosen.slice(0, BATCH));
      if (conflicts > 0) setMessage(t("rel.conflicts").replace("{count}", String(conflicts)));
      onChanged();
    } catch (failure) {
      setMessage(failure instanceof ApiError ? errorMessage(t, failure) : t("rel.failed"));
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      {message && <div className="notice warn small" role="alert">{message}</div>}
      <ul className="relations">
        {suggestions.map((suggestion) => (
          <li key={`${suggestion.subjectUri} ${suggestion.relation} ${suggestion.objectUri}`} className="row">
            <span>
              <strong>{suggestion.subjectLabel}</strong>{" "}
              <span className="muted">
                {t(suggestion.relation === "related" ? "rel.isRelated" : "rel.isUnder")}
              </span>{" "}
              <strong>{suggestion.objectLabel}</strong>
            </span>
            <span className="badge manual">
              {t(suggestion.source === "wikidata" ? "rel.fromWikidata" : "rel.fromTaxonomy")}
            </span>
            {suggestion.matchedByName && (
              <span className="badge fallback" title={t("rel.byNameHint")}>
                {t("rel.byName")}
              </span>
            )}
            {/* One item of the row, so that the two choices wrap together. */}
            <span className="row decision">
              <button
                className="confirm small"
                disabled={busy}
                onClick={() => void decide("accepted", [suggestion])}
              >
                {t("rel.accept")}
              </button>
              <button
                className="reject small"
                disabled={busy}
                onClick={() => void decide("rejected", [suggestion])}
              >
                {t("rel.reject")}
              </button>
            </span>
          </li>
        ))}
      </ul>
      {suggestions.length > 1 && (
        <button className="small" disabled={busy} onClick={() => void decide("accepted", suggestions)}>
          {t("rel.acceptAll")} ({Math.min(suggestions.length, BATCH)})
        </button>
      )}
    </>
  );
}

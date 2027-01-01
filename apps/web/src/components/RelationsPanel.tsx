import { useEffect, useState } from "react";
import * as api from "../api/client";
import {
  ApiError,
  type GraphEdge,
  type RelationKind,
  type RelationSuggestion,
  type SearchTermRow,
} from "../api/types";
import { errorMessage, useI18n } from "../i18n";
import { Loading } from "./Loading";
import { RelationSuggestions } from "./RelationSuggestions";

const KINDS: RelationKind[] = ["broader", "narrower", "related"];

/** One term's relations to the other terms of the collection: see, add, remove, decide. */
export function RelationsPanel({
  collectionId,
  term,
  language,
  suggestions,
  revision,
  onChanged,
  onClose,
}: {
  collectionId: string;
  term: SearchTermRow;
  language: string;
  /** The collection's suggestions; only those about this term are shown. */
  suggestions: RelationSuggestion[];
  /** Changes whenever the collection does, so the list is read again. */
  revision: number;
  onChanged: () => void;
  onClose: () => void;
}) {
  const { t } = useI18n();
  const [edges, setEdges] = useState<GraphEdge[] | null>(null);
  const [others, setOthers] = useState<SearchTermRow[]>([]);
  const [kind, setKind] = useState<RelationKind>("broader");
  const [target, setTarget] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const uri = term.conceptUri;

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api.getConceptGraph(collectionId, uri, language),
      api.searchTerms(collectionId, { lang: language, limit: 500 }),
    ])
      .then(([graph, all]) => {
        if (cancelled) return;
        setEdges(graph.edges.filter((edge) => edge.targetKind === "concept"));
        setOthers(
          all.terms
            .filter((other) => other.conceptUri !== uri)
            .sort((a, b) => a.label.localeCompare(b.label)),
        );
      })
      .catch((failure) => {
        if (!cancelled) setError(failure instanceof ApiError ? errorMessage(t, failure) : t("rel.failed"));
      });
    return () => {
      cancelled = true;
    };
  }, [collectionId, uri, language, revision]);

  async function change(action: () => Promise<unknown>) {
    setBusy(true);
    setError(null);
    try {
      await action();
      setTarget("");
      onChanged();
    } catch (failure) {
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("rel.failed"));
    } finally {
      setBusy(false);
    }
  }

  const own = suggestions.filter((s) => s.subjectUri === uri || s.objectUri === uri);

  return (
    <div className="card">
      <div className="row">
        <h2>
          {t("rel.heading")} “{term.label}”
        </h2>
        <span className="spacer" />
        <button className="small" onClick={onClose}>
          {t("common.close")}
        </button>
      </div>

      {error && <div className="notice error" role="alert">{error}</div>}
      {edges === null && !error && <Loading />}
      {edges?.length === 0 && <p className="muted small">{t("rel.none")}</p>}

      {edges && edges.length > 0 && (
        <ul className="relations">
          {KINDS.flatMap((relation) =>
            edges
              .filter((edge) => edge.edge.endsWith(`#${relation}`))
              .map((edge) => (
                <li key={`${relation} ${edge.target}`} className="row">
                  <span className="muted small">{t(`rel.${relation}`)}</span>
                  <strong>{edge.targetLabel}</strong>
                  {edge.inferred && <span className="badge none">{t("graph.inferred")}</span>}
                  {edge.origin && <span className="badge manual">{t("rel.fromTaxonomy")}</span>}
                  <span className="spacer" />
                  <button
                    className="small"
                    disabled={busy}
                    aria-label={`${t("rel.remove")}: ${t(`rel.${relation}`)}, ${edge.targetLabel}`}
                    onClick={() =>
                      void change(() =>
                        api.deleteRelation(collectionId, {
                          subjectUri: uri,
                          relation,
                          objectUri: edge.target,
                        }),
                      )
                    }
                  >
                    {t("rel.remove")}
                  </button>
                </li>
              )),
          )}
        </ul>
      )}

      {own.length > 0 && (
        <>
          <h3>{t("rel.suggestions")}</h3>
          <p className="muted small">{t("rel.suggestionsIntro")}</p>
          <RelationSuggestions collectionId={collectionId} suggestions={own} onChanged={onChanged} />
        </>
      )}

      <h3>{t("rel.addHeading")}</h3>
      <form
        className="row"
        onSubmit={(event) => {
          event.preventDefault();
          void change(() =>
            api.decideRelations(collectionId, "accepted", [
              { subjectUri: uri, relation: kind, objectUri: target },
            ]),
          );
        }}
      >
        <label className="stack small">
          {t("rel.kind")}
          <select value={kind} onChange={(event) => setKind(event.target.value as RelationKind)}>
            {KINDS.map((relation) => (
              <option key={relation} value={relation}>
                {t(`rel.${relation}`)}
              </option>
            ))}
          </select>
        </label>
        <label className="stack small" style={{ flex: 1, minWidth: 200 }}>
          {t("rel.term")}
          <select value={target} onChange={(event) => setTarget(event.target.value)} required>
            <option value="">{t("rel.choose")}</option>
            {others.map((other) => (
              <option key={other.conceptUri} value={other.conceptUri}>
                {other.label}
              </option>
            ))}
          </select>
        </label>
        <button className="primary small" type="submit" disabled={busy || target === ""}>
          {t("rel.add")}
        </button>
      </form>
    </div>
  );
}

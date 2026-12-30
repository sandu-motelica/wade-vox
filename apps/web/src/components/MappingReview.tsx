import { useEffect, useState } from "react";
import * as api from "../api/client";
import { ApiError, type CandidateRanking, type SearchTermRow } from "../api/types";
import { pluralKey, useI18n, errorMessage } from "../i18n";
import { ScoreBreakdown } from "./ScoreBreakdown";

/**
 * Reviewing one term's candidate entities.
 *
 * The three decisions a reviewer can make are all first-class here. Rejecting is a
 * button, not the absence of confirming, because a rejection is recorded: it is how
 * the system remembers not to propose the same wrong candidate again.
 */
export function MappingReview({
  collectionId,
  term,
  language,
  onDecided,
  onClose,
}: {
  collectionId: string;
  term: SearchTermRow;
  language: string;
  onDecided: () => void;
  onClose: () => void;
}) {
  const { t } = useI18n();
  const [ranking, setRanking] = useState<CandidateRanking | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [manualUri, setManualUri] = useState("");

  const conceptId = api.localName(term.conceptUri);

  useEffect(() => {
    let cancelled = false;
    setRanking(null);
    setError(null);

    api
      .rankCandidates(collectionId, conceptId, language)
      .then((result) => {
        if (!cancelled) setRanking(result);
      })
      .catch((failure) => {
        if (!cancelled) {
          setError(
            failure instanceof ApiError
              ? errorMessage(t, failure)
              : t("map.sourcesFailed"),
          );
        }
      });

    return () => {
      cancelled = true;
    };
  }, [collectionId, conceptId, language]);

  async function decide(
    status: "confirmed" | "rejected" | "manual",
    targetUri: string,
    source: string,
    score?: number,
    label?: string,
    description?: string | null,
  ) {
    setBusy(targetUri);
    setError(null);
    try {
      await api.decideMapping(collectionId, conceptId, {
        targetUri,
        status,
        source,
        ...(status === "manual" ? {} : { score }),
        // The source's own label and description travel with a confirmation, so the
        // term keeps what the knowledge base knows instead of only a bare IRI.
        labels: label ? [{ value: label, language }] : undefined,
        definitions: description ? [{ value: description, language }] : undefined,
      });
      onDecided();
    } catch (failure) {
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("map.saveFailed"));
    } finally {
      setBusy(null);
    }
  }

  return (
    <div className="card">
      <div className="row">
        <h2 style={{ margin: 0 }}>{t("map.heading")} “{term.label}”</h2>
        <span className="spacer" style={{ flex: 1 }} />
        <button className="small" onClick={onClose}>
          {t("common.close")}
        </button>
      </div>

      {term.mappingStatus && (
        <p className="small muted">
          {t("map.currently")}{" "}
          <span className={`badge ${term.mappingStatus.toLowerCase()}`}>{term.mappingStatus}</span>{" "}
          → <code>{term.mappingTarget}</code>. {t("map.replaces")}
        </p>
      )}

      {error && <div className="notice error" role="alert">{error}</div>}

      {ranking === null && !error && (
        <p className="muted">{t("map.asking")}</p>
      )}

      {ranking && (
        <>
          <SourceReport ranking={ranking} />

          {ranking.rejectedCount > 0 && (
            <p className="small muted">
              {t(pluralKey(ranking.rejectedCount, "map.rejectedOne", "map.rejectedFew", "map.rejectedMany"))
                .replace("{count}", String(ranking.rejectedCount))}{" "}
              {t("map.manualPossible")}
            </p>
          )}

          {ranking.candidates.length === 0 && (
            <div className="empty">
              {t(ranking.rejectedCount > 0 ? "map.allRejected" : "map.noCandidates")}
            </div>
          )}

          <div className="stack">
            {ranking.candidates.map((candidate, index) => (
              <div key={candidate.uri} className={`candidate${index === 0 ? " top" : ""}`}>
                <div className="row">
                  <span className="score">{candidate.score.toFixed(3)}</span>
                  <strong>{candidate.label}</strong>
                  <span className="badge none">{candidate.source}</span>
                  {index === 0 && <span className="badge manual">{t("map.bestMatch")}</span>}
                </div>

                {candidate.description && <p className="small">{candidate.description}</p>}

                <p className="small muted">{candidate.explanation}</p>

                <ScoreBreakdown parts={candidate.scoreParts} weights={ranking.weights} />

                <div className="row" style={{ marginTop: ".6rem" }}>
                  <a className="small" href={candidate.uri} target="_blank" rel="noreferrer noopener">
                    {t("map.openIn")} {candidate.source}
                  </a>
                  <span style={{ flex: 1 }} />
                  <button
                    className="confirm small"
                    disabled={busy !== null}
                    onClick={() =>
                      decide("confirmed", candidate.uri, candidate.source, candidate.score,
                        candidate.label, candidate.description)
                    }
                  >
                    {busy === candidate.uri ? t("map.saving") : t("map.confirm")}
                  </button>
                  <button
                    className="reject small"
                    disabled={busy !== null}
                    onClick={() => decide("rejected", candidate.uri, candidate.source, candidate.score)}
                  >
                    {t("map.reject")}
                  </button>
                </div>
              </div>
            ))}
          </div>

          <form
            className="stack"
            style={{ marginTop: "1rem" }}
            onSubmit={(event) => {
              event.preventDefault();
              void decide("manual", manualUri.trim(), guessSource(manualUri));
            }}
          >
            <h3>{t("map.manualHeading")}</h3>
            <p className="small muted" style={{ margin: 0 }}>
              {t("map.manualHint")}
            </p>
            <div className="row">
              <input
                style={{ flex: 1, minWidth: 260 }}
                value={manualUri}
                onChange={(e) => setManualUri(e.target.value)}
                placeholder="https://www.wikidata.org/entity/Q…"
                required
                maxLength={2000}
              />
              <button className="small" type="submit" disabled={busy !== null || manualUri.trim() === ""}>
                {t("map.useIri")}
              </button>
            </div>
          </form>
        </>
      )}
    </div>
  );
}

/**
 * What each knowledge source did.
 *
 * Shown whether or not it went well. A source that timed out must look different from
 * a source that answered and had nothing, or "no candidates" silently becomes a
 * statement about the world rather than about the network.
 */
function SourceReport({ ranking }: { ranking: CandidateRanking }) {
  const { t } = useI18n();
  const down = ranking.sources.filter((s) => !s.available);

  return (
    <>
      {down.length > 0 && (
        <div className="notice warn">
          {down.map((s) => (
            <div key={s.name} className="small">
              <strong>
                {s.name} {t("map.sourceUnavailable")}
              </strong>{" "}
              {s.error} {t("map.remainingSource")}
            </div>
          ))}
        </div>
      )}
      <p className="small muted">
        {ranking.sources
          .filter((s) => s.available)
          .map((s) => `${s.name}: ${s.candidateCount} ${t("map.candidatesIn")} ${s.elapsedMs} ms`)
          .join(" · ")}
        {ranking.contextTermCount > 0 &&
          ` · ${t("map.rankedAgainst")} ${ranking.contextTermCount} ${t("map.otherTerms")}`}
      </p>
    </>
  );
}

function guessSource(uri: string): string {
  if (uri.includes("wikidata.org")) return "Wikidata";
  if (uri.includes("dbpedia.org")) return "DBpedia";
  if (uri.includes("schema.org")) return "SchemaOrg";
  return "LocalTaxonomy";
}

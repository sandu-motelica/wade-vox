import { useCallback, useEffect, useState } from "react";
import * as api from "../api/client";
import { ApiError, type InteractionKind, type Recommendation, type RecommendationResult } from "../api/types";
import { ScoreBreakdown } from "./ScoreBreakdown";

/**
 * Recommended concepts, each with the reasoning that produced it.
 *
 * Two things this screen deliberately shows that a recommender usually hides. The
 * strategy banner says which signals were actually combined, so a cold-start list is
 * never presented as if it were personalised. And every score can be expanded into
 * its signals, including the ones that contributed nothing -- a reader can see what
 * was considered, not only what won.
 */
export function Recommendations({ onBack }: { onBack: () => void }) {
  const [language, setLanguage] = useState("en");
  const [result, setResult] = useState<RecommendationResult | null>(null);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState<ApiError | null>(null);
  const [acting, setActing] = useState<string | null>(null);

  const load = useCallback(async () => {
    setBusy(true);
    setError(null);
    try {
      setResult(await api.getRecommendations(language, 12));
    } catch (failure) {
      setError(failure instanceof ApiError ? failure : new ApiError(0, "Unexpected error", String(failure)));
    } finally {
      setBusy(false);
    }
  }, [language]);

  useEffect(() => {
    void load();
  }, [load]);

  async function give(concept: Recommendation, kind: InteractionKind) {
    setActing(concept.conceptUri);
    try {
      await api.recordInteraction(concept.conceptUri, kind);
      // Reload rather than patch the list in place. The feedback changes the ranking
      // of everything, not just this row, and showing the stale order would make the
      // feedback look as though it did nothing.
      await load();
    } catch (failure) {
      setError(failure instanceof ApiError ? failure : new ApiError(0, "Could not save", String(failure)));
    } finally {
      setActing(null);
    }
  }

  return (
    <section>
      <div className="row">
        <button className="small" onClick={onBack}>
          &larr; Collections
        </button>
        <h2>Recommendations</h2>
        <span className="spacer" />
        <label className="small">
          Language{" "}
          <select value={language} onChange={(event) => setLanguage(event.target.value)}>
            <option value="en">English</option>
            <option value="ro">Română</option>
          </select>
        </label>
      </div>

      {error && (
        <p className="error" role="alert">
          <strong>{error.title}.</strong> {error.message}
        </p>
      )}

      {result && (
        <div className="strategy" role="status">
          <p>
            <strong>{result.coldStart ? "Popular starting points" : "Personalized for you"}</strong>{" "}
            <span className="muted">— {result.strategy}</span>
          </p>
          <p className="muted small">
            {result.candidatesConsidered} concept(s) considered
            {result.candidatesSuppressed > 0 && (
              <>, {result.candidatesSuppressed} already acted on and left out</>
            )}
            , ranked in {result.elapsedMilliseconds} ms.
          </p>
          {result.coldStart && (
            <p className="muted small">
              Nothing is known about your interests yet, so these are ranked by how widely
              attested each concept is. Set your interests under <em>Profile</em>, or save and
              dismiss a few of these, and the ranking becomes personal.
            </p>
          )}
        </div>
      )}

      {busy && <p className="muted">Ranking…</p>}

      {!busy && result?.recommendations.length === 0 && (
        <p className="muted">
          Nothing left to recommend. You have acted on everything in the candidate pool.
        </p>
      )}

      <ul className="recommendations">
        {result?.recommendations.map((item) => (
          <li key={item.conceptUri} className="recommendation">
            <div className="row">
              <h3>
                {item.label}
                {item.labelIsFallback && (
                  <span className="badge" title={`No ${language} label; showing another language.`}>
                    fallback
                  </span>
                )}
              </h3>
              <span className="spacer" />
              <span className="score" title="Hybrid score, 0 to 1">
                {item.score.toFixed(3)}
              </span>
            </div>

            {item.topic && <p className="muted small">{item.topic}</p>}
            {item.definition && <p>{item.definition}</p>}

            <p className="why">{item.why}</p>

            <ScoreBreakdown
              parts={Object.fromEntries(item.signals.map((s) => [s.name, s.value]))}
              weights={Object.fromEntries(item.signals.map((s) => [s.name, s.weight]))}
            />

            <details>
              <summary className="small">Why these numbers</summary>
              <ul className="signals">
                {item.signals.map((signal) => (
                  <li key={signal.name}>
                    <strong>{signal.name}</strong>{" "}
                    <span className="muted">
                      {signal.value.toFixed(3)} × weight {signal.weight.toFixed(2)} ={" "}
                      {(signal.value * signal.weight).toFixed(3)}
                    </span>
                    <br />
                    <span className="small">{signal.explanation}</span>
                  </li>
                ))}
              </ul>
            </details>

            <div className="row actions">
              <button
                disabled={acting === item.conceptUri}
                onClick={() => void give(item, "LikedRecommendation")}
              >
                Useful
              </button>
              <button
                className="secondary"
                disabled={acting === item.conceptUri}
                onClick={() => void give(item, "DismissedRecommendation")}
              >
                Not for me
              </button>
              <button
                className="small"
                disabled={acting === item.conceptUri}
                onClick={() => void give(item, "Viewed")}
                title="Records that you looked at this, a weak positive signal."
              >
                Mark as seen
              </button>
            </div>
          </li>
        ))}
      </ul>
    </section>
  );
}

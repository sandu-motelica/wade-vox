import { useCallback, useEffect, useState } from "react";
import * as api from "../api/client";
import { useI18n, errorMessage, languageNames, pluralKey, type MessageKey } from "../i18n";
import {
  ApiError,
  type InteractionKind,
  type Reason,
  type Recommendation,
  type RecommendationResult,
} from "../api/types";
import { ScoreBreakdown, signalName } from "./ScoreBreakdown";
import { Loading } from "./Loading";
import { Reveal } from "./Reveal";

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
  const { t } = useI18n();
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
      setError(failure instanceof ApiError ? failure : new ApiError(0, "Unexpected error", String(failure), "unknown"));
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
      setError(failure instanceof ApiError ? failure : new ApiError(0, "Could not save", String(failure), "unknown"));
    } finally {
      setActing(null);
    }
  }

  // Composed here from the weights, because the service's own `strategy` sentence is
  // English only. A weight of zero means the signal had no evidence.
  function strategy(ranked: RecommendationResult): string {
    if (ranked.coldStart) return t("rec.strategyColdStart");
    const used = Object.entries(ranked.weights)
      .filter(([, weight]) => weight > 0)
      .map(([name]) => signalName(name, t));
    return `${t("rec.strategyHybrid")} ${used.join(" + ")}`;
  }

  function sentence(reason: Reason): string {
    const { count, topic, percent, languages } = reason.values;
    const key =
      reason.code === "content_shared_features"
        ? pluralKey(Number(count), "reason.content_shared_one",
            "reason.content_shared_few", "reason.content_shared_many")
        : (`reason.${reason.code}` as MessageKey);

    const names = languages
      ?.split("/")
      .map((tag) => languageNames[tag as keyof typeof languageNames] ?? tag)
      .join(", ");

    // An unknown key has no message; the empty string sends the caller to the fallback.
    return (t(key) ?? "")
      .replace("{count}", count ?? "")
      .replace("{topic}", topic ?? "")
      .replace("{percent}", percent ?? "")
      .replace("{languages}", names ?? "");
  }

  // A code this build does not know, from a newer service, shows the service's English.
  function explain(reasons: Reason[] | undefined, english: string): string {
    const sentences = (reasons ?? []).map(sentence);
    return sentences.length > 0 && sentences.every(Boolean) ? sentences.join(" ") : english;
  }

  return (
    <section>
      <div className="row">
        <button className="small" onClick={onBack}>
          &larr; {t("nav.collections")}
        </button>
        <h2>{t("rec.heading")}</h2>
        <span className="spacer" />
        <label className="small">
          {t("common.contentLanguage")}{" "}
          <select value={language} onChange={(event) => setLanguage(event.target.value)}>
            <option value="en">English</option>
            <option value="ro">Română</option>
          </select>
        </label>
      </div>

      <Reveal loading={busy}>
        {error && (
          <div className="notice error" role="alert">
            {errorMessage(t, error)}
          </div>
        )}

        {result && (
          <div className="strategy" role="status">
            <p>
              <strong>{result.coldStart ? t("rec.coldStart") : t("rec.personalized")}</strong>{" "}
              <span className="muted">({strategy(result)})</span>
            </p>
            <p className="muted small">
              {result.candidatesConsidered} {t("rec.considered")}
              {result.candidatesSuppressed > 0 && (
                <>, {result.candidatesSuppressed} {t("rec.suppressed")}</>
              )}
              , {t("rec.rankedIn")} {result.elapsedMilliseconds} ms.
            </p>
            {result.coldStart && (
              <p className="muted small">{t("rec.coldStartHint")}</p>
            )}
          </div>
        )}

        {busy && <Loading label={t("rec.ranking")} />}

        {!busy && result?.recommendations.length === 0 && (
          <p className="muted">
            {t("rec.empty")}
          </p>
        )}

        <ul className="recommendations">
          {result?.recommendations.map((item) => (
            <li key={item.conceptUri} className="recommendation">
              <div className="row">
                <h3>
                  {item.label}
                  {item.labelIsFallback && (
                    <span className="badge" title={t("rec.fallbackHint")}>
                      {t("rec.fallback")}
                    </span>
                  )}
                </h3>
                <span className="spacer" />
                <span className="score" title={t("rec.scoreTitle")}>
                  {item.score.toFixed(3)}
                </span>
              </div>

              {item.topic && <p className="muted small">{item.topic}</p>}
              {item.definition && <p>{item.definition}</p>}

              <p className="why">{explain(item.whyReasons, item.why)}</p>

              <ScoreBreakdown
                parts={Object.fromEntries(item.signals.map((s) => [s.name, s.value]))}
                weights={Object.fromEntries(item.signals.map((s) => [s.name, s.weight]))}
              />

              <details>
                <summary className="small">{t("rec.whyNumbers")}</summary>
                <ul className="signals">
                  {item.signals.map((signal) => (
                    <li key={signal.name}>
                      <strong>{signalName(signal.name, t)}</strong>{" "}
                      <span className="muted">
                        {signal.value.toFixed(3)} × {t("rec.weight")} {signal.weight.toFixed(2)} ={" "}
                        {(signal.value * signal.weight).toFixed(3)}
                      </span>
                      <br />
                      <span className="small">{explain(signal.reasons, signal.explanation)}</span>
                    </li>
                  ))}
                </ul>
              </details>

              <div className="row actions">
                <button
                  className="confirm"
                  disabled={acting === item.conceptUri}
                  onClick={() => void give(item, "LikedRecommendation")}
                >
                  {t("rec.useful")}
                </button>
                <button
                  className="reject"
                  disabled={acting === item.conceptUri}
                  onClick={() => void give(item, "DismissedRecommendation")}
                >
                  {t("rec.notForMe")}
                </button>
                <button
                  disabled={acting === item.conceptUri}
                  onClick={() => void give(item, "Viewed")}
                  title={t("rec.markSeenHint")}
                >
                  {t("rec.markSeen")}
                </button>
              </div>
            </li>
          ))}
        </ul>
      </Reveal>
    </section>
  );
}

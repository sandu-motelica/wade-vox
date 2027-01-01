import { useEffect, useState } from "react";
import * as api from "../api/client";
import { useI18n, errorMessage, languageNames, pluralKey, type MessageKey } from "../i18n";
import {
  ApiError,
  type CollectionSummary,
  type Reason,
  type Recommendation,
  type RecommendationResult,
} from "../api/types";
import { CollectionPicker } from "./CollectionPicker";
import { collectionTitle } from "./Collections";
import { Icon } from "./Icon";
import { ScoreBreakdown, signalName } from "./ScoreBreakdown";
import { Loading } from "./Loading";
import { Reveal } from "./Reveal";

/** What the last action did. */
type Outcome = { text: string; failed: boolean };

function asApiError(failure: unknown): ApiError {
  return failure instanceof ApiError ? failure : new ApiError(0, "Unexpected error", String(failure), "unknown");
}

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
  const { t, language: uiLanguage } = useI18n();
  const [language, setLanguage] = useState("en");
  const [result, setResult] = useState<RecommendationResult | null>(null);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState<ApiError | null>(null);
  const [acting, setActing] = useState<string | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const [collections, setCollections] = useState<CollectionSummary[]>([]);

  useEffect(() => {
    let current = true;
    setBusy(true);
    setError(null);
    setOutcome(null);
    api.getRecommendations(language, 12)
      .then((ranked) => current && setResult(ranked))
      .catch((failure) => current && setError(asApiError(failure)))
      .finally(() => current && setBusy(false));
    return () => {
      current = false;
    };
  }, [language]);

  useEffect(() => {
    api.listCollections().then(setCollections, (failure) => setError(asApiError(failure)));
  }, []);

  // A confirmation leaves by itself; a failure stays until the next action.
  useEffect(() => {
    if (!outcome || outcome.failed) return;
    const timer = setTimeout(() => setOutcome(null), 6000);
    return () => clearTimeout(timer);
  }, [outcome]);

  /** Sends one action, confirms it, and ranks the list again without the concept. */
  async function act(
    { conceptUri, label }: Recommendation, message: MessageKey,
    send: () => Promise<unknown>, collection = "",
  ) {
    setActing(conceptUri);
    setOutcome(null);
    try {
      await send();
      setOutcome({
        text: t(message).replace("{label}", () => label).replace("{collection}", () => collection),
        failed: false,
      });
      setResult(await api.getRecommendations(language, 12));
    } catch (failure) {
      setOutcome({ text: errorMessage(t, asApiError(failure)), failed: true });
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

      <div className="toast-area" role="status">
        {outcome && (
          <p className={outcome.failed ? "toast failed" : "toast"}>
            {!outcome.failed && <Icon name="check" />}
            {outcome.text}
          </p>
        )}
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

              {item.definition && <p className="definition">{item.definition}</p>}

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
                <CollectionPicker
                  collections={collections}
                  disabled={acting !== null}
                  onCreate={onBack}
                  onPick={(collection) => void act(item, "rec.added",
                    () => api.addPublicConcept(api.localName(collection.uri), item.conceptUri),
                    collectionTitle(collection, uiLanguage, t))}
                />
                <button
                  disabled={acting !== null}
                  onClick={() => void act(item, "rec.liked",
                    () => api.recordInteraction(item.conceptUri, "LikedRecommendation"))}
                >
                  {t("rec.moreLikeThis")}
                </button>
                <button
                  className="reject"
                  disabled={acting !== null}
                  onClick={() => void act(item, "rec.dismissed",
                    () => api.recordInteraction(item.conceptUri, "DismissedRecommendation"))}
                >
                  {t("rec.notInterested")}
                </button>
              </div>
            </li>
          ))}
        </ul>
      </Reveal>
    </section>
  );
}

import { useEffect, useState } from "react";
import * as api from "../api/client";
import { ApiError, type Profile, type Topic, type TopicPreference } from "../api/types";
import { useI18n, errorMessage } from "../i18n";
import { Loading } from "./Loading";
import { Reveal } from "./Reveal";

/**
 * The topics the recommender is told to care about, and how much.
 *
 * The weights are the point. A checkbox would say only that someone is interested;
 * a slider says how much, which is what lets the profile signal rank rather than
 * merely filter. The topics themselves are the public taxonomy's schemes, so a
 * declared interest is an IRI that matches concepts directly instead of a string
 * somebody has to spell the same way twice.
 *
 * The topics come from /api/v1/topics, which reads them from the triple store. A list
 * in the client could drift from the taxonomy, and could not grow without a front-end
 * rebuild.
 */
export function ProfileEditor({ onBack }: { onBack: () => void }) {
  const { t, language: uiLanguage } = useI18n();
  const [topics, setTopics] = useState<Topic[]>([]);
  const [weights, setWeights] = useState<Record<string, number>>({});
  const [language, setLanguage] = useState<string>("en");
  const [busy, setBusy] = useState(false);
  const [loaded, setLoaded] = useState(false);
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState<ApiError | null>(null);

  useEffect(() => {
    void (async () => {
      setBusy(true);
      setError(null);
      try {
        // Both in one pass: the topic list and the weights already set on it. Loading
        // the weights first would briefly render every slider against an empty list.
        const [catalogue, profile] = await Promise.all([
          api.listTopics(uiLanguage),
          api.getProfile(),
        ]);
        setTopics(catalogue);
        apply(profile);
      } catch (failure) {
        setError(failure instanceof ApiError ? failure : new ApiError(0, "Could not load", String(failure)));
      } finally {
        setBusy(false);
        setLoaded(true);
      }
    })();
  }, [uiLanguage]);

  function apply(profile: Profile) {
    setWeights(Object.fromEntries(profile.topics.map((t: TopicPreference) => [t.topic, t.weight])));
    // Falls back to English rather than to nothing: the select has to show something,
    // and an empty value would read as "no language" when none has been chosen yet.
    setLanguage(profile.languages[0] ?? "en");
  }

  async function save() {
    setBusy(true);
    setSaved(false);
    setError(null);
    try {
      const chosen = Object.entries(weights)
        // A weight of zero is not an interest. Dropping it here is what makes the
        // slider a way to remove a topic as well as to set one. A stored topic that is
        // no longer offered has no slider, so it is dropped as well.
        .filter(([uri, weight]) => weight > 0 && topics.some((topic) => topic.uri === uri))
        .map(([topic, weight]) => ({ topic, weight }));

      apply(await api.savePreferences(chosen, language));
      setSaved(true);
    } catch (failure) {
      setError(failure instanceof ApiError ? failure : new ApiError(0, "Could not save", String(failure)));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section>
      <div className="row">
        <button className="small" onClick={onBack}>
          &larr; {t("nav.collections")}
        </button>
        <h2>{t("profile.heading")}</h2>
      </div>

      <p className="muted">{t("profile.stored")}</p>

      {error && (
        <div className="notice error" role="alert">
          {errorMessage(t, error)}
        </div>
      )}

      <Reveal loading={!loaded}>
        {!loaded ? (
          <Loading />
        ) : (
          <>
          <fieldset disabled={busy}>
            <legend>{t("profile.title")}</legend>
            <p className="muted small">{t("profile.topicsFromStore")}</p>
            {topics.length === 0 && !busy && <p className="muted small">{t("common.none")}</p>}
            {topics.map((topic) => {
              const weight = weights[topic.uri] ?? 0;
              return (
                <div className="row preference" key={topic.uri}>
                  <label htmlFor={`w-${topic.uri}`}>
                    {topic.title}{" "}
                    <span className="muted small">
                      ({topic.concepts} {t("profile.conceptCount")})
                    </span>
                  </label>
                  <input
                    id={`w-${topic.uri}`}
                    type="range"
                    min={0}
                    max={1}
                    step={0.1}
                    value={weight}
                    onChange={(event) =>
                      setWeights({ ...weights, [topic.uri]: Number(event.target.value) })
                    }
                  />
                  <span className="value" aria-live="off">
                    {weight === 0 ? t("profile.notInterested") : weight.toFixed(1)}
                  </span>
                </div>
              );
            })}
          </fieldset>

          <fieldset disabled={busy}>
            <legend>{t("profile.labelLanguage")}</legend>
            <p className="muted small">{t("profile.labelLanguageHint")}</p>
            <label>
              <input
                type="radio"
                name="language"
                value="en"
                checked={language === "en"}
                onChange={() => setLanguage("en")}
              />{" "}
              English
            </label>{" "}
            <label>
              <input
                type="radio"
                name="language"
                value="ro"
                checked={language === "ro"}
                onChange={() => setLanguage("ro")}
              />{" "}
              Română
            </label>
          </fieldset>

          <div className="row">
            <button onClick={() => void save()} disabled={busy}>
              {busy ? t("profile.saving") : t("profile.save")}
            </button>
            {saved && (
              <span className="muted small" role="status">
                {t("profile.savedDetail")}
              </span>
            )}
          </div>
          </>
        )}
      </Reveal>
    </section>
  );
}

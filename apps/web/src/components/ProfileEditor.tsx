import { useEffect, useState } from "react";
import * as api from "../api/client";
import { ApiError, type Profile, type TopicPreference } from "../api/types";

/**
 * The topics the recommender is told to care about, and how much.
 *
 * The weights are the point. A checkbox would say only that someone is interested;
 * a slider says how much, which is what lets the profile signal rank rather than
 * merely filter. The topics themselves are the public taxonomy's schemes, so a
 * declared interest is an IRI that matches concepts directly instead of a string
 * somebody has to spell the same way twice.
 */
const TOPICS: { uri: string; label: string }[] = [
  { uri: "https://example.org/vox/id/topic-semantic-web", label: "Semantic Web" },
  { uri: "https://example.org/vox/id/topic-web-platform", label: "Web platform" },
  { uri: "https://example.org/vox/id/topic-data-systems", label: "Data systems" },
  { uri: "https://example.org/vox/id/topic-language-technology", label: "Language technology" },
  { uri: "https://example.org/vox/id/topic-trust-and-access", label: "Trust and access" },
];

export function ProfileEditor({ onBack }: { onBack: () => void }) {
  const [weights, setWeights] = useState<Record<string, number>>({});
  const [language, setLanguage] = useState<string>("en");
  const [busy, setBusy] = useState(true);
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState<ApiError | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        apply(await api.getProfile());
      } catch (failure) {
        setError(failure instanceof ApiError ? failure : new ApiError(0, "Could not load", String(failure)));
      } finally {
        setBusy(false);
      }
    })();
  }, []);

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
      const topics = Object.entries(weights)
        // A weight of zero is not an interest. Dropping it here is what makes the
        // slider a way to remove a topic as well as to set one.
        .filter(([, weight]) => weight > 0)
        .map(([topic, weight]) => ({ topic, weight }));

      apply(await api.savePreferences(topics, language));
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
          &larr; Collections
        </button>
        <h2>Profile</h2>
      </div>

      <p className="muted">
        What you declare here is stored as RDF in your own profile graph and read by the
        recommendation service. Nothing else reads it, and it holds no personal data —
        only topics and a language.
      </p>

      {error && (
        <p className="error" role="alert">
          <strong>{error.title}.</strong> {error.message}
        </p>
      )}

      <fieldset disabled={busy}>
        <legend>Topics of interest</legend>
        {TOPICS.map((topic) => {
          const weight = weights[topic.uri] ?? 0;
          return (
            <div className="row preference" key={topic.uri}>
              <label htmlFor={`w-${topic.uri}`}>{topic.label}</label>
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
                {weight === 0 ? "not interested" : weight.toFixed(1)}
              </span>
            </div>
          );
        })}
      </fieldset>

      <fieldset disabled={busy}>
        <legend>Label language</legend>
        <p className="muted small">
          One language, because the semantic model allows one. It selects which labels are
          shown; where a label is missing in it, the fallback is marked rather than hidden.
        </p>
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
          {busy ? "Saving…" : "Save preferences"}
        </button>
        {saved && (
          <span className="muted small" role="status">
            Saved. Your recommendations have changed.
          </span>
        )}
      </div>
    </section>
  );
}

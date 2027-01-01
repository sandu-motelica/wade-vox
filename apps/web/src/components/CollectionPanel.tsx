import { useCallback, useEffect, useId, useState, type KeyboardEvent } from "react";
import * as api from "../api/client";
import type { InferenceResult, InferenceStatus, RelationSuggestion, ShareState } from "../api/types";
import { useI18n } from "../i18n";
import { ExportDownloads, PublicLink } from "./CollectionExport";
import { Icon } from "./Icon";
import { Loading } from "./Loading";
import { RelationSuggestions } from "./RelationSuggestions";
import { Reveal } from "./Reveal";

const TABS = [
  { id: "share", label: "share.title" },
  { id: "suggestions", label: "rel.tab" },
  { id: "reasoning", label: "reason.title" },
] as const;

type Tab = (typeof TABS)[number]["id"];

/**
 * The owner's tools for a whole collection, one per tab: whether it is published, which
 * relations are waiting for a decision, and what the rules derive.
 *
 * Suggestions and reasoning are kept apart because they ask different things of the
 * reader: a suggestion does nothing until it is accepted, while the rules apply on their own.
 */
export function CollectionPanel({
  collectionId,
  revision,
  suggestions,
  suggestionsLoading,
  suggestionsFailed,
  wikidataDown,
  onRelationsChanged,
}: {
  collectionId: string;
  /** Changes whenever the collection's relations do, so the reasoning figures follow. */
  revision: number;
  suggestions: RelationSuggestion[];
  /** A source has not answered yet. */
  suggestionsLoading: boolean;
  suggestionsFailed: boolean;
  wikidataDown: boolean;
  onRelationsChanged: () => void;
}) {
  const { t } = useI18n();
  const id = useId();
  const [tab, setTab] = useState<Tab>("share");

  const [share, setShare] = useState<ShareState | null>(null);
  const [pending, setPending] = useState<InferenceStatus | null>(null);
  const [lastRun, setLastRun] = useState<InferenceResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setError(null);
    try {
      const [state, preview] = await Promise.all([
        api.getVisibility(collectionId),
        api.previewInferences(collectionId),
      ]);
      setShare(state);
      setPending(preview);
    } catch (problem) {
      setError(problem instanceof Error ? problem.message : String(problem));
    }
  }, [collectionId]);

  useEffect(() => {
    void load();
  }, [load, revision]);

  async function toggle() {
    if (share === null) return;
    setBusy(true);
    setError(null);
    try {
      setShare(await api.setVisibility(collectionId, !share.isPublic));
    } catch (problem) {
      setError(problem instanceof Error ? problem.message : String(problem));
    } finally {
      setBusy(false);
    }
  }

  async function materialize() {
    setBusy(true);
    setError(null);
    try {
      const result = await api.materializeInferences(collectionId);
      setLastRun(result);
      // Re-read the preview so the "would be added" figure reflects the new state
      // rather than the one the button was pressed on.
      setPending(await api.previewInferences(collectionId));
    } catch (problem) {
      setError(problem instanceof Error ? problem.message : String(problem));
    } finally {
      setBusy(false);
    }
  }

  function moveTab(event: KeyboardEvent) {
    const step = event.key === "ArrowRight" ? 1 : event.key === "ArrowLeft" ? -1 : 0;
    if (step === 0) return;
    event.preventDefault();
    const index = TABS.findIndex((item) => item.id === tab);
    const next = TABS[(index + step + TABS.length) % TABS.length]!.id;
    setTab(next);
    document.getElementById(`${id}-${next}-tab`)?.focus();
  }

  const panel = (name: Tab) => ({
    role: "tabpanel",
    id: `${id}-${name}`,
    "aria-labelledby": `${id}-${name}-tab`,
    hidden: tab !== name,
  });

  // A collection that was never reasoned over is marked stale by its first write, but
  // there is nothing stored yet that could have fallen behind.
  const outdated = pending !== null && pending.stale && pending.materializedAt !== null;

  const loading =
    tab === "suggestions"
      ? suggestionsLoading && suggestions.length === 0
      : share === null && error === null;

  return (
    <section className="card collection-panel">
      <div className="tabs" role="tablist" aria-label={t("collection.tools")} onKeyDown={moveTab}>
        {TABS.map((item) => (
          <button
            key={item.id}
            id={`${id}-${item.id}-tab`}
            role="tab"
            aria-selected={tab === item.id}
            aria-controls={`${id}-${item.id}`}
            tabIndex={tab === item.id ? 0 : -1}
            onClick={() => setTab(item.id)}
          >
            {t(item.label)}
            {item.id === "suggestions" && suggestions.length > 0 && (
              <span className="count">{suggestions.length}</span>
            )}
          </button>
        ))}
      </div>

      <Reveal loading={loading}>
        {error !== null && tab !== "suggestions" && (
          <div className="notice error small" role="alert">
            {error}
          </div>
        )}

        <div {...panel("share")}>
          {share === null ? (
            error === null && <Loading />
          ) : (
            <>
              <p className={share.isPublic ? "small with-icon published" : "small with-icon"}>
                <Icon name={share.isPublic ? "eye" : "eyeOff"} />
                <span>
                  {share.isPublic ? t("share.public") : t("share.private")}
                  {share.publishedAt !== null && (
                    <span className="muted">
                      {" "}
                      ({t("share.publishedAt")} {new Date(share.publishedAt).toLocaleDateString()})
                    </span>
                  )}
                </span>
              </p>

              {/* Shown before the act, not after: the warning is only useful while the
                  decision is still reversible by not making it. */}
              {!share.isPublic && <p className="muted small warning">{t("share.warning")}</p>}

              <button className="small" disabled={busy} onClick={() => void toggle()}>
                {share.isPublic ? t("share.withdraw") : t("share.publish")}
              </button>

              {share.isPublic && <PublicLink collectionId={collectionId} />}
              <ExportDownloads collectionId={collectionId} />
            </>
          )}
        </div>

        <div {...panel("suggestions")}>
          {suggestions.length > 0 && <p className="muted small">{t("rel.suggestionsIntro")}</p>}
          {/* Mounted even when empty, so a message about the last decision stays. */}
          <RelationSuggestions
            collectionId={collectionId}
            suggestions={suggestions}
            onChanged={onRelationsChanged}
          />
          {suggestionsLoading ? (
            <Loading />
          ) : suggestionsFailed ? (
            <p className="muted small">{t("rel.loadFailed")}</p>
          ) : (
            suggestions.length === 0 && <p className="muted small">{t("rel.empty")}</p>
          )}
          {wikidataDown && <p className="muted small">{t("rel.wikidataDown")}</p>}
        </div>

        <div {...panel("reasoning")}>
          <p className="muted small">{t("reason.explain")}</p>
          {pending === null && error === null && <Loading />}

          {pending !== null && (
            <>
              <ul className="rules small">
                {pending.rules.map((rule) => (
                  <li key={rule.name}>
                    <code>{rule.name}</code>
                    <span className="muted">
                      {": "}
                      {rule.triples} {t("reason.pending")}
                    </span>
                  </li>
                ))}
              </ul>

              {/* What is stored, and whether it still follows from the data. Without
                  this the panel answered only "what would reasoning add", so a collection
                  whose entailments had been retracted by an edit looked the same as one
                  that had never needed any. */}
              <p className="muted small">
                {pending.materializedAt === null ? (
                  t("reason.never")
                ) : (
                  <>
                    <strong>{pending.inferredTriples}</strong> {t("reason.present")} ·{" "}
                    {t("reason.lastRun")} {pending.materializedAt.slice(0, 16).replace("T", " ")}
                  </>
                )}
              </p>

              {outdated && <div className="notice warn small">{t("reason.staleWarning")}</div>}

              {pending.pendingTotal === 0 && !outdated ? (
                <p className="muted small">{t("reason.none")}</p>
              ) : (
                <button className="small" disabled={busy} onClick={() => void materialize()}>
                  {outdated ? t("reason.refresh") : t("reason.run")}
                </button>
              )}
            </>
          )}

          {lastRun !== null && (
            <p className="small">
              <strong>{lastRun.triplesAdded}</strong> {t("reason.added")},{" "}
              <strong>{lastRun.rounds}</strong> {t("reason.rounds")}
              <span className="muted"> ({lastRun.elapsedMilliseconds} ms)</span>
            </p>
          )}
        </div>
      </Reveal>
    </section>
  );
}

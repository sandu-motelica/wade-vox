import { useCallback, useEffect, useState } from "react";
import * as api from "../api/client";
import type { InferenceResult, InferenceStatus, ShareState } from "../api/types";
import { useI18n } from "../i18n";
import { Icon } from "./Icon";
import { Loading } from "./Loading";
import { Reveal } from "./Reveal";

/**
 * The two owner-only controls a collection has: whether it is published, and
 * whether its entailments have been materialized.
 *
 * They share a panel because they share a subject and an audience, not because they
 * are related: publishing is a privacy decision, reasoning is a data decision.
 */
export function SharingPanel({
  collectionId,
  revision,
}: {
  collectionId: string;
  /** Changes whenever the collection's relations do, so the reasoning figures follow. */
  revision: number;
}) {
  const { t } = useI18n();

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

  return (
    <section className="panel sharing-panel">
      <Reveal loading={share === null && error === null}>
        {error !== null && (
          <div className="notice error small" role="alert">
            {error}
          </div>
        )}

        <h3>{t("share.title")}</h3>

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
          </>
        )}

        <h3>{t("reason.title")}</h3>
        <p className="muted small">{t("reason.explain")}</p>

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

            {pending.stale && <div className="notice warn small">{t("reason.staleWarning")}</div>}

            {pending.pendingTotal === 0 && !pending.stale ? (
              <p className="muted small">{t("reason.none")}</p>
            ) : (
              <button className="small" disabled={busy} onClick={() => void materialize()}>
                {pending.stale ? t("reason.refresh") : t("reason.run")}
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
      </Reveal>
    </section>
  );
}

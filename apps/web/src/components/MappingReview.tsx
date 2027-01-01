import { useCallback, useEffect, useState, type ReactNode } from "react";
import * as api from "../api/client";
import {
  ApiError,
  type CandidateRanking,
  type KnowledgeSource,
  type MappingRecord,
  type RankedCandidate,
  type SearchTermRow,
  type SourceStatus,
} from "../api/types";
import { useI18n, errorMessage } from "../i18n";
import { ScoreBreakdown } from "./ScoreBreakdown";
import { Loading } from "./Loading";

/** The sources that suggest entities. A term has at most one link in each. */
const SUGGESTING: KnowledgeSource[] = ["Wikidata", "DBpedia"];

/**
 * One term's links to external entities: what it is linked to, what is suggested, what was
 * refused.
 *
 * Rejecting is a button, not the absence of confirming, because a rejection is recorded:
 * it is how the system remembers not to propose the same wrong candidate again. The panel
 * stays open after a decision, so that a term can be linked in several sources in one go.
 */
export function MappingReview({
  collectionId,
  term,
  language,
  relationSuggestions,
  onChanged,
  onShowRelations,
  onClose,
}: {
  collectionId: string;
  term: SearchTermRow;
  language: string;
  /** How many relations are suggested for this term. A new link can bring some. */
  relationSuggestions: number;
  onChanged: (linkedSources: KnowledgeSource[]) => void;
  onShowRelations: () => void;
  onClose: () => void;
}) {
  const { t } = useI18n();
  const [decisions, setDecisions] = useState<MappingRecord[] | null>(null);
  const [ranking, setRanking] = useState<CandidateRanking | null>(null);
  const [round, setRound] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [manualUri, setManualUri] = useState("");

  const conceptId = api.localName(term.conceptUri);

  const report = useCallback(
    (failure: unknown, fallback: string) =>
      setError(failure instanceof ApiError ? errorMessage(t, failure) : fallback),
    [t],
  );

  useEffect(() => {
    let cancelled = false;
    api
      .listMappings(collectionId, conceptId, language)
      .then((list) => !cancelled && setDecisions(list))
      .catch((failure) => !cancelled && report(failure, t("map.loadFailed")));
    return () => {
      cancelled = true;
    };
  }, [collectionId, conceptId, language]);

  // Asked again after every decision, because others take the place of a decided entity.
  // The previous answer stays on screen meanwhile, without what was decided since.
  useEffect(() => {
    let cancelled = false;
    api
      .rankCandidates(collectionId, conceptId, language)
      .then((result) => !cancelled && setRanking(result))
      .catch((failure) => !cancelled && report(failure, t("map.sourcesFailed")));
    return () => {
      cancelled = true;
    };
  }, [collectionId, conceptId, language, round]);

  async function change(target: string, action: () => Promise<unknown>) {
    setBusy(target);
    setError(null);
    try {
      await action().catch((failure) => report(failure, t("map.saveFailed")));
      // Read again even after a failure, which can mean that the links were changed elsewhere.
      const list = await api.listMappings(collectionId, conceptId, language);
      setDecisions(list);
      setRound((current) => current + 1);
      onChanged([...new Set(list.filter(isLink).map((link) => link.source))]);
    } catch (failure) {
      report(failure, t("map.loadFailed"));
    } finally {
      setBusy(null);
    }
  }

  const decide = (status: "confirmed" | "rejected", candidate: RankedCandidate) =>
    change(candidate.uri, () =>
      api.decideMapping(collectionId, conceptId, {
        targetUri: candidate.uri,
        status,
        score: candidate.score,
        // The source's own label and description travel with the decision, so the term
        // keeps what the knowledge base knows instead of only a bare IRI.
        labels: [{ value: candidate.label, language }],
        definitions: candidate.description ? [{ value: candidate.description, language }] : undefined,
      }),
    );

  const undo = (decision: MappingRecord) =>
    change(decision.targetUri, () => api.removeMapping(collectionId, conceptId, decision.targetUri));

  const links = decisions?.filter(isLink) ?? [];
  const rejected = decisions?.filter((decision) => !isLink(decision)) ?? [];
  const linked = SUGGESTING.filter((source) => links.some((link) => link.source === source));
  const allLinked = linked.length === SUGGESTING.length;
  // A linked source is still asked, as evidence for the other one, but suggests nothing.
  const suggesting = ranking?.sources.filter((source) => !linked.includes(source.name)) ?? [];
  const candidates = ranking?.candidates.filter(
    (candidate) =>
      !linked.includes(candidate.source) && !rejected.some((r) => r.targetUri === candidate.uri),
  );

  return (
    <div className="card links-panel">
      <div className="row">
        <h2>
          {t("map.heading")} “{term.label}”
        </h2>
        <span className="spacer" />
        <button className="small" onClick={onClose}>
          {t("common.close")}
        </button>
      </div>

      {error && <div className="notice error" role="alert">{error}</div>}

      <h3>{t("terms.colLinkedTo")}</h3>
      {decisions === null && !error && <Loading />}
      {decisions && links.length === 0 && <p className="muted small">{t("map.none")}</p>}
      <div className="stack">
        {links.map((link) => (
          <div key={link.uri} className="candidate">
            <EntityName decision={link}>
              {link.label && <code className="small">{identifier(link)}</code>}
            </EntityName>
            {link.description && <p className="small">{link.description}</p>}
            <div className="row">
              <DecisionNote link={link} />
              <span className="spacer" />
              <a className="small" href={link.targetUri} target="_blank" rel="noreferrer noopener">
                {t("map.open")}
              </a>
              <button className="danger small" disabled={busy !== null} onClick={() => void undo(link)}>
                {busy === link.targetUri ? t("map.saving") : t("map.unlink")}
              </button>
            </div>
          </div>
        ))}
      </div>

      {relationSuggestions > 0 && (
        <p className="row small">
          {t("map.relationSuggestions").replace("{count}", String(relationSuggestions))}
          <button className="small" onClick={onShowRelations}>
            {t("terms.relations")}
          </button>
        </p>
      )}

      <h3>{t("rel.suggestions")}</h3>
      {linked.map((source) => (
        <p key={source} className="muted small">
          {t("map.sourceLinked").replace("{source}", t(`source.${source}`))}
        </p>
      ))}
      {decisions && !ranking && !allLinked && !error && <Loading label={t("map.asking")} />}

      {ranking && candidates && !allLinked && (
        <>
          <SourceReport sources={suggesting} contextTermCount={ranking.contextTermCount} />

          {candidates.length === 0 && suggesting.some((source) => source.available) && (
            <div className="empty">{t("map.noCandidates")}</div>
          )}

          <div className="stack">
            {candidates.map((candidate, index) => (
              <div key={candidate.uri} className="candidate">
                <div className="row">
                  <span className="score">{candidate.score.toFixed(3)}</span>
                  <strong>{candidate.label}</strong>
                  <span className="badge none">{t(`source.${candidate.source}`)}</span>
                  {index === 0 && <span className="badge manual">{t("map.bestMatch")}</span>}
                </div>

                {candidate.description && <p className="small">{candidate.description}</p>}

                <p className="small muted">{candidate.explanation}</p>

                <ScoreBreakdown parts={candidate.scoreParts} weights={ranking.weights} />

                <div className="row" style={{ marginTop: ".6rem" }}>
                  <a className="small" href={candidate.uri} target="_blank" rel="noreferrer noopener">
                    {t("map.open")}
                  </a>
                  <span className="spacer" />
                  <button
                    className="confirm small"
                    disabled={busy !== null}
                    onClick={() => void decide("confirmed", candidate)}
                  >
                    {busy === candidate.uri ? t("map.saving") : t("map.confirm")}
                  </button>
                  <button
                    className="reject small"
                    disabled={busy !== null}
                    onClick={() => void decide("rejected", candidate)}
                  >
                    {t("map.reject")}
                  </button>
                </div>
              </div>
            ))}
          </div>
        </>
      )}

      {rejected.length > 0 && (
        <details>
          <summary>
            {t("map.rejected")} ({rejected.length})
          </summary>
          <ul className="relations">
            {rejected.map((decision) => (
              <li key={decision.uri}>
                <EntityName decision={decision}>
                  <span className="spacer" />
                  <a className="small" href={decision.targetUri} target="_blank" rel="noreferrer noopener">
                    {t("map.open")}
                  </a>
                  <button className="small" disabled={busy !== null} onClick={() => void undo(decision)}>
                    {t("map.restore")}
                  </button>
                </EntityName>
              </li>
            ))}
          </ul>
        </details>
      )}

      <details>
        <summary>{t("map.manualHeading")}</summary>
        <p className="small muted">{t("map.manualHint")}</p>
        <form
          className="row"
          onSubmit={(event) => {
            event.preventDefault();
            const targetUri = manualUri.trim();
            void change(targetUri, async () => {
              await api.decideMapping(collectionId, conceptId, { targetUri, status: "manual" });
              setManualUri("");
            });
          }}
        >
          <input
            style={{ flex: 1, minWidth: 260 }}
            aria-label={t("map.manualHeading")}
            value={manualUri}
            onChange={(e) => setManualUri(e.target.value)}
            placeholder="https://www.wikidata.org/wiki/Q…"
            required
            maxLength={2000}
          />
          <button className="small" type="submit" disabled={busy !== null || manualUri.trim() === ""}>
            {t("map.useIri")}
          </button>
        </form>
      </details>
    </div>
  );
}

const isLink = (decision: MappingRecord) => decision.status !== "Rejected";

/** The short identifier, such as a Q number. Another vocabulary's IRI is shown whole. */
const identifier = ({ source, targetUri }: MappingRecord) =>
  source === "LocalTaxonomy" ? targetUri : api.localName(targetUri);

/** An entity by its name, or by its identifier when the decision did not record one. */
function EntityName({ decision, children }: { decision: MappingRecord; children?: ReactNode }) {
  const { t } = useI18n();
  return (
    <div className="row">
      <strong>{decision.label ?? identifier(decision)}</strong>
      <span className="badge none">{t(`source.${decision.source}`)}</span>
      {children}
    </div>
  );
}

/** How and when a link was made. */
function DecisionNote({ link }: { link: MappingRecord }) {
  const { t, language } = useI18n();
  const date = new Date(link.decidedAt).toLocaleDateString(language, { dateStyle: "medium" });
  return (
    <span className="small muted">
      {t(link.status === "Manual" ? "map.addedManually" : "map.confirmedOn")} {date}
      {link.score !== null && ` · ${t("map.score")} ${link.score.toFixed(3)}`}
    </span>
  );
}

/**
 * What each knowledge source did.
 *
 * Shown whether or not it went well. A source that timed out must look different from
 * a source that answered and had nothing, or "no candidates" silently becomes a
 * statement about the world rather than about the network.
 */
function SourceReport({
  sources,
  contextTermCount,
}: {
  sources: SourceStatus[];
  contextTermCount: number;
}) {
  const { t } = useI18n();
  const down = sources.filter((s) => !s.available);
  const up = sources.filter((s) => s.available);

  return (
    <>
      {down.length > 0 && (
        <div className="notice warn">
          {down.map((s) => (
            <div key={s.name} className="small">
              <strong>
                {s.name} {t("map.sourceUnavailable")}
              </strong>{" "}
              {s.error} {up.length > 0 && t("map.remainingSource")}
            </div>
          ))}
        </div>
      )}
      {up.length > 0 && (
        <p className="small muted">
          {up
            .map((s) => `${s.name}: ${s.candidateCount} ${t("map.candidatesIn")} ${s.elapsedMs} ms`)
            .join(" · ")}
          {contextTermCount > 0 &&
            ` · ${t("map.rankedAgainst")} ${contextTermCount} ${t("map.otherTerms")}`}
        </p>
      )}
    </>
  );
}

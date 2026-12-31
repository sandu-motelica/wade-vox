import { useI18n, type MessageKey } from "../i18n";

// Entity-linking and recommendation signals share this component, so that a reviewer
// comparing a mapping score with a recommendation score reads them the same way.
const SIGNAL_NAMES: Record<string, MessageKey> = {
  sourceScore: "signal.sourceScore",
  contextOverlap: "signal.contextOverlap",
  sourceAgreement: "signal.sourceAgreement",
  descriptionPresent: "signal.descriptionPresent",
  content: "signal.content",
  profile: "signal.profile",
  behaviour: "signal.behaviour",
  coldStart: "signal.coldStart",
};

/** A signal's name in the reader's language; an unknown one is shown as it came. */
export function signalName(key: string, t: (key: MessageKey) => string): string {
  const message = SIGNAL_NAMES[key];
  return message ? t(message) : key;
}

/**
 * Draws a candidate's score as its weighted parts.
 *
 * A single number tells a reviewer that the system is confident, not why. The bars
 * show each part's *contribution* — value × weight — rather than its raw value,
 * because a signal that scored 1.0 under a weight of 0.08 did not carry the
 * candidate, and a full-width bar would claim that it did.
 *
 * All bars share one scale: the largest contribution any part could make, which is
 * the largest weight. That makes the bars comparable with each other instead of each
 * filling its own private scale.
 */
export function ScoreBreakdown({
  parts,
  weights,
}: {
  parts: Record<string, number>;
  weights: Record<string, number>;
}) {
  const { t } = useI18n();

  const scale = Math.max(...Object.values(weights), 0.0001);

  const rows = Object.entries(parts)
    .map(([key, value]) => ({
      key,
      name: signalName(key, t),
      weight: weights[key] ?? 0,
      contribution: value * (weights[key] ?? 0),
    }))
    .sort((a, b) => b.weight - a.weight);

  return (
    <div className="parts">
      {rows.map((row) => (
        <ScorePart
          key={row.key}
          name={row.name}
          weight={row.weight}
          contribution={row.contribution}
          scale={scale}
        />
      ))}
    </div>
  );
}

function ScorePart({
  name,
  weight,
  contribution,
  scale,
}: {
  name: string;
  weight: number;
  contribution: number;
  scale: number;
}) {
  const { t } = useI18n();

  return (
    <>
      <span className="name" title={`${t("rec.weight")} ${weight}`}>
        {name}
      </span>
      <span
        className="bar"
        role="img"
        aria-label={t("signal.contributed")
          .replace("{name}", name)
          .replace("{value}", contribution.toFixed(3))
          .replace("{weight}", String(weight))}
      >
        <span style={{ width: `${Math.min((contribution / scale) * 100, 100)}%` }} />
      </span>
      <span className="value">{contribution.toFixed(3)}</span>
    </>
  );
}

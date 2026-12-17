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
  const names: Record<string, string> = {
    // Entity-linking signals (P3).
    sourceScore: "label match",
    contextOverlap: "page context",
    sourceAgreement: "both sources",
    descriptionPresent: "described",
    // Recommendation signals (P4). Reusing this component rather than writing a
    // second one keeps both explanations reading the same way, which matters when a
    // reviewer is comparing a mapping score against a recommendation score.
    content: "similar to yours",
    profile: "your interests",
    behaviour: "your activity",
    coldStart: "how well attested",
  };

  const scale = Math.max(...Object.values(weights), 0.0001);

  const rows = Object.entries(parts)
    .map(([key, value]) => ({
      key,
      name: names[key] ?? key,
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
  return (
    <>
      <span className="name" title={`weight ${weight}`}>
        {name}
      </span>
      <span
        className="bar"
        role="img"
        aria-label={`${name} contributed ${contribution.toFixed(3)} of a possible ${weight}`}
      >
        <span style={{ width: `${Math.min((contribution / scale) * 100, 100)}%` }} />
      </span>
      <span className="value">{contribution.toFixed(3)}</span>
    </>
  );
}

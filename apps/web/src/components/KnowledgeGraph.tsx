import { useCallback, useEffect, useMemo, useState } from "react";
import * as api from "../api/client";
import type { ConceptGraph, GraphEdge } from "../api/types";
import { useI18n } from "../i18n";
import { Loading } from "./Loading";
import { Reveal } from "./Reveal";

/**
 * The interactive knowledge-graph view: concepts, the semantic relationships between
 * them, and the source documents a term was found on.
 *
 * Drawn as hand-written SVG in a radial layout rather than with a force-directed
 * graph library. The view shows one concept's immediate neighbourhood -- a dozen
 * nodes at most, by construction, because the API returns one SKOS step -- and for
 * that a deterministic ring is easier to read than a simulation that settles
 * somewhere different on every render. It also keeps the bundle free of a 60 kB
 * physics engine for a picture with no physics in it.
 *
 * Navigation is the point: selecting a neighbour re-centres the view on it, which is
 * how a user walks the hierarchy. The visited concepts are kept as a trail so that
 * walking away from a concept is reversible.
 */
type Filter = "all" | "concepts" | "inferred";

interface Props {
  collectionId: string;
  startConcept: { uri: string; label: string };
  onBack: () => void;
}

const RADIUS = 150;
const CENTRE = { x: 210, y: 180 };

export function KnowledgeGraph({ collectionId, startConcept, onBack }: Props) {
  const { t, language } = useI18n();

  const [trail, setTrail] = useState<{ uri: string; label: string }[]>([startConcept]);
  const [graph, setGraph] = useState<ConceptGraph | null>(null);
  const [contentLanguage, setContentLanguage] = useState(language);
  const [filter, setFilter] = useState<Filter>("all");
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  // The trail always holds at least the concept the view opened on: it starts with
  // one entry and walkBackTo only ever slices to index + 1. The fallback states that
  // invariant for the type checker instead of asserting it away.
  const current = trail[trail.length - 1] ?? startConcept;

  // The label the server resolved in the content language, falling back to the one
  // the user clicked through from. That row came from the term list, which has its
  // own label-language selector, so without this the centre of a Romanian graph was
  // drawn in whatever language that screen happened to be set to.
  const centreLabel = graph?.label ?? current.label;

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setGraph(await api.getConceptGraph(collectionId, current.uri, contentLanguage));
    } catch (problem) {
      setError(problem instanceof Error ? problem.message : String(problem));
      setGraph(null);
    } finally {
      setLoading(false);
    }
  }, [collectionId, current.uri, contentLanguage]);

  useEffect(() => {
    void load();
  }, [load]);

  const edges = useMemo(() => {
    const all = graph?.edges ?? [];
    if (filter === "concepts") return all.filter((e) => e.targetKind === "concept");
    if (filter === "inferred") return all.filter((e) => e.inferred);
    return all;
  }, [graph, filter]);

  const nodes = useMemo(
    () =>
      edges.map((edge, index) => {
        // Spread the neighbours evenly, starting at the top. The angle depends only on
        // the index, so the same neighbourhood always draws the same way.
        const angle = (2 * Math.PI * index) / Math.max(edges.length, 1) - Math.PI / 2;
        return {
          edge,
          x: CENTRE.x + RADIUS * Math.cos(angle),
          y: CENTRE.y + RADIUS * Math.sin(angle),
        };
      }),
    [edges],
  );

  function walkTo(edge: GraphEdge) {
    if (edge.targetKind !== "concept") return;
    setTrail((previous) => [...previous, { uri: edge.target, label: edge.targetLabel }]);
  }

  function walkBackTo(index: number) {
    setTrail((previous) => previous.slice(0, index + 1));
  }

  return (
    <section className="panel graph-panel">
      <div className="row">
        <button className="small" onClick={onBack}>
          ← {t("common.back")}
        </button>
        <h2>{t("graph.title")}</h2>
      </div>

      <p className="muted small">{t("graph.intro")}</p>

      <div className="row controls">
        <label className="small">
          {t("graph.filter")}{" "}
          <select value={filter} onChange={(event) => setFilter(event.target.value as Filter)}>
            <option value="all">{t("graph.filterAll")}</option>
            <option value="concepts">{t("graph.filterConcepts")}</option>
            <option value="inferred">{t("graph.filterInferred")}</option>
          </select>
        </label>

        <label className="small">
          {t("common.contentLanguage")}{" "}
          <select
            value={contentLanguage}
            onChange={(event) => setContentLanguage(event.target.value as "en" | "ro")}
          >
            {/* The labels on the nodes come from the store in this language. It is
                separate from the interface language on purpose: reading an English
                vocabulary through a Romanian interface is a normal thing to want. */}
            <option value="en">English</option>
            <option value="ro">Română</option>
          </select>
        </label>
      </div>

      {/* The trail doubles as breadcrumbs and as the way back. */}
      <nav className="trail small" aria-label={t("graph.navigateHint")}>
        {trail.map((step, index) => (
          <span key={step.uri}>
            {index > 0 && <span className="muted"> › </span>}
            <button
              className="link"
              disabled={index === trail.length - 1}
              onClick={() => walkBackTo(index)}
            >
              {step.label}
            </button>
          </span>
        ))}
      </nav>

      <Reveal loading={loading}>
        {error !== null && (
          <div className="notice error row" role="alert">
            {error}
            <button className="small" onClick={() => void load()}>
              {t("common.retry")}
            </button>
          </div>
        )}

        {loading && <Loading />}

        {!loading && error === null && edges.length === 0 && (
          <p className="muted small">{t("graph.empty")}</p>
        )}

        {edges.length > 0 && (
          <>
            <svg
              className="concept-graph"
              viewBox="0 0 420 360"
              role="img"
              aria-label={`${centreLabel}: ${edges.length}`}
            >
              <defs>
                <marker
                  id="arrow"
                  viewBox="0 0 10 10"
                  refX="9"
                  refY="5"
                  markerWidth="6"
                  markerHeight="6"
                  orient="auto-start-reverse"
                >
                  <path d="M 0 0 L 10 5 L 0 10 z" className="arrow-head" />
                </marker>
              </defs>

              {nodes.map(({ edge, x, y }) => (
                <line
                  key={`edge-${edge.edge}-${edge.target}`}
                  x1={CENTRE.x}
                  y1={CENTRE.y}
                  x2={x}
                  y2={y}
                  markerEnd="url(#arrow)"
                  className={edge.inferred ? "graph-edge inferred" : "graph-edge"}
                />
              ))}

              {nodes.map(({ edge, x, y }) => (
                <g
                  key={`node-${edge.edge}-${edge.target}`}
                  className={`graph-node ${edge.targetKind}`}
                  transform={`translate(${x}, ${y})`}
                  tabIndex={edge.targetKind === "concept" ? 0 : -1}
                  role={edge.targetKind === "concept" ? "button" : undefined}
                  onClick={() => walkTo(edge)}
                  onKeyDown={(event) => {
                    if (event.key === "Enter" || event.key === " ") {
                      event.preventDefault();
                      walkTo(edge);
                    }
                  }}
                >
                  <circle r={edge.targetKind === "page" ? 7 : 10} />
                  <text y={-16} textAnchor="middle">
                    {truncate(edge.targetLabel)}
                  </text>
                  <text y={24} textAnchor="middle" className="edge-label">
                    {shortEdge(edge.edge)}
                  </text>
                </g>
              ))}

              <g className="graph-node centre" transform={`translate(${CENTRE.x}, ${CENTRE.y})`}>
                <circle r={14} />
                <text y={-22} textAnchor="middle">
                  {truncate(centreLabel)}
                </text>
              </g>
            </svg>

            <ul className="legend small">
              <li>
                <span className="swatch asserted" /> {t("graph.asserted")}
              </li>
              <li>
                <span className="swatch inferred" /> {t("graph.inferred")}
              </li>
              <li>
                <span className="swatch page" /> {t("graph.page")}
              </li>
            </ul>

            <p className="muted small">{t("graph.navigateHint")}</p>
          </>
        )}
      </Reveal>
    </section>
  );
}

/** Keeps a long label from overrunning its neighbour on the ring. */
function truncate(label: string, limit = 22): string {
  return label.length <= limit ? label : `${label.slice(0, limit - 1)}…`;
}

/** `skos:broader` from the full IRI, which is what a reader recognises. */
function shortEdge(iri: string): string {
  const local = iri.split(/[#/]/).pop() ?? iri;
  return iri.includes("skos") ? `skos:${local}` : local;
}

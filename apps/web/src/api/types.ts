/** Shapes the Core API returns. Kept in one file so a contract change breaks loudly. */

export interface TokenPair {
  accessToken: string;
  tokenType: string;
  expiresInSeconds: number;
  identifier: string;
}

export interface CollectionSummary {
  uri: string;
  graph: string;
  created: string | null;
  titleEn: string | null;
  titleRo: string | null;
}

export interface CreatedCollection {
  id: string;
  uri: string;
  /** The title by language tag. */
  titles: { en?: string; ro?: string };
}

/** "LocalTaxonomy" stands for any vocabulary that is not one of the others. */
export type KnowledgeSource = "Wikidata" | "DBpedia" | "SchemaOrg" | "LocalTaxonomy";

/** One decision about a term and an external entity. */
export interface MappingRecord {
  uri: string;
  conceptUri: string;
  targetUri: string;
  status: "Confirmed" | "Rejected" | "Manual";
  source: KnowledgeSource;
  score: number | null;
  decidedAt: string;
  /** Null when the decision was made without them, for example about an IRI typed by hand. */
  label: string | null;
  description: string | null;
}

export interface SearchTermRow {
  conceptUri: string;
  label: string;
  labelLanguage: string;
  /** True when no label existed in the requested language and another was shown. */
  usedFallback: boolean;
  mentions: number;
  linkedSources: KnowledgeSource[];
}

export interface SearchResult {
  collectionId: string;
  language: string;
  query: string;
  status: string;
  total: number;
  offset: number;
  terms: SearchTermRow[];
}

export interface SourceStatus {
  name: KnowledgeSource;
  available: boolean;
  error: string | null;
  fromCache: boolean;
  elapsedMs: number;
  candidateCount: number;
}

export interface RankedCandidate {
  uri: string;
  label: string;
  description: string | null;
  source: KnowledgeSource;
  score: number;
  scoreParts: Record<string, number>;
  explanation: string;
  sourceExplanation: string;
}

export interface CandidateRanking {
  conceptUri: string;
  term: string;
  language: string;
  contextTermCount: number;
  weights: Record<string, number>;
  sources: SourceStatus[];
  candidates: RankedCandidate[];
}

export interface LabelInput {
  value: string;
  language: string;
}

export interface ProblemDetail {
  title: string;
  detail: string;
  errors: unknown[];
  /**
   * Stable identifier for what went wrong, e.g. "invalid_credentials". The part to
   * branch on: the title and detail are English diagnostics carrying dynamic content,
   * and the language the user reads is decided here, not at the server.
   */
  code?: string;
  /** Present on 429 only: how long to wait, as a number rather than inside a sentence. */
  retryAfterSeconds?: number;
}

/** An API failure carrying the server's own explanation, so the UI can show it. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
    detail: string,
    readonly code?: string,
    readonly retryAfterSeconds?: number,
  ) {
    super(detail);
    this.name = "ApiError";
  }
}

// -- profile and recommendations --------------------------------------

export interface TopicPreference {
  topic: string;
  /** Strength of the declared interest, in [0,1]. */
  weight: number;
}

export interface Profile {
  topics: TopicPreference[];
  /** At most one: the semantic model allows a single preferred language. */
  languages: string[];
}

export type InteractionKind = "LikedRecommendation" | "DismissedRecommendation";

/** One part of an explanation as data, so it can be said in the reader's language. */
export interface Reason {
  code: string;
  values: Record<string, string>;
}

export interface ScoreSignal {
  name: "content" | "profile" | "behaviour" | "coldStart";
  value: number;
  /** The weight actually applied, after renormalisation. 0 means no evidence. */
  weight: number;
  explanation: string;
  reasons: Reason[];
}

export interface Recommendation {
  conceptUri: string;
  label: string;
  /** True when the label came back in a language other than the one requested. */
  labelIsFallback: boolean;
  definition: string | null;
  topic: string | null;
  topicUri: string | null;
  score: number;
  signals: ScoreSignal[];
  why: string;
  whyReasons: Reason[];
}

export interface RecommendationResult {
  language: string;
  candidatesConsidered: number;
  candidatesSuppressed: number;
  coldStart: boolean;
  strategy: string;
  weights: Record<string, number>;
  recommendations: Recommendation[];
  elapsedMilliseconds: number;
}

// -- linked data, reasoning and the knowledge graph ---------------------

export interface Topic {
  uri: string;
  title: string;
  description: string;
  concepts: number;
}

export interface GraphEdge {
  source: string;
  edge: string;
  target: string;
  targetLabel: string;
  targetKind: "concept" | "page";
  /** True when a rule derived this edge rather than a person asserting it. */
  inferred: boolean;
  /** Where the relation was taken from, or null when a person stated it. */
  origin: string | null;
}

export type RelationKind = "broader" | "narrower" | "related";

export interface RelationInput {
  subjectUri: string;
  relation: RelationKind;
  objectUri: string;
  /** Set on a suggestion, so that accepting it records where it came from. */
  source?: SuggestionSource;
}

export type SuggestionSource = "taxonomy" | "wikidata";

export interface RelationSuggestion extends RelationInput {
  subjectLabel: string;
  objectLabel: string;
  /** True when a term was matched to the taxonomy by name rather than by a link. */
  matchedByName: boolean;
}

export interface RelationSuggestions {
  /** False when the source did not answer, which is not the same as having nothing. */
  available: boolean;
  suggestions: RelationSuggestion[];
}

export interface ConceptGraph {
  concept: string;
  label: string;
  language: string;
  edges: GraphEdge[];
}

export interface ShareState {
  uri: string;
  isPublic: boolean;
  publishedAt: string | null;
  publicUrl: string | null;
}

export interface RuleDescription {
  name: string;
  uri: string | null;
  triples: number;
}

export interface InferenceStatus {
  collection: string;
  rules: RuleDescription[];
  pendingTotal: number;
  inferredTriples: number;
  materializedAt: string | null;
  staleSince: string | null;
  stale: boolean;
}

export interface InferenceResult {
  collection: string;
  triplesAdded: number;
  rounds: number;
  byRule: RuleDescription[];
  elapsedMilliseconds: number;
}

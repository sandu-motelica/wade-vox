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
}

export interface CreatedCollection {
  id: string;
  uri: string;
  titleEn: string;
  titleRo: string;
}

export type MappingStatus = "Candidate" | "Confirmed" | "Rejected" | "Manual";

export interface SearchTermRow {
  conceptUri: string;
  label: string;
  labelLanguage: string;
  /** True when no label existed in the requested language and another was shown. */
  usedFallback: boolean;
  mentions: number;
  mappingTarget: string | null;
  mappingStatus: MappingStatus | null;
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
  name: string;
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
  source: string;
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
}

/** An API failure carrying the server's own explanation, so the UI can show it. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
    detail: string,
  ) {
    super(detail);
    this.name = "ApiError";
  }
}

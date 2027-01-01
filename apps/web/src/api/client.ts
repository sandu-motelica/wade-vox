import {
  ApiError,
  type ConceptGraph,
  type InferenceResult,
  type InferenceStatus,
  type ShareState,
  type Topic,
  type CandidateRanking,
  type CollectionSummary,
  type CreatedCollection,
  type InteractionKind,
  type LabelInput,
  type MappingRecord,
  type ProblemDetail,
  type Profile,
  type RecommendationResult,
  type RelationInput,
  type RelationSuggestions,
  type SearchResult,
  type SuggestionSource,
  type TokenPair,
  type TopicPreference,
} from "./types";

/**
 * The one place that talks to the Core API.
 *
 * The token is held in memory and mirrored into sessionStorage, not localStorage.
 * sessionStorage is cleared when the tab closes and is not shared between tabs, so a
 * token left on a shared machine does not outlive the session. Neither is proof
 * against a script running on this origin -- nothing in the browser is -- which is
 * why the API's CORS policy does not allow credentials and the token never travels
 * in a cookie.
 */
const TOKEN_KEY = "vox.token";
const IDENTIFIER_KEY = "vox.identifier";

let token: string | null = sessionStorage.getItem(TOKEN_KEY);
let identifier: string | null = sessionStorage.getItem(IDENTIFIER_KEY);

export function currentIdentifier(): string | null {
  return identifier;
}

export function isSignedIn(): boolean {
  return token !== null;
}

function remember(pair: TokenPair): void {
  token = pair.accessToken;
  identifier = pair.identifier;
  sessionStorage.setItem(TOKEN_KEY, pair.accessToken);
  sessionStorage.setItem(IDENTIFIER_KEY, pair.identifier);
}

export function signOut(): void {
  token = null;
  identifier = null;
  sessionStorage.removeItem(TOKEN_KEY);
  sessionStorage.removeItem(IDENTIFIER_KEY);
}

async function send(path: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  if (init.body !== undefined) headers.set("Content-Type", "application/json");
  if (token) headers.set("Authorization", `Bearer ${token}`);

  const response = await fetch(path, { ...init, headers });

  if (response.status === 401 && token) {
    // The token expired or was revoked. Clearing it here means every screen
    // immediately falls back to the sign-in form, instead of each one separately
    // discovering that its request failed.
    signOut();
    throw new ApiError(401, "Session expired", "Please sign in again.", "session_expired");
  }

  if (!response.ok) {
    let problem: ProblemDetail | null = null;
    try {
      problem = (await response.json()) as ProblemDetail;
    } catch {
      // A non-JSON error body is still an error; it just cannot be quoted.
    }
    throw new ApiError(
      response.status,
      problem?.title ?? `Request failed (${response.status})`,
      problem?.detail ?? "The server did not explain the failure.",
      problem?.code,
      problem?.retryAfterSeconds,
    );
  }

  return response;
}

async function request<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await send(path, init);
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

// -- authentication ---------------------------------------------------------

export async function register(id: string, password: string): Promise<void> {
  const pair = await request<TokenPair>("/api/v1/auth/register", {
    method: "POST",
    body: JSON.stringify({ identifier: id, password }),
  });
  remember(pair);
}

export async function signIn(id: string, password: string): Promise<void> {
  const pair = await request<TokenPair>("/api/v1/auth/login", {
    method: "POST",
    body: JSON.stringify({ identifier: id, password }),
  });
  remember(pair);
}

// -- collections ------------------------------------------------------------

export function listCollections(): Promise<CollectionSummary[]> {
  return request<CollectionSummary[]>("/api/v1/collections");
}

/** `language` is the one the title and the description are written in. */
export function createCollection(
  title: string,
  description: string,
  language: "en" | "ro",
): Promise<CreatedCollection> {
  return request<CreatedCollection>("/api/v1/collections", {
    method: "POST",
    body: JSON.stringify({ [language === "ro" ? "titleRo" : "titleEn"]: title, description }),
  });
}

/** Removes the collection with everything in it, including its public page. */
export function deleteCollection(collectionId: string): Promise<void> {
  return request<void>(`/api/v1/collections/${collectionId}`, { method: "DELETE" });
}

// -- terms ------------------------------------------------------------------

export function searchTerms(
  collectionId: string,
  options: { q?: string; lang?: string; status?: string; limit?: number } = {},
): Promise<SearchResult> {
  const query = new URLSearchParams({
    q: options.q ?? "",
    lang: options.lang ?? "en",
    status: options.status ?? "any",
  });
  if (options.limit !== undefined) query.set("limit", String(options.limit));
  return request<SearchResult>(`/api/v1/collections/${collectionId}/search?${query}`);
}

/** Copies a recommended concept, in both languages, into one of the user's collections. */
export function addPublicConcept(collectionId: string, conceptUri: string): Promise<unknown> {
  return request(`/api/v1/collections/${collectionId}/public-concepts`, {
    method: "POST",
    body: JSON.stringify({ conceptUri }),
  });
}

export function editConcept(
  collectionId: string,
  conceptId: string,
  prefLabels: LabelInput[],
  definitions: LabelInput[],
): Promise<unknown> {
  return request(`/api/v1/collections/${collectionId}/concepts/${conceptId}`, {
    method: "PATCH",
    body: JSON.stringify({ prefLabels, definitions }),
  });
}

export function deleteConcept(collectionId: string, conceptId: string): Promise<void> {
  return request<void>(`/api/v1/collections/${collectionId}/concepts/${conceptId}`, {
    method: "DELETE",
  });
}

// -- entity linking ---------------------------------------------------------

export function rankCandidates(
  collectionId: string,
  conceptId: string,
  lang: string,
): Promise<CandidateRanking> {
  return request<CandidateRanking>(
    `/api/v1/collections/${collectionId}/concepts/${conceptId}/candidates?lang=${lang}&limit=8`,
  );
}

export function listMappings(collectionId: string, conceptId: string, lang: string): Promise<MappingRecord[]> {
  return request(`/api/v1/collections/${collectionId}/concepts/${conceptId}/mappings?lang=${lang}`);
}

export function decideMapping(
  collectionId: string,
  conceptId: string,
  decision: {
    targetUri: string;
    status: "confirmed" | "rejected" | "manual";
    score?: number;
    labels?: LabelInput[];
    definitions?: LabelInput[];
  },
): Promise<unknown> {
  return request(`/api/v1/collections/${collectionId}/concepts/${conceptId}/mappings`, {
    method: "POST",
    body: JSON.stringify(decision),
  });
}

/** Undoes a decision: removes the link with what it added to the term, or forgets the refusal. */
export function removeMapping(collectionId: string, conceptId: string, targetUri: string): Promise<unknown> {
  const query = new URLSearchParams({ target: targetUri });
  return request(`/api/v1/collections/${collectionId}/concepts/${conceptId}/mappings?${query}`, {
    method: "DELETE",
  });
}

// -- relations between terms ------------------------------------------------

export function suggestRelations(
  collectionId: string,
  lang: string,
  source: SuggestionSource,
): Promise<RelationSuggestions> {
  return request(
    `/api/v1/collections/${collectionId}/relation-suggestions?lang=${lang}&source=${source}`,
  );
}

export function decideRelations(
  collectionId: string,
  status: "accepted" | "rejected",
  relations: RelationInput[],
): Promise<{ stored: number; conflicts: number }> {
  return request(`/api/v1/collections/${collectionId}/relations`, {
    method: "POST",
    body: JSON.stringify({
      status,
      relations: relations.map(({ subjectUri, relation, objectUri, source }) => ({
        subjectUri,
        relation,
        objectUri,
        source,
      })),
    }),
  });
}

export function deleteRelation(collectionId: string, relation: RelationInput): Promise<unknown> {
  const query = new URLSearchParams({
    subject: relation.subjectUri,
    relation: relation.relation,
    object: relation.objectUri,
  });
  return request(`/api/v1/collections/${collectionId}/relations?${query}`, { method: "DELETE" });
}

/** Turns a concept IRI into the local name the API's paths use. */
export function localName(uri: string): string {
  return uri.slice(uri.lastIndexOf("/") + 1);
}

// -- profile ----------------------------------------------------------------

export function getProfile(): Promise<Profile> {
  return request<Profile>("/api/v1/profile");
}

export function savePreferences(
  topics: TopicPreference[],
  language: string | null,
): Promise<Profile> {
  return request<Profile>("/api/v1/profile/preferences", {
    method: "PUT",
    // A replace, not a merge: sending the full list is how a topic gets removed.
    body: JSON.stringify({ topics, languages: language ? [language] : [] }),
  });
}

export function recordInteraction(conceptUri: string, kind: InteractionKind): Promise<unknown> {
  return request("/api/v1/interactions", {
    method: "POST",
    body: JSON.stringify({ conceptUri, kind }),
  });
}

// -- recommendations --------------------------------------------------------

/**
 * Served by the recommendation microservice, not the Core API.
 *
 * It is a different origin in deployment, which is why it has its own base path here
 * rather than sharing `/api`. In development the Vite proxy forwards `/rec` to it, so
 * the token still never crosses a preflight.
 */
export function getRecommendations(
  lang: string,
  limit = 10,
): Promise<RecommendationResult> {
  return request<RecommendationResult>(`/rec/api/v1/recommendations?lang=${lang}&limit=${limit}`);
}

// -- topics, graph, sharing and reasoning -------------------------------

/**
 * The declarable topics, read from the store.
 *
 * A constant in the client could drift from the taxonomy and could not grow without a
 * front-end rebuild.
 */
export function listTopics(lang: string): Promise<Topic[]> {
  return request<Topic[]>(`/api/v1/topics?lang=${lang}`);
}

export function getConceptGraph(
  collectionId: string,
  conceptUri: string,
  lang: string,
): Promise<ConceptGraph> {
  return request<ConceptGraph>(
    `/api/v1/collections/${collectionId}/graph` +
      `?concept=${encodeURIComponent(conceptUri)}&lang=${lang}`,
  );
}

export function getVisibility(collectionId: string): Promise<ShareState> {
  return request<ShareState>(`/api/v1/collections/${collectionId}/visibility`);
}

export function setVisibility(collectionId: string, isPublic: boolean): Promise<ShareState> {
  return request<ShareState>(`/api/v1/collections/${collectionId}/visibility`, {
    method: "PUT",
    body: JSON.stringify({ visibility: isPublic ? "public" : "private" }),
  });
}

export function previewInferences(collectionId: string): Promise<InferenceStatus> {
  return request<InferenceStatus>(`/api/v1/collections/${collectionId}/inferences`);
}

export function materializeInferences(collectionId: string): Promise<InferenceResult> {
  return request<InferenceResult>(`/api/v1/collections/${collectionId}/inferences`, {
    method: "POST",
  });
}

/** Where a published collection can be read by anyone, with no token. */
export function publicUrlFor(collectionId: string): string {
  return `${window.location.origin}/id/${collectionId}`;
}

/** The owner's complete export, as a file in one of the RDF formats. */
export async function exportCollection(collectionId: string, format: string): Promise<Blob> {
  const response = await send(`/api/v1/collections/${collectionId}/export?format=${format}`);
  return response.blob();
}

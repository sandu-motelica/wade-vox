# How VoX ranks recommendations

Referenced from `Recommendation/Scorers.cs`, from `HybridRanker.cs` and from the
public `GET /api/v1/recommendations/method` endpoint. It records what the ranking
does, which parts come from the paper the course recommends, and — at least as
importantly — where it departs from that paper and why.

## The paper

Durão, F. and Dolog, P., *Extending a Hybrid Tag-Based Recommender System with
Personalization*, [arXiv:1203.0332](https://arxiv.org/abs/1203.0332) (2012).

Their setting is a folksonomy: users attach free-text tags to resources, and
similarity between two resources is the cosine of their tag vectors. The paper's
contribution is that a raw cosine is not enough, and it extends it with three
factors:

| Factor | Their definition |
|---|---|
| Tag **popularity** | how many resources carry the tag, over the total number of resources |
| Tag **representativeness** | the term frequency of the tag's word inside the document |
| User–tag **affinity** | `card{r : (u,t,r) ∈ R} / card{t : (t,u) ∈ Ru}` — the share of a user's tagging activity that involves this tag |

Their document score is `Ds = Σ weight(Tag_i) · Σ representativeness(Tag_i)`, and
their similarity between two documents is

```
Similarity(Di, Dii) = [ Ds(Di) + Ds(Dii) · cosine(T_Di, T_Dii) ] · Affinity(u, t)
```

## Where candidates come from

Recommendations are new concepts, so they come only from the **public taxonomy**. A
user's own collections are evidence of interest and are never recommended back.

The taxonomy has 717 computer science concepts in 20 topics, all labelled in English and
Romanian. Its hierarchy is taken from the
[Computer Science Ontology](https://cso.kmi.open.ac.uk/about) 3.5 and its labels from
Wikidata. CSO has no Romanian labels and some of its links to Wikidata are wrong, so a
topic is kept only if its Wikidata entity has both labels and is called the same as the
topic. Topics that are not about computing are left out by an explicit list.
`scripts/build-public-taxonomy.py` generates the file, which is stored in the
repository and loaded into Fuseki. Nothing is fetched from the Web while ranking.

Each request runs these steps:

1. **Evidence.** `q14` finds the public concepts the user already has in a collection. A
   term matches through a confirmed mapping to the same entity, or through the same label
   in either language. It counts as `Saved`, dated by the page it was captured from.
   `q16` and `q17` read the declared interests and the recorded actions.
2. **Candidates.** `q07` starts from that evidence and returns the parents, children and
   siblings of those concepts, every concept in a declared topic, and the top concept of
   each topic.
3. **Features.** `q15` reads the features of these concepts only, and the ranking below
   orders them.

A term from another domain has no public counterpart. It stays in the collection but does
not influence recommendations. A user who has only such terms is treated as new.

## What VoX has instead of tags

VoX has no folksonomy. It has curated SKOS, which is both an advantage and the
reason the method needs adapting: the structure is richer than free text, but there
are no tagging events to count.

A concept's **feature set** stands in for its tag set. A feature is an IRI, never a
string, so two concepts match because they refer to the same thing rather than
because somebody spelled a word the same way twice. There are two kinds, both read from
the store by `q15-concept-features.rq`:

| Feature | Where it comes from | Why it is evidence |
|---|---|---|
| Neighbour | `skos:broader`, in both directions | Semantic adjacency |
| The concept itself | its IRI | Lets a direct neighbour share a feature with it |

The topic is not a feature. A topic holds up to about 100 concepts, so sharing one would
count for more than a real connection. It is used by the profile signal instead.

## What is kept from the paper

**Popularity**, unchanged in spirit:

```
Popularity(f) = (number of candidate concepts carrying f) / (total candidates)
```

**Representativeness**, substituted. The paper counts how often a tag's term occurs
in the document body. A SKOS concept has no body to count in — it has a label and a
short definition. The substitution is a uniform share:

```
Representativeness(c, f) = 1 / |F(c)|
```

which sums to 1 over a concept's features, as a term-frequency distribution does. It
is a weaker signal than the paper's, and this is stated rather than hidden: a concept
with four features spreads its mass more thinly than one with two, which is the
property the paper's factor is there to provide.

A concept's vector entry is then

```
Vector(c)[f] = Representativeness(c, f) × (0.5 + 0.5 × Popularity(f))
```

The `0.5 +` is a floor, and it is deliberate. Without it, a feature that no other
concept carries has popularity 0 and annihilates the term, so a concept that is
*entirely distinctive* scores zero against everything — the opposite of what a
recommender should do with it.

**Affinity**, kept as a quantity but moved. Defined as in the paper (the share of the
user's recorded activity that involves a given feature), computed over time-decayed
interactions.

## Where VoX departs from the paper, and why

### 1. Affinity is a signal, not an outer multiplier

In the paper, affinity multiplies the whole similarity. For a user who has done
nothing, every affinity is 0, so every score is 0.

New users must also receive recommendations, so affinity became one weighted signal of three
instead of a gate on the other two. A user with no history still gets a content and
profile score; a user with history gets affinity as a third contribution.

### 2. A signal with no evidence is renormalised away, not counted as zero

If a user has declared no preferences, the profile signal is not scored 0 and
averaged in — its weight is removed and the remaining weights are rescaled to sum
to 1.

Counting it as zero would cap a new user's best possible score at the share of the
weights they happen to have evidence for, which penalises them for being new, and
would make scores from users at different stages incomparable. The weights that were
actually applied are reported in every response, so the arithmetic can be checked.

### 3. The profile signal has no equivalent in the paper

The paper personalises from tagging behaviour alone. VoX also lets a user *declare*
weighted interests and a language, which is data the paper's system does not have.
The profile signal scores a candidate on:

- `TopicShare` (0.75): the weight of the best-matching declared preference, matched
  against the candidate's scheme, the candidate itself, or one of its neighbours.
- `LanguageShare` (0.25): whether the concept actually has a label in the declared
  language.

### 4. Interaction kinds are weighted; the paper's tagging events are uniform

| Kind | Weight | Reasoning |
|---|---|---|
| `Saved` | 1.0 | The strongest positive signal: it cost the user something. |
| `LikedRecommendation` | 0.9 | Explicit approval, but one click. |
| `AcceptedMapping` | 0.8 | A considered judgement about the concept. |
| `Viewed` | 0.3 | Weak: opening a page may mean interest or a mis-click. |
| `RejectedMapping`, `DismissedRecommendation` | 0.0 | Contribute no interest. |

These numbers are **our own ordering, not a result from the paper**. The ordering is
defensible; the exact values are not calibrated against anything, and that is a
stated limitation.

### 5. Time decay

The paper has no temporal component. VoX decays each interaction exponentially with
a half-life of **30 days**, so a concept someone cared about last year does not
outweigh what they are reading now. Thirty days is a guess, not a measurement, and it
is marked as one in `RankingOptions`. A future timestamp is treated as fresh rather
than as an error, because a clock skew in the store should not erase a user's
history.

### 6. Dismissals suppress rather than down-rank

A dismissed concept is **removed** from the result, not ranked lower. A recommender
that keeps offering something a person explicitly refused reads as not listening, and
no weighting makes that acceptable.

Everything a user has engaged with is suppressed, for a related reason — and for one
concrete defect: a liked concept is maximally similar to itself, so before this was
fixed it came back at the top of its own recommendation list. Suppression is not
forgetting: the interaction still counts as evidence for everything else.

## The hybrid

```
score(c) = Σ over signals with evidence of ( value(signal, c) × normalised weight(signal) )
```

Default weights, published at `/api/v1/recommendations/method` and pinned by a test
so the published figures cannot drift from the ones in use:

| Signal | Weight |
|---|---|
| content | 0.50 |
| profile | 0.30 |
| behaviour | 0.20 |

Content leads because it is the only signal grounded in the curated semantic
structure rather than in what the user has said or done, and so is the one least
likely to trap a user in what they already know.

### Cold start

When no signal has evidence, the candidates are the top concepts of each topic, ranked by
how many concepts they connect to. It is labelled as a cold start in `strategy` and in
`coldStart`, and the UI says so in words, because presenting a popularity ranking as a
personalised one is a lie that users cannot detect.

Equal scores are ordered the same way. They are common for a user who has only declared a
topic, because every concept in it matches equally well.

The paper offers a related idea that supports this: it treats a tag as representing a
user's preference only when its frequency reaches 70% of that user's most frequent
tag, and otherwise concludes the user has no clear preference. The mechanism differs;
the principle — that having no usable signal is a state worth naming rather than
papering over — is the same.

## What this is not

This is **not** a reproduction of the paper's experiments, and no claim is made that
these weights reproduce its results. The paper evaluates against a tagging dataset
VoX does not have. What is taken is its formulation of popularity,
representativeness and affinity, and its argument that a bare cosine over tag vectors
under-performs without them.

No offline accuracy evaluation has been run — there is no ground-truth set of "correct"
recommendations for this vocabulary, and inventing one would produce a number that
measures nothing. The evidence is behavioural instead, checked by
`tests/integration/recommendation_e2e.py`: different profiles get different results,
preference changes move the ranking, feedback changes later output, every score
decomposes into the signals that produced it, and all of it comes from SPARQL over the
triple store.

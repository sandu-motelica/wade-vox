namespace Vox.RecommendationApi.Recommendation;

/// <summary>
/// The feature vectors every signal is computed from, and the two corpus-level
/// quantities the method of Durao and Dolog (2012) is built on.
///
/// Their system works over folksonomy tags: free text attached to pages by users.
/// VoX has no such tags, and inventing them would mean throwing away the curated
/// structure it does have. The adaptation treats three kinds of curated link as the
/// tag set of a concept -- the scheme it is filed under, the concepts it is related
/// to, and the external entity a confirmed mapping points at. Two concepts sharing
/// those are about the same things, which is the property their cosine measure needs.
///
/// Where this departs from the paper is recorded in
/// docs/architecture/recommendation-method.md; the short version is that a
/// vocabulary has few features per item and no repeat counts, so representativeness
/// cannot be term frequency and is derived from feature sparsity instead.
/// </summary>
internal sealed class FeatureIndex
{
    private readonly Dictionary<Uri, HashSet<Uri>> _featuresByConcept;
    private readonly Dictionary<Uri, int> _documentFrequency;
    private readonly int _conceptCount;

    public FeatureIndex(IReadOnlyDictionary<Uri, IReadOnlyCollection<Uri>> featuresByConcept)
    {
        _featuresByConcept = featuresByConcept.ToDictionary(
            pair => pair.Key,
            pair => new HashSet<Uri>(pair.Value));

        _conceptCount = Math.Max(_featuresByConcept.Count, 1);

        _documentFrequency = new Dictionary<Uri, int>();
        foreach (var features in _featuresByConcept.Values)
        {
            foreach (var feature in features)
            {
                _documentFrequency[feature] = _documentFrequency.GetValueOrDefault(feature) + 1;
            }
        }
    }

    public int ConceptCount => _featuresByConcept.Count;

    public IReadOnlyCollection<Uri> FeaturesOf(Uri concept) =>
        _featuresByConcept.TryGetValue(concept, out var features) ? features : [];

    /// <summary>
    /// Tag popularity, as the paper defines it: how many items carry this feature, over
    /// the number of items. In [0,1].
    ///
    /// The paper treats popularity as a boost, reasoning that popular tags anchor to
    /// the resources users are most confident about. That holds for a folksonomy, where
    /// a tag is popular because many people chose it. It holds less well for curated
    /// features, where a scheme is carried by all twenty of its concepts by
    /// construction rather than by anyone's judgement -- so the boost here is capped at
    /// a factor of two rather than used as a free multiplier.
    /// </summary>
    public double Popularity(Uri feature) =>
        _documentFrequency.GetValueOrDefault(feature) / (double)_conceptCount;

    /// <summary>
    /// Tag representativeness: how much of a concept's identity this feature carries.
    ///
    /// The paper measures it as term frequency -- the tags appearing most often in a
    /// document represent it best. A concept carries each of its features exactly once,
    /// so there is no frequency to count. What remains is sparsity: a concept with
    /// three features invests a third of itself in each, while one with twelve invests
    /// a twelfth. This is a substitution, not the paper's measure, and the consequence
    /// is that representativeness sums to 1 over a concept's own features.
    /// </summary>
    public double Representativeness(Uri concept, Uri feature)
    {
        var features = FeaturesOf(concept);
        return features.Count == 0 || !features.Contains(feature) ? 0.0 : 1.0 / features.Count;
    }

    /// <summary>
    /// The weighted feature vector of one concept: representativeness scaled by a
    /// capped popularity boost. Components are non-negative, so a cosine between two
    /// of these vectors lands in [0,1] and never needs clamping to look like a score.
    /// </summary>
    public IReadOnlyDictionary<Uri, double> VectorFor(Uri concept)
    {
        var features = FeaturesOf(concept);
        var vector = new Dictionary<Uri, double>(features.Count);

        foreach (var feature in features)
        {
            // 0.5 + 0.5 * popularity: a feature nothing else carries still counts for
            // half, and one everything carries counts for one. Without the floor, a
            // concept whose features are all unique would score zero against
            // everything, which is the opposite of what a distinctive concept deserves.
            var boost = 0.5 + 0.5 * Popularity(feature);
            vector[feature] = Representativeness(concept, feature) * boost;
        }

        return vector;
    }

    /// <summary>
    /// Cosine of the angle between two sparse non-negative vectors. Returns 0 when
    /// either is empty, which is the honest answer for "how similar is this to
    /// nothing" -- and is what makes the cold-start case detectable rather than a
    /// division by zero.
    /// </summary>
    public static double Cosine(
        IReadOnlyDictionary<Uri, double> left, IReadOnlyDictionary<Uri, double> right)
    {
        if (left.Count == 0 || right.Count == 0) return 0.0;

        double dot = 0.0;
        // Iterate the smaller side: the dot product only has terms where both agree.
        var (small, large) = left.Count <= right.Count ? (left, right) : (right, left);
        foreach (var (key, value) in small)
        {
            if (large.TryGetValue(key, out var other)) dot += value * other;
        }

        if (dot == 0.0) return 0.0;

        var leftNorm = Math.Sqrt(left.Values.Sum(v => v * v));
        var rightNorm = Math.Sqrt(right.Values.Sum(v => v * v));
        if (leftNorm == 0.0 || rightNorm == 0.0) return 0.0;

        return Math.Clamp(dot / (leftNorm * rightNorm), 0.0, 1.0);
    }

    /// <summary>
    /// Sums weighted concept vectors into one interest vector. Used to turn "everything
    /// this user engaged with, each weighted by how much it counts" into a single
    /// vector the candidates can be compared against.
    /// </summary>
    public IReadOnlyDictionary<Uri, double> Accumulate(IEnumerable<(Uri Concept, double Weight)> parts)
    {
        var accumulated = new Dictionary<Uri, double>();

        foreach (var (concept, weight) in parts)
        {
            if (weight <= 0.0) continue;
            foreach (var (feature, value) in VectorFor(concept))
            {
                accumulated[feature] = accumulated.GetValueOrDefault(feature) + value * weight;
            }
        }

        return accumulated;
    }
}

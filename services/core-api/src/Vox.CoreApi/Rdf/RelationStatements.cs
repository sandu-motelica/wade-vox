using VDS.RDF;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Rdf;

/// <summary>
/// The reified record of a decision about one relation: that a person asserted it, or that
/// they refused it.
/// </summary>
public static class RelationStatements
{
    /// <summary>
    /// Marks a relation as asserted, so retraction can tell it from one a rule derived.
    ///
    /// <para>A curator may assert a relation that a rule would also produce. Retraction
    /// removes every triple carrying a rule marking, so without this the curator's
    /// assertion was deleted and then re-derived: the fact survived and the attribution
    /// did not. With it, retraction spares the triple and removes only the rule's claim.</para>
    ///
    /// <para>The agent is the owner's opaque pseudonym IRI. It is omitted rather than
    /// invented when the caller did not supply one.</para>
    /// </summary>
    /// <param name="source">The dataset the relation was taken from, if a person did not state it.</param>
    public static void MarkAsserted(
        this VoxVocabulary vocabulary, IGraph graph, Uri subject, Uri predicate, Uri target,
        Uri? agent, Uri? source = null)
    {
        var statement = Reify(vocabulary, graph, "assertion-", subject, predicate, target, vocabulary.AssertedAt, agent);

        if (source is not null)
            graph.Assert(statement, graph.CreateUriNode(new Uri(Ns.Prov + "wasDerivedFrom")), graph.CreateUriNode(source));
    }

    /// <summary>Records that a suggested relation was refused. The relation is not written.</summary>
    public static void MarkRejected(
        this VoxVocabulary vocabulary, IGraph graph, Uri subject, Uri predicate, Uri target, Uri agent) =>
        Reify(vocabulary, graph, "rejection-", subject, predicate, target, vocabulary.RejectedAt, agent);

    /// <summary>
    /// The statement IRI is derived from the triple it describes, so deciding the same thing
    /// twice marks it once.
    /// </summary>
    private static IUriNode Reify(
        VoxVocabulary vocabulary, IGraph graph, string prefix, Uri subject, Uri predicate, Uri target,
        Uri when, Uri? agent)
    {
        var statement = graph.CreateUriNode(vocabulary.Id(
            prefix + VoxUri.Deterministic("", $"{subject}|{predicate}|{target}")));

        void Add(Uri property, INode value) => graph.Assert(statement, graph.CreateUriNode(property), value);

        Add(new Uri(Ns.Rdf + "type"), graph.CreateUriNode(new Uri(Ns.Rdf + "Statement")));
        Add(new Uri(Ns.Rdf + "subject"), graph.CreateUriNode(subject));
        Add(new Uri(Ns.Rdf + "predicate"), graph.CreateUriNode(predicate));
        Add(new Uri(Ns.Rdf + "object"), graph.CreateUriNode(target));
        Add(when, graph.CreateLiteralNode(
            DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), new Uri(Ns.Xsd + "dateTime")));
        if (agent is not null)
            Add(new Uri(Ns.Prov + "wasAttributedTo"), graph.CreateUriNode(agent));

        return statement;
    }
}

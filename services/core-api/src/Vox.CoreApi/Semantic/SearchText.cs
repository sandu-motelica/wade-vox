using System.Text;

namespace Vox.CoreApi.Semantic;

/// <summary>
/// Folds search text so that a Romanian speaker who types without diacritics still
/// finds terms stored with them.
///
/// <para>"bază" and "baza" are the same word to someone searching; the second is what
/// gets typed, because the diacritics are three keystrokes away on most layouts and
/// absent from many phone keyboards. Before this, the search folded case but not
/// diacritics and the two did not match, which made the search close to useless in the
/// language half the vocabulary is written in.</para>
///
/// <para>SPARQL 1.1 has no normalization function, so the fold happens twice: here for
/// the text the user typed, and as a REPLACE chain in q13 for the labels in the store.
/// The two must agree exactly or the search silently misses rows, which is what
/// <c>SearchTextTests</c> is there to catch. <see cref="Replacements"/> is the single
/// list both sides are written from, and the query file names this class.</para>
///
/// <para>Deliberately not <see cref="string.Normalize(NormalizationForm)"/> with the
/// combining marks stripped. That would fold every language's diacritics, including
/// ones that distinguish words rather than decorate them, and it cannot be expressed in
/// SPARQL — so the store side would do something different from this side, which is the
/// one thing that must not happen.</para>
/// </summary>
public static class SearchText
{
    /// <summary>
    /// The folded characters, lower case only, because case is folded first.
    ///
    /// <para>Romanian ș and ț exist in two encodings: comma-below (U+0219, U+021B),
    /// which is correct, and cedilla (U+015F, U+0163), which predates it and is still
    /// what a good deal of stored text and many keyboards produce. Both fold, or the
    /// search would depend on which decade a label was typed in.</para>
    /// </summary>
    public static readonly IReadOnlyList<(char From, char To)> Replacements =
    [
        ('\u0103', 'a'), // ă  a-breve
        ('\u00e2', 'a'), // â  a-circumflex
        ('\u00ee', 'i'), // î  i-circumflex
        ('\u0219', 's'), // ș  s-comma-below
        ('\u015f', 's'), // ş  s-cedilla
        ('\u021b', 't'), // ț  t-comma-below
        ('\u0163', 't'), // ţ  t-cedilla
    ];

    /// <summary>Lower-cases and folds the diacritics listed in <see cref="Replacements"/>.</summary>
    public static string Fold(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;

        var lowered = value.ToLowerInvariant();
        var builder = new StringBuilder(lowered.Length);

        foreach (var character in lowered)
        {
            var folded = character;
            foreach (var (from, to) in Replacements)
            {
                if (character == from) { folded = to; break; }
            }
            builder.Append(folded);
        }

        return builder.ToString();
    }

    /// <summary>
    /// The nested REPLACE chain that folds a label inside SPARQL, built from the same
    /// list, so q13 cannot drift from <see cref="Fold"/> without a test noticing.
    ///
    /// <para>Returned for the test to compare against the query file rather than
    /// injected into it: the query stays a file a reviewer can read and run by hand,
    /// which is the whole point of keeping the queries out of the code.</para>
    /// </summary>
    public static string SparqlFold(string expression)
    {
        var folded = $"LCASE({expression})";
        foreach (var (from, to) in Replacements)
            folded = $"REPLACE({folded}, \"{from}\", \"{to}\")";
        return folded;
    }
}

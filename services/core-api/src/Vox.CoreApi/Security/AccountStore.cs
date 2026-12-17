using Microsoft.Extensions.Logging;
using VDS.RDF;
using Vox.CoreApi.Rdf;
using Vox.CoreApi.Semantic;

namespace Vox.CoreApi.Security;

/// <summary>
/// Reads and writes credential records, in their own graph.
///
/// The accounts graph is never part of any user's <see cref="GraphScope"/>. That is
/// not a convention to remember but the reason the graph exists: a user's scope is
/// built from the collections they own, so there is no path by which a request can
/// name this graph, and no query a user can influence that reads from it.
///
/// Nothing here returns a hash to a caller. Verification happens inside
/// <see cref="VerifyAsync"/> and the answer is a boolean.
/// </summary>
public sealed class AccountStore
{
    private readonly IRdfStore _store;
    private readonly VoxVocabulary _vocabulary;
    private readonly ShaclValidator _validator;
    private readonly PasswordHasher _hasher;
    private readonly ILogger<AccountStore> _logger;

    public AccountStore(
        IRdfStore store, VoxVocabulary vocabulary, ShaclValidator validator,
        PasswordHasher hasher, ILogger<AccountStore> logger)
    {
        _store = store;
        _vocabulary = vocabulary;
        _validator = validator;
        _hasher = hasher;
        _logger = logger;
    }

    public Uri AccountsGraph => new($"{_vocabulary.GraphNamespace}accounts");

    private GraphScope AccountsScope => GraphScope.Of(AccountsGraph);

    /// <summary>
    /// Creates an account, or returns why it could not be created.
    ///
    /// The identifier is taken as given and is a pseudonym: it is never treated as a
    /// name, and an identifier containing '@' is refused earlier, because an email is
    /// personal data and this system stores none.
    /// </summary>
    public async Task<RegistrationResult> RegisterAsync(
        string identifier, string password, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(identifier, cancellationToken) is not null)
            return RegistrationResult.AlreadyTaken();

        var (hash, salt, iterations) = _hasher.Hash(password);

        // Both IRIs are minted fresh, and neither is derived from the identifier.
        //
        // Deriving them (P3 did) made ownership a function of the *name*: every
        // collection ever created under the P2 header `X-Vox-User: alice` resolved to
        // the same owner IRI that registering "alice" would produce, so the first
        // person to claim a name inherited whatever had been stored under it. The
        // same held after a deletion -- re-registering a freed name would walk into
        // the previous holder's vocabulary.
        //
        // With a minted IRI, a name is only a way to log in. What a session may read
        // is decided by an IRI that exists exactly once, and that nothing outside
        // this method can predict.
        var owner = _vocabulary.Id(VoxUri.Mint(VoxUri.UserPrefix));
        var accountUri = _vocabulary.Id(VoxUri.Mint(VoxUri.AccountPrefix));

        var graph = new Graph();
        _vocabulary.ApplyPrefixes(graph);
        var account = graph.CreateUriNode(accountUri);

        graph.Assert(account, graph.CreateUriNode(new Uri(Ns.Rdf + "type")),
            graph.CreateUriNode(_vocabulary.Account));
        graph.Assert(account, graph.CreateUriNode(new Uri(Ns.Schema + "identifier")),
            graph.CreateLiteralNode(identifier, new Uri(Ns.Xsd + "string")));
        graph.Assert(account, graph.CreateUriNode(_vocabulary.PasswordHash),
            graph.CreateLiteralNode(hash, new Uri(Ns.Xsd + "string")));
        graph.Assert(account, graph.CreateUriNode(_vocabulary.PasswordSalt),
            graph.CreateLiteralNode(salt, new Uri(Ns.Xsd + "string")));
        graph.Assert(account, graph.CreateUriNode(_vocabulary.HashIterations),
            graph.CreateLiteralNode(iterations.ToString(), new Uri(Ns.Xsd + "integer")));
        graph.Assert(account, graph.CreateUriNode(_vocabulary.OwnedBy),
            graph.CreateUriNode(owner));

        // Validated like everything else that reaches the store. A credential record
        // with no hash on it would be an account anyone could log into.
        _validator.EnsureValid(graph);

        await _store.InsertAsync(graph, AccountsGraph, cancellationToken);

        // Logged without the identifier: an authentication log that lists who exists
        // is a user list for anyone who can read it.
        _logger.LogInformation("Registered a new account ({Triples} triples)", graph.Triples.Count);

        return RegistrationResult.Created(new VoxUser(identifier), owner);
    }

    /// <summary>The account for an identifier, or null. Never returns the hash.</summary>
    public async Task<AccountSummary?> FindAsync(
        string identifier, CancellationToken cancellationToken = default)
    {
        var record = await LoadAsync(identifier, cancellationToken);
        return record is null ? null : new AccountSummary(record.Account, record.Owner);
    }

    /// <summary>
    /// True when the password matches. Takes the same time either way.
    /// </summary>
    public async Task<AccountSummary?> VerifyAsync(
        string identifier, string password, CancellationToken cancellationToken = default)
    {
        var record = await LoadAsync(identifier, cancellationToken);

        if (record is null)
        {
            // Do the work anyway. Returning immediately for an unknown identifier
            // makes login a membership oracle: the fast answers are the names that
            // are free, the slow ones are the names that exist.
            _hasher.BurnEquivalentWork(password);
            return null;
        }

        return _hasher.Verify(password, record.Hash, record.Salt, record.Iterations)
            ? new AccountSummary(record.Account, record.Owner)
            : null;
    }

    private async Task<AccountRecord?> LoadAsync(string identifier, CancellationToken cancellationToken)
    {
        var results = await _store.SelectAsync(
            "q12-account-by-identifier",
            SparqlParameters.Empty.WithLiteral("identifier", identifier),
            AccountsScope,
            cancellationToken);

        var row = results.FirstOrDefault();
        if (row is null) return null;

        return new AccountRecord(
            Account: new Uri(row["account"].ToString()),
            Owner: new Uri(row["owner"].ToString()),
            Hash: Literal(row["hash"]),
            Salt: Literal(row["salt"]),
            Iterations: int.TryParse(Literal(row["iterations"]), out var rounds) ? rounds : 0);
    }

    private static string Literal(INode node) =>
        node is ILiteralNode literal ? literal.Value : node.ToString();

    private sealed record AccountRecord(Uri Account, Uri Owner, string Hash, string Salt, int Iterations);
}

public sealed record AccountSummary(Uri Account, Uri Owner);

public sealed record RegistrationResult(bool Success, VoxUser? User, Uri? Owner, string? Error)
{
    public static RegistrationResult Created(VoxUser user, Uri owner) => new(true, user, owner, null);

    public static RegistrationResult AlreadyTaken() =>
        new(false, null, null, "That identifier is already registered.");
}

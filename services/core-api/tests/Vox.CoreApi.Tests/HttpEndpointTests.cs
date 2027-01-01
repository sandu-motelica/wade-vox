using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// End-to-end tests over real HTTP against the real pipeline.
///
/// These assert status codes and payload shapes, which is the layer the service-level
/// tests cannot reach: binding, the validation filter, the 401/404/503 mapping, and
/// the problem-detail body a client actually has to read.
/// </summary>
[Collection(VoxApiCollection.Name)]
public class HttpEndpointTests
{
    private readonly VoxApiFactory _api;

    public HttpEndpointTests(VoxApiFactory api) => _api = api;

    private static StringContent Json(string json) =>
        new(json, Encoding.UTF8, "application/json");

    private async Task<string> NewCollectionAsync(HttpClient client, string title = "Test collection")
    {
        var response = await client.PostAsync("/api/v1/collections",
            Json($$"""{"titleEn":"{{title}}"}"""));
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetString()!;
    }

    // -- identification ------------------------------------------------------

    [SkippableTheory]
    [InlineData("/api/v1/collections")]
    [InlineData("/api/v1/candidates?term=graph")]
    [InlineData("/api/v1/profile")]
    public async Task Every_endpoint_but_health_refuses_an_anonymous_caller(string path)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var response = await (await _api.ClientForAsync(null)).GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SkippableFact]
    public async Task Health_is_reachable_without_identifying_yourself()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // A monitoring probe must not need a user, and health must not leak one.
        var response = await (await _api.ClientForAsync(null)).GetAsync("/health");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.GetProperty("tripleStore").GetProperty("reachable").GetBoolean());
    }

    [SkippableTheory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("someone@example.com")]
    [InlineData("this-identifier-is-far-too-long-to-be-plausible-and-should-be-refused-outright-because-it-exceeds-the-limit")]
    public async Task An_unusable_identifier_is_refused_at_registration(string identifier)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // An identifier cannot arrive on a request at all -- it comes from a
        // token this server signed -- so the place to refuse a bad one is the only
        // place one can be chosen. The email case matters most: an address is personal
        // data, so it is refused at the door rather than hashed into an IRI and
        // quietly stored.
        var response = await (await _api.ClientForAsync(null)).PostAsJsonAsync(
            "/api/v1/auth/register",
            new { identifier, password = VoxApiFactory.TestPassword });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // -- validation ----------------------------------------------------------

    [SkippableTheory]
    [InlineData("{}")]
    [InlineData("""{"titleEn":""}""")]
    [InlineData("""{"titleEn":null}""")]
    public async Task A_collection_without_a_title_is_a_400_naming_the_field(string body)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var response = await (await _api.ClientForAsync("validation-user"))
            .PostAsync("/api/v1/collections", Json(body));
        var problem = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("TitleEn", problem, StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public async Task A_collection_can_have_only_a_Romanian_title_and_its_description_follows_it()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);
        var client = await _api.ClientForAsync("validation-user");

        var response = await client.PostAsync("/api/v1/collections",
            Json("""{"titleRo":"Baze de date","description":"Note de curs"}"""));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();

        var turtle = await client.GetStringAsync(
            $"/api/v1/collections/{created.GetProperty("id").GetString()}/export?format=turtle");
        Assert.Contains("\"Baze de date\"@ro", turtle);
        Assert.Contains("\"Note de curs\"@ro", turtle);
    }

    [SkippableFact]
    public async Task Malformed_json_is_a_400_not_a_500()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var response = await (await _api.ClientForAsync("validation-user"))
            .PostAsync("/api/v1/collections", Json("{ this is not json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // -- isolation -----------------------------------------------------------

    [SkippableFact]
    public async Task One_user_cannot_read_or_write_another_users_collection()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var alice = await _api.ClientForAsync("http-alice");
        var bob = await _api.ClientForAsync("http-bob");
        var collectionId = await NewCollectionAsync(alice, "Alice's collection");

        foreach (var path in new[] { "terms", "export", "provenance", "unmapped" })
        {
            var response = await bob.GetAsync($"/api/v1/collections/{collectionId}/{path}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        var write = await bob.PostAsync($"/api/v1/collections/{collectionId}/concepts",
            Json("""{"prefLabels":[{"language":"en","value":"intrusion"}]}"""));
        Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);

        // And the owner is unaffected by all of that.
        var owner = await alice.GetAsync($"/api/v1/collections/{collectionId}/terms");
        Assert.Equal(HttpStatusCode.OK, owner.StatusCode);
    }

    [SkippableFact]
    public async Task A_collection_that_does_not_exist_is_indistinguishable_from_one_you_cannot_see()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var alice = await _api.ClientForAsync("http-alice");
        var bob = await _api.ClientForAsync("http-bob");
        var hers = await NewCollectionAsync(alice, "Hidden");

        var notYours = await bob.GetAsync($"/api/v1/collections/{hers}/terms");
        var notReal = await bob.GetAsync("/api/v1/collections/collection-0000000000000000/terms");

        // The same answer, deliberately: a difference would let a caller enumerate
        // which collection identifiers exist. The bodies echo the id the caller sent,
        // which tells them nothing they did not already know, so they are compared
        // with that one substitution removed.
        Assert.Equal(notReal.StatusCode, notYours.StatusCode);
        Assert.Equal(
            (await notReal.Content.ReadAsStringAsync()).Replace("collection-0000000000000000", "ID"),
            (await notYours.Content.ReadAsStringAsync()).Replace(hers, "ID"));
    }

    [SkippableFact]
    public async Task Listing_collections_returns_only_your_own()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var carol = await _api.ClientForAsync("http-carol");
        var dave = await _api.ClientForAsync("http-dave");
        var hers = await NewCollectionAsync(carol, "Carol's");
        var his = await NewCollectionAsync(dave, "Dave's");

        var listed = await carol.GetFromJsonAsync<JsonElement>("/api/v1/collections");
        var uris = listed.EnumerateArray().Select(e => e.GetProperty("uri").GetString()!).ToList();

        Assert.Contains(uris, u => u.EndsWith(hers));
        Assert.DoesNotContain(uris, u => u.EndsWith(his));
    }

    // -- dependencies --------------------------------------------------------

    [SkippableFact]
    public async Task Extraction_reports_503_when_the_nlp_service_is_down()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // The factory points the API at a port nothing listens on. A dependency being
        // unavailable must say so, not return an empty term list that reads as
        // "this page has no terms in it".
        var response = await (await _api.ClientForAsync("http-alice")).PostAsync("/api/v1/extract",
            Json("""{"html":"<html><body><article><p>A knowledge graph stores entities and the relationships between them, which is enough text for this to be treated as content.</p></article></body></html>","url":"https://example.org/a"}"""));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [SkippableTheory]
    [InlineData("""{"url":"https://example.org/a"}""")]
    [InlineData("""{"html":"<p>hi</p>"}""")]
    [InlineData("""{"html":"<p>hi</p>","url":"ftp://example.org/a"}""")]
    [InlineData("""{"html":"<p>hi</p>","url":"not-a-url"}""")]
    public async Task An_unusable_extraction_request_is_refused_before_the_nlp_service_is_called(string body)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        // 400, not 503: the request is wrong regardless of whether NLP is up, and
        // saying "service unavailable" would send the caller to the wrong problem.
        var response = await (await _api.ClientForAsync("http-alice")).PostAsync("/api/v1/extract", Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // -- content negotiation -------------------------------------------------

    [SkippableTheory]
    [InlineData("text/turtle")]
    [InlineData("application/ld+json")]
    [InlineData("application/rdf+xml")]
    [InlineData("application/n-triples")]
    public async Task Export_honours_the_accept_header(string mediaType)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var client = await _api.ClientForAsync("http-export");
        var collectionId = await NewCollectionAsync(client, "Export test");

        var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/collections/{collectionId}/export");
        request.Headers.Add("Accept", mediaType);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);

        // A collection with no concepts must still export as itself. N-Triples caught
        // this: Turtle emits @prefix lines even for an empty graph, so it looked fine
        // while the graph was in fact empty.
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("ConceptScheme", body);
    }

    [SkippableFact]
    public async Task An_unsupported_language_is_refused_rather_than_returning_nothing()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var client = await _api.ClientForAsync("http-lang");
        var collectionId = await NewCollectionAsync(client, "Language test");

        // Silently returning an empty list would read as "this collection has no
        // French terms", which is a different and wrong statement.
        var response = await client.GetAsync($"/api/v1/collections/{collectionId}/terms?lang=fr");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [SkippableTheory]
    [InlineData("jsonld", "application/ld+json")]
    public async Task An_explicit_format_parameter_overrides_the_accept_header(
        string format, string expected)
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var client = await _api.ClientForAsync("http-format");
        var collectionId = await NewCollectionAsync(client, "Format test");

        var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/collections/{collectionId}/export?format={format}");
        request.Headers.Add("Accept", "text/turtle");
        var response = await client.SendAsync(request);

        Assert.Equal(expected, response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task Export_refuses_an_accept_header_it_cannot_satisfy()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var client = await _api.ClientForAsync("http-406");
        var collectionId = await NewCollectionAsync(client, "Not acceptable test");

        // Returning Turtle to a client that said it cannot read Turtle is worse than
        // refusing, because it looks like success.
        var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/collections/{collectionId}/export");
        request.Headers.Add("Accept", "application/pdf");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotAcceptable, response.StatusCode);
    }

    [SkippableFact]
    public async Task Export_defaults_to_turtle_when_the_caller_has_no_preference()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var client = await _api.ClientForAsync("http-wildcard");
        var collectionId = await NewCollectionAsync(client, "Wildcard test");

        var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/v1/collections/{collectionId}/export");
        request.Headers.Add("Accept", "*/*");
        var response = await client.SendAsync(request);

        Assert.Equal("text/turtle", response.Content.Headers.ContentType?.MediaType);
    }

    [SkippableFact]
    public async Task An_unknown_format_parameter_is_refused_rather_than_silently_defaulted()
    {
        Skip.IfNot(_api.Available, _api.SkipReason);

        var client = await _api.ClientForAsync("http-badformat");
        var collectionId = await NewCollectionAsync(client, "Bad format test");

        var response = await client.GetAsync(
            $"/api/v1/collections/{collectionId}/export?format=yaml");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

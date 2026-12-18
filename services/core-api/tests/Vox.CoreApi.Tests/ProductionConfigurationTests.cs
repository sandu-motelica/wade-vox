using Vox.CoreApi.Configuration;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// P6.1: the configuration a deployment must get right before it is allowed to start.
///
/// <para>Two of these cover a real hazard rather than a hypothetical one. The signing
/// key in <c>.env.example</c> is 56 bytes, so the length check passed it: a deployment
/// that copied the template and filled in everything except that line would have
/// started and signed tokens with a key anyone who read the repository already has.
/// And <c>example.org</c> is the development default, so the same copied template would
/// have minted permanent identifiers under a domain IANA reserves for documentation,
/// which resolve for nobody.</para>
///
/// <para>Both are allowed in development on purpose: a shared throwaway key and a
/// documentation origin are what a template is for.</para>
/// </summary>
public class ProductionConfigurationTests
{
    private static VoxOptions Valid() => new()
    {
        BaseUri = "https://vocab.example-deployment.test/vox/",
        Auth = new AuthOptions
        {
            SigningKey = "9f2c4e1a7b3d5068afce2147369b8d05e7a14c92f6038b5d",
        },
    };

    private static List<string> Errors(VoxOptions options, bool isDevelopment) =>
        options.Validate(isDevelopment).ToList();

    [Fact]
    public void A_fully_configured_deployment_validates()
    {
        Assert.Empty(Errors(Valid(), isDevelopment: false));
    }

    [Theory]
    [InlineData("replace-me-with-at-least-32-bytes-of-random-base64")] // the one shipped
    [InlineData("change-me-locally-and-make-it-at-least-32-bytes-ok")]
    [InlineData("REPLACE-ME-WITH-SOMETHING-LONGER-THAN-THIRTY-TWO")]   // case ignored
    [InlineData("replace-me-properly-with-a-real-key-of-sufficient-length")]
    public void A_placeholder_signing_key_is_refused_in_production(string key)
    {
        var options = Valid();
        options.Auth.SigningKey = key;

        var errors = Errors(options, isDevelopment: false);
        Assert.Contains(errors, error => error.Contains("placeholder"));
    }

    [Fact]
    public void A_placeholder_signing_key_is_allowed_in_development()
    {
        var options = Valid();
        options.Auth.SigningKey = "replace-me-with-at-least-32-bytes-of-random-base64";

        Assert.Empty(Errors(options, isDevelopment: true));
    }

    [Fact]
    public void A_real_looking_key_is_not_mistaken_for_a_placeholder()
    {
        // The guard matches on words, so a genuine base64 key must not trip it.
        var options = Valid();
        options.Auth.SigningKey = Convert.ToBase64String(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));

        Assert.Empty(Errors(options, isDevelopment: false));
    }

    [Theory]
    [InlineData("https://example.org/vox/")]
    [InlineData("https://example.com/vox/")]
    [InlineData("https://vocab.example.net/vox/")]
    public void A_documentation_domain_is_refused_in_production(string baseUri)
    {
        var options = Valid();
        options.BaseUri = baseUri;

        var errors = Errors(options, isDevelopment: false);
        Assert.Contains(errors, error => error.Contains("documentation domain"));
    }

    [Fact]
    public void A_documentation_domain_is_allowed_in_development()
    {
        var options = Valid();
        options.BaseUri = "https://example.org/vox/";

        Assert.Empty(Errors(options, isDevelopment: true));
    }

    [Fact]
    public void A_short_key_is_still_refused_whatever_it_says()
    {
        var options = Valid();
        options.Auth.SigningKey = "too-short";

        Assert.Contains(Errors(options, isDevelopment: false),
            error => error.Contains("at least 32 bytes"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_sweep_interval_that_would_spin_is_refused(int pollSeconds)
    {
        var options = Valid();
        options.Reasoning.PollSeconds = pollSeconds;

        Assert.Contains(Errors(options, isDevelopment: false),
            error => error.Contains("PollSeconds"));
    }

    [Fact]
    public void A_negative_quiet_period_is_refused()
    {
        var options = Valid();
        options.Reasoning.QuietPeriodSeconds = -1;

        Assert.Contains(Errors(options, isDevelopment: false),
            error => error.Contains("QuietPeriodSeconds"));
    }

    [Fact]
    public void A_quiet_period_of_zero_is_allowed()
    {
        // Zero means "refresh as soon as the sweep sees it", which is what a small
        // deployment with no write bursts wants and what the tests use.
        var options = Valid();
        options.Reasoning.QuietPeriodSeconds = 0;

        Assert.Empty(Errors(options, isDevelopment: false));
    }
}

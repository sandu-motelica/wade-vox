using System.ComponentModel.DataAnnotations;
using Vox.CoreApi.Models;
using Xunit;

namespace Vox.CoreApi.Tests;

/// <summary>
/// The request contracts carry DataAnnotations. Those attributes were documentation
/// only until <c>AddValidation()</c> was registered: a body missing a required field
/// bound as null, reached the RDF writer, and surfaced as a 500 with no usable
/// message. These tests pin the constraints the endpoints now enforce.
///
/// They check the contract, not the HTTP pipeline, which HttpEndpointTests covers.
/// </summary>
public class RequestValidationTests
{
    private static IReadOnlyList<ValidationResult> Validate(object instance)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(instance, new ValidationContext(instance), results, true);
        return results;
    }

    [Fact]
    public void An_over_long_title_is_rejected()
    {
        // The ceiling exists because the title is written into RDF and shown in a
        // 390-pixel popup; it is not an arbitrary number.
        var errors = Validate(new CreateCollectionRequest(new string('x', 201), null, null));

        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(CreateCollectionRequest.TitleEn)));
    }

    [Fact]
    public void A_concept_without_a_preferred_label_is_rejected()
    {
        var errors = Validate(new CreateConceptRequest(null!, null, null, null, null));

        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(CreateConceptRequest.PrefLabels)));
    }
}

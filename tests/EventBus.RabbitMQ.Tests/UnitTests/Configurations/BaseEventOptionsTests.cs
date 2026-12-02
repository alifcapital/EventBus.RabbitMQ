using System.Text.Json;
using EventBus.RabbitMQ.Publishers.Options;
using EventStorage.Models;

namespace EventBus.RabbitMQ.Tests.UnitTests.Configurations;

public class BaseEventOptionsTests : BaseTestEntity
{
    #region GetJsonSerializer

    [TestCaseSource(nameof(NamingPolicyCases))]
    public void GetJsonSerializer_PropertyNamingPolicyIsSet_ShouldUseMatchingJsonNamingPolicy(
        NamingPolicyType? propertyNamingPolicy, JsonNamingPolicy expectedJsonNamingPolicy)
    {
        var eventOptions = new EventPublisherOptions { PropertyNamingPolicy = propertyNamingPolicy };

        var jsonSerializerOptions = eventOptions.GetJsonSerializer();

        Assert.That(jsonSerializerOptions.PropertyNamingPolicy, Is.SameAs(expectedJsonNamingPolicy));
    }

    [Test]
    public void GetJsonSerializer_CalledTwice_ShouldReturnSameInstance()
    {
        var eventOptions = new EventPublisherOptions { PropertyNamingPolicy = NamingPolicyType.SnakeCaseLower };

        var firstOptions = eventOptions.GetJsonSerializer();
        var secondOptions = eventOptions.GetJsonSerializer();

        Assert.That(secondOptions, Is.SameAs(firstOptions));
    }
    
    #endregion

    #region Helper methods

    /// <summary>
    /// Gets the naming police type with its expected the JSON naming policy.
    /// </summary>
    private static IEnumerable<TestCaseData> NamingPolicyCases()
    {
        yield return new TestCaseData(null, null);
        yield return new TestCaseData(NamingPolicyType.PascalCase, null);
        yield return new TestCaseData(NamingPolicyType.CamelCase, JsonNamingPolicy.CamelCase);
        yield return new TestCaseData(NamingPolicyType.SnakeCaseLower, JsonNamingPolicy.SnakeCaseLower);
        yield return new TestCaseData(NamingPolicyType.SnakeCaseUpper, JsonNamingPolicy.SnakeCaseUpper);
        yield return new TestCaseData(NamingPolicyType.KebabCaseLower, JsonNamingPolicy.KebabCaseLower);
        yield return new TestCaseData(NamingPolicyType.KebabCaseUpper, JsonNamingPolicy.KebabCaseUpper);
    }

    #endregion
}

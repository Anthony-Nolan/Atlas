using Atlas.MatchingAlgorithm.Clients.AzureManagement.Extensions;
using Atlas.MatchingAlgorithm.Models.AzureManagement;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Clients.AzureManagement.Extensions;

[TestFixture]
public class AzureDatabaseSizeExtensionsTests
{
    private const int AutoPauseDuration = 120;

    [TestCase(AzureDatabaseSize.GP_Gen5_2)]
    [TestCase(AzureDatabaseSize.GP_Gen5_8)]
    [TestCase(AzureDatabaseSize.GP_Gen5_10)]
    [TestCase(AzureDatabaseSize.GP_Gen5_40)]
    public void ToAzureApiUpdateBody_ForProvisionedGeneralPurpose_SetsGeneralPurposeTierAndName(AzureDatabaseSize databaseSize)
    {
        var body = JObject.Parse(databaseSize.ToAzureApiUpdateBody(AutoPauseDuration));

        body["sku"]!["tier"]!.Value<string>().Should().Be("GeneralPurpose");
        body["sku"]!["name"]!.Value<string>().Should().Be(databaseSize.ToString());
        body["sku"]!["capacity"]!.Type.Should().Be(JTokenType.Null);
    }

    [TestCase(AzureDatabaseSize.GP_Gen5_8, AutoPauseDuration)]
    [TestCase(AzureDatabaseSize.GP_Gen5_8, null)]
    public void ToAzureApiUpdateBody_ForProvisionedGeneralPurpose_SendsNoAutoPauseDelay(AzureDatabaseSize databaseSize, int? autoPauseDuration)
    {
        var body = JObject.Parse(databaseSize.ToAzureApiUpdateBody(autoPauseDuration));

        ((JObject)body["properties"]).ContainsKey("autoPauseDelay").Should().BeFalse();
    }

    [Test]
    public void ToAzureApiUpdateBody_ForServerless_SetsGeneralPurposeTierNameAndAutoPauseDelay()
    {
        var body = JObject.Parse(AzureDatabaseSize.GP_S_Gen5_8.ToAzureApiUpdateBody(AutoPauseDuration));

        body["sku"]!["tier"]!.Value<string>().Should().Be("GeneralPurpose");
        body["sku"]!["name"]!.Value<string>().Should().Be("GP_S_Gen5_8");
        body["properties"]!["autoPauseDelay"]!.Value<int>().Should().Be(AutoPauseDuration);
    }

    [Test]
    public void ToAzureApiUpdateBody_ForServerlessWithNoAutoPauseDuration_TurnsAutoPauseOff()
    {
        var body = JObject.Parse(AzureDatabaseSize.GP_S_Gen5_8.ToAzureApiUpdateBody(null));

        body["properties"]!["autoPauseDelay"]!.Value<int>().Should().Be(-1);
    }

    [TestCase(AzureDatabaseSize.S3, "Standard", 100)]
    [TestCase(AzureDatabaseSize.P6, "Premium", 1000)]
    public void ToAzureApiUpdateBody_ForDtuTier_SetsTierAndCapacityAndNoAutoPauseDelay(AzureDatabaseSize databaseSize, string tier, int capacity)
    {
        var body = JObject.Parse(databaseSize.ToAzureApiUpdateBody(AutoPauseDuration));

        body["sku"]!["tier"]!.Value<string>().Should().Be(tier);
        body["sku"]!["capacity"]!.Value<int>().Should().Be(capacity);
        ((JObject)body["properties"]).ContainsKey("autoPauseDelay").Should().BeFalse();
    }
}

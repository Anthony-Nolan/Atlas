using Atlas.MatchingAlgorithm.Clients.AzureManagement.Extensions;
using Atlas.MatchingAlgorithm.Models.AzureManagement;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Clients.AzureManagement.Extensions;

[TestFixture]
public class AzureDatabaseSizeExtensionsTests
{
    private const int AutoPauseDuration = 120;

    [TestCase(AzureDatabaseSize.GP_Gen5_2, AutoPauseDuration, """{"sku":{"tier":"GeneralPurpose","capacity":null,"name":"GP_Gen5_2"},"properties":{}}""")]
    [TestCase(AzureDatabaseSize.GP_Gen5_8, AutoPauseDuration, """{"sku":{"tier":"GeneralPurpose","capacity":null,"name":"GP_Gen5_8"},"properties":{}}""")]
    [TestCase(AzureDatabaseSize.GP_Gen5_8, null, """{"sku":{"tier":"GeneralPurpose","capacity":null,"name":"GP_Gen5_8"},"properties":{}}""")]
    [TestCase(AzureDatabaseSize.GP_Gen5_10, AutoPauseDuration, """{"sku":{"tier":"GeneralPurpose","capacity":null,"name":"GP_Gen5_10"},"properties":{}}""")]
    [TestCase(AzureDatabaseSize.GP_Gen5_40, AutoPauseDuration, """{"sku":{"tier":"GeneralPurpose","capacity":null,"name":"GP_Gen5_40"},"properties":{}}""")]
    public void ToAzureApiUpdateBody_ForProvisionedGeneralPurpose_SendsTierAndNameAndNoAutoPauseDelay(
        AzureDatabaseSize databaseSize,
        int? autoPauseDuration,
        string expectedBody)
    {
        var body = databaseSize.ToAzureApiUpdateBody(autoPauseDuration);

        body.Should().Be(expectedBody);
    }

    [TestCase(AutoPauseDuration, """{"sku":{"tier":"GeneralPurpose","capacity":null,"name":"GP_S_Gen5_8"},"properties":{"autoPauseDelay":120}}""")]
    [TestCase(null, """{"sku":{"tier":"GeneralPurpose","capacity":null,"name":"GP_S_Gen5_8"},"properties":{"autoPauseDelay":-1}}""")]
    public void ToAzureApiUpdateBody_ForServerless_SendsUnchangedBody(int? autoPauseDuration, string expectedBody)
    {
        var body = AzureDatabaseSize.GP_S_Gen5_8.ToAzureApiUpdateBody(autoPauseDuration);

        body.Should().Be(expectedBody);
    }

    [TestCase(AzureDatabaseSize.S3, """{"sku":{"tier":"Standard","capacity":100,"name":null},"properties":{}}""")]
    [TestCase(AzureDatabaseSize.P6, """{"sku":{"tier":"Premium","capacity":1000,"name":null},"properties":{}}""")]
    public void ToAzureApiUpdateBody_ForDtuTier_SendsUnchangedBody(AzureDatabaseSize databaseSize, string expectedBody)
    {
        var body = databaseSize.ToAzureApiUpdateBody(AutoPauseDuration);

        body.Should().Be(expectedBody);
    }

    [Test]
    public void ToAzureApiUpdateBody_ForEachSize_DoesNotThrow([Values] AzureDatabaseSize databaseSize)
    {
        var act = () => databaseSize.ToAzureApiUpdateBody(AutoPauseDuration);

        act.Should().NotThrow();
    }
}

using System;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ServiceBus.Monitoring;
using AutoFixture;
using AwesomeAssertions;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Azure.ResourceManager;
using Azure.ResourceManager.ServiceBus;
using Azure.ResourceManager.ServiceBus.Mocking;
using Azure.ResourceManager.ServiceBus.Models;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.Common.Test.ServiceBus.Monitoring;

[TestFixture]
public class ServiceBusSubscriptionReaderTests
{
    private Fixture fixture;
    private string azureSubscriptionId;
    private string resourceGroupName;
    private string namespaceName;
    private MockableServiceBusArmClient mockableArmClient;
    private ServiceBusNamespaceResource serviceBusNamespace;
    private ServiceBusSubscriptionReader reader;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        azureSubscriptionId = fixture.Create<Guid>().ToString();
        resourceGroupName = fixture.Create<string>();
        namespaceName = fixture.Create<string>();
        var namespaceId = new ResourceIdentifier(
            $"/subscriptions/{azureSubscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.ServiceBus/namespaces/{namespaceName}");

        // The ARM extension methods get their client through ArmClient.GetCachedClient, as Microsoft documents for mocking.
        serviceBusNamespace = Substitute.For<ServiceBusNamespaceResource>();
        mockableArmClient = Substitute.For<MockableServiceBusArmClient>();
        mockableArmClient.GetServiceBusNamespaceResource(namespaceId).Returns(serviceBusNamespace);
        var armClient = Substitute.For<ArmClient>();
        armClient.GetCachedClient(Arg.Any<Func<ArmClient, MockableServiceBusArmClient>>()).Returns(mockableArmClient);

        reader = new ServiceBusSubscriptionReader(armClient, namespaceId, Substitute.For<ServiceBusClient>());
    }

    [Test]
    public async Task GetTopicNames_ReturnsNameOfEachTopicOfNamespace()
    {
        var topicNames = fixture.CreateMany<string>().ToList();
        var topicPages = Pageable(topicNames.Select(TopicResource).ToArray());
        var topics = Substitute.For<ServiceBusTopicCollection>();
        topics.GetAllAsync().ReturnsForAnyArgs(topicPages);
        serviceBusNamespace.GetServiceBusTopics().Returns(topics);

        var names = await reader.GetTopicNames();

        names.Should().Equal(topicNames);
    }

    [Test]
    public async Task GetSubscriptionMessageCounts_ListsSubscriptionsOfTopicInNamespace()
    {
        var topicName = fixture.Create<string>();
        ResourceIdentifier topicId = null;
        var topic = TopicWithSubscriptions();
        mockableArmClient.GetServiceBusTopicResource(Arg.Do<ResourceIdentifier>(id => topicId = id)).Returns(topic);

        await reader.GetSubscriptionMessageCounts(topicName);

        topicId.ToString().Should().Be(
            $"/subscriptions/{azureSubscriptionId}/resourceGroups/{resourceGroupName}/providers/Microsoft.ServiceBus/namespaces/{namespaceName}/topics/{topicName}");
    }

    [Test]
    public async Task GetSubscriptionMessageCounts_ReturnsCountsOfEachSubscription()
    {
        var topicName = fixture.Create<string>();
        var expectedCounts = fixture.CreateMany<string>()
            .Select(subscriptionName =>
                new SubscriptionMessageCounts(topicName, subscriptionName, fixture.Create<long>(), fixture.Create<long>()))
            .ToList();
        var subscriptions = expectedCounts
            .Select(counts => SubscriptionResource(SubscriptionData(
                name: counts.SubscriptionName,
                countDetails: ArmServiceBusModelFactory.MessageCountDetails(
                    activeMessageCount: counts.ActiveMessageCount,
                    deadLetterMessageCount: counts.DeadLetterMessageCount))))
            .ToArray();
        var topic = TopicWithSubscriptions(subscriptions);
        mockableArmClient.GetServiceBusTopicResource(Arg.Any<ResourceIdentifier>()).Returns(topic);

        var counts = await reader.GetSubscriptionMessageCounts(topicName);

        counts.Should().Equal(expectedCounts);
    }

    [Test]
    public void ToMessageCounts_WithCountDetails_ReturnsTopicSubscriptionAndCounts()
    {
        var topicName = fixture.Create<string>();
        var subscriptionName = fixture.Create<string>();
        var activeMessageCount = fixture.Create<long>();
        var deadLetterMessageCount = fixture.Create<long>();
        var subscription = SubscriptionData(
            name: subscriptionName,
            countDetails: ArmServiceBusModelFactory.MessageCountDetails(
                activeMessageCount: activeMessageCount,
                deadLetterMessageCount: deadLetterMessageCount));

        var counts = ServiceBusSubscriptionReader.ToMessageCounts(topicName, subscription);

        counts.Should().Be(new SubscriptionMessageCounts(topicName, subscriptionName, activeMessageCount, deadLetterMessageCount));
    }

    [Test]
    public void ToMessageCounts_WithoutCountDetails_ThrowsWithTopicAndSubscriptionNames()
    {
        var topicName = fixture.Create<string>();
        var subscriptionName = fixture.Create<string>();
        var subscription = SubscriptionData(name: subscriptionName, countDetails: null);

        var act = () => ServiceBusSubscriptionReader.ToMessageCounts(topicName, subscription);

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain(topicName).And.Contain(subscriptionName);
    }

    [Test]
    public void ToMessageCounts_WithoutDeadLetterCount_Throws()
    {
        var subscription = SubscriptionData(
            name: fixture.Create<string>(),
            countDetails: ArmServiceBusModelFactory.MessageCountDetails(
                activeMessageCount: fixture.Create<long>(),
                deadLetterMessageCount: null));

        var act = () => ServiceBusSubscriptionReader.ToMessageCounts(fixture.Create<string>(), subscription);

        act.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void CreateCredential_WithClientId_ReturnsManagedIdentityCredential()
    {
        var clientId = fixture.Create<Guid>().ToString();

        var credential = ServiceBusSubscriptionReader.CreateCredential(clientId);

        credential.Should().BeOfType<ManagedIdentityCredential>();
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void CreateCredential_WithoutClientId_ReturnsDefaultAzureCredential(string clientId)
    {
        var credential = ServiceBusSubscriptionReader.CreateCredential(clientId);

        credential.Should().BeOfType<DefaultAzureCredential>();
    }

    // The factory keeps an older overload without userMetadata, so a call with only these two names is ambiguous.
    private static ServiceBusSubscriptionData SubscriptionData(string name, MessageCountDetails countDetails) =>
        ArmServiceBusModelFactory.ServiceBusSubscriptionData(name: name, countDetails: countDetails, userMetadata: null);

    private static ServiceBusTopicResource TopicResource(string name)
    {
        var topic = Substitute.For<ServiceBusTopicResource>();
        // userMetadata: null for the same reason as in SubscriptionData.
        topic.Data.Returns(ArmServiceBusModelFactory.ServiceBusTopicData(name: name, userMetadata: null));
        return topic;
    }

    private static ServiceBusTopicResource TopicWithSubscriptions(params ServiceBusSubscriptionResource[] subscriptions)
    {
        var subscriptionPages = Pageable(subscriptions);
        var subscriptionCollection = Substitute.For<ServiceBusSubscriptionCollection>();
        subscriptionCollection.GetAllAsync().ReturnsForAnyArgs(subscriptionPages);
        var topic = Substitute.For<ServiceBusTopicResource>();
        topic.GetServiceBusSubscriptions().Returns(subscriptionCollection);
        return topic;
    }

    private static ServiceBusSubscriptionResource SubscriptionResource(ServiceBusSubscriptionData data)
    {
        var subscription = Substitute.For<ServiceBusSubscriptionResource>();
        subscription.Data.Returns(data);
        return subscription;
    }

    private static AsyncPageable<T> Pageable<T>(params T[] values) where T : notnull =>
        AsyncPageable<T>.FromPages([Page<T>.FromValues(values, continuationToken: null, Substitute.For<Response>())]);
}

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.ServiceBus.Monitoring;
using Atlas.Functions.Services.ServiceBusMonitoring;
using Atlas.Functions.Settings;
using AwesomeAssertions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;

namespace Atlas.Functions.Test.Services.ServiceBusMonitoring
{
    [TestFixture]
    internal class ServiceBusSubscriptionProbeTests
    {
        private const string Topic = "search-results-ready";
        private const string OtherTopic = "matching-requests";

        private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

        private IServiceBusSubscriptionReader reader;
        private IServiceBusSubscriptionMetrics metrics;
        private IAtlasLogger logger;
        private FakeTimeProvider timeProvider;
        private ServiceBusMonitoringSettings settings;

        [SetUp]
        public void SetUp()
        {
            reader = Substitute.For<IServiceBusSubscriptionReader>();
            metrics = Substitute.For<IServiceBusSubscriptionMetrics>();
            logger = Substitute.For<IAtlasLogger>();
            timeProvider = new FakeTimeProvider(Now);
            settings = new ServiceBusMonitoringSettings { IgnoredSubscriptions = "audit, Debug" };

            reader.GetTopicNames().Returns(new[] { Topic });
            reader.GetSubscriptionMessageCounts(Arg.Any<string>()).Returns(Array.Empty<SubscriptionMessageCounts>());
        }

        private ServiceBusSubscriptionProbe CreateProbe() =>
            new(reader, metrics, logger, timeProvider, Options.Create(settings));

        private static SubscriptionMessageCounts Counts(
            string subscription, long active = 0, long deadLetter = 0, string topic = Topic, DateTimeOffset? accessedAt = null) =>
            new(topic, subscription, active, deadLetter, accessedAt ?? Now);

        [Test]
        public async Task RecordSubscriptionMetrics_RecordsCountsAndTimeSinceLastAccessOfEachSubscription()
        {
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[]
            {
                Counts("wmda", active: 0, deadLetter: 2, accessedAt: Now.AddMinutes(-3))
            });

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.Received(1).RecordActiveMessages(Topic, "wmda", 0);
            metrics.Received(1).RecordDeadLetterMessages(Topic, "wmda", 2);
            metrics.Received(1).RecordTimeSinceLastAccess(Topic, "wmda", 180);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_RecordsSubscriptionsOfEachTopic()
        {
            reader.GetTopicNames().Returns(new[] { Topic, OtherTopic });
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts("wmda") });
            reader.GetSubscriptionMessageCounts(OtherTopic).Returns(new[] { Counts("matching-algorithm", topic: OtherTopic) });

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.Received(1).RecordActiveMessages(Topic, "wmda", Arg.Any<long>());
            metrics.Received(1).RecordActiveMessages(OtherTopic, "matching-algorithm", Arg.Any<long>());
        }

        [TestCase("audit")]
        [TestCase("AUDIT")]
        [TestCase("debug")]
        public async Task RecordSubscriptionMetrics_IgnoredSubscription_RecordsNoMetrics(string subscription)
        {
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts(subscription, active: 5) });

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.ReceivedCalls().Should().BeEmpty();
            await reader.DidNotReceiveWithAnyArgs().PeekOldestMessageEnqueuedTime(default, default);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_NoIgnoredSubscriptionsSetting_RecordsAllSubscriptions()
        {
            settings.IgnoredSubscriptions = null;
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts("audit") });

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.Received(1).RecordActiveMessages(Topic, "audit", 0);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_ActiveMessages_RecordsAgeOfOldestMessage()
        {
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts("wmda", active: 3) });
            reader.PeekOldestMessageEnqueuedTime(Topic, "wmda").Returns(Now.AddHours(-2));

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.Received(1).RecordOldestMessageAge(Topic, "wmda", 7200);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_NoActiveMessages_DoesNotPeek()
        {
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts("wmda", active: 0) });

            await CreateProbe().RecordSubscriptionMetrics();

            await reader.DidNotReceiveWithAnyArgs().PeekOldestMessageEnqueuedTime(default, default);
            metrics.DidNotReceiveWithAnyArgs().RecordOldestMessageAge(default, default, default);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_PeekFindsNoMessage_RecordsNoAge()
        {
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts("wmda", active: 1) });
            reader.PeekOldestMessageEnqueuedTime(Topic, "wmda").Returns((DateTimeOffset?)null);

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.DidNotReceiveWithAnyArgs().RecordOldestMessageAge(default, default, default);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_TimeAfterNow_RecordsZero()
        {
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts("wmda", active: 1, accessedAt: Now.AddSeconds(2)) });
            reader.PeekOldestMessageEnqueuedTime(Topic, "wmda").Returns(Now.AddSeconds(1));

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.Received(1).RecordTimeSinceLastAccess(Topic, "wmda", 0);
            metrics.Received(1).RecordOldestMessageAge(Topic, "wmda", 0);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_ReadingOneTopicFails_LogsWarningAndRecordsOtherTopics()
        {
            reader.GetTopicNames().Returns(new[] { Topic, OtherTopic });
            reader.GetSubscriptionMessageCounts(Topic).Throws(new InvalidOperationException("topic deleted"));
            reader.GetSubscriptionMessageCounts(OtherTopic).Returns(new[] { Counts("matching-algorithm", topic: OtherTopic) });

            await CreateProbe().RecordSubscriptionMetrics();

            logger.Received(1).SendTrace(
                Arg.Is<string>(m => m.Contains(Topic) && m.Contains("topic deleted")),
                LogLevel.Warn,
                Arg.Is<Dictionary<string, string>>(p => p["Topic"] == Topic && !p.ContainsKey("Subscription")));
            metrics.Received(1).RecordActiveMessages(OtherTopic, "matching-algorithm", Arg.Any<long>());
        }

        [Test]
        public async Task RecordSubscriptionMetrics_PeekFails_LogsWarningAndRecordsOtherSubscriptions()
        {
            reader.GetSubscriptionMessageCounts(Topic).Returns(new[] { Counts("wmda", active: 1), Counts("nova", active: 1) });
            reader.PeekOldestMessageEnqueuedTime(Topic, "wmda").Throws(new InvalidOperationException("peek failed"));
            reader.PeekOldestMessageEnqueuedTime(Topic, "nova").Returns(Now.AddSeconds(-10));

            await CreateProbe().RecordSubscriptionMetrics();

            metrics.Received(1).RecordActiveMessages(Topic, "wmda", 1);
            logger.Received(1).SendTrace(
                Arg.Is<string>(m => m.Contains("wmda") && m.Contains("peek failed")),
                LogLevel.Warn,
                Arg.Is<Dictionary<string, string>>(p => p["Topic"] == Topic && p["Subscription"] == "wmda"));
            metrics.Received(1).RecordOldestMessageAge(Topic, "nova", 10);
        }

        [Test]
        public async Task RecordSubscriptionMetrics_ListingTopicsFails_Throws()
        {
            reader.GetTopicNames().Throws(new InvalidOperationException("unauthorised"));

            await FluentActions.Invoking(() => CreateProbe().RecordSubscriptionMetrics())
                .Should().ThrowAsync<InvalidOperationException>();
        }
    }
}

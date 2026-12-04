namespace Atlas.MatchingAlgorithm.Settings
{
    public class DataRefreshSettings
    {
        /// <summary>
        /// When false, automatic running of the data refresh will be disabled
        /// </summary>
        public bool AutoRunDataRefresh { get; set; }
        
        public string ActiveDatabaseSize { get; set; }
        public string DormantDatabaseSize { get; set; }
        public string RefreshDatabaseSize { get; set; }
        
        public int DormantDatabaseAutoPauseTimeout { get; set; }
        public int ActiveDatabaseAutoPauseTimeout { get; set; }
        
        public string DatabaseAName { get; set; }
        public string DatabaseBName { get; set; }
        // ReSharper disable once UnusedMember.Global This property is only used in the Function TimerTrigger binding. Listed here for increased discoverability.
        public string CronTab { get; set; }

        /// <summary>
        /// Being fully Transactional is safer, but noticeably slower, due to limitations of how much we can parallelise.
        /// This is primarily limited by lack of Distributed Transaction support from .NET Core 3. See ATLAS-562.
        /// </summary>
        /// <seealso cref="DonorManagementSettings.OngoingDifferentialDonorUpdatesShouldBeFullyTransactional"/>
        public bool DataRefreshDonorUpdatesShouldBeFullyTransactional { get; set; }

        /// <summary>
        /// Name of topic where validated data refresh requests will be sent.
        /// </summary>
        public string RequestsTopic { get; set; }

        /// <summary>
        /// Name of topic where notifications of job completion (both success and failure) should be sent,
        /// in order to permit the automation of downstream tasks.
        /// Note: This is distinct from the support topics. Messages sent to <see cref="CompletionTopic"/> are designed
        /// to be consumed by automated workflows, whereas messages sent to the support topics are designed to be
        /// read by end-users in the support team.
        /// </summary>
        /// <remarks>
        /// The message model, <see cref="Client.Models.DataRefresh.CompletedDataRefresh"/>, is in the published client models
        /// package, so the message is a public contract. No Atlas production app consumes this topic. In this repository the
        /// consumers are the manual test tools, in Atlas.MatchPrediction.Test.Verification and
        /// Atlas.MatchPrediction.Test.Validation: they wait for this message before they continue. Terraform creates only an
        /// "audit" subscription, so each consumer must add its own subscription.
        ///
        /// A job that <see cref="Services.DataRefresh.IDataRefreshCleanupService"/> closes is marked as failed, but no message
        /// is sent to this topic for it.
        /// </remarks>
        public string CompletionTopic { get; set; }
        public int SendRetryCount { get; set; }
        public int SendRetryCooldownSeconds { get; set; }

        /// <summary>
        /// How long the run-level lease on a data refresh record stays valid without renewal.
        /// Long enough that ordinary GC or CPU contention cannot displace a healthy owner, and short enough that an
        /// owner that has genuinely died does not block the next legitimate run for long.
        /// </summary>
        /// <remarks>
        /// Defaulted here rather than relying on configuration, so that an installation which has not yet had the
        /// corresponding app setting deployed still gets a usable lease rather than one that expires immediately.
        /// </remarks>
        public int LeaseDurationMinutes { get; set; } = 30;

        /// <summary>
        /// How often the invocation holding the lease renews it. Must leave room for several consecutive renewal
        /// failures within one <see cref="LeaseDurationMinutes"/>; see DataRefreshOrchestrator for the exact rule.
        /// </summary>
        /// <inheritdoc cref="LeaseDurationMinutes" path="/remarks"/>
        public int LeaseRenewalIntervalSeconds { get; set; } = 60;

        /// <summary>
        /// How long a refresh record that holds no lease must have shown no sign of life before the watchdog re-requests
        /// it. Must be longer than <see cref="LeaseDurationMinutes"/>; see DataRefreshWatchdog for the exact rule.
        /// </summary>
        /// <remarks>
        /// A record without a lease is either waiting for its request message (a new record, or one whose run failed and
        /// released its lease while Service Bus delivers the request again), or its request message was lost. Only time
        /// tells the two apart, so this is long enough for a request message to arrive.
        ///
        /// A record with a lease uses <see cref="WatchdogLeaseExpiryMarginMinutes"/> instead.
        ///
        /// Defaulted here rather than relying on configuration, for the reason given on <see cref="LeaseDurationMinutes"/>.
        /// </remarks>
        public int WatchdogGraceDurationMinutes { get; set; } = 60;

        /// <summary>
        /// How long after the end of its lease a refresh record that still holds a lease counts as stalled, so that the
        /// watchdog re-requests it. Must be positive.
        /// </summary>
        /// <remarks>
        /// The lease of a running refresh is renewed every <see cref="LeaseRenewalIntervalSeconds"/>, so an ended lease means
        /// that the invocation holding it is gone, for example because its process was stopped. This margin only covers the
        /// difference between the clock of the host that renewed the lease and the clock of the host that runs the watchdog.
        ///
        /// Defaulted here rather than relying on configuration, for the reason given on <see cref="LeaseDurationMinutes"/>.
        /// </remarks>
        public int WatchdogLeaseExpiryMarginMinutes { get; set; } = 5;

        /// <summary>
        /// A crontab determining how often the watchdog sweeps for stalled refresh records. Recovering a record whose
        /// invocation was stopped therefore takes up to <see cref="LeaseDurationMinutes"/> - the lease has to end first -
        /// plus <see cref="WatchdogLeaseExpiryMarginMinutes"/>, plus one sweep interval.
        /// </summary>
        /// <remarks>
        /// Unlike the other lease and watchdog settings, this one cannot be defaulted here: the Functions host reads it
        /// to resolve the TimerTrigger binding. Without the app setting the host still starts and every other function
        /// in the app runs normally - only this one fails to index, and then never fires. A missing value therefore
        /// presents as a healthy app whose stalled refreshes are silently never recovered.
        /// </remarks>
        // ReSharper disable once UnusedMember.Global This property is only used in the Function TimerTrigger binding. Listed here for increased discoverability.
        public string WatchdogCronSchedule { get; set; }
    }
}
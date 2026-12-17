# Support

This README contains useful information for supporting the ATLAS system, and some troubleshooting steps for common problems.

## Notifications 

Two types of notifications are sent from ATLAS, and should be routed to appropriate communication channels as part of ATLAS setup (see the [integration README](README_Integration.md))

- Notifications

These contain potentially useful information, such as details on successful import processes.
 
- Alerts

These contain information that should be actioned - e.g. failures in import processes. 

We recommend routing these to different channels, so that alerts can always be acted upon.

## Service Bus

### Message counts per subscription

Azure Monitor splits the Service Bus message metrics (`ActiveMessages`, `DeadletteredMessages`) by topic only, not by subscription. Most topics have an `audit` subscription that nothing reads, so the active messages of these topics are never 0, and do not show whether an app or a client has stopped reading.

So the timer `RecordServiceBusSubscriptionMetrics` of the Atlas functions app (`<ENV>-ATLAS-FUNCTIONS`) reads the counts of each subscription every 5 minutes (`SERVICE_BUS_MONITORING_CRON_SCHEDULE`), and sends them to Application Insights as metrics, with the dimensions `Topic` and `Subscription`:

| Metric | What it is |
|--------|------------|
| `ServiceBus.ActiveMessages` | Messages waiting to be read. |
| `ServiceBus.DeadLetterMessages` | Messages in the dead-letter queue. |
| `ServiceBus.OldestMessageAgeSeconds` | Age of the oldest message in the subscription, from a peek. Only sent when there are active messages. The message can be one that a reader holds now (locked), a deferred message, or an expired message that Service Bus has not removed yet. |

To find a reader that has stopped, use `ServiceBus.OldestMessageAgeSeconds`: it grows while messages wait. A subscription with no messages sends no age, because a stopped reader is no problem until a message comes. There is no metric for the last read time: the `AccessedAt` time of a subscription does not show when its own reader last read it (on DEV, two subscriptions of one topic had the same `AccessedAt`, to the 100 nanoseconds).

The timer only reads counts and peeks: it never receives, locks or removes a message. It sends no metrics for the subscriptions in `SERVICE_BUS_MONITORING_IGNORED_SUBSCRIPTIONS` (default `audit,debug,local,testing-service,test-reader`), on any topic. If it cannot read one topic or subscription, it logs a Warning trace and goes on with the next one.

The `support` subscriptions of the `notifications` and `alerts` topics are not ignored by default: on DEV, a client outside Atlas reads them. On an environment where nothing reads them, add `support` to `SERVICE_BUS_MONITORING_IGNORED_SUBSCRIPTIONS`.

The timer reads the topics and the counts through Azure Resource Manager, as the identity `<ENV>-atlas-id-functions`. This identity has the Reader role on the namespace. The timer peeks with the read-write connection string (Listen). With these two accesses, the app does not need the Manage right. Each run makes one Azure Resource Manager read for the topic list, and one for each topic. Azure Resource Manager gives each identity a bucket of 250 reads that refills at 25 a second. The timer reads far less than this limit. The Azure SDK retries a throttled read (HTTP 429).

The timer is disabled in `local.settings.template.json` (`AzureWebJobs.RecordServiceBusSubscriptionMetrics.Disabled`). To run it locally:
- Sign in to Azure with an account that has the Reader role on the namespace, for example with `az login`.
- Leave `ServiceBusMonitoring:ManagedIdentityClientId` empty.
- Set `ServiceBusMonitoring:NamespaceResourceId` to the resource id of the namespace.
- Set `ServiceBusMonitoring:PeekConnectionString` to a connection string with the Listen right.
- Set the flag to `false`.


To see the subscriptions with waiting messages:

```kusto
customMetrics
| where timestamp > ago(1h)
| where name == "ServiceBus.ActiveMessages"
| extend Topic = tostring(customDimensions.Topic), Subscription = tostring(customDimensions.Subscription)
| summarize ActiveMessages = max(value) by bin(timestamp, 5m), Topic, Subscription
| where ActiveMessages > 0
| order by timestamp desc
```

Each run sends one value per subscription, so use `max`, not `sum`, in a time bin.


## Haplotype Frequency Upload

### HLA Metadata Dictionary lookup errors

The haplotype frequency set (HFS) import process involves validating and converting the provided HLA data.

> Is lookup failing for the first allele in the file, or import failing with a dictionary error?

If the failed lookup is the first typing listed in the uploaded HFS file, or if the error states "The given key 'A' was not present in the dictionary" (or some other dictionary related error), it is likely that the **HLA Metadata Dictionary** (HMD) has not been generated for the given HLA nomenclature version (or something went wrong during HMD creation). Check the [`nomenclatureVersion` used in the file](/Schemas/HFSetSchema.json#5), and trigger recreation of the HMD using the endpoint [`RefreshHlaMetadataDictionaryToSpecificVersion` on the matching-algorithm functions app](/Atlas.MatchingAlgorithm.Functions/Functions/HlaMetadataDictionaryFunctions.cs#47).

Atlas components have an in-memory cache of the HMD which lasts ~24 hours. Restart the relevant functions app (in the case of HFS import, the match prediction app) to ensure the new version of the HMD is used.

// TODO: #775: Improve error messaging in this scenario

> Is the typing in the HFS a valid allele and also part of a G-Group?

ATLAS only supports haplotype frequency data encoded as G-Groups ("large", e.g., `01:01:01G` or "small", e.g., `01:01g`). The import will fail if the file contains an allele name that is actually part of a wider G group. E.g., if a "large" G group HFS file contains the allele `A*01:01:01:01`, the file will be rejected because the allele is part of `A*01:01:01G`. Another example for "small" G group is the allele `A*43:02N` which should be submitted as the g group named, `43:01`.

In this case, the local function, `TransformHaplotypeFrequencySet`, can be used to correct the HFS. [See this README for further details](/README_ManualTesting.md/#transform-a-haplotype-frequency-set-file-to-findreplace-an-invalid-typing).


### Rolling back an upload

Haplotype Frequency sets are soft-deleted as part of the import process. This means that in the case of an issue with the latest set for a registry/ethnicity, it is possible to 
very quickly roll back to a previous version.

This is not automated - it will require manually changing the SQL database. The active set in question will need to have its `Active` column set to 0, and the desired replacement set to `1`. 
These two steps must happen in order, as only one set can be active (per ethnicity/registry pair) at a time.

After the SQL change, call `POST /api/RefreshActiveHaplotypeFrequencySetCache` on the match prediction functions app (function key needed). It writes the
active sets to the distributed cache, so every app uses the rolled-back set within 1 minute. Without the call, an app can use the replaced set for up to 24 hours.
The call takes 30 seconds or more. If it returns `503`, the distributed cache did not store the sets: call it again later.
See [the active set cache](README_MatchPredictionAlgorithm.md#the-active-set-cache).

Alternatively, an older file can be re-uploaded, which will automatically become active if successful. This does not require database access, but does require access to the upload file
for the desired rollback, and will take longer than the manual SQL approach - especially for large sets (order of minutes). A re-upload needs no call to the
endpoint above: the import writes the distributed cache itself.

### After a restore or a copy of the match prediction database

A restore or a copy of the match prediction database (for example, a copy of LIVE into DEV) changes the active sets without an import. After it, call
`POST /api/RefreshActiveHaplotypeFrequencySetCache` on the match prediction functions app (see [Rolling back an upload](#rolling-back-an-upload)).
Without the call, apps can use the list of active sets of the old database, from the distributed cache, for up to 24 hours. Set ids are SQL identity values,
so an id in that list can belong to a different set in the new database. The frequency sets themselves need no step: their keys in the distributed cache
are content hashes, or have the import time of the set, and each app checks the row of each set that it uses once a minute, and loads a replaced set again (see
[the frequency set cache](README_MatchPredictionAlgorithm.md#the-frequency-set-cache)). The content hashes are in the database, so they need no step either.

### Content hashes of the frequency sets

Sets with the same frequencies share one entry in the caches of the apps, by their content hash (`HaplotypeFrequencySets.ContentHash`): see
[the frequency set cache](README_MatchPredictionAlgorithm.md#the-frequency-set-cache). An import writes the hash of its sets. A set of an import from before
content hashes has no hash: until the backfill writes it, the set has an entry of its own, as before.

**After the release of content hashes (4.2.0), in each installation:** call `POST /api/BackfillHaplotypeFrequencySetContentHashes` on the match
prediction functions app (function key needed). The call starts the backfill in the background of the app, and returns `202` with the counts: `sets`,
`setsWithNoContentHash`, `contentHashesOfActiveSets`, `contentHashes`, and `isRunning`. The backfill reads the frequencies of each set with no hash, the active
sets first, and logs each set (`Content hash of HF set ...`). On a copy of WMDA LIVE (about 19 million rows) it takes about half an hour from a developer
machine, and less from Azure. Call the endpoint again to see the progress: `200` means that every set has a hash. If the app restarts during the backfill, the
backfill stops, and the next call continues it. A call that goes to another instance of the app can start a second backfill there: this costs reads, and does no
harm.

**Do not change the frequencies of a set with SQL.** The content hash of the set would then not match its frequencies, and the apps usually do not see it. An
app reads the frequencies of a content hash from SQL only when the distributed cache does not have them, and the distributed cache keeps them for 30 days. So
all the sets with that hash keep the frequencies from before the change, and usually no error is logged. Only an app that reads the frequencies of the changed
set from SQL logs an error (`HF set {id}: its rows do not have the content hash in its row ...`), and uses them for that set only. Atlas itself never changes
the frequencies of a set: an import makes new sets, and a rollback changes only the `Active` flags. To change frequencies, import a new file.

If the frequencies of a set were changed with SQL, set the `ContentHash` of that set to `NULL`, and call the backfill at once. Until the backfill writes the new
hash, the apps can still give the set its frequencies from before the change. After that, each app loads the new frequencies at its next check of the set (once
a minute).

### Alert: the new active sets are not confirmed in the distributed cache

An import has completed, but its writes of the new list of active sets to the distributed cache (Redis) failed: the 4 writes in the 2 minutes after the import.
Apps can use the replaced sets for up to 24 hours. When the cache is available again, call `POST /api/RefreshActiveHaplotypeFrequencySetCache` (see
[Rolling back an upload](#rolling-back-an-upload)).

### Application Insights events of an upload

The match prediction functions app (`<ENV>-ATLAS-MATCH-PREDICTION-FUNCTION`) sends these custom events for the import of a haplotype frequency set file.

| Event | When | Properties | Metrics |
|---|---|---|---|
| `Haplotype Frequency Set Import Succeeded` | The import stored and activated the new sets. | `FileName`, `TotalImportDurationInMs` (from the upload to the end of the import, as text), `UploadedDateTime`, `ImportedDateTime` | None |
| `HF set import failed` | The import of the file failed. | `FileName`, `UploadedDateTime` (when the upload has a time), `FailureType` | None |

The times have the format `MM/dd/yyyy HH:mm:ss UTC`, for example `12/11/2026 14:30:45 UTC`. With the file name, the upload time identifies one upload: a
later upload can have the same file name.

| `FailureType` | Cause |
|---|---|
| `EmptyFile` | `EmptyHaplotypeFileException`: the file has no contents or no haplotypes. |
| `MalformedFile` | `MalformedHaplotypeFileException`: the file failed the validation of its contents, for example a frequency of 0. |
| `HaplotypeFormat` | `HaplotypeFormatException`: the JSON of the file does not have the schema of a frequency set file. |
| `DuplicateHaplotypes` | `DuplicateHaplotypeImportException`: the file has the same haplotype more than once. |
| `HlaMetadataDictionary` | `HlaMetadataDictionaryException`: see [HLA Metadata Dictionary lookup errors](#hla-metadata-dictionary-lookup-errors). |
| `Error` | Any other exception, or a delivery that stopped before or outside the import. The import message went to the dead-letter queue (see below). |

When the import sends the failed event, and when not:

- For the first five failure types, the import sends the event once. It also sends a Warn trace and a Medium alert, which have the message of the
  exception. The message of the upload then completes, and Service Bus does not deliver it again.
- For any other exception in the import, each failed delivery sends the exception, with the property `FileName`, to the `exceptions` table, and the High
  alert "Haplotype Frequency Set Import Failure". It sends no event. A delivery can also stop before or outside the import, for example on the blob binding or
  a function timeout. Such a delivery sends no alert, and no exception with the `FileName`. Service Bus then delivers the message again, up to 10 deliveries.
  After the last delivery, the message goes to the dead-letter queue of the subscription `haplotype-frequency-import`. The function
  `ImportHaplotypeFrequencySetDeadLetterQueueListener` reads it, sends one `HF set import failed` event with `FailureType` = `Error`, and completes it. So the
  message leaves the dead-letter queue, and the dead-letter count of the subscription is normally 0. Messages that stay in the dead-letter queue show that
  the listener does not run: look at its invocations and errors in Application Insights. To import the file again, upload it again. The `Error` event has no
  exception type: see the `exceptions` rows with the same `FileName`. If there are none, look at the failed invocations of `ImportHaplotypeFrequencySet`.
- The alert [the new active sets are not confirmed in the distributed cache](#alert-the-new-active-sets-are-not-confirmed-in-the-distributed-cache) sends no
  failed event: the import completed, its sets are active, and it sent its success event.
- The success event has the `Info` level. The failed event has the `Warn` level. Each event also has the property `LogLevel`. When
  `ApplicationInsights:LogLevel` of the match prediction functions app is above `Info`, the app does not send the success event. Above `Warn`, it does not
  send the failed event either.
- Sampling does not drop the events. The events have no patient information, and never the message of an exception.

The failed uploads:

```kusto
customEvents
| where timestamp > ago(30d)
| where name == "HF set import failed"
| project timestamp,
    FileName = tostring(customDimensions.FileName),
    UploadedDateTime = tostring(customDimensions.UploadedDateTime),
    FailureType = tostring(customDimensions.FailureType)
| order by timestamp desc
```


## Data Refresh 

### Manual Trigger

Atlas can be configured to automatically re-run the data refresh process as soon as it detects a new HLA nomenclature version. There are some cases when it may be preferable to run the job manually: 

(a) If the same nomenclature version is re-uploaded to the source, e.g. to fix any errors
(b) If this installation of Atlas has opted to disable the auto-run refresh - in this case manual will be the only way to trigger this job
    - An example reason to maintain manual control would be to ensure that haplotype frequency nomenclature and matching nomenclature are updated simultaneously
    
To manually trigger the Job, call the `SubmitDataRefreshRequestManual` HTTP Azure function, on the Data Refresh Functions App (`DATA-REFRESH-FUNCTION`).
Configuration options are available as per the model `DataRefreshRequest`

### In the case of the refresh job server dying

The data refresh function is set up such that if it *fails* for any reason, the algorithm/infrastructure will be left in a reasonable state.

If, however, the server were to stop mid-job, automatic teardown would not be applied - in particular, the database would be left at a more expensive tier than is required. We can describe such a refresh as "stalled"

(The reasons for this include: a release of ATLAS, a manual restart of the service running the refresh, Azure dropping the worker running the refresh e.g. due to a power failure, or unavoidable maintenance.)

In this case there are two options:

#### (a) Continued Refresh

Refresh requests are managed via the service-bus topic: `data-refresh-requests`.
The automatic replay of a live message - or the manual replay of a dead-lettered message - will lead to the continuation of an incomplete job.

Check Application Insights for continuation progress or exceptions.

If request replay fails and Application Insights shows the exception: "Exception while executing function: RunDataRefresh [...] There is no record of an initiated job. Please submit a new data refresh request.",
then find the record for your data refresh attempt with the shared db table, `[MatchingAlgorithmPersistent].[DataRefreshHistory]` and set value of `[RefreshLastContinuedUtc]` to `NULL`.
This will allow the job to continue from where it left off.

##### HLA nomenclature version and HLA Metadata Dictionary snapshot

Each run records two values in `[MatchingAlgorithmPersistent].[DataRefreshHistory]`:

- `HlaNomenclatureVersion`: the HLA nomenclature version of the run. It is read from WMDA once, and recorded before
  the HLA Metadata Dictionary is recreated.
- `HlaMetadataDictionarySnapshotUtc`: the time, in UTC, that identifies the HLA Metadata Dictionary tables the run
  created. Every table of the run ends its name with this time, in the format `yyyyMMddHHmmssfff`. It is recorded when
  the `MetadataDictionaryRefresh` stage completes. It is empty for runs from before this value was recorded.

A continued run keeps both values. It does not read the version from WMDA again, even if WMDA has a newer version.
If the run stopped while the dictionary was being recreated, the next attempt recreates it again under the recorded
version, and records the snapshot of that last recreation.

##### Stale leases, and how they clear themselves

Only one invocation may process a refresh record at a time, enforced by a lease held on the record. A replayed
message is refused while that lease is held, and completes without running any stage.

**When the Functions host stops cleanly** (for example a restart of the app, or a restart because the worker ran out
of memory), the invocation gets a cancellation. It then:

1. shortens its lease to two renewal intervals (`2 x DataRefresh:LeaseRenewalIntervalSeconds`, 2 minutes by default),
2. stops the run at the next batch boundary, leaving the record open,
3. releases the lease, if the run stops before the process does,
4. fails, so that Service Bus delivers the request again.

The new delivery claims the record and continues from the last completed stage. If the lease is still the short
lease of the stopped invocation, the new delivery waits until it ends (2 minutes at most) and tries once more. If
the stopped invocation is still running then, and still renews its short lease, the new delivery fails with
`DataRefreshShortLeaseStillHeldException`, and Service Bus delivers the request again. So the
refresh continues within a few minutes of the restart. The trace "The Functions host is shutting down" shows when this
happened.

**When the process is killed without warning**, the lease is not shortened or released. It stays valid for up to
`DataRefresh:LeaseDurationMinutes` (30 by default) after the last renewal.

**This recovers on its own, and normally needs no intervention.** The `RecoverStalledDataRefreshes` timer
function sweeps for open records that have stalled, and publishes a fresh request for each:

- a record with a lease that ended more than `DataRefresh:WatchdogLeaseExpiryMarginMinutes` (5 by default) ago;
- a record with no lease that has shown no sign of life for `DataRefresh:WatchdogGraceDurationMinutes` (60 by default).

Whichever invocation then claims the record resumes it from its last completed stage. At the default settings a
record abandoned by a dead worker is picked back up within roughly 35 to 50 minutes of its last lease renewal: the
30 minute lease, plus the 5 minute margin, plus up to one sweep interval (`DataRefresh:WatchdogCronSchedule`, every
15 minutes by default).

It also covers the two cases a redelivery cannot. A replay refused by the lease is *consumed* - completed, not
dead-lettered - so there may be nothing left to replay; and a request message can be lost before it is ever
delivered. The first leaves a lease that ends, and the second no lease, so the sweep finds both.

Each recovery logs an Application Insights **event** named `Data refresh stall auto-recovered`, carrying the
record id. Nothing else emits it, so it is worth alerting on: a record recovered repeatedly is failing for some
reason the retry cannot fix, and wants investigating rather than leaving to the sweep.

##### Intervening before the watchdog does

Only needed if you cannot wait out the grace period, or if the watchdog itself is not running. To check the
latter, look at the `RecoverStalledDataRefreshes` function's own invocation and exception telemetry in
Application Insights. Do not go by the recovery event above: it fires only when a stall is actually found, so
its absence is the ordinary healthy state and says nothing about whether the sweep is running.

Publish a request to the `data-refresh-requests` topic yourself:

```json
{ "DataRefreshRecordId": <record id> }
```

The job then continues from its last completed stage, unlike (b), which marks the record failed so that the
next refresh starts from scratch.

If the record still holds a live lease, that request will be refused, and - **only if you are certain the
original process is gone** - the lease has to be cleared first:

```sql
UPDATE [MatchingAlgorithmPersistent].[DataRefreshHistory]
SET LeaseOwner = NULL, LeaseExpiresUtc = NULL
WHERE Id = <record id>
```

Clearing a live lease lets two refreshes run against one record and the same transient database, each
independently deciding which stages to skip.

Note that clearing the lease alone does not hand the record to the watchdog any sooner: the sweep also requires
the record to have been idle for the whole grace period, measured from `RefreshLastContinuedUtc`. Publishing the
request is what recovers it immediately.

#### (b) Manual cleanup
 
If you prefer not to continue a refresh, any live request messages must be purged from the `data-refresh` subscription of the `data-refresh-requests` topic, and teardown performed.
Teardown can either be done entirely manually, or the `RunDataRefreshCleanup` function (on the Data Refresh Functions App) can be run, which performs the described steps.
 
If a refresh stalls locally, you can likely ignore the infrastructure part of this checklist.

- Azure Infrastructure
  - **URGENT** - if the database was scaled up to the refresh level, it will need to be manually scaled back down. This should be done as soon as possible, as the refresh size is likely to have very high operating costs
  - The Donor Import functions may need to be turned back on
  - This is encapsulated within the "RunDataRefreshCleanup" function - which can be triggered rather than manually changing infrastructure if preferred
- Search Algorithm Database
  - The transient database should be mostly safe to ignore - live searches will not move to the database that failed the refresh, and beginning a new refresh will wipe the data to begin again
  - Indexes may need manually adding to the hla tables, if the job crashed between dropping indexes and recreating, it may fail on future runs until they are re-added
  - The latest entry in the `DataRefreshHistory` table will not be marked as complete, and no future refresh jobs will run. It should be manually marked as failed, and an end date added.
    - If the `RunDataRefreshCleanup` function was used for infrastructure cleanup, this will have been covered by that function
  - The donor genotype precomputation run of the record must be cancelled, so that the workers stop.
    - `RunDataRefreshCleanup` does this. If you clean up by hand, use the SQL in [When the refresh fails](#when-the-refresh-fails).
- A refresh that is [paused for a manual decision](#the-paused-data-refresh)
  - `RunDataRefreshCleanup` also closes a paused record as failed, cancels its run, and clears its pause and its pending
    decision. As for any record, it sends no failure alert and no `CompletedDataRefresh` message. To close a paused
    refresh with these messages, send the `Fail` decision instead.

### Donor genotype precomputation (stage 65)

Stage 65 stores the imputed genotype sets of all donors. It sends the work to the precomputation workers, and waits
until they have done it. On a full donor set, the stage can run for many hours. For how the stage works and its
settings, see [the Matching Algorithm README](README_MatchingAlgorithm.md#donor-genotype-precomputation-data-refresh-stage-65).

When `DonorGenotypePrecomputation:Enabled` is `false`, the stage does no work. It logs `DATA REFRESH: Stage
DonorGenotypePrecomputation is turned off`, and `DonorGenotypePrecomputationCompleted` gets a value at once. No
worker runs, and no alert of this section is sent.

#### Normal progress

- The stage, the timers and the workers log to Application Insights with the prefix `DONOR GENOTYPE PRECOMPUTATION:`.
- After the build, one trace gives the count of donors, groups and batches, and the time of each build step.
- While the stage waits, it logs the count of batches in each status every `PollIntervalSeconds`, for example
  `1200 of 4000 batches done`. This count must go up.
- The workers send metrics for each batch: `DonorGenotypePrecomputation.BatchDurationMs`,
  `DonorGenotypePrecomputation.BatchComputedGroupCount` and `DonorGenotypePrecomputation.BatchFrequencySetCount`
  (`customMetrics | where name startswith "DonorGenotypePrecomputation."`).
- The number of worker replicas follows the count of messages on the `precomputation-worker` subscription.
- When the stage is complete, the column `DonorGenotypePrecomputationCompleted` of the refresh record gets a value.

#### Alert: "Data refresh donor genotype precomputation has stalled"

High priority. No batch has finished for `StallAlertMinutes`, and the data refresh still waits. The stage sends one
alert for each stall. When a batch finishes again, it logs `Batches of run ... finish again`.

Do these checks:

1. Make sure that the workers run. Look at the replicas of the worker Container App and at their logs. A worker starts
   also when no refresh record is open. For each message, it reads the record that the message names. If it cannot
   read the persistent database, it abandons the message and logs `could not be finished`.
2. Look at the `precomputation-worker` subscription:
   - Messages wait, but no worker takes them: the problem is in the workers.
   - No message waits, and batches stay `Requested`: the messages are lost. See [A lost message](#a-lost-message).
3. Look at the dead-letter queue of the subscription. See [The dead-letter queue](#the-dead-letter-queue).
4. Make sure that the timer functions of the Data Refresh app run: `FinaliseCompletedPrecomputationRuns`,
   `MarkAbandonedPrecomputationBatches` and `RequeueFailedPrecomputationBatches`. Look at their invocations in
   Application Insights. If every batch is `ResultsReceived` or `PermanentlyFailed`, but the run is still `Running`,
   the finalise timer does not run.
5. Batches that stay `InProgress`: a worker that stopped keeps its batch until the lease expires
   (`PrecomputeWorker:BatchLeaseMinutes`, 60 by default). Then the timers send the batch again.

Use the [SQL for support](#sql-for-support) to see the batches.

#### Alert: "Data refresh donor genotype precomputation failed for N donor(s)"

Medium priority. The run is complete, and some donors have no stored genotype set for one or more combinations of
loci. The failed donors are at or below the threshold (`DataRefresh:Precompute:MaxFailedDonorFraction`). **The data
refresh continued.** The alert gives the counts, the threshold, and up to 10 sample errors: the first failure of each
different message.

Above the threshold, the refresh does not continue. It pauses, and sends the high-priority alert of
[The paused data refresh](#the-paused-data-refresh) instead.

Read the sample errors. Usual causes:

- An HLA typing that the HLA Metadata Dictionary does not accept. Stage 50 usually reports the same donors in its own
  failed-donors alert.
- No haplotype frequency set for the registry and ethnicity, and no global set.
- An outage that lasted for all the retries of a batch. These batches are `PermanentlyFailed`.

The stage removes the groups and their donors (the staging data) after it sends this alert. So the failed groups and
the failed donors of the [SQL for support](#sql-for-support) are available only while the stage runs. After that, find
the donors that have no stored set with the last query of that section. A paused refresh keeps its staging data until
the decision.

The refresh does not compute these donors again. An update of a donor computes its sets again, and so does the next
full data refresh.

#### The paused data refresh

##### Alert: "Data refresh paused: donor genotype precomputation failed for N donor(s)"

High priority. More donors failed in stage 65 than `DataRefresh:Precompute:MaxFailedDonorFraction` allows (0.001 by
default). The refresh does not continue, and it is not closed. It waits for your decision. There is no time limit.

When the refresh pauses, it does these steps:

1. It keeps the run, the batches and the staging data. Stage 65 is not marked as complete.
2. It starts to scale the dormant database down to the dormant size, and sends this alert. The alert says if Azure
   refused to start the scale-down. Then you must scale the database down by hand. The teardown failure alert also
   comes.
3. It waits until the scale-down has ended. On a full database, this can take a long time.
4. It sets `AwaitingManualDecisionSinceUtc` on the record, and releases the lease, in one update. From then on, the
   endpoint accepts a decision.

The alert gives the counts, the threshold, the manual retries of the run so far, and up to 10 sample errors. Read the
sample errors, and use the [SQL for support](#sql-for-support) to find the cause. The staging data stays while the
record is paused, so the queries of the failed groups and the failed donors work.

##### Choose a decision

| Decision | Use it when | What happens |
|---|---|---|
| `Complete` | You accept the failures. | The refresh resumes, and marks stage 65 as complete. It does not scale the database up. Stages 70 and 80 run, the database is swapped, and the `CompletedDataRefresh` message goes out. The failed donors have no stored genotype set until they are updated, or until the next full refresh. The staging data is removed after stage 80, before the swap. |
| `RetryFailedBatches` | You fixed the cause, for example a missing haplotype frequency set, or an outage. | The refresh resumes. Stage 30 scales the database up. Stage 65 resets the permanently failed batches and the batches with failed groups, and sends only these batches again. Then the refresh continues, or pauses again if too many donors fail again ("paused again"). |
| `Fail` | You do not want this refresh. | The record is closed as failed. Then the failure alert and a `CompletedDataRefresh` message (not successful) go out, and the run is cancelled. There is no swap. You can request a new refresh. |

##### Send the decision

Call the `ResolvePausedDataRefresh` function of the Data Refresh Functions App (`DATA-REFRESH-FUNCTION`) with a
function key. `DecidedBy` is optional. It goes into the `SupportComments` of the record, and into the telemetry event.

```bash
curl -X POST "https://<data refresh function app>.azurewebsites.net/api/ResolvePausedDataRefresh?code=<function key>" \
  -H "Content-Type: application/json" \
  -d '{ "DataRefreshRecordId": 123, "Decision": "RetryFailedBatches", "DecidedBy": "J. Smith" }'
```

| Response | Meaning |
|---|---|
| 200 | The decision is taken. The body says what happens next. |
| 400 | The body is not valid. `Decision` must be `Complete`, `RetryFailedBatches` or `Fail`. |
| 404 | There is no record with this id. |
| 409 | Nothing changed. The record is closed, has a decision already, or is not paused. After the paused alert, the record is not paused until the scale-down has ended: try again later. |
| 500 | `Complete` or `RetryFailedBatches`: the decision is recorded, but the refresh request was not published. **Do not send the decision again.** The watchdog requests the refresh, within about 75 minutes at the default settings. To resume at once, publish the request yourself, as in [Intervening before the watchdog does](#intervening-before-the-watchdog-does). |

A `Fail` call can take about a minute. The record is closed at once, but then the call removes the staging data from the
dormant database, which can be auto-paused and must resume first. If the database does not resume in time, the call
still returns 200, and the next refresh removes the staging data.

Each decision appends one line to `SupportComments`, for example
`2026-10-08 14:05:12Z Manual decision: RetryFailedBatches (by J. Smith).`

##### While the record is paused

- No invocation can claim the record. A redelivered or replayed request completes, and does nothing.
- The watchdog does not request the record again. At each sweep, it logs one warning for each paused record:
  `Data refresh record <id> is paused for a manual decision since ...`. You can use this trace for a log alert rule.
- A new refresh request is refused, also with `ForceDataRefresh`. The error names the paused record and the endpoint.
- The precomputation timers do not read the run, so the dormant database can auto-pause.
- Donor updates for the paused database stay on its subscription. Stage 80 applies them after the decision. A long
  pause makes stage 80 longer.
- The workers have no messages, so the worker Container App scales to zero.
- `RunDataRefreshCleanup` closes the paused record as failed. See [(b) Manual cleanup](#b-manual-cleanup).

Application Insights events: `Data refresh paused for a manual decision`, `Data refresh paused again for a manual
decision`, `Data refresh manual decision taken`, and `Data refresh resumed after a manual decision`
(`customEvents | where name startswith "Data refresh"`). Sampling does not drop these events.

If the invocation stops during the scale-down, the record is not paused yet. The watchdog resumes it when the lease
has expired and the grace period has passed (about 95 minutes at the default settings). Stage 30 scales the database up
again, stage 65 reports again, and the pause starts again, with a second alert.

```sql
-- Persistent database: the paused records, and the records with a decision that the refresh has not applied yet.
SELECT Id, [Database], AwaitingManualDecisionSinceUtc, PendingManualDecision, LeaseOwner, LeaseExpiresUtc, SupportComments
FROM [MatchingAlgorithmPersistent].[DataRefreshHistory]
WHERE RefreshEndUtc IS NULL
  AND (AwaitingManualDecisionSinceUtc IS NOT NULL OR PendingManualDecision IS NOT NULL)
```

#### SQL for support

Run the persistent database query first. Run the other queries on the transient database of the refresh record: the
`Database` column gives `DatabaseA` or `DatabaseB`.

```sql
-- Persistent database: the open refresh record, the stages that it has completed, and its manual decision state.
SELECT Id, [Database], HlaNomenclatureVersion, RefreshRequestedUtc, RefreshLastContinuedUtc,
       IndexRecreationCompleted, DonorGenotypePrecomputationCompleted, DatabaseScalingTearDownCompleted,
       AwaitingManualDecisionSinceUtc, PendingManualDecision
FROM [MatchingAlgorithmPersistent].[DataRefreshHistory]
WHERE RefreshEndUtc IS NULL
```

```sql
-- The run of the record. The stage still waits while the record is open, DonorGenotypePrecomputationCompleted is
-- NULL, and the run is Building or Running. Building: the build runs. Running: the workers compute the batches.
SELECT Id, Status, TotalDonorCount, TotalGroupCount, TotalBatchCount, GroupsPerBatch, CreatedUtc, StatusDateUtc, CompletedUtc
FROM DonorGenotypePrecomputationRuns
WHERE DataRefreshRecordId = <record id>
```

```sql
-- The batches in each status.
SELECT Status, COUNT(*) AS Batches, SUM(FailedGroupCount) AS FailedGroups, MIN(StatusDateUtc) AS OldestStatusDateUtc
FROM DonorGenotypePrecomputationBatches
WHERE RunId = <run id>
GROUP BY Status
```

```sql
-- The batches that failed, or that have failed groups. FailureException has the full error.
SELECT Id, BatchNumber, Status, RetryCount, FailedGroupCount, FailureMessage, LeaseExpiresUtc, DispatchedUtc, StatusDateUtc
FROM DonorGenotypePrecomputationBatches
WHERE RunId = <run id>
  AND (Status IN ('Failed', 'Abandoned', 'PermanentlyFailed') OR FailedGroupCount > 0)
ORDER BY Id
```

```sql
-- The failed groups of the batches with results. RepresentativeDonorId is the DonorId of the donor that the worker used.
SELECT b.Id AS BatchId, g.Id AS GroupId, g.AllowedLociKey, g.RepresentativeDonorId, g.DonorCount, g.FailureMessage
FROM DonorGenotypePrecomputationBatches b
INNER JOIN DonorGenotypePrecomputationGroups g ON g.Id BETWEEN b.FirstGroupId AND b.LastGroupId
WHERE b.RunId = <run id>
  AND b.Status = 'ResultsReceived'
  AND b.FailedGroupCount > 0
  AND g.RunId = <run id>
  AND g.SubjectGenotypeSetValueId IS NULL
```

```sql
-- The failed donors, against the threshold. This is the count of the failure alert: all the donors of a permanently
-- failed batch, and the donors of the failed groups of a batch with results. Each donor counts one time.
WITH FailedGroups AS (
    SELECT g.Id AS GroupId
    FROM DonorGenotypePrecomputationBatches b
    INNER JOIN DonorGenotypePrecomputationGroups g ON g.Id BETWEEN b.FirstGroupId AND b.LastGroupId
    WHERE b.RunId = <run id>
      AND g.RunId = <run id>
      AND (b.Status = 'PermanentlyFailed'
           OR (b.Status = 'ResultsReceived' AND b.FailedGroupCount > 0 AND g.SubjectGenotypeSetValueId IS NULL))
),
FailedDonors AS (
    SELECT COUNT(DISTINCT gd.DonorId) AS FailedDonorCount
    FROM FailedGroups fg
    INNER JOIN DonorGenotypePrecomputationGroupDonors gd ON gd.GroupId = fg.GroupId
)
SELECT fd.FailedDonorCount, r.TotalDonorCount,
       CAST(fd.FailedDonorCount AS float) / NULLIF(r.TotalDonorCount, 0) AS FailedDonorFraction
FROM DonorGenotypePrecomputationRuns r
CROSS JOIN FailedDonors fd
WHERE r.Id = <run id>
```

After the stage, the staging tables are truncated, so no table shows which donors failed. Use the count in the
completion log of the stage, or in the failure alert. Do not look for donors with fewer than four rows in
`DonorSubjectGenotypeSets`: a donor has no row, by design, for each combination of loci at which its typing is
unambiguous at small g group (ATL-478). A donor that is unambiguous at all five loci is unambiguous at every
combination, so it has no rows at all. SQL cannot tell these donors from failed ones, because the rule needs the HLA
Metadata Dictionary. To check single donors, call the debug endpoint `POST debug/precompute/genotypeSets/compute` of
the Data Refresh app with their `ExternalDonorCodes` and `CompareWithStored`: a donor with no row by design gets
`NotStoredUnambiguous`, and a missing row gets `NoStoredRow` (see
[the Match Prediction README](README_MatchPredictionAlgorithm.md#parity-check-comparewithstored)). The check reads the
stored value by its key, as search does, and not the donor's rows in `DonorSubjectGenotypeSets` (ATL-424). A donor that
failed in the stage still gets `Match` when a value with its key exists, for example from another donor with the same
typing and frequency set, and search then uses that value too. So `NoStoredRow` shows the donors that have no stored
value for search, not all the donors that failed in the stage.

#### A lost message

A batch is `Requested` when its message is on the topic. No timer moves a `Requested` batch, so a batch whose message
is gone stops the stage. The stall alert then tells you.

A message is lost when all of these are true:

- Batches of the run stay `Requested`.
- The active message count of the `precomputation-worker` subscription is 0. (The count includes the messages that a
  worker holds.)
- The dead-letter queue of the subscription is empty.

Then mark these batches as abandoned. The requeue timer sends each batch again, or marks it as permanently failed when
it has no retries left.

```sql
-- Transient database of the refresh record.
UPDATE DonorGenotypePrecomputationBatches
SET Status = 'Abandoned', FailureMessage = 'The message was lost. Abandoned by support.', StatusDateUtc = SYSUTCDATETIME()
WHERE RunId = <run id> AND Status = 'Requested'
```

#### The dead-letter queue

The `AbandonDeadLetteredPrecomputationBatches` function of the Data Refresh app reads the dead-letter queue of the
`precomputation-worker` subscription. For each message, it marks the batch as abandoned, and the requeue timer sends
the batch again. So the dead-letter queue is normally empty.

- A message that names no batch is removed, and the function logs the error
  `A dead-lettered batch message names no batch`. That batch stays `Requested`: see [A lost message](#a-lost-message).
- Messages that stay in the dead-letter queue show that the function does not run. Look at its invocations and errors
  in Application Insights.

#### When the refresh fails

When the refresh fails, it closes its record, then cancels the precomputation run (status `Cancelled`) and removes the
staging data. The workers skip the messages that are left on the subscription, because their record is closed.
`RunDataRefreshCleanup` does the same for each record that it closes.

- A temporary database error while the stage waits does not stop the stage. The stage logs the warning
  `could not read run`, and reads the run again at the next poll. When the polls fail for
  `DataRefresh:Precompute:StallAlertMinutes`, the stage fails.
- After a SQL error, the refresh is not closed. The refresh scales the database down to the dormant size, and Service
  Bus delivers the refresh request again. Stage 30 then scales the database up, and stage 65 continues its run. While
  the database scales, batches can fail. The requeue timer sends them again.
- If the cancel fails, the Data Refresh app logs the error `could not be cancelled`. The workers still skip the
  messages of the closed record: only the batches that they took before it closed can finish. Cancel the run by hand,
  so that its status is correct, and remove the staging data. Do this on the transient database of the record:

```sql
UPDATE DonorGenotypePrecomputationRuns
SET Status = 'Cancelled', StatusDateUtc = SYSUTCDATETIME()
WHERE DataRefreshRecordId = <record id> AND Status IN ('Building', 'Running');

TRUNCATE TABLE DonorGenotypePrecomputationGroupDonors;
TRUNCATE TABLE DonorGenotypePrecomputationGroups;
```

A cancelled run cannot continue. Request a new data refresh. Its data deletion stage removes all the precomputation
tables of the database.

#### When the refresh invocation ends during stage 65

The `functionTimeout` of the Data Refresh app (`host.json`) is 2 days, for the whole refresh. A release, a restart or a
platform event can also end the invocation. Stage 65 can continue after this:

1. The lease of the record expires, and the watchdog requests the refresh again. See
   [Stale leases, and how they clear themselves](#stale-leases-and-how-they-clear-themselves). This takes about 90 to
   105 minutes.
2. Stage 30 runs again. The database is still at the refresh size, so it does not change.
3. Stage 65 continues from its run. It does not build again. It sends the pending batches, and waits again.

The workers and the timers continue while no invocation runs, so little work is lost.

### Application Insights events

The data refresh sends these custom events to Application Insights (`customEvents | where name startswith "Data refresh"`).
Sampling does not drop them. They have no patient information.

| Event | When | Properties | Metrics |
|---|---|---|---|
| `Data refresh stage started` | An attempt starts to run a stage, from scratch or as a continuation. | `DataRefreshRecordId`, `Stage`, `ExecutionMode` (`FromScratch` or `Continuation`) | None |
| `Data refresh stage completed` | The completion of the stage is written to the record. | The same as `Data refresh stage started`. After a `Complete` decision: `DataRefreshRecordId`, `Stage` and `ManualDecision` instead. | `DurationMs`: the time of this attempt's run of the stage. None after a `Complete` decision. |
| `Data refresh completed` | The record is closed, as successful or as failed. | `DataRefreshRecordId`, `Success` (`true` or `false`), `TargetDatabase` (`A` or `B`), `HlaNomenclatureVersion`, and for a failed refresh `FailureType`, `ExceptionType` and `InnerExceptionType` | `DurationMs`: from the request of the refresh to its end |

When the data refresh sends the events, and when not:

- A stage that an earlier attempt completed, and that this attempt skips, sends no event.
- The `MetadataDictionaryRefresh` stage includes the read of the HLA nomenclature version from WMDA.
- A stage that does not complete sends no `Data refresh stage completed` event: a stage that fails, a run that stops
  (a host shutdown or a lost lease), and stage 65 when it pauses for a manual decision. When
  `DonorGenotypePrecomputation:Enabled` is `false`, stage 65 completes at once, and sends both events.
- So a stage with `Data refresh stage started` and no `Data refresh stage completed` is not always running. It stopped
  when the same record has a later `Data refresh stage started`, `Data refresh paused for a manual decision`,
  `Data refresh paused again for a manual decision` or `Data refresh completed` event: a next attempt started, the
  refresh paused, or the record is closed. With no later event, the stage is running, or its attempt stopped and the
  next attempt has not started yet. Show such a stage as "in progress or stopped".
- The `Complete` decision marks stage 65 as complete. The attempt that applies it sends `Data refresh stage completed`
  for stage 65, with the property `ManualDecision` = `Complete`, and with no `ExecutionMode` and no `DurationMs`: no
  attempt ran the stage to its end. Then it skips the stage.
- The duration of a stage is the time of this attempt only. For a stage with the `ExecutionMode` `Continuation`, it does
  not include the earlier attempts. The record does not keep the start time of a stage.
- The `ExecutionMode` `Continuation` means only that an earlier attempt completed the previous stage, and not this one.
  It does not mean that the stage goes on from where the earlier attempt stopped:
  - `DonorHlaProcessing` goes on from the last donor that an earlier attempt processed.
  - `DonorGenotypePrecomputation` (stage 65) goes on from its run, in both modes.
  - `DonorImport` deletes all the donors and imports them all again. Its `DurationMs` is the time of a full import.
  - The other stages run again in full.
- The duration of the refresh goes from `RefreshRequestedUtc` to `RefreshEndUtc` of the record. It includes all the
  attempts and the pauses.
- Each closed record normally has one `Data refresh completed` event. A cleanup in the short time between the end of a
  run and the close of its record can give the record a second event. So, for the result of a record, use its last
  event. An attempt that stops and continues later sends none: a host shutdown, a SQL error (the request is delivered
  again), a lost lease, or a pause.
- A failed refresh has no `HlaNomenclatureVersion` when it failed before it read the version.
- The stage events and the event of a successful refresh have the `Info` level. The event of a failed refresh has the
  `Warn` level. Each event also has the property `LogLevel`. When `ApplicationInsights:LogLevel` of the Data Refresh app
  is above `Info`, the app does not send the stage events and the event of a successful refresh. Above `Warn`, it does
  not send the event of a failed refresh either.

| `FailureType` | What closed the record |
|---|---|
| `Error` | The refresh failed with an exception. `ExceptionType` has the name of the exception type, for example `InvalidOperationException`. When the exception wraps another exception, `InnerExceptionType` has the name of the type of the innermost one, which is usually the cause. For example, the `DonorImport` stage wraps each failure in a `DonorImportHttpException`. The event does not have the message or the stack trace: see the trace `Data Refresh Failed`, which has the exception text. |
| `ManualDecision` | The `Fail` decision for a paused refresh. See [The paused data refresh](#the-paused-data-refresh). |
| `Cleanup` | `RunDataRefreshCleanup`, or the cleanup after a request goes to the dead-letter queue. See [(b) Manual cleanup](#b-manual-cleanup). |

The last successful data refresh:

```kusto
customEvents
| where name == "Data refresh completed"
| where tostring(customDimensions.Success) == "true"
| top 1 by timestamp desc
| project timestamp,
    DataRefreshRecordId = tostring(customDimensions.DataRefreshRecordId),
    TargetDatabase = tostring(customDimensions.TargetDatabase),
    HlaNomenclatureVersion = tostring(customDimensions.HlaNomenclatureVersion),
    DurationHours = todouble(customMeasurements.DurationMs) / 3600000
```


## Deployed version and release markers

Use these to see if a problem started after a release, and which Atlas version an environment runs.

### Deployed version

The telemetry of every app and worker has the Atlas version in `application_Version`, for example `4.2.0`. The build reads it
from `version.json`. Before 4.2.0, `application_Version` did not have the Atlas version. Most functions apps had `1.0.0.0`. The
public API had the version of its project with a fourth part, for example `4.1.0.0`. The two Container Apps workers had a .NET
version from their container image, for example `10.0.15`.

Each environment has its own Application Insights resource, `<ENV>-ATLAS`. So a query on that resource gives the versions of
that environment.

Rows that the Functions host sends have no version. These are all `requests`, and the traces and exceptions that the host logs
for a function call. The Atlas code runs in a separate worker process, and it cannot change these rows.

The version of each app now:

```kusto
union traces, dependencies, customEvents, exceptions
| where timestamp > ago(1d) and isnotempty(application_Version)
| summarize arg_max(timestamp, application_Version) by cloud_RoleName
| project cloud_RoleName, application_Version, lastSeen = timestamp
```

An app that sent no rows in the time range does not show. For an app that runs only at times, use a longer time range, for
example `ago(30d)`. The donor genotype precomputation worker runs only during a data refresh.

When each version ran, for each app:

```kusto
union traces, dependencies, customEvents, exceptions
| where timestamp > ago(7d) and isnotempty(application_Version)
| summarize firstSeen = min(timestamp), lastSeen = max(timestamp) by cloud_RoleName, application_Version
```

Failed requests, with the version of their function call. The version comes from the rows that the Atlas code of the same app
sent with the same `operation_Id`. One operation can go through more than one app, so the query also matches on
`cloud_RoleName`. The version is empty when the Atlas code of the app sent nothing in that call.

```kusto
requests
| where timestamp > ago(1d) and success == false
| join kind=leftouter (
    union traces, dependencies, exceptions
    | where timestamp > ago(1d) and isnotempty(application_Version)
    | summarize atlasVersion = take_any(application_Version) by operation_Id, cloud_RoleName
  ) on operation_Id, cloud_RoleName
| project timestamp, cloud_RoleName, name, resultCode, atlasVersion
```

### Release markers

In each stage of a release, the App Service deploy tasks create a `Deployment` annotation for each functions app. The name of
the annotation is `Atlas Release - Release-<n>`. Its properties include `Label`, `BuildNumber`, `SourceBranch` and
`ReleaseEnvironmentName`. A failed deployment also creates a marker: `Label` is `Success`, or `Error` when the deployment of
that app failed. The annotations show on the charts of Application Insights.

The Container Apps get their image from Terraform, earlier in the same release. They get no annotation of their own.

To list the annotations:

```bash
az rest --method get --uri "https://management.azure.com/subscriptions/<subscription>/resourceGroups/<resource group>/providers/Microsoft.Insights/components/<ENV>-ATLAS/Annotations?api-version=2015-05-01&start=<from>&end=<to>"
```

The annotations do not have the Atlas version. The version of a release is the `application_Version` of the rows after its
markers.


## Atlas data state

The data refresh, the MAC import and the haplotype frequency set import keep their results only in SQL and Table Storage.
Application Insights keeps logs for a limited time, so the log of the last refresh or import can be gone. So the timer
`RecordAtlasDataState` of the Atlas functions app (`<ENV>-ATLAS-FUNCTIONS`) sends the custom event `Atlas data state` every
hour (`ATLAS_DATA_STATE_CRON_SCHEDULE`, default `0 0 * * * *`, app setting `AtlasDataState:CronSchedule`), with these
properties:

| Property | What it is |
|----------|------------|
| `ActiveDatabase` | The transient matching database that search reads: `A` or `B`. It is the `Database` of the last successful data refresh record. After a hot swap, the latest event can show the old database until the next run of the timer (one hour with the default schedule). |
| `DataRefreshRecordId` | The `Id` of that record in `[MatchingAlgorithmPersistent].[DataRefreshHistory]`. |
| `HlaNomenclatureVersion` | The HLA nomenclature version of that record: the version that search uses, for example `3640`. Each haplotype frequency set has its own version, which the event does not include. |
| `LastSuccessfulDataRefreshUtc` | The `RefreshEndUtc` of that record: the time of the hot swap. |
| `LatestPublishedHlaNomenclatureVersion` | The latest stable IMGT/HLA version, for example `3650`. The app reads it from the file `Allelelist_history.txt` (about 29 MB) at `HlaMetadataDictionary:HlaNomenclatureSourceUrl`, as the data refresh does. Each instance of the app keeps the value for up to one day, so it downloads the file about once a day, and a new version can show up to one day late. If the read fails, the app logs the exception as a Warning, and sends the event without this property. |
| `LastSuccessfulMacImportUtc` | The end of the last successful MAC import, also of an import that found no new MACs. It is the `Timestamp` of the row `Metadata/LastSuccessfulImport` in the MAC table (`AtlasMultipleAlleleCodes`). The import writes this row at the end of each successful run. If this write fails, the import logs the exception and does not fail, because the MACs are already stored: the value then stays at an earlier run until the next successful run. |
| `LastHaplotypeFrequencySetImportUtc` | The latest `DateTimeAdded` of the active haplotype frequency sets: the start of the import of the newest set in use. A failed import leaves an inactive set, and does not change this value. A rollback with SQL can move it back to an older set. |

The times are in UTC, in the ISO 8601 round-trip format, for example `2026-12-10T14:00:00.1234567Z`.

The event leaves out each value that does not exist:

- With no successful data refresh: the four values of the refresh record, and `LatestPublishedHlaNomenclatureVersion`. The app reads the latest version through the HLA Metadata Dictionary of the active version, and there is no active version before the first successful refresh. This occurs only on a new installation.
- Before the first successful MAC import after the release of 4.2.0: `LastSuccessfulMacImportUtc`.
- With no active haplotype frequency set: `LastHaplotypeFrequencySetImportUtc`.

If the app cannot read the persistent database, the match prediction database or the MAC table, the run fails, and the app
sends no event for that hour. The function logs the exception. The next run tries again.

The event has no patient information. Sampling does not drop the event. The app sends the event at the `Info` level, so an app
whose `ApplicationInsights:LogLevel` is above `Info` sends no event.

The timer also runs locally. It reads the local SQL Server and Azurite, and it downloads `Allelelist_history.txt` from
`HlaMetadataDictionary:HlaNomenclatureSourceUrl`.

The latest event:

```kusto
customEvents
| where timestamp > ago(1d)
| where name == "Atlas data state"
| top 1 by timestamp desc
| project timestamp,
    ActiveDatabase = tostring(customDimensions.ActiveDatabase),
    DataRefreshRecordId = tostring(customDimensions.DataRefreshRecordId),
    HlaNomenclatureVersion = tostring(customDimensions.HlaNomenclatureVersion),
    LastSuccessfulDataRefreshUtc = todatetime(customDimensions.LastSuccessfulDataRefreshUtc),
    LatestPublishedHlaNomenclatureVersion = tostring(customDimensions.LatestPublishedHlaNomenclatureVersion),
    LastSuccessfulMacImportUtc = todatetime(customDimensions.LastSuccessfulMacImportUtc),
    LastHaplotypeFrequencySetImportUtc = todatetime(customDimensions.LastHaplotypeFrequencySetImportUtc)
```

To compare the event with the stores:

```sql
-- Persistent database: ActiveDatabase, DataRefreshRecordId, HlaNomenclatureVersion and LastSuccessfulDataRefreshUtc.
SELECT TOP 1 Id, [Database], HlaNomenclatureVersion, RefreshEndUtc
FROM [MatchingAlgorithmPersistent].[DataRefreshHistory]
WHERE WasSuccessful = 1 AND RefreshEndUtc IS NOT NULL
ORDER BY RefreshEndUtc DESC
```

```sql
-- Match prediction database: LastHaplotypeFrequencySetImportUtc. The value can have an offset; the event gives it in UTC.
SELECT MAX(DateTimeAdded) FROM [MatchPrediction].[HaplotypeFrequencySets] WHERE Active = 1
```

For `LastSuccessfulMacImportUtc`, open the `AtlasMultipleAlleleCodes` table, for example with Azure Storage Explorer, and read
the `Timestamp` of the row with `PartitionKey` `Metadata` and `RowKey` `LastSuccessfulImport`. Do not use the row
`Metadata/LastImported`: it changes only when the import stores new MACs.


## Search

### Search error - "donor id not found"

The matching algorithm uses internal donor ids for search, and will look up external donor codes on completion of a search request. It assumes that all donors matched will be present in the master Atlas donor store.

If this assumption is broken, an exception will be thrown and the search will fail. (This will manifest as a `KeyNotFoundException` in [SearchService.cs](Atlas.MatchingAlgorithm/Services/Search/SearchService.cs)) 

There is an edge case in which this situation is possible - if a donor is removed from the Atlas system, and shows up in a search result set before the matching algorithm has applied the deletion to its donor store - 
this window is configurable, but expected to be in the order of a low number of minutes.

Automatic retry logic should take care of this edge case, but if a search repeatedly fails with such an error:

- If the search was very quick, wait a few minutes to give the matching donor processor a chance to apply the deletion
- If the issue still persists, it implies that the master donor store and the matching store have drifted out of sync. This is not expected and will require investigation.

### Searches not returning results

Searches should post a notification to the `search-results-ready` topic - either for success, containing information about the results, or notifying of an algorithm failure. 

If no notification is received, either: 

- The search is still running

Check the `matching-results-ready` topic's `audit` subscription to see if the matching component finished - matching is expected to be much quicker than match prediction.

Query application insights for logs relating to the search request in question - both Matching and Match Prediction log a customDimension `SearchRequestId` to quickly identify all logs for a given search.
If logs are still actively being written, the search is likely just a very long-running one.

- The search failed, but no notification was received

In theory this is not possible, but it could happen due to either a bug in ATLAS, or a failure in the Azure infrastructure running the application. 
 
Check the Application Insights logs for the search request id, looking out for any `Exceptions` in particular. 

### Matching Algorithm running out of memory

For particularly large searches, some test cases have caused OOM exceptions on deployed hardware. If this happens, first determine whether the solution has been configured appropriately on your 
environment - if it is still deemed to have too high memory usage, development investigation may be needed. The configuration options that affect memory usage are: 

- Service plan
    - The smallest available elastic service plan is an EP1 elastic plan. This should be enough for most search use cases, but if other configuration options lead to high memory usage, scaling up to a higher 
    plan is an easy step to take to prevent OOM errors.
- Number of allowed invocations per instance
    - As the elastic plan scales out to multiple instances, each instance will be allowed more memory as per the service plan (and charged accordingly), so this is not a concern for memory
    - Each instance has a certain number of allowed concurrent processes - the more parallel searches per instance, the higher the memory usage.
    - This can be configured in [the relevant host.json](Atlas.MatchingAlgorithm.Functions/host.json)
- The matching batch size
    - This determines the size of batches used internally in the matching process. Broadly speaking, a higher batch size leads to faster searches, but higher memory usage
    
Testing on a search with ~20,000 donor results (on a dataset of ~30M donors) indicates that, with a batch size of 250,000, a single search uses a peak of *roughly* 1.2GB. Of this, ~400Mb are used for cached reference data, 
and will therefore be a constant baseline rather than scaling with concurrent searches. This test case is expected to be a reasonable "worst-case" scenario for memory usage, in the a 30M donor test environment.   

### Matching requests appear to not be processing

The matching algorithm has a high SQL timeout, as it's expected that expensive searches under high load can take a while to run.

In the case of some transient database failures, connections will not be closed, and this timeout will be hit before the search fails. (One example of this is if the provisioned database is too small for the concurrent searches
run on it. If this is the case, either the provisioned database must be increased in processing power, or the number of concurrent searches should be reduced - [see settings above for how to change this](#matching-algorithm-running-out-of-memory))
 
This problem may manifest itself as follows:

- A single search appears to have hung and is not read from the matching queue
    - This will be the case if Atlas was not running at capacity when the transient failure occured.
    - Without manual changes, the search will restart after the SQL timeout expires (approx. one hour)
    - To expedite this, restart the matching algorithm function
- No searches are read from the matching queue
    - This will be the case if Atlas was running at capacity when the transient failure occured.
    - Without manual changes, no searches will be processed until the SQL timeout expires (approx. one hour)
    - To expedite this, restart the matching algorithm function

### Search is not completing

If a search has not yet returned results after a reasonable period of time, there are some steps that can be taken to track this "missing" search:

* Matching Algorithm
  * Is the search still ongoing in the matching algorithm? 
    * Check the `matching-requests` topic, in the `matching-algorithm` subscription. There are three possible states for your search: 
      * (i) Still processing: the message initiating your search request is still in the subscription. This indicates matching is still ongoing for your searches. 
        * All searches are expected to run in a low number of minutes - if it has been significantly longer than that, you may be running on a database tier that is too low for your data volume. 
      * (ii) Dead lettered: the message will be found in the dead letter queue. This means the search failed x times, where x is the retry count (default is 10 attempts). 
        * You should be able to identify the failure reason from the matching results message if present, and AI logs if not.
      * (iii) Complete: the message is no longer in the subscription, nor the dead-letter queue. 
  * Was the request scheduled for match prediction? 
    * Check the `matching-results-ready` topic, in the `audit` subscription.
    * If your search is not in this subscription, it was never queued for match prediction - and thus is not ever expected to have results in the `search-results-ready` topic / `atlas-search-results` blob container. 
    * For searches run without match prediction, the matching results are expected to be used directly - i.e. the `matching-results-ready` topic / `matching-algorith-results` blob container.
  * Is the request still scheduled for match prediction orchestration? 
    * If your search is still in the `matching-results-ready` topic's `match-prediction-orchestration` subscription, this implies that the `Atlas` functions app is failing to initiate match prediction
    * Note that messages leaving this subscription do *NOT* indicate that they have completed match prediction - just that match prediction has begun
  * Is match prediction still ongoing?
    * We have a few options available to help track match prediction:
      * Durable Functions Storage
        * Match Prediction horizontal scaling is managed by the Azure Durable Functions framework - we can look at the azure storage account used to drive this process, but cannot guarantee that this structure will stay the same with future updates
          * In the `<env>atlasdurablefunc` storage account: 
            * `AzureFunctionsHubInstances` will contain a row per orchestrator function, with a `RunTimeStatus` - this status can be used to identify orchestrator functions that are still in progress
            * In the `atlasfunctionshub-workitems` queue, any items in this queue indicate work is still being performed by durable functions
      * Results Files
        * Each donor will have a unique match prediction output, written to `<env>atlasstorage/match-prediction-results`. 
        * The matching algorithm output message will contain a number of donors matched in the search
        * You can compare the number of donors expected to be returned, to the number of results files in the folder for your search request
        * If the number of results files is increasing over time, this indicates match prediction is still ongoing
      * AI Logs
        * Match prediction will log, as `traces`, multiple stages of the process, in addition to the trace logs written by the functions framework itself
    * If it appears that the match prediction functions app is continuously starting batches of donors, but never finishing them, it is possible that the functions app is running on a service plan without enough memory to handle the prediction work (this will be 
    more likely in scenarios with very ambiguous patients/donors, or if the match prediction _batch size_ or _number of concurrent activity functions per instance_ are set too high.)
      * If you're seeing such behaviour, try: 
        * (a) reducing the number of concurrent activity functions
        * (b) increasing the amount of memory available by scaling up the app service plan

### Replaying a dead-lettered match prediction batch

A search is split into match prediction batches. Each batch is a message on the `parallel-match-prediction-requests`
topic, in the `match-prediction` subscription, and a row in `[MatchPrediction].[ParallelMatchPredictionBatches]`.
Service Bus delivers a batch that fails again, up to the max delivery count of the subscription (10 by default). After
the last failed delivery:
- the message is in the dead-letter queue of the subscription;
- the batch row is `Failed`, with the error in `FailureMessage` and `FailureException`;
- once every other batch of the run has an outcome, the consumer gets a failure notification
  (`StageReached = MatchPredictionBatchProcessing`, `WillRetry = false`).

A failed batch takes no later result (ATL-546): a late success, for example from a worker that lost its message lock,
would be a second notification for the same search. So before you replay the message, set the batch back to `Requested`.
`@BatchId` is the `BatchId` in the body of the message.

```sql
DECLARE @BatchId int = <BatchId>;

UPDATE [MatchPrediction].[ParallelMatchPredictionBatches]
SET BatchStatus = 'Requested',
    BatchStatusDate = SYSUTCDATETIME(),
    ResultReceivedTimeUtc = NULL,
    FailureMessage = NULL,
    FailureException = NULL
WHERE Id = @BatchId AND BatchStatus = 'Failed';
```

If the statement updates no row, read the `BatchStatus` of the batch:
- `ResultsReceived`: the batch has a result, so there is nothing to replay. Remove the message from the dead-letter queue.
- `Requested` or `Abandoned`: no failure was recorded, for example because the worker could not send it. The run is
  abandoned after `AtlasFunction:Orchestration:AbandonBatchAfterMinutes`, with a failure notification. You can replay
  the message without the statement.

Then resubmit the message from the dead-letter queue to the topic, for example with Service Bus Explorer.
- If the batch works, and every other batch of the run has a result, the finaliser sends a success notification. The
  consumer gets it after the earlier failure notification for the same search.
- If the batch fails on every delivery again, the message is dead-lettered again and the batch is `Failed` again. No
  new notification is sent.

### Repeat search or rerun probabilities differ from the original search

Match prediction can read precomputed (stored) donor genotype sets, or compute every donor live. The Atlas Public API
chooses the method once for each search, when it accepts the search (ATL-535). So a search and a later search on the
same patient can use different methods:
- A repeat search is a new search for the Public API. Its method is chosen again, from the switch
  (`AtlasFunction:Search:DefaultUsePrecomputedGenotypeSets`) and the share
  (`AtlasFunction:Search:UsePrecomputedGenotypeSetsRequestPercentage`). It does not reuse the method of the original
  search.
- A rerun with `Atlas.Utilities.RerunFailedSearches` is computed live. The utility clears the stored value, and the
  rerun does not pass through the Public API. The exception is a repeat search that failed after it changed its stored
  result set: the utility reruns only its match prediction, which keeps the method chosen for the repeat search (see
  [below](#rerunning-a-repeat-search-that-failed-after-matching)).

The stored sets should be the same as the live sets, but the probabilities can differ slightly, for this reason
alone. To see the method of a search, read `IsPrecomputedMatchPrediction` in `[SearchTracking].[SearchRequestMatchPredictions]`
(`NULL` for searches from before 4.1), or the `Precomputed genotype sets method chosen` event in Application Insights.
See [the Match Prediction README](README_MatchPredictionAlgorithm.md#switching-it-on-and-off).

### Rerunning a repeat search that failed after matching

When the matching of a repeat search is complete, the repeat search sends its matching results notification. Then, in one
transaction, it changes the stored result set of the original search and writes its row in
`[RepeatSearch].[RepeatSearchHistoryRecords]`. If match prediction fails after that, the consumer gets a failure for the
repeat search, but the stored set has already changed.

A delivery of a repeat search request whose repeat search id has a history row sends no results. It logs the warning
"Repeat search id: ... is already recorded ...". Running the repeat search again would compare with the changed set, so
the removed donors would be missing from its results. So only the match prediction of such a repeat search must be run
again, on the results that its matching already uploaded.

`Atlas.Utilities.RerunFailedSearches` does this for you. For each failed repeat search, it checks
`[RepeatSearch].[RepeatSearchHistoryRecords]` (setting `Rerun:RepeatSearchConnectionString`):
- No history row: it sends the request again, and prints "re-submitting repeat ...: request sent again".
- A history row: it does not send the request. It finds the matching results notification of the repeat search in the
  `audit` subscription of `repeat-search-matching-results-ready` and sends a copy to the topic, with
  `SearchRequest.ParallelMatchPrediction` set to the `--forced-parallel` value. It prints "... matching results
  notification ... sent again ...". Match prediction runs again on the results that the matching of the repeat search
  uploaded, and the consumer gets the results after the earlier failure notification.
- A history row, but the notification is no longer in `audit`: it sends nothing, and prints "SKIPPED repeat ...". This
  repeat search cannot be rerun automatically. Tell the consumer that the repeat search failed and will not send results.
  To get a complete list of donors, the consumer must start a new search, not a new repeat search: a repeat search
  returns only the changes since the stored set, and the stored set already has the changes of the failed repeat search.
  So a new repeat search would not list the donors that the failed repeat search removed.

At the end it prints how many repeat searches had their request sent again, their notification sent again, or were
skipped.

The manual steps below do the same as the utility for one repeat search, with one difference: a copy that is sent
unchanged keeps the `SearchRequest.ParallelMatchPrediction` value of the first run, and match prediction chooses its path
from this value. Use the steps when you cannot run the utility. The `audit` subscription keeps messages for a limited time
only, so if the utility skipped the repeat search, these steps will not find the notification either:
1. Check that the repeat search has a history row:
   ```sql
   SELECT * FROM [RepeatSearch].[RepeatSearchHistoryRecords] WHERE RepeatSearchRequestId = '<repeat search id>';
   ```
2. In the `audit` subscription of the `repeat-search-matching-results-ready` topic, find the matching results
   notification of the repeat search: the message with the application properties `RepeatSearchRequestId` = the repeat
   search id and `WasSuccessful` = `true`. The `audit` subscription keeps messages for a limited time only.
3. Send a copy of the message to the `repeat-search-matching-results-ready` topic, for example with Service Bus Explorer.
   Match prediction runs again with the first results, and the consumer gets the results after the earlier failure
   notification.

### Storing the results of an expired search again

The retention job (`DeleteExpiredResultSets`, see [README_Configuration](README_Configuration.md#search-results)) deletes
the donor codes of a set that was not used for `RepeatSearch:ResultsRetentionDays`. Then it marks the set `Expired`
(`Status` = `3`) in `[RepeatSearch].[CanonicalResultSets]`. The row stays, so that a repeat search of the original search
fails at once as expired. A store of the results of an `Expired` or `Deleting` set does not store them again: it logs the
warning "The stored results of search ... have expired ..." and completes the message. So a replay of the store message
alone does not bring the results back.

To store the results again, you need a copy of the matching results notification of the original search, and the
matching results files that it names must still be in blob storage. A copy can be in:
- the dead-letter queue of the `repeat-search` subscription of `matching-results-ready`, when each delivery of the store
  failed. The set then stays `InProgress`, and the job expires it as an abandoned store when it is not used for the
  retention period. A dead-letter queue keeps its messages until they are removed.
- the `audit` subscription of `matching-results-ready`: the message with the application properties `SearchRequestId` =
  the search id and `WasSuccessful` = `true`. This subscription keeps messages for 14 days only, so it has no copy for a
  set that the job expired with a retention of 14 days or more.

If there is no copy, the results cannot be stored again, and the consumer must run a new search. This is also true for
a set that the job expired by mistake, for example after a wrong retention value, or for a set that the migration of
`LastUsedAt` dated too early (see the 4.2.0 entries of the [changelog](/Atlas.Functions.PublicApi/CHANGELOG_Atlas.md)).

With a copy, store the results again:
1. Correct the cause first, for example the retention value. Else the next run of the job expires the set again.
2. Do the next steps only when no run of the job is in progress: a run can still delete donor codes of a `Deleting` set.
   A run sends the custom event `Expired repeat search result sets deleted` to Application Insights when it ends.
3. Set the set back to `InProgress`, last used now. Do this before you send the copy: a store of an `Expired` or
   `Deleting` set completes the message and does nothing, so a copy from the dead-letter queue is then used up.
   ```sql
   UPDATE [RepeatSearch].[CanonicalResultSets]
   SET Status = 0, LastUsedAt = SYSDATETIMEOFFSET()
   WHERE OriginalSearchRequestId = '<search id>' AND Status IN (2, 3);
   ```
   This also covers a set that stays `Deleting` after step 1: the job continues such a set only while it was last used
   before the cut-off. Until the results are stored again, a repeat search of this search waits, as for a search that is
   not stored yet.
4. Send the copy to the `matching-results-ready` topic, for example with Service Bus Explorer. The `repeat-search`
   subscription then takes the set over, as for a store that did not finish: it deletes the donor codes that are left,
   and stores all of them again.

The subscriptions of `matching-results-ready` have no filters, so each of them gets the copy. The
`match-prediction-orchestration` subscription then runs match prediction of the original search again, and the consumer
gets the search results of the original search a second time. Tell the consumer before you send the copy.

### Search logs

[Log files](/Atlas.Client.Models/Search/Results/SearchLogs.cs) named `{search-request-id}-log.json` are uploaded to `matching-algorithm-results` and `atlas-search-results` containers. 

## MACs

### New MAC is showing as unrecognised

MACs are imported nightly - if a search is run for a brand new MAC less than a day after it was published, the MAC store will not be up to date, and a lookup error will occur. 

If MAC lookup fails:

- If the MAC is not valid
   
The exception is expected.

- If the MAC is valid, and <24 hours old

The MAC has not yet been imported. Manually trigger an early MAC import, or wait 24 hours.

(To manually trigger an import, call the `ManuallyImportMacs` function - either from a REST client of your choice, including the function key from Azure as an authorisation header, or directly from the Azure Portal's "Funtions" view, which allows you to execute individual functions directly from the portal)

If this happens frequently, consider increasing the frequency of the MAC import.

- If the MAC is valid, and >24 hours old

Check the MAC store in Azure storage, to see if it has been imported. 

If not, the import may be failing - check the Atlas Functions app logs in Azure Portal / Application Insights

### MAC Import is failing

Check exception details from the MAC import jon in AI. 

If the error mentions "The specified entity already exists." - check the following data in the `<env>atlasstorage/AtlasMultipleAlleleCodes` table in Azure Table Storage: 

(a) Record with `Partition=Metadata` and `Row=LastImported` - this is the logged last imported MAC
(b) Query the same table to see if this is correct - use the partition key of the length of the last seen MAC, and a >= operator to see if any later MACs exist. 

If the MAC import catastrophically fails between inserting new MACs and updating the "last seen" MAC (e.g. due to a platform failure), these can stray out of sync. 

In this case, identify the *actual* last imported MAC manually, and update the "LastUpdated" row to be correct. From this point onwards the import job should work as expected. 

A failure of the import after the re-sync of the metadata also sends the High alert "MAC Import failed" and the exception, as each other failure does. Before 4.2.0, it sent neither.

### Application Insights event of the MAC import

Each run of the MAC import (the timer `ImportMacs` or `ManuallyImportMacs` of the Atlas functions app, `<ENV>-ATLAS-FUNCTIONS`) sends the custom event
`MAC import completed` at its end.

| When | Properties | Metrics |
|---|---|---|
| The import stored the new MACs, also when there were no new MACs. | `Success` = `true` | `AddedMacCount`: the number of new MACs that the import gave to the insert, 0 when there were none. `DurationMs`: from the start of the import to its end. |
| The import failed. | `Success` = `false`, `FailureType`, `ExceptionType`, and `InnerExceptionType` when the exception wraps another exception | `DurationMs`: from the start of the import to its failure. |

| `FailureType` | The step that failed |
|---|---|
| `MacFile` | The download, the unzip or the parse of the NMDP MAC file (`MacDictionary:Download:MacSourceUrl`). For example, a download that fails after its retries gives `ExceptionType` `HttpRequestException`. |
| `Storage` | A read or a write of the MAC table (`AtlasMultipleAlleleCodes`): the read of the last stored MAC, or the insert of the new MACs. |

- `ExceptionType` has the name of the exception type, for example `HttpRequestException`. `InnerExceptionType` has the name of the type of the innermost exception, which is usually the cause. The event does not have the message or the stack trace: see the exception in the `exceptions` table, which has the same `operation_Id`.
- After a re-sync of the metadata (see [MAC Import is failing](#mac-import-is-failing)), `AddedMacCount` is the number of MACs of the second fetch. It does not include the MACs that the failed first insert stored before its failed batch.
- A failure to write the time of the successful import (the row `Metadata/LastSuccessfulImport`) does not fail the import. The event then has `Success` = `true`.
- The event of a successful import has the `Info` level. The event of a failed import has the `Warn` level. Each event also has the property `LogLevel`. When `ApplicationInsights:LogLevel` of the Atlas functions app is above `Info`, the app does not send the event of a successful import. Above `Warn`, it does not send the event of a failed import either.
- Sampling does not drop the event. The event has no patient information.
- Application Insights keeps the events for a limited time. For the last successful import after that time, see `LastSuccessfulMacImportUtc` in [Atlas data state](#atlas-data-state).

The last successful MAC import:

```kusto
customEvents
| where name == "MAC import completed"
| where tostring(customDimensions.Success) == "true"
| top 1 by timestamp desc
| project timestamp,
    AddedMacCount = toint(customMeasurements.AddedMacCount),
    DurationMs = todouble(customMeasurements.DurationMs)
```

The failed MAC imports:

```kusto
customEvents
| where timestamp > ago(30d)
| where name == "MAC import completed"
| where tostring(customDimensions.Success) == "false"
| project timestamp,
    FailureType = tostring(customDimensions.FailureType),
    ExceptionType = tostring(customDimensions.ExceptionType),
    InnerExceptionType = tostring(customDimensions.InnerExceptionType),
    DurationMs = todouble(customMeasurements.DurationMs)
| order by timestamp desc
```

## Donor Import

### Donors are failed to import

All donors that didn't pass validation are logged not only to AI, but also to a database table where could be queried ([see donor import README](/README_DonorImport.md/#file-validation)).

### Searchable donor count per registry

A wrong donor file can remove many donors of a registry, and the import still succeeds. To see such a drop, the timer `RecordSearchableDonorCounts` of the donor import functions app (`<ENV>-ATLAS-DONOR-IMPORT-FUNCTION`) counts the donors in the donor store every hour (`DONOR_IMPORT_SEARCHABLE_DONOR_COUNT_CRONTAB`, default `0 0 * * * *`), and sends the counts to Application Insights as the metric `SearchableDonorCount`, with the dimensions `RegistryCode` and `DonorType` (`Adult` or `Cord`).

Every donor in the donor store is searchable: a deleted donor is removed from the store. The count is of the donor store, not of the matching algorithm database: a donor whose update the matching algorithm has not applied yet (or could not apply, see [below](#re-publish-failed-updated-searchable-donors-messages)) is counted. A donor with no registry code is counted under `(none)`: the import file schema allows a null `donPool`.

A registry or donor type that loses all its donors still gets a count: 0. The count query only returns the registries and donor types that have donors, so each run stores the counts it sent in the table `Donors.SearchableDonorCounts` of the donor import database. The next run sends 0 for each stored registry and donor type that the query no longer returns, and keeps sending 0 on later runs. Zeros are only sent after a successful count, so a failed or missed run sends nothing, and does not look like a lost registry. Zeros start with the second run after the release: the first run has no stored counts.

The metric sends no donor details: only registry codes, donor types and counts. Each run also sends the custom event `Searchable donor counts recorded`, with:

| Property | What it is |
|----------|------------|
| `RecordedPairs` | Registry and donor type pairs whose count was sent, zeros included. |
| `ZeroCountPairs` | Pairs sent as 0, because they had donors before and have none now. |
| `NotRecordedPairs` | Pairs whose count could not be sent. |
| `RecordedDonors` | Total of the counts that were sent. |
| `QueryMilliseconds` | Time of the count query. |

The metric takes up to 2000 registry codes. If a count cannot be sent, the event is `Searchable donor counts partly recorded` (Warning), with the pairs in `NotRecorded`, and the metric `SearchableDonorCount.NotRecorded` (sent each run, normally 0) shows the number of pairs.

The query reads the index on `(RegistryCode, DonorType, LastUpdated)` of the `Donors` table, in its order, so it needs no sort, but it reads every row of the index: its time grows with the number of donors. If it costs too much on a large donor store, run it less often with `DONOR_IMPORT_SEARCHABLE_DONOR_COUNT_CRONTAB`.

To see the counts of each registry:

```kusto
customMetrics
| where timestamp > ago(7d)
| where name == "SearchableDonorCount"
| extend RegistryCode = tostring(customDimensions.RegistryCode), DonorType = tostring(customDimensions.DonorType)
| summarize Donors = max(value) by bin(timestamp, 1h), RegistryCode, DonorType
| order by RegistryCode asc, DonorType asc, timestamp asc
```

Each run sends one value per registry and donor type, so use `max`, not `sum`, in a time bin.

### Re-publish failed `updated-searchable-donors` messages
After completion of donor import, any detected donor changes are published as messages to the `updated-searchable-donors` topic, for consumption by the matching algorithm donor management functions.
They process the updates in batches and apply them to the active matching algorothm database, so that the changes will be visible to search requests.

Sometimes an update may fail to be applied when it should have been.
A real world example: the donor HLA contains a very new MAC which has not yet made it to the MAC dictionary, resulting in a HLA expansion failure.
In such a case, after updating the MAC dictionary, invoke the http endpoint `ManuallyPublishDonorUpdatesByDonorId` on `<ENV>-ATLAS-DONOR-IMPORT-FUNCTION` with the Atlas donor ID in the request body (wrap one or more IDs in an `int[]`).
This will re-publish an update for the affected donor.

Note, this function publishes a brand new update message containing the latest data held for the donor, as the data within the original failed update may be out of date.
If the donor has been deleted from the donor store since the original update failure, then the new message will reflect that to ensure the donor is no longer searchable.
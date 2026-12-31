# Changelog
Changelog for Atlas as a product: it will cover functional and algorithmic changes that affect Atlas as a whole.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Product version is represented by the version tag of the `Functions.PublicApi` project.
The project version will be appropriately incremented with each change to the product and the nature of the changes logged below.

## Contents
- [Feature Flags](#feature-flags)
- [Version Logs](#version-logs)

## Feature Flags
Feature flags permit greater control over the release of new features (see this [ADR](/ArchitecturalDecisionRecord/Phase2/009-Feature_Flags.md) for more background). FFs are managed within Azure using an App Configuration resource (`[ENV]-ATLAS-APP-CONFIGURATION`). This section of the changelog documents feature flags, their state within an Atlas version (new (`N`), removed (`R`), or inherited from previous version (`P`)), and the ticket that describes their eventual removal ("retirement plan").

### 2.1.0
|State|Name|Component|Description|Retirement Plan|
|-----|----|---------|-----------|---------------|
|**R**|useDonorInfoStoredInMatchingAlgorithmDb|Matching Algorithm| IMPORTANT: Donor metadata will now _only_ be read from the matching db, instead of from the donor store, during the matching phase of search. |#1067|

### 1.6.0

|State|Name|Component|Description|Retirement Plan|
|-----|----|---------|-----------|---------------|
|N|useDonorInfoStoredInMatchingAlgorithmDb|Matching Algorithm|Enables reading of donor metadata from the matching db (instead of from the donor store) during the matching phase of search.|#1067|

## Version Logs

**Key** (in use from v1.6.0 onwards)
* E - Enhancement, i.e., new feature or extension of existing feature
* BF - Bug Fix
* BREAKING - Breaking change at the API level
* FBC - Functionally Breaking Change, i.e., significant change to the behaviour of an existing feature but the API remains unchanged

### 4.3.0

#### Scoring
* FBC: Each Matching Algorithm and Repeat Search app process reads the grade and confidence weightings (`MatchingAlgorithmPersistent.GradeWeightings` and `ConfidenceWeightings`) once, and keeps them. Before, each search and each scoring request read them from SQL. Ranking results do not change.
  * **Deployment step:** if you change a weight with SQL, restart the Matching Algorithm and Repeat Search functions apps afterwards. Until they restart, they rank with the old weights, and two instances can rank with different weights. Before this version, the next search used the new weight.
* E: The HLA Metadata Dictionary converts the scoring data of each table row once, and keeps it on the row in the whole-table cache. All cache entries that use a row (MACs, allele strings and other names) share these objects, when the whole table is in the cache. Before, each cache miss converted the JSON of all rows of the name again. Each MAC or allele-string entry kept its own copy of every allele. Now a MAC or allele-string entry keeps only its distinct P groups, G groups and serologies. A cache miss on rows that were used before is faster. The shared objects live as long as the whole-table cache of their version. The scoring info types now copy their collections into read-only collections. Lookup results, grades, confidences and ranking do not change. See the [HLA Metadata Dictionary README](/README_HlaMetadataDictionary.md#caching).
* E: Batch scoring (`ScoreBatch`) finds the result of each donor with a dictionary lookup. Before, it searched the whole list of results for each donor. The time of this step grew with the square of the batch size (894 ms for 5,000 donors). Results do not change.
* E: A search scores each distinct donor typing once, and reuses the result for the other donors with that typing. Search results do not change. Repeat Search gets the same change.

#### Match Prediction
* FBC: Precomputed donor genotype sets are now the default method of match prediction. The default of the Public API switch `AtlasFunction:Search:DefaultUsePrecomputedGenotypeSets` (Terraform variable `DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS`) changes from `false` to `true`, and the canary share is removed: the setting `AtlasFunction:Search:UsePrecomputedGenotypeSetsRequestPercentage` and the Terraform variable `USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE`. A search or a repeat search that leaves `UsePrecomputedGenotypeSets` empty now takes the value of the switch, with no random choice. The switch stays as the kill switch: with `false`, every such search is computed live. A value set on the request is still kept. See the [Match Prediction README](/README_MatchPredictionAlgorithm.md#switching-it-on-and-off).
  * **Deployment step:** where `MATCHING_DONOR_GENOTYPE_PRECOMPUTATION_ENABLED` is `false`, set `DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS` to `false` before you release this version. Without it, the Terraform validation fails.
  * **Deployment step:** before you release this version, read the switch and the share of each other environment. Where the switch is not set, or the share is below `100`, some or all searches are computed live now. After this release, all of them use precomputed sets, unless the switch is set to `false`.
  * **Deployment step:** remove the value of `USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE` from your release when you stop releasing earlier versions. This version does not declare the variable: Terraform ignores a `TF_VAR_` environment variable for it, and gives a warning for a value in a `.tfvars` file, but stops with an error for a value given with `-var`. Earlier versions still use it: where the switch is `true`, an earlier version released without it gets the default `0`, so all its searches are computed live.
* BREAKING: Parallel match prediction, which runs the batches in the match prediction worker (Container App), is now the only path. The sequential path, which ran them in the Atlas functions app, is removed, with everything that chose between the two: `SearchRequest.ParallelMatchPrediction`, the Public API setting `AtlasFunction:Search:DefaultParallelMatchPrediction` and the Terraform variable `DEFAULT_PARALLEL_MATCH_PREDICTION`. A request that still has `ParallelMatchPrediction` is accepted, and the field is ignored: with `false`, the search also runs on the parallel path.
  * The settings that only the sequential path used are removed: `AtlasFunction:Orchestration:MatchPredictionBatchSize` (`ORCHESTRATION_MATCH_PREDICTION_BATCH_SIZE`) and `AtlasFunction:AzureStorage:MatchPredictionProcessingBatchSize` (`MATCHING_PREDICTION_PROCESSING_BATCH_SIZE`).
  * Search Tracking: the `MatchPredictionStarted` event no longer has `IsParallelMatchPrediction`. The column `SearchRequestMatchPredictions.IsParallelMatchPrediction` stays for older searches, and is always `true` for new ones. The failure stages `PrepareMatchPredictionBatches`, `RunMatchPredictionAlgorithm` and `PersistSearchResults` are no longer sent.
  * `Atlas.Utilities.RerunFailedSearches` no longer has the `--forced-parallel` argument.
  * **Deployment step:** where `DEFAULT_PARALLEL_MATCH_PREDICTION` is `false` or not set, searches run on the sequential path now. Before you release this version, check that the match prediction worker and its Service Bus topics are deployed there, and that the worker has enough replicas and memory for the search load.
  * **Deployment step:** deploy when no search is in match prediction on the sequential path. The activities of that path no longer exist, so such a search cannot finish after the deployment.
  * **Deployment step:** remove the values of the three Terraform variables above from your release when you stop releasing earlier versions. This version does not declare them. An earlier version released without `DEFAULT_PARALLEL_MATCH_PREDICTION` gets the default `false`, so its searches run on the sequential path.

#### Matching Algorithm
* BF: A search with scoring ran all of matching two times. The first run only counted the matching results. The second run gave the rows to score. Now matching runs once, for original and repeat searches. The search results do not change. Each attempt of a search now sends `MatchingAlgorithmCoreMatchingStarted` and `MatchingAlgorithmCoreMatchingEnded` once. A split search logs the trace with the number of duplicate rows removed once. In Search Tracking, `AlgorithmCore_Matching_StartTimeUtc` now has the start of the only run of matching. Before, it had the start of the second run.
  * The `Matching` and `Matching timing: Phase 2 complete` timers, and the time from `MatchingAlgorithmCoreMatchingStarted` to `MatchingAlgorithmCoreMatchingEnded`, now always include the scoring time. Before, Application Insights also had these times without scoring, from the first time that matching ran. To see the time of matching only, use the time from `MatchingAlgorithmCoreMatchingStarted` to `MatchingAlgorithmCoreScoringStarted`. This is correct only for a search that is not split, and that finds fewer donors in phase 1 than `MatchingBatchSize`.

### 4.2.0

#### Search Results
* BF: When the matching results of a search had 10 or more batched files, the final results were not in ranking order: the files were read in blob listing order (`1`, `10`, `11`, ..., `2`). Atlas now reads the files of a batched results folder in number order, so the final results are in ranking order again (batched and not batched final results, both match prediction paths, original and repeat searches).
* FBC: Batched results files are now named with the number padded with zeros to 6 digits (`000001.json`, `000002.json`, ...), so blob listing order is the same as number order. Consumers that build the file names themselves must use the new names; consumers should read the files in number order. See [README_Integration](/README_Integration.md#receiving-search-results).

#### Matching Algorithm
* BF: Concurrent searches could get stuck in matching when the matching app scaled out, until the SQL command timeout (3600 s). The query of each locus streams its donors while the next locus is queried, and it held a SQL memory grant (for its `DISTINCT` and `ORDER BY`) all that time. With many searches at once, these open queries could take the whole grant pool, so the next-locus queries waited for memory (`RESOURCE_SEMAPHORE`) that would only be freed after they finished. Now each locus query writes its result to a temp table with a clustered index on the donor id first, and streams it from there in that order, so the open query needs no memory grant. Matching results do not change.
* BF: A search that allows a mismatch at a locus could run in matching until the SQL command timeout (3600 s), and time out again on each retry. SQL Server could reuse a query plan made for a search with few donors at that locus, and that plan is far too slow for a search with millions of donors. Now the statement that joins the donors of the two positions gets a new plan on each run, for its real row counts. Matching results do not change.

#### Match Prediction
* E: After a haplotype frequency set import, every app uses the new set within 1 minute of the success notification, not 5 minutes. The apps share the list of active sets through the distributed cache (Redis), when one is configured. See [the active set cache](/README_MatchPredictionAlgorithm.md#the-active-set-cache).
  * An import takes 30 seconds longer: 30 seconds after the success notification, it writes the list to the distributed cache again. If the cache does not store the list after 4 more writes, the import sends a medium-priority alert (see [README_Support](/README_Support.md#alert-the-new-active-sets-are-not-confirmed-in-the-distributed-cache)).
  * The default of the Terraform variable `MATCH_PREDICTION_ACTIVE_HF_SET_CACHE_EXPIRY_MINUTES` changes from 5 to 1, and the match prediction worker container now uses it too. If your installation sets this variable, set it to 1: it is also how long an imported set can take to reach every app.
* E: New endpoint on the Match Prediction functions app (`<ENV>-ATLAS-MATCH-PREDICTION-FUNCTION`): `POST /api/RefreshActiveHaplotypeFrequencySetCache`. It writes the active sets from SQL to the distributed cache. Call it after a change of the active sets with SQL (see [Rolling back an upload](/README_Support.md#rolling-back-an-upload)), and after a restore or a copy of the match prediction database (see [README_Support](/README_Support.md#after-a-restore-or-a-copy-of-the-match-prediction-database)).
  * If the distributed cache is configured when you deploy this version, and a set is imported during the deployment, call this endpoint after the deployment. The apps of the old version do not write the distributed cache.
* E: The apps share the haplotype frequency sets that they load, through the distributed cache (Redis), when one is configured. An app that does not hold a set reads it from the distributed cache, and reads SQL only when the distributed cache does not have the set. So new app instances, and apps that load a set again, read SQL less often. See [the frequency set cache](/README_MatchPredictionAlgorithm.md#the-frequency-set-cache).
  * The distributed cache keeps each active set for 30 days. The 208 active sets of a copy of WMDA LIVE take about 106 MB in it.
  * After a restore or a copy of the match prediction database, the sets need no step: the key of a set in the distributed cache has its import time, not only its id, and each app checks the import time of each set that it uses once a minute (`MATCH_PREDICTION_ACTIVE_HF_SET_CACHE_EXPIRY_MINUTES`), and loads a replaced set again. This check runs in the background: match prediction does not wait for it, also when SQL is slow or cannot be reached.
* E: The frequency set cache of each app process now has a limit on memory, not on the number of sets: the sets differ in size by about a hundred times. The memory of a set is estimated from its number of haplotypes. See [the settings](/README_MatchPredictionAlgorithm.md#haplotypefrequencysetcachemaxcachedfrequencysetmegabytes--haplotypefrequencysetcachesetcacheexpiryminutes).
  * The Terraform variable `MATCH_PREDICTION_MAX_CACHED_FREQUENCY_SETS` (default `10`) is replaced by `MATCH_PREDICTION_MAX_CACHED_FREQUENCY_SET_MEGABYTES` (default `768`). 768 MiB holds 10 sets of the largest size, as the old default did, and about 32 sets of the average size. In the worst case, the sets of one process can use about 760 MiB, about 30 % more than with the old default.
  * The Terraform variable of the match prediction worker, `MATCH_PREDICTION_WORKER_MAX_CACHED_FREQUENCY_SETS` (default `30`, new in 4.1.0), is replaced by `MATCH_PREDICTION_WORKER_MAX_CACHED_FREQUENCY_SET_MEGABYTES` (default `832`). In a DEV search load, the 30 sets that a worker replica used most took at most 805 MiB, so 832 MiB holds them, as the old default of 30 sets did.
  * If your installation sets one of the old variables, set the new variable instead.
  * The functions apps that load frequency sets now check the `HaplotypeFrequencySetCache` settings when they start, as the workers do: an app without `HaplotypeFrequencySetCache:MaxCachedFrequencySetMegabytes` (for example, with a `local.settings.json` from an older version) does not start, and the error names the setting.
* E: The expiry of a frequency set in each app process is now sliding: a set that is not used for `MATCH_PREDICTION_SET_CACHE_EXPIRY_MINUTES` (default `60`) is removed, and a set in use stays. Before, a set was loaded again at the end of this time, also when it was in use: for example, each hour during stage 65 of a data refresh. The expiry of the match prediction worker, `MATCH_PREDICTION_WORKER_SET_CACHE_EXPIRY_MINUTES` (default `1440`), is sliding too.
* E: Haplotype frequency sets with the same frequencies share one cache entry in each app, one place in its memory limit, and one value in the distributed cache. An import makes one set for each registry and ethnicity pair of its file, and each of these sets has the same frequencies: the import now writes their content hash (`HaplotypeFrequencySets.ContentHash`) to all of them. On a copy of WMDA LIVE, the 208 active sets have 42 contents: an app loads each content once, all of them fit in the default memory limit, and the distributed cache holds about 14 MB of them, not 106 MB. Results do not change. See [the frequency set cache](/README_MatchPredictionAlgorithm.md#the-frequency-set-cache).
  * The apps read the frequencies of a set in the order of their ids (`ORDER BY Id`). This is the order in which they read them before; now SQL must keep it.
  * After you deploy this version, call the new endpoint on the Match Prediction functions app, `POST /api/BackfillHaplotypeFrequencySetContentHashes`, once: it writes the content hash of the sets of older imports, in the background, and a call shows the progress (see [README_Support](/README_Support.md#content-hashes-of-the-frequency-sets)). Until then, these sets work as before, each with an entry of its own.
  * Do not change the frequencies of a set with SQL: import a new file instead (see [README_Support](/README_Support.md#content-hashes-of-the-frequency-sets)).
* E: The apps read the frequencies of a haplotype frequency set from SQL with MARS (Multiple Active Result Sets) off, also when their connection string turns it on. With MARS, SQL Server waits for the client after a few packets, so the read of a large set waited for many network round trips. On a copy of WMDA LIVE, the read of the largest set (274,606 haplotypes) took 24.7 s with MARS and 0.5 s without it from a developer machine, and 7.2 s with MARS from a DEV app in Azure, in another region than the database. The connection strings do not change. See [the frequency set cache](/README_MatchPredictionAlgorithm.md#the-frequency-set-cache).
* E: Search reads each stored donor genotype set by its key (the typing, the haplotype frequency set and the loci), once for each distinct key in a match prediction batch. Before, it read one copy of the set for each donor id, through the donor's link row. The donors of one donor input have the same typing and frequency set metadata, so they now share one read. Results do not change. See [How search finds a donor's stored set](/README_MatchPredictionAlgorithm.md#how-search-finds-a-donors-stored-set).
  * A donor that a donor import updated after matching, or a donor with no link row, now uses the stored set of its key when one is stored, and is not computed live.
  * The outcome `TypingChanged` no longer happens, and its metric is removed from the `Precomputed genotype sets used` event. `StaleFrequencySet` now happens only when a frequency set is activated for the donor during a batch.
  * Search no longer adds a link row for a donor whose stored set it read.
* BF: With parallel match prediction, a search could get a failure notification (`StageReached = MatchPredictionBatchProcessing`, `WillRetry = false`) and then a success for the same search. Each failed delivery of a batch sent a failure result, and Service Bus still retried the batch. Now the worker sends a failure only on the last delivery of a batch (the max delivery count of the `match-prediction` subscription, 10 by default). A batch that works on a retry gives one success notification and no failure. See [README_Integration](/README_Integration.md#receiving-search-results).
  * New worker setting `MatchPredictionWorker:RequestsMaxDeliveryCount`. Terraform sets it from the max delivery count of the `match-prediction` subscription, so there is no new Terraform variable.
  * The first outcome of a batch stays: a success that comes after a recorded failure is ignored, with a Warning "batch already has an outcome".
  * **Deployment step:** to replay a dead-lettered match prediction batch, first set the batch back to `Requested` with the SQL in [Replaying a dead-lettered match prediction batch](/README_Support.md#replaying-a-dead-lettered-match-prediction-batch). Without this step, the replay is ignored. This is also true for batches that are already in the dead-letter queue of the `match-prediction` subscription when you deploy this version.
  * Failed deliveries before the last one now log a Warning, not an Error. The last failed delivery logs an Error.
* FBC: The canary share of parallel match prediction is removed: the Public API setting `AtlasFunction:Search:ParallelMatchPredictionRequestPercentage` and the Terraform variable `PARALLEL_MATCH_PREDICTION_REQUEST_PERCENTAGE`. A search or a repeat search that leaves `ParallelMatchPrediction` empty now takes the path of the switch `AtlasFunction:Search:DefaultParallelMatchPrediction` (Terraform variable `DEFAULT_PARALLEL_MATCH_PREDICTION`) only: `true` takes the parallel path, and `false` takes the legacy sequential path. No random choice is made. A value set on the request is still kept.
  * **Deployment step:** before you release this version, read the switch and the share of each environment. Where the switch is `true` and the share is below `100`, some or all searches take the legacy path now (all of them when the share is `0`, the Terraform default), and all of them take the parallel path after this release. Set the switch to the path that you want there.
  * **Deployment step:** remove the value of `PARALLEL_MATCH_PREDICTION_REQUEST_PERCENTAGE` from your release when you stop releasing earlier versions. This version does not declare the variable. Terraform ignores a `TF_VAR_PARALLEL_MATCH_PREDICTION_REQUEST_PERCENTAGE` environment variable, and gives a warning for a value in a `.tfvars` file. But it stops with an error for a value given with `-var`: remove such a value before you release this version. Earlier versions still use the variable: where the switch is `true`, an earlier version released without it gets the Terraform default `0`, so all its searches take the legacy path.
* E: A failed import of a haplotype frequency set file now sends the custom event `HF set import failed` to Application Insights. Before, a failure sent only a Warn trace or an exception, and an alert. The properties are `FileName`, `UploadedDateTime` (when the upload has a time, in the format of the success event) and `FailureType`: `EmptyFile`, `MalformedFile`, `HaplotypeFormat`, `DuplicateHaplotypes` and `HlaMetadataDictionary` for the five known failures of a file, and `Error` for any other exception. The event has no patient information and never the message of an exception. It is sent at the `Warn` level. Sampling does not drop it. See [README_Support](/README_Support.md#application-insights-events-of-an-upload).
  * An unexpected exception sends the event only from the new function `ImportHaplotypeFrequencySetDeadLetterQueueListener`, when the import message goes to the dead-letter queue of the `haplotype-frequency-import` subscription after its last delivery. The function completes the message, so the message leaves the dead-letter queue: to import the file again, upload it again. Each failed delivery still sends the High alert and the exception, as before.
  * **Deployment note**: at the release, the new function reads the messages that are already in that dead-letter queue. It sends a failed event for each of them, with its original upload time, and removes them from the queue.
  * Application Insights no longer samples the existing success event, `Haplotype Frequency Set Import Succeeded`. Its name and its properties do not change.

#### Debug
* E: The parity check of the genotype set compute debug endpoint (`CompareWithStored`) reads a donor's stored row by the key of its live set, as search now does, and not through the donor's link row. The response no longer has the result `TypingChanged` or the field `StoredHlaTypingKey`. With `HaplotypeFrequencySetId`, the row of that set is read; for a donor, the result is `StaleFrequencySet` when search would not use that set now. See the [Match Prediction README](/README_MatchPredictionAlgorithm.md#parity-check-comparewithstored).

#### Distributed Cache
* E: Terraform now creates the distributed cache: an Azure Managed Redis per environment, `an-<ENV>-atlas-redis`, and configures the six apps that use it. They sign in with Microsoft Entra ID as `<ENV>-atlas-id-functions`; access keys are disabled. See [Distributed cache](/README_Deployment.md#distributed-cache-azure-managed-redis).
  * This is a new paid resource: by default `Balanced_B1` without high availability. Two new Terraform variables size it: `DISTRIBUTED_CACHE_SKU_NAME` (default `Balanced_B1`) and `DISTRIBUTED_CACHE_HIGH_AVAILABILITY_ENABLED` (default `false`).
  * In a production environment, set `DISTRIBUTED_CACHE_HIGH_AVAILABILITY_ENABLED` to `true` before you deploy this version. Changing it later recreates the cache.
* E: New app setting `DistributedCache:Enabled` (default `true`): the kill switch of the distributed cache. When it is `false`, no app connects to Redis, whatever the connection string is: every read misses and the apps read from SQL. The Redis instance is not changed. See [Distributed cache](/README_Deployment.md#distributed-cache-azure-managed-redis).

#### Search Tracking
* E: The apps also send their search tracking events to Application Insights, as custom events (`customEvents | where name == "<event>"`), next to the Service Bus messages from which the search tracking functions write SQL. This is the first step to build search tracking metrics in Application Insights. Search tracking keeps its SQL database, and the Service Bus messages and the SQL rows do not change.
  * The public API sends `SearchRequested` for each search request and repeat search request.
  * The matching algorithm sends the events of each attempt of a search or a repeat search: `MatchingAlgorithmAttemptStarted`, `MatchingAlgorithmCoreMatchingStarted`, `MatchingAlgorithmCoreMatchingEnded`, `MatchingAlgorithmCoreScoringStarted`, `MatchingAlgorithmCoreScoringEnded`, `MatchingAlgorithmPersistingResultsStarted`, `MatchingAlgorithmPersistingResultsEnded` and `MatchingAlgorithmCompleted`.
  * The top-level functions app and the match prediction worker send the match prediction events of a search or a repeat search: `MatchPredictionStarted`, `MatchPredictionBatchPreparationStarted`, `MatchPredictionBatchPreparationEnded`, `MatchPredictionRunningBatchesStarted`, `MatchPredictionRunningBatchesEnded`, `MatchPredictionPersistingResultsStarted`, `MatchPredictionPersistingResultsEnded`, `MatchPredictionResultsSent` and `MatchPredictionCompleted`. With parallel match prediction, the worker sends `MatchPredictionRunningBatchesStarted` and `MatchPredictionRunningBatchesEnded` for each batch. An event can come more than one time for a search: for a retried batch or step, and `MatchPredictionCompleted` for an abandoned run that later gets its late batch results. The SQL row keeps the last one.
  * The properties of an event are the fields of the search tracking event, with the same names and the values of the Service Bus message: for example `SearchIdentifier`, `OriginalSearchIdentifier` and `AttemptNumber`. The fields of a nested object have their path as the name, for example `CompletionDetails.FailureInfo.Type` (in KQL, `customDimensions["CompletionDetails.FailureInfo.Type"]`). An enum value is its name, not the number that the message has. A field without a value has no property. `AtlasLogger` also adds a `LogLevel` property, with the value `Info`.
  * The events have no patient information. `SearchRequested` has no `RequestJson` property: the search request, with the patient's HLA typing, ethnicity code and registry code, stays only in the Service Bus message and the SQL row. `MatchingAlgorithmCompleted` and `MatchPredictionCompleted` have the type of a failure, but not its message or stack trace (`FailureInfo.Message` and `FailureInfo.ExceptionStacktrace`): the message of an HLA lookup error names the patient's HLA. These also stay only in the Service Bus message and the SQL row.
  * Search tracking events are not sampled, also when the app samples its other telemetry.
  * The events are sent at the `Info` level: an app whose `ApplicationInsights:LogLevel` is above `Info` does not send them.
* E: `MatchingAlgorithmCompleted` and `MatchPredictionCompleted` of a failed search now have the stage that failed, `CompletionDetails.FailureInfo.Stage` (in KQL, `customDimensions["CompletionDetails.FailureInfo.Stage"]`), next to the type. A successful completion has no stage.
  * `MatchingAlgorithmCompleted` (original and repeat searches): `Initiation` (sending `MatchingAlgorithmAttemptStarted`), `Validation` (in a repeat search, also marking the canonical result set as used), `AlgorithmCore` (matching and scoring, with the HLA lookups), `ResultsDiff` (repeat search only: the diff with the canonical result set), `PersistingResults` (the upload of the results), `ResultsNotification` (publishing the matching results notification) and `ApplyingResultsDiff` (repeat search only: the change of the canonical result set after the notification). Each stage includes the search tracking events that are sent during it. Every failure type has a stage: for example, a `ValidationError` has `Validation`, and an `HlaMetadataDictionaryError` normally has `AlgorithmCore`.
  * `MatchPredictionCompleted`: the values are the `StageReached` of the failure notification that the search consumer gets for the same failure, except for a failed publish of the batch messages (see below). Sequential path: `PrepareMatchPredictionBatches`, `RunMatchPredictionAlgorithm` and `PersistSearchResults` (with type `OrchestrationError`), and `Orchestrator` for other orchestrator code and for a failed search tracking activity (with type `UnexpectedError`). Parallel path: `PrepareAndDispatchParallelMatchPredictionBatches` (`OrchestrationError`, or `BatchWorkerFailure` for a failed publish of the batch messages), `MatchPredictionBatchProcessing` (`BatchWorkerFailure` and `Abandoned`), `MatchPredictionCompletion` (`UnexpectedError`), and `Orchestrator` (`UnexpectedError`, for a failed `MatchPredictionStarted` activity).
  * With parallel match prediction, a failure of the `PrepareAndDispatchParallelMatchPredictionBatches` activity in the orchestrator now sends `MatchPredictionCompleted` (type `OrchestrationError`, stage `PrepareAndDispatchParallelMatchPredictionBatches`, no batch counts). Before, it sent none. If the activity created its run before it failed, the run is abandoned later, and Search Tracking keeps that later completion (`Abandoned`, `MatchPredictionBatchProcessing`).
  * A failure to publish the batch messages inside the `PrepareAndDispatchParallelMatchPredictionBatches` activity is reported by the finaliser with type `BatchWorkerFailure`, as before, and stage `PrepareAndDispatchParallelMatchPredictionBatches`, as the exception of this failure has. The search consumer still gets `StageReached = MatchPredictionBatchProcessing`.
  * Search Tracking saves the stage in new SQL columns, next to each `FailureInfo_Type` column. See the [Search Tracking data changelog](/Atlas.SearchTracking.Data/CHANGELOG_Data.md).
  * During the deployment, an event that the search tracking functions of the old version read loses its stage: they ignore the new field.
* BF: With parallel match prediction, a failure of the activity that sends `MatchPredictionStarted` (after its retries, for example when Service Bus cannot be reached) now ends the search as a failure, as the sequential path does. Before, the orchestration failed and nothing else happened: the search consumer got no notification, and no `MatchPredictionCompleted` was sent. Now, for original and repeat searches:
  * the exception is logged with `Stage = Orchestrator`,
  * the search consumer gets a failure notification with `StageReached = Orchestrator`,
  * `MatchPredictionCompleted` is sent with type `UnexpectedError`, stage `Orchestrator` and no batch counts,
  * no batches are dispatched.
* BF: Search Tracking saves a `MatchPredictionCompleted` event for a search that has no `SearchRequestMatchPredictions` row: this happens when the `MatchPredictionStarted` message never reached Service Bus, on both paths. It saves the result on `SearchRequests` (`MatchPrediction_IsSuccessful`, `MatchPrediction_FailureInfo_Type`, `MatchPrediction_FailureInfo_Stage`, ...), creates no match prediction row, and logs a Warning trace: `Search <id> has no match prediction row, so the MatchPredictionCompleted event was saved only on the search request`. Before, it updated `SearchRequests`, then failed, and the message was retried until it went to the dead-letter queue.
  * What support sees for this failure: in SQL, `SearchRequests.MatchPrediction_FailureInfo_Stage = 'Orchestrator'` and no `SearchRequestMatchPredictions` row, because no `MatchPredictionStarted` message reached Service Bus. In Application Insights, an exception with `Stage = Orchestrator`, a `MatchPredictionCompleted` event with stage `Orchestrator`, and the Warning trace from the search tracking functions.
  * Application Insights can still have `MatchPredictionStarted` events for the search. The apps send each search tracking event to Application Insights before they send its Service Bus message, so each try of the activity sends one custom event (each with a new `StartTimeUtc`), also when its Service Bus send then fails.
  * If Service Bus was down for longer than the retries, the failure notification and the `MatchPredictionCompleted` message can fail too. Once the completion activity runs, Application Insights still has the `MatchPredictionCompleted` event, but SQL has no completion and there is no Warning trace, because the message never arrived.

#### Data Refresh
* E: The data refresh now sends three custom events to Application Insights (`customEvents | where name startswith "Data refresh"`), for dashboards and alerts. Before, only traces, notifications and the `DataRefreshHistory` row had the stages and the result of a refresh. See [README_Support](/README_Support.md#application-insights-events).
  * `Data refresh stage started` and `Data refresh stage completed`, for each stage that an attempt runs, from scratch or as a continuation, `MetadataDictionaryRefresh` included: the properties `DataRefreshRecordId`, `Stage` and `ExecutionMode` (`FromScratch` or `Continuation`). The completed event also has the metric `DurationMs`: the time of this attempt's run of the stage. A stage that an earlier attempt completed, and that the attempt skips, sends no event. A stage that does not complete sends no completed event: a stage that fails, a run that stops, and stage 65 when it pauses for a manual decision. The `Complete` manual decision marks stage 65 as complete: the attempt that applies it sends `Data refresh stage completed` for stage 65 with the property `ManualDecision` (`Complete`), and with no `ExecutionMode` and no `DurationMs`. The `MetadataDictionaryRefresh` stage includes the read of the HLA nomenclature version from WMDA.
  * `Data refresh completed`, when a data refresh record is closed: by the refresh, as successful or as failed, by the `Fail` manual decision, and by the cleanup (`RunDataRefreshCleanup`, or the cleanup after a request goes to the dead-letter queue). The properties are `DataRefreshRecordId`, `Success` (`true` or `false`), `TargetDatabase` (`A` or `B`) and `HlaNomenclatureVersion`, and for a failed refresh `FailureType` (`Error`, `ManualDecision` or `Cleanup`) and, for `Error`, `ExceptionType` (the name of the exception type) and, when the exception wraps another exception, `InnerExceptionType` (the name of the type of the innermost exception). The metric `DurationMs` goes from the request of the refresh to its end, and includes all the attempts and the pauses. The event has no `HlaNomenclatureVersion` when the refresh failed before it read the version. An attempt that stops and continues later (a host shutdown, a SQL error, a lost lease or a pause) does not send it. A record normally has one such event; a cleanup in the short time between the end of a run and the close of its record can give it a second one, so the result of a record is its last event.
  * The events have no patient information, and a failed refresh does not send the message or the stack trace of its exception.
  * The stage events and the event of a successful refresh are sent at the `Info` level, and the event of a failed refresh at the `Warn` level: when the `ApplicationInsights:LogLevel` of the Data Refresh app is above `Info`, the app does not send the stage events and the event of a successful refresh, and above `Warn`, not the event of a failed refresh either. `AtlasLogger` also adds a `LogLevel` property. Sampling does not drop these events. Sampling also no longer drops the four events of a manual decision and `Data refresh stall auto-recovered`: before, it could drop them.
* E: The active matching database can now be on provisioned General Purpose compute (`GP_Gen5_2` to `GP_Gen5_40`), as well as the DTU and serverless (`GP_S_Gen5_*`) tiers. The last stage of the data refresh scales the refreshed database from the refresh tier to this tier, and sends no auto-pause delay, as provisioned compute cannot auto-pause. Provisioned compute has about 5.2 GB of memory per vCore, against 3 GB for serverless, and Azure does not trim its cache, so it suits an active database that runs searches every day. The dormant database should not use a provisioned tier, as it would not auto-pause and would be billed for all its vCores. The tier is set with `MATCHING_DATA_REFRESH_DB_SIZE_ACTIVE`; no tier changes unless this setting is changed. See [the setting](/README_Configuration.md#matching-algorithm).
  * A new value of `MATCHING_DATA_REFRESH_DB_SIZE_ACTIVE` takes effect at the end of the next data refresh. The release does not scale the active database, because Terraform ignores the tier of the transient matching databases. To move the active database to the new tier before the next refresh, scale it by hand when no data refresh is in progress.
* E: Each replica of the donor genotype precomputation worker (stage 65) now loads the HLA metadata lookups that imputation uses before it takes its first batch, at the nomenclature version of the data refresh and at the version of each active haplotype frequency set. Before, a new replica read them one row at a time during its first batches. If the load fails, the worker logs a warning and starts as before. The worker waits for the load for at most 2 minutes: then it logs a warning and starts, and the lookups continue to load in the background. With no data refresh in progress, it loads nothing. See [the stage](/README_MatchingAlgorithm.md#how-the-stage-works).
* E: The HLA processing stage no longer checks each donor batch for new P-groups. The stage already inserts every P-group of the HLA nomenclature version before the first batch, so the check never found one, but it took about 10 minutes of a full refresh. If a donor's HLA still has a P-group that is not in the database, the stage now fails with a clear error, and does not insert the P-group. Donor updates outside a data refresh still insert new P-groups. The check for new HLA names does not change.

#### Matching Algorithm
* E: The matching algorithm and donor management functions apps now load every HLA metadata lookup table of the active nomenclature version except the allele groups when they start and each night (`UpdateHlaMetadataDictionaryCache`), not only the allele names. Before, an app loaded the other tables only when it first read them, and read single rows until a table was loaded. So each app now keeps more lookups in memory, also some that it does not read: the scoring, DPB1 TCE group and serology to alleles lookups in donor management, and the small g group and G group to P group lookups in the matching algorithm app. See [Caching](/README_HlaMetadataDictionary.md#caching).
* E: A search with mismatches runs as overlapping sub-searches, so the same donor can be found by more than one sub-search. The matching algorithm now removes these duplicate rows before scoring, not after ranking. So each donor is scored once, and the duplicate rows are no longer held in memory until ranking. In a search with many sub-searches, a large part of the rows from matching can be duplicates. The search results do not change: the same donors, in the same order, with the same scores and match details. If a donor update changes the HLA of a donor between two sub-searches of the same search, each typing is scored, and the row that ranks first is returned, as before. To find the duplicate rows, the search keeps a 64-bit fingerprint of the HLA of each donor, not the HLA itself. A search that is not split into sub-searches has no duplicate rows, so it does not do this check. In a split search, each read of the matching results logs a trace with the number of duplicate rows removed; a search with scoring reads the matching results twice, so it logs this trace twice. This applies to original and repeat searches.

#### Repeat Search
* BF: A repeat search no longer fails when the results of its original search are not stored yet, for example when the repeat search functions app stores a large search before them. The repeat search waits: it publishes its request to `repeat-search-requests` again, to be delivered 5 minutes later, and checks again then. Before, it failed at once with the validation error "there is no record of the original search".
  * The repeat search fails with this validation error, as before, only after it waits for 24 hours from its first request. So a repeat search of an unknown original search now fails 24 hours after the request, not at once.
  * While it waits, the repeat search sends no failure notification and no search tracking events: its attempt starts when it runs, and the `InitiationTimeUtc` of the attempt is the time of the first request, so the wait counts as queue time. Each wait logs a trace with the original search id, the repeat search id and the time waited so far. The `audit` subscription of `repeat-search-requests` gets the request again at each wait.
  * Two new Terraform variables set the wait: `REPEAT_SEARCH_ORIGINAL_RESULTS_WAIT_INTERVAL_SECONDS` (default `300`) and `REPEAT_SEARCH_MAX_WAIT_FOR_ORIGINAL_RESULTS_MINUTES` (default `1440`; `0` turns the wait off). They set the app settings `RepeatSearch:OriginalResultsWaitIntervalSeconds` and `RepeatSearch:MaxWaitForOriginalResultsMinutes` of the repeat search functions app.
* BF: The repeat search functions app (`StoreOriginalSearchResults`) now stores the donor codes of an original search in chunks, and no longer loads the whole results into memory. Before, it deserialised all the matching results, with their scoring data and donor HLA, only to get the donor codes, and inserted them in one transaction with a 30 s timeout: large searches ran out of memory (for example 175,000 donors and more on DEV), and large searches failed on the SQL timeout. A retry started again from zero.
  * The app reads only the donor codes: a single results file as a stream, and batched results one file at a time. Memory use no longer grows with the number of donors.
  * Each chunk is inserted with its own bulk copy, which commits every `StoreOriginalSearchResultsBulkCopy:BatchSize` rows (default `10000`). The new app setting `StoreOriginalSearchResultsBulkCopy:ChunkSize` (Terraform variable `STORE_ORIGINAL_SEARCH_RESULTS_CHUNK_SIZE`, default `10000`) sets the number of donor codes in a chunk. With both at the default, each chunk is one commit. The timeout `StoreOriginalSearchResultsBulkCopy:Timeout` (`STORE_ORIGINAL_SEARCH_RESULTS_BULKCOPY_TIMEOUT`) now applies to the bulk copy of each chunk, and its default changes from 30 s to 300 s. On a copy of WMDA LIVE, with 741 million rows in `RepeatSearch.SearchResults`, a chunk took more than 30 s: each new row went to a random page of the old unique index on (`ExternalDonorCode`, `CanonicalResultSetId`), which this version replaces (see the entry below), and most of these pages must be read from disk. With 300 s, a search of 275,527 donors was stored with one delivery, in 28 chunks and 447 s. If your installation sets this variable, set it to 300 or more.
  * A canonical result set now has a status: `InProgress` while it is stored, `Complete` at the end. If the results message is delivered again while the set is in progress, the new delivery takes over the set, deletes its rows and stores it again; the earlier delivery can no longer start a chunk or complete the set. A chunk that the earlier delivery started just before the take-over can still commit, but the unique index on (`CanonicalResultSetId`, `ExternalDonorCode`) of `SearchResults` makes one of the two inserts of the same code fail, and a failed current delivery starts again. A delivery after the set is complete does nothing, as before. The set is only completed when the number of donor codes read equals `NumberOfResults` of the notification.
  * Repeat searches use only complete sets: a set that is still in progress is treated as not stored. So a repeat search of it waits, as when there is no set yet (see the entry above), and fails validation only after the maximum wait.
  * A store whose message goes to the dead-letter queue now leaves the set `InProgress`, with the chunks that it committed. Before, the rollback left no set. Repeat searches do not use the set. A replay of the dead-lettered message takes the set over, deletes its rows and stores it again.
  * Each store logs a trace at its start with the search request id, `NumberOfResults` and `ResultsBatched`, and a failed store logs its exception with the same properties. The other telemetry of the store, for example its SQL dependencies, also has the search request id. Before, a failed store could not be linked to its search. Each stored set sends the custom event `Original search results stored` to Application Insights, with the search request id and the number of donors, the number of chunks and the time taken. This event is not sampled.
  * The migration adds the `Status` and `StoreAttemptId` columns to `RepeatSearch.CanonicalResultSets` (see the [data changelog](/Atlas.RepeatSearch.Data/CHANGELOG_Data.md)). Existing sets are `Complete`.
* E: Storing the results of an original search, and the inserts of a repeat search, no longer read a random page of a large index for each donor code. The unique index of `RepeatSearch.SearchResults` is now on (`CanonicalResultSetId`, `ExternalDonorCode`), with the set first, so the rows of a new set go to the end of the index. The index on `CanonicalResultSetId` alone is dropped. See the [data changelog](/Atlas.RepeatSearch.Data/CHANGELOG_Data.md).
  * **Deployment step:** the migration builds the new index online, over the whole `SearchResults` table, in the transaction of its migration (the release runs each migration in its own transaction). On a large table, build the index by hand before the release, out of hours, with the SQL in the [data changelog](/Atlas.RepeatSearch.Data/CHANGELOG_Data.md). The migration then only drops the old indexes. Just before the release, check with the query in the data changelog that the manual build is complete and not paused: a paused build blocks the migration. The build needs free space in the database of about the size of the old unique index. On a copy of the WMDA LIVE database (741 million rows in `SearchResults`, Azure SQL S7), the build took about 5.5 hours, and storing the results of an original search with 275,527 donors then took 24 seconds instead of 447 seconds.
* E: To find the donors of the original results that were deleted from the donor store, a repeat search now reads only their donor codes from `Donors.Donors`, from the unique index on `ExternalDonorCode`. Before, it read the full donor row, with all HLA columns, of each donor of the original results. On a copy of the WMDA LIVE database, this read took 10.5 of the 14.3 minutes of a repeat search of 275,527 donors, and it caused most of the nightly disk-read peaks of the shared database. The results of a repeat search do not change.
* E: A new job of the repeat search functions app (`DeleteExpiredResultSets`, a timer) deletes the stored result sets of original searches that have not been used for a given number of days. Before, Atlas never deleted them: on WMDA LIVE, `RepeatSearch.SearchResults` held 925 million rows (209 GB, 75 % of the database), and 546 million of them were in sets not used for more than 1 year.
  * A set is used when its results are stored, and when a repeat search of it starts. The new column `RepeatSearch.CanonicalResultSets.LastUsedAt` keeps this time. The migration fills it for the existing sets (see the [data changelog](/Atlas.RepeatSearch.Data/CHANGELOG_Data.md)).
  * The job deletes one set at a time: its donor codes in batches, then marks the set `Expired`. The set row stays, so a repeat search can tell an expired set from one that is not stored yet. It keeps `RepeatSearchHistoryRecords`. Before it deletes a set, it marks the set `Deleting`, in the same statement that checks that the set is still not used. A repeat search marks the set as used in the same way, before it reads the set. So a repeat search never reads a partly deleted set. A run stops at its time limit at the end of a batch, and the next run continues the set first.
  * A repeat search of a set that is `Deleting` or `Expired` fails at once, with no wait, with the new validation error "Can not run a repeat search for search request with Id: {id}, as the stored results of the original search have expired." A repeat search of an unknown original search still waits for up to `REPEAT_SEARCH_MAX_WAIT_FOR_ORIGINAL_RESULTS_MINUTES` (default 24 hours), then fails with the validation error "there is no record of the original search". For an expired set, consumers get the new text in the failure notification of the repeat search (`FailureInfo.MatchingAlgorithmFailureInfo.ValidationError`, and in `FailureInfo.Summary`), and in the failure notification of its matching (`FailureInfo.ValidationError`).
  * A replay of a dead-lettered store message for a set that is `Deleting` or `Expired` does not store the results again: it logs a warning and completes. To store the results of a set that the job expired by mistake, see [README_Support](/README_Support.md#storing-the-results-of-an-expired-search-again).
  * Four new Terraform variables set the job: `REPEAT_SEARCH_RESULTS_RETENTION_DAYS` (default `0`: the job is off), `REPEAT_SEARCH_RESULTS_DELETE_CRON_SCHEDULE` (default `0 0 3 * * *`: 03:00 UTC every day, away from the nightly WMDA repeat searches at about 01:00 UTC), `REPEAT_SEARCH_RESULTS_DELETE_MAX_RUN_MINUTES` (default `180`) and `REPEAT_SEARCH_RESULTS_DELETE_BATCH_SIZE` (default `4000`, and it must be 1 or more). They set the app settings `RepeatSearch:ResultsRetentionDays`, `RepeatSearch:ResultsDeleteCronSchedule`, `RepeatSearch:ResultsDeleteMaxRunMinutes` and `RepeatSearch:ResultsDeleteBatchSize`. See [README_Configuration](/README_Configuration.md#search-results).
  * **Deployment step:** the job is off by default, because a delete cannot be undone. To turn it on, set `REPEAT_SEARCH_RESULTS_RETENTION_DAYS` to the retention agreed for the installation, for example `365`. The first runs then delete all the old sets: on a large table, this takes several nights. Check the log write rate, the DTU and the used space of the shared database during these runs. The database uses the freed space again, so no shrink is needed.
  * Before you turn the job on, count the sets that the first runs will delete, and check that the number is as expected (replace `365` with your retention): `SELECT COUNT(*) FROM RepeatSearch.CanonicalResultSets WHERE LastUsedAt < DATEADD(day, -365, SYSDATETIMEOFFSET()) AND Status <> 3;` (`Status <> 3` leaves out the sets that an earlier run expired). The migration takes the dates of repeat searches from `RepeatSearchHistoryRecords` only. If the repeat history of your installation starts later than its search tracking, a set that was last repeated before the history started gets an earlier date, and the job can delete it earlier than the retention says.
  * On a large table, build the index of the entry above by hand before the release, also if the old sets are not deleted yet: the job then deletes on the new index, where the rows of a set are next to each other. With the old unique index, each deleted row is a random page read, as each inserted row was.
  * Each run sends the custom event `Expired repeat search result sets deleted` to Application Insights, with the retention, the cut-off time, how the run ended (`Result`: `Completed`, `TimeLimit`, `Cancelled` or `Failed`), the number of sets and rows deleted, and the time taken. A run that fails or is cancelled also sends it, with the rows deleted until then. This event is not sampled. When the job is off, each run logs a trace that says so.
* BF: A retried repeat search now reports the same new, updated and removed donors as its first attempt. Before, a repeat search changed the stored result set of its original search before it uploaded its results and published its results notification. If the upload, the publish or the history record failed, the retry compared its matching results with the changed set: the removed and deleted donors were missing from `NoLongerMatchingDonors`, new donors were counted as updated, and a second history record was written. Later repeat searches of the same search could not report these removed donors either.
  * The repeat search now changes the stored set only after its results notification is published. The change of the set and the history record (`RepeatSearch.RepeatSearchHistoryRecords`) are written in one SQL transaction, once for each repeat search id. The transactions of two repeat searches of the same original search run one after the other, and a donor that the other repeat search added in the meantime is not added again. Each statement of the transaction adds or deletes at most 2,000 donors, so that SQL Server does not lock the whole `RepeatSearch.SearchResults` table until the commit.
  * If this transaction fails, the repeat search sends no failure notification, because the consumer already has the results. The repeat search is retried, and sends its results again. So a consumer can receive two success notifications for one repeat search (see [README_Integration](/README_Integration.md#receiving-search-results)). The retry compares with the same stored set, unless another repeat search of the same original search changed it in the meantime. If the last delivery also fails, the request goes to the dead-letter queue, and the consumer gets a failure notification after the success notification.
  * A delivery of a repeat search request whose repeat search id already has a history record sends no results: it stops at the start, with no matching, no notification and no search tracking events. It logs a warning with the search id and the repeat search id. This happens when the request is delivered again after the set was changed, for example when the search tracking event at the end of the attempt fails. A second check after the diff stops a delivery that ran at the same time as the delivery that changed the set (for example after a host shutdown), before it uploads its results. That delivery sends no completed event to search tracking, so the results sent time and the counts of the delivery that sent the results stay.
  * `Atlas.Utilities.RerunFailedSearches` no longer sends the request of a failed repeat search that already has a history record (it failed after its matching, for example in match prediction): that request would send no results. Instead, it sends the matching results notification of the repeat search again, from the `audit` subscription of `repeat-search-matching-results-ready`, so that only match prediction runs again, on the results that the matching of the repeat search uploaded. If the notification is no longer in `audit`, it sends nothing and says so. Before, the utility sent the request again, which ran matching again against the changed set and sent the wrong lists. The utility has a new setting, `Rerun:RepeatSearchConnectionString`. See [README_Support](/README_Support.md#rerunning-a-repeat-search-that-failed-after-matching).
  * `ElapsedTime` in the matching results notification of a repeat search no longer includes the change of the set and the history record: they now run after the notification.
  * The migration adds an index on `RepeatSearchRequestId` to `RepeatSearch.RepeatSearchHistoryRecords` (see the [data changelog](/Atlas.RepeatSearch.Data/CHANGELOG_Data.md)).
  * Release: if an attempt on the previous version failed after it wrote its history record, and its retry runs on this version, the retry does nothing, so that repeat search sends no results after its failure notification. On the previous version, that retry sent the wrong lists.

#### Blob Storage
* E: Each app process now uses one Azure Blob Storage client for each storage account. Before, it made a new client for each object that reads or writes blobs: for example, two for each batch message of the match prediction worker. Blob reads and writes do not change.
* E: Each app process checks that a blob container exists only before its first upload to that container. Before, it checked before each upload, which added one storage request to each upload: for example, to each batch of the match prediction worker.
  * If two apps make the same container at the same time, the upload no longer fails.
  * Do not delete a blob container while the apps run. An app that has checked a container does not make it again until the app restarts, and its uploads to that container fail.

#### Service Bus
* BF: Each app process now keeps one Service Bus sender for each topic that it sends to, for as long as it runs. Before, the apps made a new sender, with its own link to Service Bus, for each search request, repeat search request and results notification that they sent, and for each function call or worker batch that sent other messages. Some of these senders were never closed, for example the one for the batch results of the match prediction worker: each one kept its link open until Service Bus closed it, 10 minutes after its last message. Now each app process uses one link for each topic, and closes its links when it stops.
* E: New timer on the Atlas functions app, `RecordServiceBusSubscriptionMetrics`: every 5 minutes, it sends the active and dead-letter message counts of each topic subscription to Application Insights, with the age of the oldest message when there are active messages. Azure Monitor splits these counts by topic only, and the `audit` subscriptions that nothing reads hide the other subscriptions of a topic. See [README_Support](/README_Support.md#message-counts-per-subscription).
  * The timer reads the counts through Azure Resource Manager, as the shared identity `<ENV>-atlas-id-functions`. Terraform gives this identity the Reader role on the Service Bus namespace, and sets the app settings `ServiceBusMonitoring:NamespaceResourceId` and `ServiceBusMonitoring:ManagedIdentityClientId`. The timer peeks with the read-write connection string, in the app setting `ServiceBusMonitoring:PeekConnectionString`. So the settings of the functions app have no connection string with the Manage right, and the app does not need one.
  * New Terraform variables: `SERVICE_BUS_MONITORING_CRON_SCHEDULE` (default `0 */5 * * * *`) and `SERVICE_BUS_MONITORING_IGNORED_SUBSCRIPTIONS` (default `audit,debug,local,testing-service,test-reader`).

#### MAC Dictionary
* BF: The `GetHlaFromMac` function of the top-level functions app (`<ENV>-ATLAS-FUNCTIONS`) now expands the MAC in its `macCode` query parameter, with the first field in `firstField`. Before, it used the first field as the MAC code: `GetHlaFromMac?macCode=AB&firstField=01` failed with HTTP 500, and only a request with the two values swapped returned the alleles. Searches, the HLA Metadata Dictionary and match prediction do not change: they expand MACs through another method, which was correct.
  * A request with the two values swapped now fails. Send the MAC code in `macCode` and the first field in `firstField`.
* BF: The MAC import now retries a failed download or unzip of the NMDP MAC file (`MacDictionary:Download:MacSourceUrl`) up to 3 times. Before, the retry did not work, and the first failure stopped the import. After the last failure, the import fails as before.
* E: The MAC import now downloads the NMDP MAC file with an `HttpClient` from `IHttpClientFactory`, not with the obsolete `WebClient`. The imported MACs do not change. A download that fails, for example a missing file, a timeout (5 minutes) or a connection failure, now throws an `HttpRequestException` whose message has the file address. Before, it threw a `WebException` whose message had no address.
  * Each download now has a time limit of 5 minutes in total, the content included. Before, the read of the content had no time limit.
* E: Each run of the MAC import now sends the custom event `MAC import completed` to Application Insights, at its end. Before, it sent only traces, and on a failure an alert and the exception. See [README_Support](/README_Support.md#application-insights-event-of-the-mac-import).
  * A successful run has the property `Success` = `true` and the metrics `AddedMacCount` (the number of new MACs that the import gave to the insert, 0 when there were none) and `DurationMs`. After a re-sync of the MAC metadata, `AddedMacCount` does not count the MACs that the failed first insert stored.
  * A failed run has the properties `Success` = `false`, `FailureType` (`MacFile` for the download, the unzip or the parse of the NMDP MAC file, `Storage` for a read or a write of the MAC table), `ExceptionType` (the name of the exception type) and, when the exception wraps another exception, `InnerExceptionType` (the name of the type of the innermost exception), and the metric `DurationMs`. It has no count.
  * The event has no patient information, and a failed run does not send the message or the stack trace of its exception. The event of a successful run is sent at the `Info` level, and the event of a failed run at the `Warn` level: an app whose `ApplicationInsights:LogLevel` is above `Info` does not send the event of a successful run. `AtlasLogger` also adds a `LogLevel` property. Sampling does not drop the event.
* BF: A failure of the MAC import after the re-sync of the MAC metadata (the second attempt after an insert of the new MACs fails) now sends the High alert "MAC Import failed" and the exception to Application Insights. Before, it sent neither. Other failures already sent them.

#### Donor Import
* E: Donor import now sends three custom events to Application Insights (`customEvents | where name == "<event>"`), for dashboards and alerts. Before, it sent only traces, alerts and result messages.
  * `Donor import file completed`, when the import of a file completes: the properties `Filename`, `UploadTime` and `RegistryCodes` (the registry codes of the donors in the file, in ordinal (case-sensitive) order and separated by commas; no property when no donor has a registry code), and the metrics `ImportedDonorCount`, `FailedDonorCount` and `DurationMs`. When a file is imported in more than one attempt, the counts and the duration are those of the whole file, as in its `DonorImportHistory` row: the duration starts at the start of the first attempt.
  * `Donor import file failed`, when Atlas cannot import a file: the properties `Filename`, `UploadTime`, `ReasonCategory` and, for a bad file, `SubType`. A bad file has the category `BadFile` and one of the sub-types `EmptyFile`, `MalformedFile`, `DonorFormatError`, `DuplicateDonor`, `DonorNotFound` and `FullModeNotAllowed`. Other failures have the category `InternalError`, and the event is sent only when the file message goes to the dead-letter queue, after its last delivery. A failed attempt that a later delivery completes sends no failed event; its exception is logged as before. A second delivery of a file that is already imported or in progress sends no event.
  * `Donor import file stalled`, when the stall check marks a file as stalled: the properties `Filename` and `UploadTime`, and the metric `TimeInProgressMs` (the time since the start of the import).
  * `Filename` is the name of the file, and `UploadTime` is its upload time (UTC, ISO 8601), as in the `DonorImportHistory` row. Together they identify one import of a file.
  * The events have no patient information. They send failed donors as a count, not as a list of donor IDs. The donor import traces and the `Searchable Donor Validation Error` event do not change.
  * The completed event is sent at the `Info` level, and the failed and stalled events at the `Warn` level. An app whose `ApplicationInsights:LogLevel` is above `Info` sends no completed event, so a rate of failed files that is calculated from these events is wrong there. The events are not sampled.
* E: Donor import reads less from the donor store for each batch, with the same results. The upserts (`NU`) of a batch read the stored donors once, not three times: one read gives both the split into new and existing donors and the rows that the changes are compared with. After the insert, the import reads the Atlas ids of the new donors only, not of all the upserts. The check that an edit (`U`) exists and that a differential create (`N`) does not exist reads only the codes of these records, and looks each code up in a set, not a list. So a batch of only upserts and deletions makes no read for this check.
* BF: A donor that a newer file has already updated is now the only donor skipped in its batch. Before, the first such donor stopped the import of the rest of its batch (up to 10,000 records): the later donors of the batch were dropped with no donor import failure, and the file still reported success. Now these donors are imported.
  * The same occurred for a donor that the same file had already updated: on a retry of a file after a failure, when an earlier batch had invalid donors (the retry reads again donors that an earlier attempt applied), and in a file with the same donor in two batches.
* E: New timer on the donor import functions app, `RecordSearchableDonorCounts`: every hour, it sends the number of donors in the donor store of each registry and donor type to Application Insights, as the metric `SearchableDonorCount` with the dimensions `RegistryCode` and `DonorType`. Support can use it to see a large drop in the donors of a registry, for example after a wrong donor file. A registry or donor type that loses all its donors is sent as 0. See [README_Support](/README_Support.md#searchable-donor-count-per-registry).
  * New table `Donors.SearchableDonorCounts` in the donor import database: the last count sent for each registry and donor type, so that the next run can send 0 for the ones that have no donors any more.
  * New Terraform variable: `DONOR_IMPORT_SEARCHABLE_DONOR_COUNT_CRONTAB` (default `0 0 * * * *`).

#### HLA Metadata Dictionary
* E: The dictionary now downloads the WMDA nomenclature files with an `HttpClient` from `IHttpClientFactory`, not with the obsolete `WebClient`. The files that it reads and their content do not change. A download that fails, for example a missing file, a timeout or a connection failure, now throws an `HttpRequestException` whose message has the file address. Before, it threw a `WebException` whose message had no address.
  * Each download now has a time limit of 5 minutes in total, the content included. Before, each read of the content had a limit of 5 minutes, and a download had no limit in total.
  * The check for a new nomenclature version now downloads all of `Allelelist_history.txt` (29 MB on 20 Nov 2026), not only its first lines, so that the time limit also covers the content.

#### Application Insights
* E: The telemetry of every app and worker now has the Atlas version in `application_Version`, for example `4.2.0`, from `version.json` at build. Before, it did not have the Atlas version: most functions apps had `1.0.0.0`, the public API had the version of its project with a fourth part (for example `4.1.0.0`), and the two Container Apps workers had a .NET version from their container image (for example `10.0.15`). The rows that the Functions host sends still have no version: all `requests`, and the traces and exceptions that the host logs for a function call. See [README_Support](/README_Support.md#deployed-version-and-release-markers).
* BF: The donor genotype precomputation worker (`<ENV>-atlas-precompute-ca`) now sends its `cloud_RoleName`. Before, it was empty, although Terraform sets `ApplicationInsights:CloudRoleName`.
* E: The nine functions apps now send their telemetry with the Application Insights connection string, in the app setting `APPLICATIONINSIGHTS_CONNECTION_STRING`, instead of the instrumentation key, `APPINSIGHTS_INSTRUMENTATIONKEY`, which Microsoft has deprecated. The telemetry still goes to `<ENV>-ATLAS`, with the same `cloud_RoleName` values. Terraform sets the new setting and removes the old one, so each functions app restarts once when you release this version. There is no new Terraform variable. The Container Apps workers already used the connection string.
* E: The nine functions apps and the two Container Apps workers now send their telemetry to `<ENV>-ATLAS` with Microsoft Entra ID, as the managed identity `<env>-atlas-id-functions`, which Terraform gives the role Monitoring Metrics Publisher on `<ENV>-ATLAS`. The functions apps have the new app setting `APPLICATIONINSIGHTS_AUTHENTICATION_STRING`, and the workers the new setting `ApplicationInsights:ManagedIdentityClientId`. The workers' connection string is now a plain environment variable, not the Container App secret `appinsights-connection-string`, which Terraform removes. This prepares for turning off local authentication on `<ENV>-ATLAS`: until then, the connection string alone still works. Each app restarts once when you release this version. There is no new Terraform variable, and local development is unchanged.
* E: Local authentication is now off on `<ENV>-ATLAS`, so it accepts only telemetry sent with Microsoft Entra ID, as the apps send it since the change above. The connection string alone is no longer enough to send telemetry. Terraform updates the Application Insights resource in place, in the same release as the change above. Until the apps restart with their Entra ID settings and their role takes effect, for a few minutes, their telemetry is rejected and lost. Telemetry sent with only the connection string is rejected from then on: from developers' machines (use an Application Insights resource of your own, see [README_MatchPredictionAlgorithm](/README_MatchPredictionAlgorithm.md#worker-project-configuration)), and the Functions scale controller logs, if an environment turns them on. The new Terraform variable `APPLICATION_INSIGHTS_LOCAL_AUTHENTICATION_ENABLED` (default `false`) turns local authentication back on in an environment: set `TF_VAR_APPLICATION_INSIGHTS_LOCAL_AUTHENTICATION_ENABLED` to `true` there and release again.
* E: New timer on the Atlas functions app, `RecordAtlasDataState`: every hour, it sends the custom event `Atlas data state` to Application Insights, with the state of the reference data of Atlas. Application Insights keeps logs for a limited time, so the log of the last data refresh or import can be gone; the hourly event always has the current state. See [README_Support](/README_Support.md#atlas-data-state).
  * The properties: `ActiveDatabase` (`A` or `B`), `DataRefreshRecordId`, `HlaNomenclatureVersion` and `LastSuccessfulDataRefreshUtc`, from the record of the last successful data refresh; `LatestPublishedHlaNomenclatureVersion`, the latest stable IMGT/HLA version; `LastSuccessfulMacImportUtc`, the end of the last successful MAC import; and `LastHaplotypeFrequencySetImportUtc`, the start of the import of the newest active haplotype frequency set. The times are in UTC, ISO 8601. A value that does not exist is left out. Before the first successful data refresh of an installation, the event also has no `LatestPublishedHlaNomenclatureVersion`: the app reads it through the HLA Metadata Dictionary of the active version.
  * The event has no patient information, and it is not sampled. It is sent at the `Info` level: an app whose `ApplicationInsights:LogLevel` is above `Info` sends no event.
  * To read `LatestPublishedHlaNomenclatureVersion`, the Atlas functions app now downloads `Allelelist_history.txt` (29 MB on 20 Nov 2026) from `HlaMetadataDictionary:HlaNomenclatureSourceUrl`, about once a day for each instance. Before, only the data refresh downloaded this file. If the download fails, the app logs the exception as a warning and sends the event without this value.
  * New Terraform variable: `ATLAS_DATA_STATE_CRON_SCHEDULE` (default `0 0 * * * *`), for the app setting `AtlasDataState:CronSchedule`.
  * The MAC import now writes the row `Metadata/LastSuccessfulImport` to the MAC table (`AtlasMultipleAlleleCodes`) at the end of each successful run, also when it finds no new MACs. The event has `LastSuccessfulMacImportUtc` only after the first successful MAC import after you release this version (02:00 UTC by default, or call `ManuallyImportMacs`). The reads of the MACs do not read this row. If the write of this row fails, the import logs the exception and does not fail, because the MACs are already stored.

#### Security
* E: NuGet packages updated to fix known vulnerabilities (patch and minor versions only, no API change):
  * `AutoMapper` 16.1.1 → 16.3.0 ([GHSA-gpwp-5797-mjff](https://github.com/advisories/GHSA-gpwp-5797-mjff), [GHSA-6vhm-j9h7-f9gh](https://github.com/advisories/GHSA-6vhm-j9h7-f9gh)).
  * `Microsoft.Data.SqlClient` 7.0.1 → 7.1.2, for `System.Security.Cryptography.Pkcs` 9.0.21 ([GHSA-846f-f764-76mx](https://github.com/advisories/GHSA-846f-f764-76mx), [GHSA-2fmv-rv2c-59x7](https://github.com/advisories/GHSA-2fmv-rv2c-59x7)). `Atlas.MatchingAlgorithm.Data.Persistent` now references 7.1.2 directly: on its own, it got 6.1.1 from EF Core, but the apps already used 7.0.1.
  * `Swashbuckle.AspNetCore` 10.3.1 referenced directly next to `AzureExtensions.Swashbuckle`, for `Microsoft.OpenApi` 2.7.5 ([GHSA-v5pm-xwqc-g5wc](https://github.com/advisories/GHSA-v5pm-xwqc-g5wc)).
  * `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 10.0.9 → 10.0.16 ([GHSA-ffhp-5cmr-mj35](https://github.com/advisories/GHSA-ffhp-5cmr-mj35)).
* E: The nine functions apps now connect to their host storage account (`AzureWebJobsStorage`) with Microsoft Entra ID, as the managed identity `<env>-atlas-id-functions`, instead of with the account key. This includes the Durable Functions task hub of the Atlas functions app. Terraform gives the identity the roles Storage Blob Data Owner, Storage Queue Data Contributor and Storage Table Data Contributor on `<env>atlasfuncstorage`, `<env>atlasdurablefunc` and `<env>atlasmatchfunc`. The apps no longer have the settings `AzureWebJobsStorage` and `AzureWebJobsDashboard`, which held the key; they have `AzureWebJobsStorage__accountName`, `__credential` and `__clientId` instead. The account key is no longer in the Terraform state of the apps.
  * The content share (Azure Files) cannot be reached with an identity, so it still uses the key. Its setting `WEBSITE_CONTENTAZUREFILECONNECTIONSTRING` is now a reference to a new Key Vault secret that Terraform owns, `function-storage-connection-string`, `durable-function-storage-connection-string` or `matching-function-storage-connection-string`, with `WEBSITE_SKIP_CONTENTSHARE_VALIDATION` set to `1`.
  * Terraform now creates a content share for each app, named after the app in lowercase, which a new app uses. An existing app keeps its current share, so these new shares stay empty in an existing environment.
  * Each app restarts once when you release this version. If an app restarts before its roles take effect, its triggers stop for a minute or two. There is no new Terraform variable, and local development is unchanged.

### 4.1.0

#### Debug
* BREAKING: The `Atlas.Debug.Client` and `Atlas.Debug.Client.Models` projects have been removed, and are no longer built or published. `4.0.0` is the last version that has them.
* BREAKING: The debug endpoints that only wrapped a resource (SQL, Service Bus, Blob Storage or Application Insights) have been removed from the Donor Import, Matching Algorithm, Repeat Search, Search Tracking and top-level functions apps.
  * [Atlas E2E tests](https://github.com/Anthony-Nolan/Atlas.Auto.Tests), the only consumer, now work with these resources directly.
  * The `debug` Service Bus subscriptions are kept, as the E2E tests read them directly.
* The debug endpoints that need Atlas code are kept: `ConvertHla`, `ScoringMetadata`, `Dpb1TceGroups` and `SerologyToAlleleMapping` on the Matching Algorithm functions app, and `Impute` and `MatchPatientDonorGenotypes` on the Match Prediction functions app.
  * BREAKING: The `CalculateGenotypeLikelihood` debug endpoint has been removed. It used a likelihood calculation that search does not use. Use `Impute`, which returns the likelihood of each imputed genotype from the calculation that search uses.
* E: New debug endpoint on the Data Refresh functions app (`<ENV>-DATA-REFRESH-FUNCTION`): `POST debug/precompute/genotypeSets/compute`. It computes the precomputed genotype set of a typing, or of up to 20 donors, live, with the engine of the pre-computation and of search. It returns the typing key, the haplotype frequency set, the genotype count, the sum of likelihoods, the size of the stored data, and on request the genotypes. With `Save`, it also stores the sets in the active matching database. A new app setting, `Debug:AllowPrecomputeWrites` (Terraform variable `MATCHING_DEBUG_ALLOW_PRECOMPUTE_WRITES`, default `false`), allows this. Turn it on in test environments only. The endpoint is in the Data Refresh app, not in the matching algorithm app, so that its imputations do not compete with searches. See the [Match Prediction README](/README_MatchPredictionAlgorithm.md#checking-stored-genotype-sets-debug-endpoint).
* E: With `CompareWithStored`, the same endpoint compares each computed set with its stored row, as search reads it: for a donor, through its link row; for a typing, for example a patient's, by the key of the live set. Each set gets a parity result (`Match`, `Mismatch` with the differences, `StaleFrequencySet`, `TypingChanged`, `NoStoredRow`, `DecodeFailed` or `Error`), and the response counts each result. With `Database` set to `Dormant`, it reads the dormant matching database at the nomenclature version of the latest refresh that wrote to it, so the rows of a data refresh can be checked before the databases swap. See the [Match Prediction README](/README_MatchPredictionAlgorithm.md#parity-check-comparewithstored).
* See [ADR 010](/ArchitecturalDecisionRecord/Phase2/010-Publish_Debug_Client.md#update-2).

#### Data Refresh
* The subscription of the Data Refresh functions app on the `data-refresh-requests` topic is renamed from `matching-algorithm` to `data-refresh`, as Data Refresh now has its own functions app.
  * Terraform deletes the old subscription and creates the new one. Messages in the old subscription, and in its dead-letter queue, are lost. Deploy when no data refresh is in progress, and with an empty dead-letter queue.
  * For local development, add a `data-refresh` subscription to the `data-refresh-requests` topic of your own Service Bus namespace.
* E: The donor genotype precomputation no longer stores the genotype set of a donor whose typing is unambiguous at small g group for a combination of loci: one small g group at both positions of every locus. Search computes such a set live without the haplotype frequency set, about as quickly as it reads a stored row. This removes many of the rows that the precomputation writes (about 61 % of the donor rows in a full DEV Data Refresh), but only a small part of the stored data. The donor import follows the same rule. In search, such a donor is counted as `NotStoredUnambiguous`, not `NoRow`, and its set is not stored back. The debug parity check reports `NotStoredUnambiguous` for it. See the [Match Prediction README](/README_MatchPredictionAlgorithm.md#donors-that-are-not-precomputed).
* E: The donor genotype precomputation stage stores its values without key-range locks. Before, each worker locked the gaps of the unique index around its new keys, so many workers waited for each other and deadlocked, mostly at the start of the stage, when the table is almost empty. Now a worker that loses a race on a key gets a unique index violation and stores the chunk again; the unique index still keeps one row per key. The donor import, search and the debug endpoint keep the locked insert.
* BF: A short drop of the connection to the matching database no longer fails the donor import or HLA processing stage of a data refresh. A bulk insert that fails with a transient SQL error (for example "A transport-level error has occurred ... Physical connection is not usable") is retried up to 3 times, after 5, 15 and 30 seconds, on a new connection. Before a retry, any rows that the failed attempt left for the batch's donors are deleted, so no row is written twice. Writes inside a transaction are not retried. Each retry is logged as a warning trace, "Bulk insert into <table> failed with a transient SQL error". This also applies to new donors written by donor management outside a transaction.
* E: New app setting `DonorGenotypePrecomputation:Enabled` (default `true`) on the Data Refresh and Donor Management functions apps. Set it to `false` in an installation that does not use match prediction. Then Data Refresh stage 65 does no work and is marked as complete, and donor imports do not precompute genotype sets. A change of the setting does not delete the stored sets: the next data refresh removes them as before. Keep the Public API switch `AtlasFunction:Search:DefaultUsePrecomputedGenotypeSets` at `false` there (Terraform checks this). See the [Matching Algorithm README](/README_MatchingAlgorithm.md#turning-the-precomputation-off).
* BF: A data refresh now continues within minutes after the Data Refresh functions host stops (for example a restart of the app, or a restart because the worker ran out of memory). Before, the stopped invocation kept its lease, the next delivery of the request was refused, and only the watchdog continued the refresh, about 1.5 hours later.
  * When the host stops, the invocation shortens its lease to two renewal intervals (2 minutes by default), stops the run at the next batch boundary, leaves the record open, releases the lease, and fails, so that Service Bus delivers the request again. A delivery that finds such a short lease waits until it ends, and claims the record. If the stopping invocation still holds the short lease then, the delivery fails, so that Service Bus delivers the request again. A failure while the host stops no longer scales the refreshed database down to the dormant size.
  * When the process is killed without warning, the watchdog now re-requests the record 5 minutes after its lease ends, not 60 minutes after. New app setting `DataRefresh:WatchdogLeaseExpiryMarginMinutes` (Terraform variable `MATCHING_DATA_REFRESH_WATCHDOG_LEASE_EXPIRY_MARGIN_MINUTES`, default `5`). `DataRefresh:WatchdogGraceDurationMinutes` now applies only to records without a lease. See [README_Support](/README_Support.md#stale-leases-and-how-they-clear-themselves).
* BF: The HLA processing stage of a data refresh uses about 1 GB less memory, so that it fits on an EP1 plan. The stage loads all MACs into memory (1.36 million in December 2026). Each MAC now holds its alleles as 2-byte indexes into one shared table of the distinct alleles, not as one long string: 368 MB instead of 1,387 MB for the current MAC table. Before, the Functions host of the Data Refresh app restarted while it loaded the MACs on an EP1 plan, and the refresh could not finish there. The stage also logs the memory in use before and after it loads the HLA Metadata Dictionary and the MACs (trace "HLA PROCESSOR: Memory ...").

#### Matching Algorithm
* BF: Donor updates no longer reach the matching databases 5–30 min late (whole message lock periods), mostly after a restart of the donor management functions app. The donor update receivers no longer prefetch messages, and each receiver, including the one the Data Refresh app uses in its last stage, is closed when its run ends.

#### Match Prediction
* E: The Atlas Public API chooses, once for each search and repeat search, whether match prediction reads precomputed donor genotype sets or imputes every donor live. It writes the choice to `SearchRequest.UsePrecomputedGenotypeSets`. Match prediction only reads that value. New Public API settings `AtlasFunction:Search:DefaultUsePrecomputedGenotypeSets` (the switch, default `false`) and `AtlasFunction:Search:UsePrecomputedGenotypeSetsRequestPercentage` (the share of searches, 0-100, default `0`) choose it; Terraform variables `DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS` and `USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE`. A change affects new searches only. A value set on the request (for QA tests) is always kept. The Public API sends the event `Precomputed genotype sets method chosen` for each search, and Search Tracking saves the method in the new column `SearchRequestMatchPredictions.IsPrecomputedMatchPrediction`. The rerun utility clears the value, so a rerun search is computed live. See the [Match Prediction README](/README_MatchPredictionAlgorithm.md#switching-it-on-and-off).
* E: Faster live imputation in match prediction, when donor genotype sets are not read from the pre-computed tables.
  * Donor inputs are batched by haplotype frequency set (registry and ethnicity), so each batch needs fewer frequency sets.
  * The match prediction worker keeps more frequency sets in its cache, for longer. New Terraform variables `MATCH_PREDICTION_WORKER_MAX_CACHED_FREQUENCY_SETS` (default `30`) and `MATCH_PREDICTION_WORKER_SET_CACHE_EXPIRY_MINUTES` (default `1440`) set them for the worker container only. The match prediction functions app is not changed.
  * The haplotype frequencies of a donor's genotypes are read from the cache in one call per donor, not one call per haplotype.
  * The HLA metadata lookups that imputation uses are loaded in one go at the start of a batch that may impute live, instead of one row at a time. Only the nomenclature versions of the frequency sets the batch uses, and the matching version, are loaded.
  * The Multiple Allele Code table is checked once per process, not once per donor.
* E: The messages on the match prediction Service Bus topics now carry their ids as application properties, so you can see the ids without reading the message body (for example, in Service Bus Explorer or in a dead-letter queue). The message bodies do not change. Properties without a value are not added.
  * `match-prediction-requests` and `match-prediction-results`: `MatchPredictionRequestId` and `SearchRequestId`.
  * `parallel-match-prediction-requests`: `SearchRequestId`.
  * `parallel-match-prediction-results`: `SearchIdentifier`.
* BF: When parallel match prediction fails while it finalises a run (for example, the batch result blobs cannot be read), the caller now learns that the search ended. Atlas sends a failed search-results-ready message (`StageReached` = `MatchPredictionCompletion`, with a short `FailureDetail` that does not include the exception text), Search Tracking gets a failed match prediction completion (`UnexpectedError`, with the exception), and a High-priority alert is raised. Before, nothing was sent, and the run was not finalised again. The run is still `FailedDuringCompletion` and is still not finalised again. If the search's result message was already sent before the failure, only the alert is raised; if Search Tracking already has a completion for the run, it is not sent a second one.

#### Search Tracking
* BF: When a repeat search fails validation (for example, there is no record of the original search), its `MatchingAlgorithmCompleted` search tracking event is no longer retried until dead-lettered. The matching algorithm attempt is now tracked before the request is validated, so the attempt is stored with the validation error. The same order is used for original searches, and for unexpected errors during validation.
* BF: Search tracking no longer stores every repeat search as "results sent" on 1 January 0001. `MatchingAlgorithm_ResultsSent` and `MatchingAlgorithm_ResultsSentTimeUtc` are now set only when a results notification (success or failure) is published, the same as for original searches.

#### Distributed Cache
* The code of the distributed cache (`IDistributedCacheProvider` in `Atlas.Common`) is in this version, but it is off: nothing uses it yet, and Terraform does not set its app settings `DistributedCache:ConnectionString` and `DistributedCache:ManagedIdentityClientId`, so it keeps nothing and no app connects to Redis. It was meant for 4.2.0, and came into this version with another change.

#### Terraform
* The `hashicorp/azurerm` provider is upgraded from 4.74.0 to 5.9.0 in `terraform/core` and `terraform/system-tests`. The minimum TLS version of the system-tests storage account and SQL server is now 1.2. It was meant for 4.2.0, and came into this version with another change.

### 4.0.1
* BF: A data refresh to HLA nomenclature version 3660 no longer fails while it recreates the HLA Metadata Dictionary. Batch inserts into Azure Table Storage now also have a size limit, not only a limit of 50 rows. Before, a batch of large rows (such as the serology to alleles lookup) could exceed the 4 MiB limit of a table batch, and the storage service rejected it (`413 RequestBodyTooLarge`). This change also applies to the import of the Multiple Allele Code Dictionary, which uses the same batch insert.
* BF: Faster matching searches. The two indexes on the `Donors` table of the matching algorithm databases that the donor join uses now have covering columns: `IX_Donors_DonorType_RegistryCode` includes `DonorId`, and `IX_DonorId` includes `DonorType` and `RegistryCode`. Before, SQL Server had to read the table for every candidate donor, and searches could time out. See [the data changelog](/Atlas.MatchingAlgorithm.Data/CHANGELOG_Data.md#401) for the migration.

### 3.0.0
* E: Updated .NET version from 6.0 to 8.0

### 2.1.0 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/8?closed=1))
The main goal of this version was to add the debug endpoints needed to enable automated end-to-end testing (E2E) of an existing Atlas installation.
A new public, open-source project has been released to host Atlas E2E tests: https://github.com/Anthony-Nolan/Atlas.Auto.Tests

#### IMPORTANT
* FBC: The feature flag, `useDonorInfoStoredInMatchingAlgorithmDb` has been removed in this version ([see section above](#210)).
  - Donor metadata will now only be read from the matching algorithm db.
  - If upgrading Atlas from a version before `1.6.0`, when the flag was introduced, then you should:
    1) First upgrade Atlas to `v2.0.3` (i.e., the version previous to this one).
    2) Run a data refresh job to populate the new metadata columns in the `Donors` table.
    3) Finally, deploy Atlas `v2.1.0`.

#### Debug
* E: A host of new endpoints has been added for the debug of the most critical and oft-used production workflows: Donor Import, Search, Repeat Search and Scoring.
* E: New projects, `Atlas.Debug.Client` and `Atlas.Debug.Client.Models`, collate these debug endpoints into client libraries that can be used by the E2E tests.
  * These projects have been added to the build pipeline to generate NuGet packages and have their own changelogs.

#### WMDA Validation Set 4
* E: `ManualTesting` projects have been refactored and enhanced to allow running of the new WMDA validation dataset for exercise 4. See [Manual Testing README](/README_ManualTesting.md#match-prediction-validation-using-wmda-datasets) for more details.

#### Search Performance
* E: Reduced RAM usage by handling blob data using streams.

#### Bug Fixes
A variety of non-critical bug fixes:
* BF: Donor import message will no longer dead-letter due to `DuplicateDonorFileImportException`.
* BF: `StoreOriginalSearchResults` ignores multiple plays of the same `matching-results-ready` message and will no longer throw `DuplicateKeyException` in this edge case.
* BF: Failed `updated-searchable-donors` messages will now be applied upon replay (assuming the underlying issue has been addressed between attempts).
* BF: Exceptions thrown on startup of `MatchingAlgorithm.Functions.DonorManagement` app have been resolved by making `MessageReceiverFactory.GetMessageReceiver` threadsafe.

### 2.0.3 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/11?closed=1))
- E: Added new terraform var, ELASTIC_SERVICE_PLAN_FOR_PUBLIC_API, to control whether a separate elastic service plan will be created for the Public API app, or whether it will run on the same elastic plan as all other functions apps.
  - See [Configuration README](/README_Configuration.md#shared) for important release notes.
  - See [this ADR](/ArchitecturalDecisionRecord/Phase2/010-Elastic_Plan_for_Public_API_Optional.md) for general info.
  - Note: the existing terraform var, `SERVICE-PLAN-MAX-SCALE-OUT`, has been renamed to `ELASTIC-SERVICE-PLAN-MAX-SCALE-OUT`. It has the same default value of `50`.

### 2.0.2 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/10?closed=1))
#### Match Prediction
- E: Optimisation: do not load haplotype frequencies into memory when the subject is high-res typed and does not require imputation.

#### Support
- E: Added `InnerException` name to the App Insights custom event that logs HLA expansion failures.
- E: Added new endpoint to allow `updated-searchable-donors` message to be re-published for a given donor, in the event the original message failed to be applied. [See Support README for more info](/README_Support.md#re-publish-failed-updated-searchable-donors-messages).
- BF: For scheduled, automated data refresh attempts, do not throw an exception if a new HLA nomenclature version has not been detected.

### 2.0.1 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/9?closed=1))
- E: Atlas can now be configured to reject Full mode import files. See [Donor Import README](../README_DonorImport.md#full-mode) for more details.
- E: For donor import `EmptyDonorFileException`: alert description now contains the name of the failed file instead of the exception stack trace.

### 2.0.0 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/7?closed=1))
Major version number bump due to breaking change in the client. See [client changelog](../Atlas.Client.Models/CHANGELOG_Client.md) for details.

* E/BF: Null allele vs. expressing HLA typing is no longer assigned the grade of `Mismatch`, and instead is assigned the new grade, `ExpressingVsNull`.
   * The most visible outcome of this change is that the match count calculated by scoring will now align with that of matching in this edge case.
   * This can be interpreted as either an enhancement or a bug fix, depending on user expectations.

### 1.6.3 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/6?closed=1))
- E: Terraform-mediated migration of classic Application Insights to workspace-based Application Insights.
  - This required the creation of a new Log Analytics workspace, named `<env>-ATLAS`
  - New release variables have been added to determine the workspace daily quota (default: unlimited) and SKU (default: PAYG).
  - Note: terraform may recreate the feature flag, `useDonorInfoStoredInMatchingAlgorithmDb`, due to [this bug](https://github.com/hashicorp/terraform-provider-azurerm/issues/23315).
    - If so, the flag will need to be manually re-enabled post release.

### 1.6.2 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/5?closed=1))
- BF: Fix for a failing search request by enhancing the scoring HMD lookup to support ambiguous molecular typings that only expands to null alleles.

### 1.6.1 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/4?closed=1))
- E: Indexes on several matching algorithm db tables have been add/amended to improve performance, based on Azure recommendations.

### 1.6.0 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/2?closed=1))
This version has a significant set of changes that were prompted by the integration of Atlas into WMDA Search and Match. Several of them are around handling of searches with very large resultsets, improvements to donor import reporting, and bug fixes identified during testing.

#### Blob Storage
* BF: Stopped excessive number of `CreateContainer` API calls being made during blob download.

#### Search
* E: Ensure all failed search requests are reported as completed by routing dead-lettered search request messages to the `search-results-ready` topic, with the appropriate failure information.
* E: Added performance logs for initial search.
* BF: all search-related logs are now being tagged with the search request ID to allow complete end-to-end tracking of a search request via Application Insights.
* E: Added matching request start time to result set.
* BF: Allows matching requests to fail - and not stall - in the event of memory issues, by disabling Auto-Heal on matching algorithm function app.
* E: Specify additional subscriptions for `search-results-ready` topic via release var.
* E: Large search result sets can be written to multiple files. 
  * Result files will now be split into two types:
    * Search summary - this will be a single file containing all search result metadata, e.g., number of matches, the original search request, etc.
    * Search results - these will be written to 1 or more files, each containing a maximum number of results (this is a configurable setting `AzureStorage:BatchSize`).
  * Search results will still be written to one file along with search summary if batch size (`SearchResultsBatchSize`) is set to a value less than or equal to '0'. 
  * Default value for 'SearchResultsBatchSize' is '0'.
* BF: searches (and repeat searches) were failing when Atlas tried to lookup info on a matching donor that had been deleted from the donor store.
  - This problem was exacerbated by hundreds of thousands of donors updates being submitted to Atlas, which meant the matching algorithm was behind donor store for several hours.
  - Dependency on the donor store during search runtime has been removed. Now all donor metadata needed for search is stored within the matching algorithm db and added to the matching result model to be made available during match prediction and repeat search.

#### Repeat Search
* E: Ensure all failed repeat search requests are reported as completed by routing dead-lettered search request messages to the `repeat-search-results-ready` topic, with the appropriate failure information.
* E: Specify additional subscriptions for `repeat-search-results-ready` topic via release var.
* E: Ability to save search results in multiple files ([see Search section](#writing-of-search-results) for further info).
* BF: `StoreOriginalSearchResults` function can now successfully process failed searches and successful searches with no matching donors.

#### Scoring
* BF: DPB1 match category is now being calculated when the locus typing contained a single null allele, by treating the locus as homozygous for the expressing allele.
* E: Scoring feature now also calculates whether a position is antigen matched or not.
* **FBC: Positional locus scores are now aligned to donor typing, instead of to the patient typing.**
  * E.g., Given a locus with a single mismatch where patient typing 1 is mismatched to donor typing 2, `ScoreDetailsAtPositionTwo` will be assigned the mismatch score.

#### Donor Import
* E: Symmetric check of donors absence/presence in Atlas storage via new function `CheckDonorIdsFromFile`.
* E: Check of donor/CBU fields within Atlas donor store via new function `CheckDonorInfoFromFile`.
* E: Tagged donor import logs with the donor import file name.
* E: Improved reporting of donor import results:
  * Failed donor updates logged to a new table within shared database, `Donor.DonorImportFailures`.
    * **FBC**: Invalid donor creates/updates are now logged instead of throwing error.
  * New topic `donor-import-results` reports succcessful and failed import results.
  * New `FailedDonorCount` column added to `Donors.DonorImportHistory` to reflect number of donors were not updated.
* E: Automatically re-publish dead-lettered donor updates that failed to be consumed by the matching algorithm. This is distinct from "replay", as the update is regenerated from latest version of the data held in the donor store, which may have changed since the original dead-lettered update was published.

#### Match Prediction
* E: Prevent large result sets from blocking the completion of smaller search requests by improving the queuing of match prediction requests within activity functions.
* BF: Locus `PositionalMatchCategories` are now re-orientated in line with scoring results.
* E: Add file name to AI event that logs a failed HF set import.
* BF: Added measures to prevent the same HF set import request being processed by multiple workers which leads to database conflict errors.
* E: Haplotype frequencies from a failed file upload are deleted from the db as part of import clean up.
* E: Match probability can now be calculated for subjects typed with HLA that is invalid in haplotype frequency set HLA version, but is valid in matching algorithm HLA version.
* BF: Corrected the handling of subjects typed with a null allele that map to a small g group.

#### Data Refresh
* E: Job will automatically retry when the matching algorithm database is asleep/unavailable.

#### Manual Testing
- E: Exercises 1 and 2 of the WMDA consensus dataset can be run via new locally-running functions added to `Atlas.ManualTesting.Functions.WmdaConsensusDatasetFunctions`.
- E: Transform haplotype frequency dataset file that failed import due to the presence of an invalid typing via new locally-running function added to `Atlas.ManualTesting.Functions.HaplotypeFrequencySetFunctions`.
- E: Retrieve search performance and failure information via new locally-running function added to `Atlas.ManualTesting.Functions.SearchOutcomesFunctions`.

#### Debugging
- E: Http-triggered functions added for debugging of scoring and match prediction:
  - Matching algorithm functions app: GET `ScoringMetadata`, `Dpb1TceGroups`, and `SerologyToAlleleMapping`.
  - Match prediction functions app: POST `Impute` and `MatchPatientDonorGenotypes`.
- BREAKING: URL of all debug endpoints (including those added before this version) now have `/debug/` as a route prefix.


### 1.5.0 ([issue list](https://github.com/Anthony-Nolan/Atlas/milestone/1?closed=1))

#### API Documentation
* Added new http function that generates a JSON schema for the requested ResultSet client model.

#### Deployment & Integration
* Atlas client models and donor import schema now published as NuGet packages to simplify task of integration.
  * Build pipeline extended with tasks for generating NuGet packages.
  * Donor import file schema and "Common" models moved to new, standalone projects so they can be published as packages.

#### Donor Import
* Bug fix: New `DonorImport` function added to publish the donor update messages that keep the matching algorithm donor store in sync with the donor import donor store. This is to prevent messages from being lost if the app restarts during donor import. A second timer function cleans up expired updates to keep the update repository from getting too large.
* Donor import validation errors now logged as custom events to Application Insights.

#### Manual Testing
* New projects have been added to permit the validation of the match prediction algorithm using an externally generated dataset.

#### Matching Algorithm
* Fixed bug where, in certain cases, potential and exact match counts per donor were not being calculated correctly.
* Matching algorithm results notification extended with failure information, including the number of times a failed search has been attempted thus far, and how many attempts remain.

#### Match Prediction
* New endpoint added that allows match prediction to be performed without running a full search. It accepts batches of match prediction requests: one patient vs. a set of donors. Results are written out to blob storage, and a notification sent to a new topic: `match-prediction-results`.
* Fix for bug where predictive match categories were not being consistently applied to different loci, despite them having the same match probability percentage values.

#### Search
* Search results notification has been extended with failure information, including:
  * the stage of failure,
  * the number of times matching has been attempted and how many attempts remain,
  * and whether search as a whole will be retried.

#### Support
* Decreased Time To Live on `audit` service bus subscriptions to avoid topic maximum size limit being reached due to old messages not being cleared. The value has been set to 14 days, which should be enough time for debug/support purposes.

### 1.4.2

#### HLA Metadata Dictionary
* Fix for bug where HMD lookup failed for a decoded MAC that included a deleted allele with an expression suffix.

### 1.4.1

#### Deployment
* Fixes made to build pipelines and terraform files.

### 1.4.0

#### Matching Algorithm

* New Batch scoring endpoint added, to allow standalone scoring feature to be run on multiple donors at once
* Performance improvements greatly improve speed of 1-3 mismatch searches, particularly in very large installations

### 1.3.0

#### Technical 

* Framework updated from .det core 3.1 to .net 6.0.
* Azure functions SDK updated from v3 to v4.

#### Donor Import

- New "changeType" supported for donor import files = `NU` = Upsert ("new or update") - allowing a consumer to provide a donor that should be added or updated, without caring whether that donor was already tracked by Atlas. 
* New config settings added to allow disabling of notifications when: 
  * File successfully imported
  * Donor deletions were attempted for donors that were not tracked in Atlas

#### Matching Algorithm

* Bug fixed where overall match confidence could be assigned "Permissive Mismatch" when non-DPB1 mismatches were known to be present

#### Match Prediction

* Major performance improvements have significantly reduced the time taken for match prediction with large haplotype frequency sets
* Bug fixed where some haplotypes were included twice in the probability calculations

#### MAC Dictionary

* Alerts are now sent when the MAC dictionary import fails

#### Search 

* Atlas can now filter donor results based on registry codes
* Dpb1 Mismatch Direction is now returned in Scoring results from searches.
* Search result now contains details about the search criteria used to initiate the search.
* Search result now contains details about the Haplotype Frequency sets used for match prediction, for both patient and donor results.

### 1.2.0

- Fixed scoring issue in which some DPB1 pairs were erroneously classified as a Non-Permissive Mismatch, when in reality they should be Permissive.
- `PermissiveMismatch` match grade has been removed and will no longer be assigned - see [Client Changelog](../Atlas.Client.Models/CHANGELOG_Client.md) for more details on this change. 

### 1.1.1

- All enum values will now be serialised to strings, to allow ease of parsing the serialised results files / http responses for external consumers, and for human-readability.

### 1.1.0

#### Changed
- Matching and Match Prediction algorithms are now able to run at different HLA nomenclature versions.
  - MPA will now use the HLA versions of the haplotype frequency sets referenced during match probability calculations.
  - Matching will continue to use the HLA version that was set at the time of the last successful data refresh.

### 1.0.1

#### Fixed
- Fix for bug that was preventing HLA metadata dictionary refresh to v3.44.0 of HLA nomenclature.

### 1.0.0

- First stable release of the Atlas product.

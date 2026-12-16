# Atlas.MatchingAlgorithm.Test.DataRefresh

Runs the Data Refresh end to end in the test process: the Data Refresh function app (`Atlas.MatchingAlgorithm.Functions.DataRefresh`)
and the precompute worker (`Atlas.MatchingAlgorithm.PrecomputeWorker`), against SQL Server, Azurite, the Service Bus emulator and Redis
in containers. It covers the Data Refresh cases of the E2E tests that are too slow or too disruptive to run against a shared environment.

The Atlas build does not run the tests that need the containers (category `InProcess`). It builds them into the "E2E" folder
of its "Tests" artifact, and the E2E pipeline (`Atlas.Auto.Tests`, stage "In-process Data Refresh") runs them from the build
it tests, with `run-in-containers.sh`. The Atlas build runs the other tests of this project with the unit tests.

## Tests

| Test | Manual case | What it checks |
|---|---|---|
| `DataRefreshHappyPathTests` (with Redis, without Redis) | TC-99, Happy path | A manual refresh empties the dormant database, leaves the active one as it is, and runs every stage, and its record has the right values during the refresh and after it. The worker computes every batch, and the example donors have their donor, log, HLA and genotype set rows, which agree with the debug endpoint `ComputeGenotypeSets`. Support gets the notifications and no alert, the completion message says the refresh succeeded, and the apps write to Redis only when the cache is on (keys beyond those that the import of the frequency set writes). |
| `FailedPrecomputationBatchesTests`, unreachable database | TC-101, Failed Precomputation Batches Below Threshold | The worker starts with the connection string of a server that does not exist, so its batches fail, get one retry and fail for good. After the first of them the worker is fixed (its host restarts) and computes the rest, retries included. The run is `CompletedWithFailures`, the refresh succeeds, and support gets one medium-priority summary alert, whose text is checked in full. |
| `FailedPrecomputationBatchesTests`, below threshold | - (a variant of TC-101: see below) | The worker starts broken (its frequency-set lookup times out) and fails exactly 2 batches, for good; the worker is fixed and computes the rest. The failed donors are below the threshold (0.75), which all of them failing would be above. |
| `FunctionCatalogTests` | - | Unit tests of the hosting: every function of the Data Refresh app is one the test host can run. They need no containers, and the Atlas build runs them with the unit tests. |

Each test takes 2 to 5 minutes, mostly the migrations of the five databases and the refresh's own polling.

The two tests of `FailedPrecomputationBatchesTests` break the worker in different ways:

| | Unreachable database (TC-101) | Below threshold (the variant) |
|---|---|---|
| How the worker is broken | `ConnectionStrings:MatchPredictionSql` to a server that does not exist: the precomputation counts it as an error of unknown cause | The frequency-set lookup throws a `TimeoutException`: a known temporary error |
| What a batch does | Tries every group, then fails | Stops at the first group, and fails |
| Failed batches | Those that fail for good before the worker is fixed | Exactly 2 |
| `MaxBatchRetries` / `MaxFailedDonorFraction` | 1 / 1 | 0 / 0.75 |

## Testiny

`[TestinyCase(101)]` on a test or a fixture links it to the manual case TC-101. `run-in-containers.sh` writes the NUnit XML results
to `<results folder>/nunit/Atlas.MatchingAlgorithm.Test.DataRefresh.xml`, with the case as the property `TestinyCase`. The
"Testiny results" stage of the E2E pipeline reads the links from such files (see "Testiny" in the README of `Atlas.Auto.Tests`).
It finds this file only once the stage "In-process Data Refresh" publishes the `nunit` folder as an artifact
`test-results-<name>-<attempt>`. Until then the links have no effect.

When the tests leave out only minor steps of the case, give the coverage in percent: `[TestinyCase(99, coverage: 90)]`. Above 85
the pipeline writes the result of the tests to the case. At 85 or below it only adds a comment.
This needs the threshold in `pipeline/Publish-TestinyResults.ps1` of `Atlas.Auto.Tests`. Without it, any coverage below 100 only adds
a comment.

TC-101 is linked in full. TC-99 is linked at 90: `DataRefreshHappyPathTests` leaves out the tables of the HLA Metadata Dictionary
in storage (steps 6 and 7), the replicas of the worker's container app (step 12), the import of a donor from a file, and
`LastSafelyProcessedDonor` of the record (a part of step 5: the app writes it only from the third batch of 2000 donors).

## How the apps are hosted

- **Data Refresh app**: a generic host with what the app's `Program` registers (`Startup.ConfigureSerialization`,
  `Startup.ConfigureLogging`, `Startup.Configure`), its `local.settings.template.json` and `host.json`, and the test settings on
  top. The Functions host is not used: `FunctionTriggerAdapter` runs the functions of the app (from their `[Function]`
  attributes, see `FunctionCatalog`) as the host would:
  - Service Bus triggers, dead-letter queue triggers included: a processor per trigger, which completes a message on success and
    abandons it on an exception, with the lock renewal of `host.json`. The message body is bound with the serializer of the
    app's `WorkerOptions`. Only triggers that complete their messages automatically (on the trigger, or by `host.json`) are run.
  - Timer triggers: their six-field CRON schedules, without overlap.
  - HTTP triggers: invoked by the test (`InvokeHttp`).
- **Precompute worker**: `WebApplicationFactory` over its `Program`, with its `appsettings.json` and the test settings on top.
  It takes 4 batches at a time, as Terraform deploys it (`MATCHING_PRECOMPUTE_WORKER_MAX_CONCURRENT_CALLS`); the broken workers
  of `FailedPrecomputationBatchesTests` take one at a time, so that only a few batches fail for good.
- The settings are the apps' local defaults (`local.settings.template.json`, `appsettings.json`), with the test settings on
  top: not the values Terraform deploys, except where a test setting says so.
- Both use the file-backed HLA Metadata Dictionary (version 3330) and MAC dictionary of the tests, and write their telemetry to one
  log file per app, which is attached to the test result.
- Settings are read once, as in Azure. To change a setting of an app, as support would, a test restarts its host.

## Data

Each test creates its own databases (prefix `InProcessTests:DatabaseNamePrefix`) and topics, and removes them at the end.
The database names are the same in each run, and each test empties Redis: do only one test run at a time against a SQL
Server and a Redis.
It seeds 40 donors into the donor store, typed from two haplotypes, and a global haplotype frequency set of those two haplotypes.
A and B are typed at the first field (XX codes): the precomputation stores genotype sets only for typings that are ambiguous at
small g group level.
The happy path test adds the example donors (`TestData.ExampleDonors`), one for each way to store a typing: unambiguous (nothing is
stored), ambiguous at C, at DQB1, at both, or at A and B, and not represented by the frequency set. It also puts old rows into both
transient databases: the refresh must delete those of the dormant database, and keep those of the active one.

## Running locally

1. Start the containers, as `run-in-containers.sh` does: SQL Server Developer (the matching migrations use `ONLINE` index
   operations), Azurite, the Service Bus emulator (its SQL Server can be the same one) and Redis.
2. Set `RUN_DATA_REFRESH_IN_PROCESS_TESTS=1` and `InProcessTests__SqlServerConnection` (the server, with no database).
   Any other setting of `appsettings.json` can be overridden in the same way.
3. `dotnet test Atlas.MatchingAlgorithm.Test.DataRefresh`

`InProcessTests__KeepDatabases=true` leaves the databases of the last test in place, to look into them.

## What it does not cover

- The Azure Functions host itself: its trigger bindings, scaling, and the real `host.json` behaviour beyond the lock renewal,
  concurrency and auto-completion; and the function invocation telemetry of `ConfigureFunctionsApplicationInsights`.
- Azure SQL scaling of the transient databases (`AzureManagement:Database:ServerName` is "local", so nothing is scaled).
- Managed identities, Key Vault references and the app settings that Terraform deploys (beyond the worker's concurrency).
- The WMDA download of HLA nomenclature: the dictionary is file-backed, at version 3330.
- The donor import that fills the donor store: the donors are written straight to the database.
- Volume: a few dozen donors, not a registry.
- Service Bus limits of the emulator: a lock of at most 5 minutes and a time to live of at most 1 hour, so `host.json`'s
  2-day lock renewal is not exercised in full.

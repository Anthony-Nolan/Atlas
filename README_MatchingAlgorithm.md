# Summary
Service for the matching, non-predictive portion of the Atlas Search Algorithm.

## Table of Contents
- [Feature Documentation](#feature-documentation)
- [Technical Documentation](#technical-documentation)

## Feature Documentation

The primary purpose of the search algorithm is to run a MUD or CBU search.
A search involves receiving some patient HLA, and returning all donors that are a potential match for that HLA.

A search request requires the following criteria:

- Donor type
  - `Adult` (MUD) or `Cord` (CBU) - only the specified donor type will be returned
- Match Criteria
  - Allows specification of an allowed number of mismatches, both overall and per locus.
  - If a donor exceeds either the total mismatch count, or any per locus count, it will not be returned
  - Some loci (Dqb1, C) are optional - if omitted, matching will not be run against these loci
- Scoring Criteria
  - Allows specification of which loci should be scored, if any.
  - Allows specification of which loci should excluded from aggregation of score results, if any.
- Search Hla Data
  - The HLA data to search against (usually the HLA typing of the patient - but can be any set of valid HLA typings, such as "alternative phenotype", or a test phenotype as Atlas does not store any patient information)
  - All known HLA should be provided, even if that locus is omitted from matching, as it may be used by scoring, when enabled.

### (1) Matching

The matching stage involves selecting potentially matching donors from the database to return from the search.

Matching is performed on a per locus level - each locus can be a 0/2, 1/2, or 2/2 match.
As each locus has two positions, matches can be in differing orientations.

We refer to matches as 'cross' or 'direct': (*P = patient, D = donor*)

- Direct: P1 <=> D1, P2 <=> D2
- Cross: P1 <=> D2, P2 <=> D1

The worst match considered is a P-group level match ([deemed "AI3" in the WMDA matching framework](https://www.nature.com/articles/bmt2010132)) - i.e. the donor and patient typings share at least one P-group. Hence our matching strategy only considers P-groups for both molecular and serological typings.

### (2) Scoring

Once all matches have been retrieved, they can be scored.

This involves:

#### (a) Grading

Each locus/position will be assigned a match grade, which will indicate the quality of the match:

|Typing Methods|Match Grade|Description|
|--------------|-----------|-----------|
|**_Expressing vs. Expressing:_**|
|Both types are molecular|gDNA|Same nucleotide sequence across entire gene.|
|Both types are molecular|cDNA|Same nucleotide sequence across coding regions only.|
|Both types are molecular|Protein|Same polypeptide sequence across coding regions only.|
|Both types are molecular|G group|Same nucleotide sequence across ABD only.|
|Both types are molecular|P group|Same polypeptide sequence across ABD only.|
|One or both types are serology|Associated|Corresponding antigens are matched at associated level.|
|One or both types are serology|Split|Corresponding antigens are matched at split level.|
|One or both types are serology|Broad|Corresponding antigens are matched at broad level.|
|Any|Mismatch|Alleles do not match|
|**_Null vs. Null:_**|
|Both types are molecular|gDNA|Same nucleotide sequence across entire gene.|
|Both types are molecular|cDNA|Same nucleotide sequence across coding regions only.|
|Both types are molecular|Partial|Same name AND have partial g/cDNA|
|Both types are molecular|Mismatch|Mismatch at the molecular level but would be considered a match at the clinical level (i.e., assigned a match count of 1).|
|**_Expressing vs Null:_**|
|Any|ExpressingVsNull|Mismatch at the molecular level but may be matched at the clinical level in a homozygous scenario ([see below](#matching))|


#### (b) Confidence

Each locus/position will be assigned a confidence, which indicates how likely the match is:

|Confidence Level|Resolutions|
|----------------|-----------|
|Definite|Both typings are molecular, and single allele resolution.|
|Exact|Both typings are molecular and map to a single P group.|
|Potential|Applies to all other pairs of matching types not described above, of any typing resolution.|
|Mismatch|The two types are mismatched; they can be of any typing resolution.|

#### (c) Antigen-level matching

Each scored position will be assessed for whether it is an antigen match or not.
See [LocusPositionScoreDetails.IsAntigenMatch](/Atlas.Client.Models/Search/Results/Matching/PerLocus/LocusPositionScoreDetails.cs#ln29) for documentation of how this is calculated.

#### (d) Ranking

The results will be ordered by a number of factors, including:

- Total mismatch count
- Weighted match grades
- Weighted match confidences

(The weightings are in the `GradeWeightings` and `ConfidenceWeightings` tables of the persistent database, so they can be changed with SQL, without a re-deploy. Each app process reads them once and keeps them: after a change, restart the Matching Algorithm and Repeat Search functions apps.)

N.B. The search team may want to account for other factors when viewing results, such as donor age, CBU cell count, etc - presentation of the final match list is deemed the responsibility of the consumer that initiated the Atlas search, as it would hold the additional patient and donor data needed to make such front-end, user-facing decisions.

#### Miscellaneous

- Scoring of P- and G-group typings has been implemented and requires validation (TODO: #748).

### HLA Interpretation
As explained above, matching is performed at the P-group level and scoring requires additional knowledge of HLA typings (termed, "HLA metadata") to grade a match. This is achieved by looking up HLA typings in the **HLA Metadata Dictionary (HMD)**. Consult the [HMD README](/README_HlaMetadataDictionary.md) for information on [how HLA typings are interpreted](/README_HlaMetadataDictionary.md#hla-conversion) and how this can impact matching and scoring (especially when [comparing serology to molecular typings](/README_HlaMetadataDictionary.md#conversion-between-serology-and-molecular-typings)).

### Handling of Null Alleles
Null/non-expressing/"N" alleles are those HLA allotypes that do not result in a protein.

#### Matching
As matching is performed at the P-group level, if one of the two positions is an "N" allele, then only the P-group(s) of the expressing typing will be considered, i.e., the locus will be treated as homozygous for the expressing P-groups. 

E.g., `A*03:01,01:11N` will be treated as `A*03:01P,03:01P`, and would be assigned a match count of 2 when compared to another typing with the same pair of P-groups, such as `A*03:01,03:01`, `A*03:20,03:112`, `A*03:411,02:43N`, and so on.

#### Scoring
Null alleles have their own match grades ([see section on Grading](#a-grading)).

In the first versions of Atlas, any comparison of null allele to an expressing typing would immediately be graded as `Mismatch`, even where the locus had a match count of 2 due to being treated as homozygous during matching. The discrepancy between matching and scoring results was deemed confusing by end-users. To remedy this, a new match grade, `ExpressingVsNull`, was added for use in this special case, and the score count now aligns with the match count.

#### MAC Interpretation
Null alleles present in the decoded/expanded allele string of a MAC are _not_ considered when matching or scoring. This behaviour was explicitly requested by the search coordinators and clinical scientist on the search algorithm development team as the expressed allele is more likely to be the true result (with some exceptions), and consideration of the null allele during search leads to undesirable results. Until the Transplant Centre updates the patient with a typing that specifies that there is a null allele, search coordinators work on the basis that the typing is expressed - and so Atlas ignores any null alleles in decoded MAC strings.

## Technical Documentation

### Projects

The solution is split across multiple projects:

#### Code Projects

- Atlas.MatchingAlgorithm
  - This project contains the actual business logic of the search algorithm
- Atlas.MatchingAlgorithm.Api
  - An ASP.NET Core WebApi wrapper exposing functionality from the algorithm project
  - Note that this is *NOT* the entry point to the application in deployed environments. Due to restrictions around long running requests when deployed in Azure, 
  this api will not be exposed.
  - Instead, the API is used for testing - it can be used locally for ease of development, and the performance and validation test projects rely on the API
- Atlas.MatchingAlgorithm.Client.Models
  - Exposes models needed to integrate with the search algorithm service from other services
- Atlas.MatchingAlgorithm.Common
  - Shared internal models / interfaces between the logic and data projects.
- Atlas.MatchingAlgorithm.Data
  - Manages the transient database, i.e. pre-processed donor data. Entity Framework is used to manage the schema, but *NOT* for querying the data
- Atlas.MatchingAlgorithm.Data.Persistent
  - Manages the persistent database, i.e. any data that does not require re-processing regularly.
  - Uses Entity Framework for schema management and querying
- Atlas.MatchingAlgorithm.Functions
  - Azure Functions App - this is the main entry point for the algorithm, as many of its features are long running and better suited to a functions app than a 
  traditional web api.
  - Note that this app should always be deployed to an *app service plan* not a consumption plan - as we require the longer timeout of an app service plan, 
  plus we do not want the app to automatically scale
- Atlas.MatchingAlgorithm.Functions.DataRefresh
  - Azure functions app responsible only for the data refresh
  - Requests a refresh manually, or on a timer when auto-run is on and a new HLA nomenclature version is available
  - Runs the refresh, re-requests stalled refreshes, and runs the cleanup
- Atlas.MatchingAlgorithm.Functions.DonorManagement
  - Azure functions app responsible only for ongoing donor imports / updates
  - Needs to be an independent app so that the three-monthly full data refresh can disable these functions for the duration of the refresh
- Atlas.MatchingAlgorithm.PrecomputeWorker
  - Worker service (not a functions app) that computes the donor genotype sets of data refresh stage 65
  - Runs on Azure Container Apps, and scales on the messages of its Service Bus subscription
  - See [Donor Genotype Precomputation](#donor-genotype-precomputation-data-refresh-stage-65)

#### Test Projects

- Atlas.MatchingAlgorithm.Test
- Atlas.MatchingAlgorithm.Test.Integration
- Atlas.MatchingAlgorithm.Test.Validation
  - These projects are covered in detail in the testing section below.
- Atlas.MatchingAlgorithm.Performance
  - A rudimentary harness for collating performance data of search times.
  - Relies on hitting an API, so is only useful locally for now
    - To run on deployed environments we'll need to add auth to the API project and deploy to the relevant
        environment


### Storage

- Note that the matching data project maintains two databases, referred to as "A" and "B". EF core will use the app setting for database "A" by default, 
defined in `ContextFactory.cs`. To locally test the hot-swapping feature, migrations will need to be run manually against both databases, A and B. In many cases just picking
 a database and always using one will be ok for local development, as the swap will only occur when the data refresh job is run.

- **Important Note Regarding Migrations:** The `MatchingHlaAt<Locus>` tables are so large that the entity framework migration runner has been known to struggle to 
cope with large migrations of existing data.
  - In such cases the data may need to be manually migrated
      
### Pre-Processing

The service has three pre-processing stages that will need to be run locally before it will be possible to run a search.

Note that steps 2 and 3 are only independent when running a "full" data refresh - i.e. importing all donors into a fresh database, then processing hla. This full refresh will only happen when the algorithm is first deployed, and from then on every three months when the underlying WMDA-provided HLA information changes. The continuous donor import for new/updated donor information will import the donor and process HLA in the same step.

#### (1) HlaMetadata Dictionary

The "Hla Metadata Dictionary" is a set of azure cloud storage tables containing nomenclature information about HLA ([see HMD README](/README_HlaMetadataDictionary.md)).
The pre-processing job fetches up to date information from WMDA, and populates these tables with the information necessary to run a search.

- Start the job by POST-ing to the Triggering the `CreateLatestVersion` endpoint, in Swagger
- The job is expected to take several minutes to run to completion
- The job will need re-running whenever:
  - (a) The schema is changed
  - (b) The data from WMDA is updated (every 3 months)

#### (2) Donor Import

The donors against which we run searches are imported from the Atlas master data store, maintained in the "DonorImport" component.
We only store as much information as is needed for a search - ID, Donor Type, and HLA information.

- Start the job by triggering the `RunDonorImport` function
- The job is expected to take several hours to run
- The job will only be re-run in full when WMDA publish a new version of the HLA Nomenclature (every 3 months).

#### (3) Hla Processing

For each donor, we expand all hla into corresponding p-groups, and store a relation in the appropriate `<MatchingHlaAt<Locus>` table

- Start the job by triggering the `ProcessDonorHla` function
- The job is expected to take multiple hours to run
- The job will only be re-run in full when WMDA publish a new version of the HLA Nomenclature (every 3 months).

### Donor Genotype Precomputation (Data Refresh stage 65)

The data refresh stores the imputed genotype set of each donor, so that a search does not have to impute the donor
again. Each donor gets at most one row in `DonorSubjectGenotypeSets` for each of the four combinations of loci
(`AllowedLociKey`):

| `AllowedLociKey` | Loci |
|---|---|
| `ABCDrb1Dqb1` | A, B, C, DRB1, DQB1 |
| `ABCDrb1` | A, B, C, DRB1 |
| `ABDrb1Dqb1` | A, B, DRB1, DQB1 |
| `ABDrb1` | A, B, DRB1 |

Each row points to a row in `SubjectGenotypeSetValues`. Donors that need the same value share one value row. Both tables
are in the transient database.

A donor gets no row for a combination at which its typing is **unambiguous at small g group** (one small g group at
both positions of every locus of the combination, ATL-478). Search computes such a set live without the haplotype
frequency set, as quickly as it reads a row, so storing it would only add rows. See
[Donors that are not precomputed](README_MatchPredictionAlgorithm.md#donors-that-are-not-precomputed).

Stage 65 (`DonorGenotypePrecomputation`) runs after the index recreation (stage 60) and before the scale-down of the
database (stage 70). So the database is still at the refresh size while the stage runs. The stage writes only to the
dormant database: the database that the refresh fills.

#### Turning the precomputation off

An installation that does not use match prediction does not need the stored sets. `DonorGenotypePrecomputation:Enabled`
(default `true`) turns the precomputation on or off for the installation. The Data Refresh app and the Donor Management
app read it. Terraform: `MATCHING_DONOR_GENOTYPE_PRECOMPUTATION_ENABLED` (ATL-488).

When it is `false`:

- Stage 65 does no work. It sends no batches and does not wait for the workers. The refresh marks the stage as complete,
  and continues with stage 70.
- A donor import does not precompute the donors that it writes: the Donor Management app, and the queued donor updates
  of stage 80.
- Search imputes every donor live. Keep the Public API switch `AtlasFunction:Search:DefaultUsePrecomputedGenotypeSets`
  at `false`, or its share `AtlasFunction:Search:UsePrecomputedGenotypeSetsRequestPercentage` at `0`. Terraform checks
  this.

A change of the setting does not delete the stored sets. They are deleted as before, whatever the value: the data
deletion (stage 20) removes all the sets of the refreshed database, and a donor update removes the sets of that donor.
So after the first refresh with the setting off, the refreshed database has no stored sets.

#### How the stage works

1. **Build.** The stage groups the donors with set-based SQL, over all donors at once. A group holds the donors that
   have the same typing at the loci of one `AllowedLociKey`, the same registry code and the same ethnicity code. So the
   stage computes each distinct value only one time. The lowest donor id of a group is its representative. The stage
   cuts the groups into batches of `GroupsPerBatch` groups. The groups of one registry and ethnicity are next to each
   other, so a batch usually needs only one haplotype frequency set.
2. **Dispatch.** The stage sends one message for each batch to the `donor-genotype-precomputation-requests` topic. The
   message holds only ids. The worker reads the batch from the database.
3. **Compute.** The precomputation workers (`Atlas.MatchingAlgorithm.PrecomputeWorker`) read the
   `precomputation-worker` subscription. For each group of a batch, a worker imputes the genotype set of the
   representative donor, with the haplotype frequency set of the registry and ethnicity of the group. First it checks
   whether the typing is unambiguous at small g group for the group's combination. Such a group is recorded as done
   with no value (`SubjectGenotypeSetValueId` = 0), and its donors get no rows. Then the worker stores the other
   values, writes the donor rows, and records the result of the batch. For each message, the worker reads the
   refresh record that the message names. When the record is open, the worker writes to the database of the record.
   When the record is closed, the worker skips the message.

   Before a worker replica takes its first message, it loads the HLA Metadata Dictionary tables that imputation reads
   (`PreWarmMatchPredictionCaches`), at the version of each open refresh record and of each active haplotype frequency
   set. Until a table is loaded, each lookup in it is a single-row Table Storage read, and a new replica takes its
   first batches at once. The warm-up is best effort: when it fails, the worker logs a warning and starts. The worker
   waits for it for at most 2 minutes (`WarmUpTimeLimit`): then it logs a warning and starts, and the tables continue
   to load in the background. With no open refresh record, it warms nothing. A frequency set imported during the
   stage, at a version that no active set had, is not warmed: its tables load when they are first used.
4. **Timers.** Functions of the Data Refresh app move the batches and the run. They act only on a running run of an
   open refresh record that has completed stage 60, has not completed stage 65, is not paused, and has no pending
   manual decision. So they do not keep a scaled-down dormant database awake.
   - `RequeueFailedPrecomputationBatches` (every 5 minutes): sends a failed or abandoned batch again, up to
     `MaxBatchRetries` times. After that, it marks the batch as permanently failed.
   - `MarkAbandonedPrecomputationBatches` (every 15 minutes): marks a batch as abandoned when the lease of its worker
     has expired.
   - `AbandonDeadLetteredPrecomputationBatches`: marks the batch of a dead-lettered message as abandoned.
   - `FinaliseCompletedPrecomputationRuns` (every 5 minutes): completes the run when every batch has results or has
     permanently failed.
5. **Wait.** The stage reads the run every `PollIntervalSeconds`, and logs the count of batches in each status. When no
   batch finishes for `StallAlertMinutes`, the stage sends one high-priority stall alert. It can send another alert only
   after a batch finishes again. A poll that fails with a temporary database error does not stop the stage: it reads
   the run again at the next poll. When the polls fail for `StallAlertMinutes`, the stage fails.
6. **Report.** When the run is complete, the stage counts the failed donors. A failed donor is in a group that failed
   for one or more `AllowedLociKey` values. A group that is unambiguous at small g group has no stored set, but it has
   not failed.
   - At or below `MaxFailedDonorFraction` of all donors: if donors failed, the stage sends one medium-priority alert.
     Then it removes its staging data (the groups and their donors), and the stage is complete.
   - Above `MaxFailedDonorFraction`: the stage is not complete. It keeps the run and its staging data, and the data
     refresh pauses for a manual decision. The refresh scales the dormant database down, sends one high-priority alert,
     and waits until the scale-down has ended. Then it marks the record as paused, and releases its lease. Stages 70 and
     80 do not run, and the record stays open. Support sends the decision (`Complete`, `RetryFailedBatches` or `Fail`) to
     the `ResolvePausedDataRefresh` endpoint. See
     [the paused data refresh in README_Support](README_Support.md#the-paused-data-refresh).

#### Failures

- An HLA typing that the HLA Metadata Dictionary does not accept fails only its group. The other groups of the batch
  continue.
- A temporary error (for example, a database, storage or network error) fails the batch. The requeue timer sends the
  batch again. A retry computes only the groups that have no value yet.
- An unknown error is a temporary error.
- A group uses the haplotype frequency set of its registry and ethnicity. If that set does not exist, it uses the set of
  the registry, and then the global set. If no global set exists, its batch fails until it has no retries left.
- A frequency set import during the stage changes the set that some groups use: the batches before the change use the
  old set, and the batches after it use the new set (within 1 minute, see
  [the active set cache](README_MatchPredictionAlgorithm.md#the-active-set-cache)). The stage does not keep one list of
  active sets for its whole run. The key of each stored row has its frequency set, and search reads the key of the set
  that it uses, so it does not find a row of a replaced set: it computes the donor live, and stores the set again
  (`NoRow`). With one list for the whole run, every row of that population would be stale, not only the rows from before
  the change.
- A batch that fails more than `MaxGroupFailuresPerBatch` groups fails as a whole, and is sent again.

#### Continuation

The run row (`DonorGenotypePrecomputationRuns`) is the state of the stage. If the refresh stops during stage 65, the
next attempt continues from the run:

- A run that has not completed its build: the stage builds it again from the start.
- A running run: the stage sends the pending batches, and waits again. The workers continue while the refresh is
  stopped.
- A complete run: the stage reports the failures, if it did not report them before. A run above the threshold pauses
  the refresh again.

A batch can be computed more than one time. This does no harm: a value is stored only one time, and the donor rows are
an upsert.

A manual decision on a paused refresh is recorded on the refresh record (`PendingManualDecision`), and the refresh that
resumes applies it:

- `Complete`: before it chooses the stage modes, the refresh marks stage 65 as complete and clears the decision, in one
  save. So stages 30 to 65 are skipped, and stages 70 and 80 run. After stage 80, before the swap, the refresh removes
  the staging data that stage 65 left. Every attempt that completes removes it, because a later attempt cannot see the
  decision any more.
- `RetryFailedBatches`: stage 30 scales the database up. Then stage 65 resets the permanently failed batches and the
  batches with failed groups to `Pending` (manual retry, `ManualRetryCount` + 1), clears the decision, sends only these
  batches, waits, and reports again. If the staging data is gone, the stage fails. Until the stage sends the batches,
  no message is out, so an attempt that stops at any step can do the steps again.
- `Fail`: the endpoint closes the record as failed, notifies, and cancels the run. No refresh resumes.

When the refresh fails, it closes its record, then cancels the run and removes the staging data. The update that closes
a record also clears its manual decision state. The workers skip every message of a closed record, and the claim skips every batch of a cancelled run.
`RunDataRefreshCleanup` does the same for each refresh record that it closes. The data deletion (stage 20) of the next
refresh removes all the precomputation tables of the database.

Stage 80 (queued donor updates) also precomputes the donors that it writes, as the Donor Management app does for a
donor update.

#### Settings

Data Refresh app (`DataRefresh:Precompute:*`):

| Setting | Default | Description |
|---|---|---|
| `RequestsTopic` | none | The topic of the batch messages: `donor-genotype-precomputation-requests`. |
| `RequestsSubscription` | none | The subscription of the workers: `precomputation-worker`. The app reads its dead-letter queue. |
| `FinaliseRunsCronSchedule` | none | The finalise timer. The template uses every 5 minutes. |
| `AbandonBatchesCronSchedule` | none | The abandon timer. The template uses every 15 minutes. |
| `RequeueBatchesCronSchedule` | none | The requeue timer. The template uses every 5 minutes. |
| `MaxBatchRetries` | 3 | How many times a failed or abandoned batch is sent again. |
| `GroupsPerBatch` | 1000 | The groups in one batch. A run keeps the value that it was built with. |
| `PollIntervalSeconds` | 60 | How often the stage reads the run while it waits. |
| `StallAlertMinutes` | 60 | How long no batch can finish before the stage sends a stall alert. Also how long the polls of the stage can fail with a temporary error before the stage fails. |
| `MaxFailedDonorFraction` | 0.001 | The fraction of all donors, from 0 to 1, that can fail before the data refresh pauses for a manual decision. 0 pauses at any failure. 1 never pauses. Terraform: `MATCHING_DATA_REFRESH_PRECOMPUTE_MAX_FAILED_DONOR_FRACTION`. |

The stage checks `GroupsPerBatch`, `PollIntervalSeconds`, `StallAlertMinutes` and `MaxFailedDonorFraction` when it
starts. A value that is out of range fails the refresh before the stage does any work.

Precomputation worker (`PrecomputeWorker:*`):

| Setting | Default | Description |
|---|---|---|
| `MaxConcurrentCalls` | 1 | The batches that one replica processes at the same time. Terraform sets 4 (`MATCHING_PRECOMPUTE_WORKER_MAX_CONCURRENT_CALLS`), with at most 20 replicas (`MATCHING_PRECOMPUTE_WORKER_CONTAINER_MAX_REPLICAS`). |
| `PrefetchCount` | 0 | The messages that one replica fetches before it needs them. |
| `BatchLeaseMinutes` | 60 | How long the claim of a batch holds. After that, a timer can mark the batch as abandoned. |
| `MaxAutoLockRenewalMinutes` | 60 | How long the worker renews the lock of a message. |
| `MaxGroupFailuresPerBatch` | 100 | The failed groups that a batch can have and still succeed. |

A batch must finish within `BatchLeaseMinutes` and `MaxAutoLockRenewalMinutes`. If it does not, another worker can
compute the batch again. `MaxConcurrentCalls` multiplied by the maximum replica count must stay below the worker and
session limits of the transient database at the refresh size.

A batch spends most of its time waiting on the database, not computing, so more batches per replica speed the stage up
until the database is busy. On DEV (43.9 M donors, 139,570 batches, 10 replicas, a P4 refresh database), 1 batch per
replica gave about 114 batches per minute (about 20 hours for the stage). 3 gave about 190 (about 12 hours), with about
the same memory per replica (about 1.6 GiB with 1, about 1.7 GiB with 3, of 4 GiB), and the database CPU and log write
went from about 35% to about 80%. So at 3, a P4 refresh database is the limit: a faster stage there needs a larger
`MATCHING_DATA_REFRESH_DB_SIZE_REFRESH`, not more workers. A larger refresh database (for example P6) may have room for
more: raise `MaxConcurrentCalls` only while the database CPU and log write stay below about 80%.

On a P6 refresh database, the next limit was the inserts into `SubjectGenotypeSetValues`. Its primary key is on an
identity column, so every insert goes to the last page of the index. With `OPTIMIZE_FOR_SEQUENTIAL_KEY` on, SQL Server
let these inserts in one at a time, and the stage stayed at about 400 to 480 batches per minute at 20 replicas, with
either 4 or 6 batches per replica. With the option off (see `CHANGELOG_Data.md`), 20 replicas with 4 batches each
reached about 600 to 630 batches per minute on a sample of about 2 M DEV donors, with the log write at about 80% to
97%. The inserts still wait on the last page, but for a shorter time. `GroupsPerBatch` 1000 was the fastest: 500 and 2000
were both slower, because smaller batches make more inserts wait on the last page at the same time, and larger batches
hold the page for longer.

ATL-495 removed the last two waits on the writes (see `CHANGELOG_Data.md`):

* Both `SubjectGenotypeSetValues` and `DonorSubjectGenotypeSets` are split into 16 hash partitions on
  `Bucket = Id % 16`, so the inserts go to 16 ends of each table, not one. The unique key indexes are not partitioned.
  Search reads the values by key on that index (ATL-424), so the read does not need the bucket.
* The stage writes its donor rows with a plain insert of the missing rows, not the upsert with a table lock, so the
  batches no longer write them one at a time. Every other writer of `DonorSubjectGenotypeSets` still uses the upsert.

On the full DEV corpus (43.9 M donors, 139,570 batches, P6, 20 replicas with 4 batches each), the stage computed in
about 3 hours at about 780 batches per minute, with no lock waits. The limit is now the log rate of the database: the
log write was 90% to 98%, at about 3.2 MB of log per batch. A faster stage needs fewer log bytes per batch, or a
refresh database with a higher log rate.

ATL-495 also made the build faster. On the same corpus it took 17 to 20 minutes, against 30 to 51 minutes before:

* The donor typings step asks for a parallel plan (`ENABLE_PARALLEL_PLAN_PREFERENCE`). The optimizer gives `HASHBYTES`
  almost no cost, so without the hint it chose a serial plan, and the hashes of all donors ran on one CPU.
* One statement writes the group donors of all four keys. With one statement per key, the second key onwards inserted
  into the middle of a full index, and read and logged much more.

Two other ideas were slower, so they are not used: an insert of the group donors into a heap with the key added after,
and building the groups from the donor typings in place of the group donors. Leaving out the unambiguous groups in the
build would save only about 1 to 3 minutes: the check needs an HLA Metadata Dictionary lookup for each of about 636,000
distinct names at each locus.

The worker also reads the `HaplotypeFrequencySetCache:*` settings. Set `AwaitConsolidatedFrequencyWarm` to `true` (see
[the Match Prediction README](README_MatchPredictionAlgorithm.md#haplotypefrequencysetcacheawaitconsolidatedfrequencywarm)).
The workers move through the registries and ethnicities together. The expiry of a set (`SetCacheExpiryMinutes`) is
sliding, so a worker does not load a large set again while it still uses it: `MaxCachedFrequencySetMegabytes` decides
how many sets stay loaded. A worker reads a set from the distributed cache when another process has read it from SQL
(see [the frequency set cache](README_MatchPredictionAlgorithm.md#the-frequency-set-cache)).

### Matching Implementation

Matching logic is split as follows:

#### (a) Database level p-group matching

This involves running SQL queries against the `<MatchingHlaAt<Locus>` tables.

These tables are queried in series, with the results from each locus providing a filter for the next locus, to minimise memory footprint and ensure 
the result dataset always shrinks.

(Note there is one exception - where all three required loci and permitted to have two mismatches, e.g. in a 4/8 or 8/10 search, no single locus can 
ensure all results are returned, so multiple loci must be queried unfiltered.)

> Performance Optimisation
>
> There is room for optimisation here, by ensuring that the queries used are the most efficient against the dataset. 
> It may be that some searches have different optimal queries (e.g. very ambiguous patients will have a lot of p-groups to query), and query selection could be made more dynamic 

#### (b) Further filtering

Finally, additional filtering is performed on the donors by e.g. donor type.

This is performed last as fetching all donor information for matches should be avoided as long as possible, as until this point we have only had need of donors p-group information

### Testing

The matching component has three levels of testing: Unit, Integration, Validation

#### Unit Testing

Contained within the `Atlas.MatchingAlgorithm.Test` project.

No external dependencies or storage, testing individual code units.

#### Integration Testing

Contained within the `Atlas.MatchingAlgorithm.Test.Integration` project.

- Uses a real SQL database, which is populated/cleared in each test run.
- External dependencies, and HlaMetadata Dictionary are stubbed out.
- Azure Storage emulator will need to be running - the tests should start this if it's not currently running, but it must be installed.
- Uses an independent DI setup, defined in `ServiceModule`. Uses publicly exposed helper methods from the core SearchAlgorithm project to ensure new dependencies only need registering once

These tests are especially useful for matching, where some logic is contained within the database layer and not covered in unit tests.

#### Validation Testing

Contained within the `Atlas.MatchingAlgorithm.Test.Validation` project.

These tests are primarily for the benefit of non-developers, intended to confirm that the algorithm conforms to the specification to the Search Team's satisfaction.

- Uses a real SQL database, which is populated/cleared in each test run.
- Dependencies are not stubbed out (may change in future)
- Uses development azure storage account (may change in future)
- Starts an in-memory OWIN server, aiming to run the application as realistically as possible.
  - All test implementations should be via HTTP requests to the in-memory service.
  - **SETUP:** As these tests spin up a full version of the application, local user secrets must be set up in the validation test project

- Tests are written in the Gherkin language, using the library `Reqnroll`
  - This allows the test suite to more more easily readable/reviewable/editable by non technical members of the Search and BioInformatics teams

See [The Validation Test README](Atlas.MatchingAlgorithm.Test.Validation/ValidationTests/Features/README_MatchingValidationTests.md) for a more detailed, non-technical overview

*Test Logging*

Some filesystem logging is configurable for the validation test suite, which will log the searched patient HLA and returned donor HLA, as well as 
match details.

This logging can be enabled for successful tests via the `app.config` file in the test project.

This can be particularly useful for debugging tests with auto-generated test data, to be sure of what searches are being run.

The logs are written to a sub-folder within the `bin` folder of the project.____  

*Test Data Errors*

- Note that there is a known, but infrequent, situation in which invalid test data can be selected.
    - TODO: ATLAS-465: Fix this invalid case

#### Secure Settings

The following keys must be set as user secrets in the api project:

- apiKey:{example-key}

*******
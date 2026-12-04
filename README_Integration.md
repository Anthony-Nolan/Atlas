# Atlas Integration Guide

This README should cover the necessary steps to integrate ATLAS into another system, assuming it has been fully set up.

* PREVIOUS: [Deployment](./README_Deployment.md), [Configuration](./README_Configuration.md) 
* NEXT: [Support](./README_Support.md)

_____________________________

> On function invocation: All HTTP functions can be triggered via HTTP, and are authenticated via functions keys. These can be found and managed in Azure Portal.
> By default, two keys will exist per function - one named `master`, which has admin access to function endpoints, and one called `default` which just has functions
> access.
>
> For systems/developers, either the default key can be used, or specific ones can be generated manually.
> 
> To authenticate an HTTP request, set the appropriate function key as either a query param or header, as described in the [Azure documentation](https://docs.microsoft.com/en-us/azure/azure-functions/functions-bindings-http-webhook-trigger?tabs=csharp)
> (query param = `code`, header = `x-functions-key`)

## Notifications 

Several of the import process steps of ATLAS have some built in notification functionality. Two service bus topics will be created by terraform: 
`notifications` and `alerts`. Subscriptions can be added to these channels and consumed as appropriate for the installation. 

Azure logic apps can easily be set up to forward the notifications appropriately - e.g. to Slack, Microsoft Teams, etc...   


## Data Import

Before searches can be run, several sets of data must be imported into the system.

Due to data dependencies, this is the recommended order for importing data on a fresh install of Atlas - only proceed with the next step after the previous one completes with success:
1) [Multiple Allele Codes](#multiple-allele-codes) via manual trigger
2) [Donor Import](#donor-import) in **Full Mode** (Differential mode will **not** succeed on a fresh install)
3) [Data Refresh](#data-refresh) via manual trigger
4) [HLA Haplotype Frequency Sets](#haplotype-frequency-sets) via file upload

Atlas should be ready to receive search requests and/or differential mode donor import files once these steps have been completed successfully.

### Multiple Allele Codes

These will be automatically imported nightly, from source data [hosted by NMDP](https://hml.nmdp.org/mac/files/alpha.v3.zip)

An import can also be manually triggered, if e.g. you don't want to wait until the next day to start using an ATLAS installation.

> The function `ManuallyImportMacs` should be called, within the `ATLAS-FUNCTIONS` functions app.

### Donor Import

There are two supported donor import processes: [Full](/README_DonorImport.md#full-mode) or [Differential](/README_DonorImport.md#differential-mode).
Both use the [following JSON schema](Schemas/DonorUpdateFileSchema.json), and will be automatically triggered when any files are uploaded to the `donors` container in Azure Blob Storage.

In both cases, we expect performance to be better with several smaller files, than with larger ones.

See [Donor Import README](/README_DonorImport.md) for more information.

> On Concurrency: The number of allowed concurrent processes of donor import files is controlled in two places. 
>
> (a) The host.json of the donor import functions app, which controls how many import processes can be run on one instance of the import. 
> (b) The application setting `WEBSITE_MAX_DYNAMIC_APPLICATION_SCALE_OUT` (set via the terraform variable `DONOR_IMPORT_MAX_INSTANCES` at release-time), which controls
> how many instances the donor import can scale out to.
>
> We recommend keeping both values at 1, i.e. disallowing concurrent import processing. Allowing concurrency introduces a risk of transaction deadlocks when writing 
> updates to the database. 
>
> If set higher, a full import will likely finish a little quicker - but there will be some level of transient failures caused by deadlocks. Auto-retry logic should
> ensure that all donors are still imported, but any import files that hit the retry limit and are dead-lettered (on the `donor-import-file-uploads` service bus topic) will need to be replayed.      

### Data Refresh

The "data refresh" is a manually triggered job in the matching algorithm. 

> It can be triggered via the `SubmitDataRefreshRequestManual` function in the `DATA-REFRESH-FUNCTION` function app

The data refresh performs several operations: 

(a) Updates the Hla Metadata Dictionary to the latest version, if necessary. 
(b) Replaces all donors in the matching algorithm with the contents of the `Donor Import` component's donor database
(c) Performs pre-processing on all donors that is a pre-requisite to running searches 
(d) Computes and stores the imputed genotype sets of all donors, with the haplotype frequency sets (see [the Matching Algorithm README](README_MatchingAlgorithm.md#donor-genotype-precomputation-data-refresh-stage-65))

> On a fresh install, no haplotype frequency set exists when the first data refresh runs (step 3 of the import order). So step (d) fails for every
> donor, and the refresh pauses for a manual decision (see [the paused data refresh](README_Support.md#the-paused-data-refresh)). Send the `Complete`
> decision: the refresh then completes with no stored genotype sets. Run the data refresh again after the haplotype frequency sets are imported (step 4),
> to store the genotype sets.

The donor replacement is performed on a secondary matching algorithm database, which is only activated for search on completion - so running this process will not 
affect running searches. 

This process is expected to be run: 
- When first installing an ATLAS installation, after a "Full" donor import has finished
- Every three months, when new HLA nomenclature is published.

The process is expected to take several hours - and will increase with both the number of donors, and the ambiguity of their HLA. 
For a dataset with ~2 million donors, the process takes 1-2 hours. Step (d) adds to this time: it grows with the number of different donor typings.

When the job ends, the matching algorithm publishes a message to the service bus topic `completed-data-refresh-jobs`, for both success and failure.
The message uses the [`CompletedDataRefresh`](Atlas.MatchingAlgorithm.Client.Models/DataRefresh/CompletedDataRefresh.cs) model: the `DataRefreshRecordId`, and a `WasSuccessful` flag.
Use this topic to start automated work that must wait for the refresh to end. It is different from the `notifications` and `alerts` topics, which are for the support team.

> Terraform creates only an `audit` subscription on this topic. To consume the messages, add your own subscription.
>
> A job that is closed by the data refresh cleanup (the `RunDataRefreshCleanup` function, or the automatic cleanup after a refresh request is dead-lettered) is marked as failed, but no message is published for it.
>
> A job that is paused for a manual decision (too many donors failed in step (d)) publishes no message while it is paused. The message comes when a
> decision ends the job: `Complete` or `RetryFailedBatches` resume the job, and `Fail` closes it as failed. A pause can last for days.

### Haplotype Frequency Sets

Haplotype frequency sets should be provided in the [specified JSON schema](Schemas/HFSetSchema.json).

They should be uploaded to the `haplotype-frequency-import` container within Azure Blob Storage. 
Anything uploaded here will be automatically processed, stored in the SQL database, and activated if all validation passes.

On success, a notification will be sent, and on failure, an alert. Every app uses the new set within a minute of the success notification.

Donors/patients will use an appropriate set based on the ethnicity/registry codes provided - such codes must be identical strings to those used in HF set import to be used.

A "global" set should be uploaded with `null` ethnicity and registry information - when no appropriate set is found for a patient/donor, this global default will be used.

**Important**: if `nomenclatureVersion` of the file is a value older than the latest version of IMGT/HLA database, then the HLA Metadata Dictionary will need to be manually refreshed to that version before file upload (see [below](#hla-metadata)).

### HLA Metadata

HLA "metadata" refers to HLA naming conventions drawn from international HLA nomenclature, [hosted here](https://raw.githubusercontent.com/ANHIG/IMGTHLA/).

HLA metadata will be automatically imported for the latest stable version at the time of a [matching algorithm data refresh](#data-refresh).

To enforce a recreation (e.g. in the case of a schema change), or to import an older version, manual endpoints can be hit.   

> The http-triggered function `RefreshHlaMetadataDictionaryToSpecificVersion` should be called within the `ATLAS-MATCHING-ALGORITHM-FUNCTIONS` functions app, and the `version` specified in the request body.

Note that the [oldest IMGT/HLA version that Atlas supports is 3.33.0](https://github.com/Anthony-Nolan/Atlas/issues/803).

## Running Searches
 
 Once all the data described above has been imported, Atlas will be ready to perform searches!
 
### Initiating a search
 
 > Search is triggered via a POST request to the `Search` function in the `ATLAS-PUBLIC-API-FUNCTION` function app

The search request should follow the format described [in this model](Atlas.Client.Models/Search/Requests/SearchRequest.cs) 

The properties of the search request are documented via XML doc-comments in this model, so will not be duplicated here.


This endpoint will: 
- (a) Validate the input of your search request, returning a 400 HTTP response code if the request is invalid
- (b) Trigger an asynchronous search process
- (c) Synchronously return a unique search identifier, which you should store, to cross reference search results to when they complete.


#### Search Request Validation

Validation rules are implemented in the following files: [Matching](Atlas.MatchingAlgorithm/Validators/SearchRequest/SearchRequestValidator.cs), 
[Match Prediction](Atlas.MatchPrediction/Validators/MatchProbabilityInputValidator.cs), [Repeat Search](Atlas.RepeatSearch/Validators/RepeatSearchRequestValidator.cs)

Slightly more human-readable documentation of the rules is as follows:

##### Initial Search 

- `DonorType` must be present, and an allowed value - 'Adult' or 'Cord'
- `SearchHlaData` must be present. If match criteria have been provided for a locus, then it must have non-null HLA values
  - All HLA provided must be recognised as valid HLA typings
    - If the HLA is not recognised, a failure notification will be sent asynchronously via the atlas repeat results topic
- `MatchCriteria`
  - A, B, DRB1 criteria must always be present
  - When present, per locus allowed mismatch count must be between 0-2 (inclusive) 
  - DPB1 may never be specified - as the algorithm is not capable of matching on this locus. Instead information from "scoring" should be used
  - Overall mismatch count may not be higher than 5. (Note that higher mismatch counts will lead to exponentially slower searches!)
- `ScoringCriteria`
  - List of loci to score must be provided - but this list may be empty!
  - List of loci to exclude from scoring aggregation must be provided - again, it may be empty!
 
##### Repeat Search

- `SearchRequest` must follow all validation rules described above
  - In addition, this is expected to be identical to the search request detail used for the initial version of the search. If any of this data (e.g. patient hla, match criteria) changes, then a brand new search should be run, 
  not a repeat search. If the provided data differs to the original search, behaviour of the algorithm is undefined
- `OriginalSearchId` must be provided, and must match a search request ID previously run through the initial search process
  - If the search request id is not recognised, a failure notification will be sent asynchronously via the atlas repeat results topic.
    It is sent only after the repeat search waits for the original search results to be stored, up to the maximum wait: 24 hours by default (`RepeatSearch:MaxWaitForOriginalResultsMinutes`).
  - If the installation sets a retention (`RepeatSearch:ResultsRetentionDays`, off by default), the stored results of a search that is not stored or
    repeated for that number of days are deleted. After that, a repeat search of it fails at once, with no wait, with the validation error
    "Can not run a repeat search for search request with Id: {id}, as the stored results of the original search have expired."
    A search whose results were never fully stored, because each store failed, also gets this error when the retention period ends.
    Before that, a repeat search of it waits, and then fails with "there is no record of the original search".
    To get results for this search again, run a new search.
- `SearchCutoffDate` must be provided

### Receiving search results

When a search is complete, a message will be sent to the `search-results-ready` subscription on the ATLAS service bus.

Consumers of ATLAS should set up a subscription for their application, and a listener for messages on said subscription.

The message contains the search ID for identification, some metadata about the search request - i.e. how many donors were matched, how long the search took - as well as a blob storage 
container and filename at which the results can be found, indicator was results batched or not and a folder name for batched results. 

The results can then be downloaded from this blob storage container. They will be stored as JSON objects, [in the format described in this model](Atlas.Client.Models/Search/Results/SearchResultSet.cs)
If results were batched, the search summary data should be downloaded from the same file, but search results should be downloaded from the files in the folder with batched results: each file contains some number of results, to load all results data from all files should be read. 

The files in the batched results folder are numbered: `000001.json`, `000002.json`, and so on. The numbers are padded with zeros to 6 digits, so name order is the same as number order. Results are in ranking order inside each file and across files: file 1 holds the best-ranked results. To keep the ranking order, read the files in number order.
* Read the files by the number in the file name, not by the order in which the blob storage lists them. Folders written before Atlas 4.2.0 have names without zeros (`1.json`, `2.json`, ..., `10.json`), and blob storage lists these in name order (`1.json`, `10.json`, `2.json`, ...).
* If a search ever has more than 999,999 files, the higher numbers have more than 6 digits (for example `1000000.json`). Reading by number handles this too.
* In versions before 4.2.0, when the matching results had 10 or more files, the order of the results across files was wrong (the files were combined in name order). See ATL-530.

**A consumer of ATLAS results notifications will need to be granted access to the following:**

- Read access to the appropriate service bus 
- Read access to the blob storage account

> IMPORTANT! 
>
> Consumers of the results messages must be idempotent. In some cases, multiple messages will be received for a single search request. 
> The most common case of this is a transient search failure - this will trigger a failure notification, then retry.
> This can lead to: 
> (a) A failure notification for a search request, followed by a success. (In the case of a truly transient error)
> (b) Several failure notifications in a row (In the case of an unexpected error that is present for all retries of a search - e.g. an Azure outage, or unexpected error with a specific search)
>
> Match prediction batch failures (`StageReached = MatchPredictionBatchProcessing`) are different: a failed batch is retried first, and a failure notification is sent when the batch has no retries left, or when the run is abandoned because a batch did not return within the configured time (`AbandonBatchAfterMinutes`). Both have `WillRetry = false`.
> Another notification can still follow it in two cases:
> (c) The run was abandoned, and the batch returned later: a success notification, or a second failure notification with the real cause.
> (d) Support replayed a dead-lettered batch by hand.
>
> A repeat search can also send its success notification twice:
> (e) The repeat search sent its results, and then failed to store its changes to the result set of the original search. It is retried, and sends its results again. It sends no failure notification between the two. The retry compares with the same stored result set, so it reports the same changes, unless donors changed between the two attempts, or another repeat search of the same original search changed the stored result set in that time. If the last retry also fails to store its changes, the consumer gets a failure notification after the success notification.


#### Receiving matching results early

As match prediction can take significantly longer to run than the matching algorithm, it is possible to retrieve results from just the matching algorithm (which includes "scoring" information, if requested) 
as soon as it's complete. 

This could be useful for e.g. showing users how many results are expected as soon as we know, so they are not surprised when a large result set takes a long time to fully complete.

These results follow the same pattern as the full search result sets. The service bus topic used is `matching-results-ready`, and the [following format is used](Atlas.Client.Models/Search/Results/ResultSet/ResultSet<MatchingAlgorithmResult>.cs) 


## Running results analysis only

ATLAS' primary purpose is to run as a full matching engine - i.e. matching donors for a search request, and analysing the results.

It is possible to run each of the results categorisation processes - "Scoring" (non-statistical) and "Match Prediction" (statistical, requires haplotype frequency sets) - independently,
on a per-donor basis.

These routes are not officially supported, so have not been rigorously load tested / documented - but the option is available.


## NuGet Packages
To aid the process of integrating Atlas into consumer services, the following API models have been made available as NuGet packages:
- Public API Client (`Atlas.Client.Models`)
- Donor Import File Schema (`Atlas.DonorImport.FileSchema.Models`)
- Matching Algorithm Client (`Atlas.MatchingAlgorithm.Client.Models`)

Some have a dependency on the package, `Atlas.Common.Public.Models`, that contains models shared by multiple components.

Please refer to [this ADR](ArchitecturalDecisionRecord/Phase2/008-Publish_NuGet_Packages.md) for more details, including pre-release versioning for continuous integration.

The packages are currently built as part of every build. They can be published to an Azure Artifacts feed using the `NuGet Push` task on the Azure DevOps release pipeline.

//TODO - Publish packages to NuGet.org and document feed URL here.

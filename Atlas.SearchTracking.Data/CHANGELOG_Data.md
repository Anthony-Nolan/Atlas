# Changelog

All notable data structure changes to Search Tracking will be documented in this file.

This includes both schema and data workflow changes.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).


## 4.3.0
* No schema change. `SearchRequestMatchPredictions.IsParallelMatchPrediction` is always `true` for new rows: parallel match prediction is the only path (ATL-664).
  The `MatchPredictionStarted` event no longer has this value. Older rows keep their value, and `false` means that the search ran on the removed sequential path.
* The stages `PrepareMatchPredictionBatches`, `RunMatchPredictionAlgorithm` and `PersistSearchResults` are no longer written to the `FailureInfo_Stage` columns. Older rows keep them.

## 4.2.0
* Added the nullable column `FailureInfo_Stage` (`nvarchar(50)`) next to each `FailureInfo_Type` column: `SearchRequests.MatchingAlgorithm_FailureInfo_Stage`,
  `SearchRequests.MatchPrediction_FailureInfo_Stage`, `SearchRequestMatchPredictions.FailureInfo_Stage` and `SearchRequestMatchingAlgorithmAttempts.FailureInfo_Stage`.
  It holds the name of the stage that failed, from the completion event (`MatchingAlgorithmCompleted` or `MatchPredictionCompleted`), as `FailureInfo_Type` holds the type.
  It is null for a successful completion, and for rows from before this version.
* A search can have a match prediction result on `SearchRequests` (`MatchPrediction_IsSuccessful`, `MatchPrediction_FailureInfo_*`) and no
  `SearchRequestMatchPredictions` row. This happens when `MatchPredictionStarted` was never sent, for example because its activity failed: the
  `MatchPredictionCompleted` event is then saved on `SearchRequests` only, with a Warning trace, and no longer retried until it is dead-lettered.

## Earlier versions
No data changelog was kept for Search Tracking before 4.2.0; see `Migrations/`.

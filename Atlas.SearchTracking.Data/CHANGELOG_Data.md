# Changelog

All notable data structure changes to Search Tracking will be documented in this file.

This includes both schema and data workflow changes.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).


## 4.2.0
* Added the nullable column `FailureInfo_Stage` (`nvarchar(50)`) next to each `FailureInfo_Type` column: `SearchRequests.MatchingAlgorithm_FailureInfo_Stage`,
  `SearchRequests.MatchPrediction_FailureInfo_Stage`, `SearchRequestMatchPredictions.FailureInfo_Stage` and `SearchRequestMatchingAlgorithmAttempts.FailureInfo_Stage`.
  It holds the name of the stage that failed, from the completion event (`MatchingAlgorithmCompleted` or `MatchPredictionCompleted`), as `FailureInfo_Type` holds the type.
  It is null for a successful completion, and for rows from before this version.

## Earlier versions
No data changelog was kept for Search Tracking before 4.2.0; see `Migrations/`.

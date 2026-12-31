using Atlas.SearchTracking.Common.Enums;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Atlas.SearchTracking.Data.Models
{
    public class SearchRequestMatchPrediction
    {
        public int Id { get; set; }

        [Required]
        [ForeignKey("SearchRequest")]
        public int SearchRequestId { get; set; }

        public SearchRequest SearchRequest { get; set; }

        [Required]
        public DateTime InitiationTimeUtc { get; set; }

        [Required]
        public DateTime StartTimeUtc { get; set; }

        public DateTime? PrepareBatches_StartTimeUtc { get; set; }

        public DateTime? PrepareBatches_EndTimeUtc { get; set; }

        public DateTime? AlgorithmCore_RunningBatches_StartTimeUtc { get; set; }

        public DateTime? AlgorithmCore_RunningBatches_EndTimeUtc { get; set; }

        public DateTime? PersistingResults_StartTimeUtc { get; set; }

        public DateTime? PersistingResults_EndTimeUtc { get; set; }

        public DateTime? CompletionTimeUtc { get; set; }

        [Column(TypeName = "nvarchar(50)")]
        public MatchPredictionFailureType? FailureInfo_Type { get; set; }

        [Column(TypeName = "nvarchar(50)")]
        public MatchPredictionFailureStage? FailureInfo_Stage { get; set; }

        public string? FailureInfo_Message { get; set; }

        public string? FailureInfo_ExceptionStacktrace { get; set; }

        public bool? IsSuccessful { get; set; }

        /// <summary>
        /// Always true for new rows: parallel match prediction is the only path (ATL-664). Kept for older rows, where false
        /// means that the search ran on the sequential path, which no longer exists.
        /// </summary>
        public bool IsParallelMatchPrediction { get; set; } = true;

        /// <summary>
        /// The method the search asked for: true for precomputed genotype sets, false for live calculation. Some donors
        /// can still be calculated live. Null on rows from before the column was added.
        /// </summary>
        public bool? IsPrecomputedMatchPrediction { get; set; }
    }
}

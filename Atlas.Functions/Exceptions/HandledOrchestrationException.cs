using System;
using Atlas.SearchTracking.Common.Enums;

namespace Atlas.Functions.Exceptions
{
    /// <summary>
    /// Used to wrap exceptions that occur in a durable function orchestration instance, and have already been handled - i.e. failure messages sent.
    /// </summary>
    internal class HandledOrchestrationException : Exception
    {
        public HandledOrchestrationException(Exception innerException, MatchPredictionFailureStage stage) : base(innerException?.Message)
        {
            Stage = stage;
        }

        /// <summary>
        /// The stage that failed, for the completion event.
        /// </summary>
        public MatchPredictionFailureStage Stage { get; }
    }
}

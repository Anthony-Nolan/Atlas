using System;

namespace Atlas.MatchingAlgorithm.Exceptions;

/// <summary>
/// Thrown when a data refresh request cannot claim its record, because the invocation of a host that is shutting down still
/// holds a short lease on it after the wait. Thrown, not logged, so that Service Bus delivers the request again.
/// </summary>
internal class DataRefreshShortLeaseStillHeldException : Exception
{
    public DataRefreshShortLeaseStillHeldException(int recordId, Guid holder, DateTime leaseExpiresUtc)
        : base($"Data refresh record {recordId} is still held by invocation {holder} with a short lease, until {leaseExpiresUtc:u}: " +
               "that invocation's host is still shutting down. The request will be delivered again.")
    {
    }
}

using System;
using System.Collections.Generic;
using Atlas.Common.ApplicationInsights;

namespace Atlas.MultipleAlleleCodeDictionary.ApplicationInsights;

/// <summary>
/// The step of a MAC import that failed.
/// </summary>
internal enum MacImportFailureType
{
    /// <summary>The download, the unzip or the parse of the NMDP MAC file.</summary>
    MacFile,

    /// <summary>A read or a write of the MAC table: the read of the last stored MAC, or the insert of the new MACs.</summary>
    Storage
}

/// <summary>
/// Sends the outcome of each MAC import run to Application Insights as the "MAC import completed" custom event.
/// </summary>
internal interface IMacImportEvents
{
    /// <param name="addedMacCount">The number of new MACs that the import gave to the insert.</param>
    /// <param name="duration">The time from the start of the import to its end.</param>
    void ImportSucceeded(int addedMacCount, TimeSpan duration);

    /// <param name="exception">
    /// The exception that failed the import. The event has only the names of its type and of the type of the innermost exception that it
    /// wraps.
    /// </param>
    /// <param name="duration">The time from the start of the import to its failure.</param>
    void ImportFailed(MacImportFailureType failureType, Exception exception, TimeSpan duration);
}

/// <summary>
/// The events have no patient information. A failed import has the names of the exception types, never a message or a stack trace.
/// <see cref="MacImportEventsTelemetryInitializer"/> keeps the events out of sampling.
/// </summary>
internal class MacImportEvents : IMacImportEvents
{
    internal const string CompletedEventName = "MAC import completed";

    private readonly IAtlasLogger logger;

    public MacImportEvents(IAtlasLogger logger)
    {
        this.logger = logger;
    }

    public void ImportSucceeded(int addedMacCount, TimeSpan duration)
    {
        var properties = new Dictionary<string, string>
        {
            { "Success", "true" }
        };

        logger.SendEvent(CompletedEventName, LogLevel.Info, properties, new Dictionary<string, double>
        {
            { "AddedMacCount", addedMacCount },
            { "DurationMs", duration.TotalMilliseconds }
        });
    }

    public void ImportFailed(MacImportFailureType failureType, Exception exception, TimeSpan duration)
    {
        var properties = new Dictionary<string, string>
        {
            { "Success", "false" },
            { "FailureType", failureType.ToString() },
            { "ExceptionType", exception.GetType().Name }
        };

        // A wrapper does not show the cause. The innermost exception does.
        var innermostException = exception.GetBaseException();
        if (!ReferenceEquals(innermostException, exception))
        {
            properties.Add("InnerExceptionType", innermostException.GetType().Name);
        }

        logger.SendEvent(CompletedEventName, LogLevel.Warn, properties, new Dictionary<string, double>
        {
            { "DurationMs", duration.TotalMilliseconds }
        });
    }
}

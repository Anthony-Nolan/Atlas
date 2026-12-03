using System;
using System.Collections.Generic;
using System.Globalization;
using Atlas.Common.ApplicationInsights;

namespace Atlas.DonorImport.ApplicationInsights;

/// <summary>
/// Sends the outcome of the import of a donor file to Application Insights as custom events.
/// </summary>
internal interface IDonorImportEvents
{
    /// <param name="fileLocation">The blob path of the file or its name; the event has the name only.</param>
    void SendFileCompleted(
        string fileLocation,
        DateTime uploadTime,
        IReadOnlyCollection<string> registryCodes,
        int importedDonorCount,
        int failedDonorCount,
        TimeSpan duration);

    /// <param name="fileLocation">The blob path of the file or its name; the event has the name only.</param>
    void SendBadFileFailed(string fileLocation, DateTime uploadTime, DonorImportBadFileType badFileType);

    /// <summary>
    /// Sends the failed event of a file whose import message went to the dead-letter queue, with the category of an internal error.
    /// </summary>
    /// <param name="fileLocation">The blob path of the file or its name; the event has the name only.</param>
    void SendFileDeadLettered(string fileLocation, DateTime uploadTime);

    /// <param name="fileLocation">The blob path of the file or its name; the event has the name only.</param>
    void SendFileStalled(string fileLocation, DateTime uploadTime, TimeSpan timeInProgress);
}

/// <summary>
/// The events carry no patient information and no donor IDs: failed donors are sent as a count. They are kept out of sampling by
/// <see cref="DonorImportEventsTelemetryInitializer"/>.
/// </summary>
internal class DonorImportEvents : IDonorImportEvents
{
    internal const string CompletedEventName = "Donor import file completed";
    internal const string FailedEventName = "Donor import file failed";
    internal const string StalledEventName = "Donor import file stalled";

    private const string BadFileCategory = "BadFile";
    private const string InternalErrorCategory = "InternalError";

    private readonly IAtlasLogger logger;

    public DonorImportEvents(IAtlasLogger logger)
    {
        this.logger = logger;
    }

    public void SendFileCompleted(
        string fileLocation,
        DateTime uploadTime,
        IReadOnlyCollection<string> registryCodes,
        int importedDonorCount,
        int failedDonorCount,
        TimeSpan duration)
    {
        var props = FileProperties(fileLocation, uploadTime);
        if (registryCodes.Count > 0)
        {
            props["RegistryCodes"] = string.Join(",", registryCodes);
        }

        logger.SendEvent(CompletedEventName, LogLevel.Info, props, new Dictionary<string, double>
        {
            { "ImportedDonorCount", importedDonorCount },
            { "FailedDonorCount", failedDonorCount },
            { "DurationMs", duration.TotalMilliseconds }
        });
    }

    public void SendBadFileFailed(string fileLocation, DateTime uploadTime, DonorImportBadFileType badFileType)
    {
        var props = FileProperties(fileLocation, uploadTime);
        props["ReasonCategory"] = BadFileCategory;
        props["SubType"] = badFileType.ToString();

        logger.SendEvent(FailedEventName, LogLevel.Warn, props);
    }

    public void SendFileDeadLettered(string fileLocation, DateTime uploadTime)
    {
        var props = FileProperties(fileLocation, uploadTime);
        props["ReasonCategory"] = InternalErrorCategory;

        logger.SendEvent(FailedEventName, LogLevel.Warn, props);
    }

    public void SendFileStalled(string fileLocation, DateTime uploadTime, TimeSpan timeInProgress)
    {
        logger.SendEvent(StalledEventName, LogLevel.Warn, FileProperties(fileLocation, uploadTime), new Dictionary<string, double>
        {
            { "TimeInProgressMs", timeInProgress.TotalMilliseconds }
        });
    }

    /// <summary>
    /// The file name and the upload time identify one import of a file, as in its <c>DonorImportHistory</c> row. SQL returns the upload
    /// time with no kind, so the kind is set to UTC before it is written.
    /// </summary>
    private static Dictionary<string, string> FileProperties(string fileLocation, DateTime uploadTime) => new()
    {
        { "Filename", DonorImportFileName.FromLocation(fileLocation) },
        { "UploadTime", DateTime.SpecifyKind(uploadTime, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture) }
    };
}

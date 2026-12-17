using System;
using System.Collections.Generic;
using System.Globalization;
using Atlas.Common.ApplicationInsights;

namespace Atlas.MatchPrediction.ApplicationInsights;

/// <summary>
/// The reason why the import of a haplotype frequency set file failed.
/// </summary>
internal enum HaplotypeFrequencySetImportFailureType
{
    /// <summary>The file has no contents or no haplotypes: <c>EmptyHaplotypeFileException</c>.</summary>
    EmptyFile,

    /// <summary>The file failed the validation of its contents: <c>MalformedHaplotypeFileException</c>.</summary>
    MalformedFile,

    /// <summary>The JSON of the file does not have the schema of a frequency set file: <c>HaplotypeFormatException</c>.</summary>
    HaplotypeFormat,

    /// <summary>The file has the same haplotype more than once: <c>DuplicateHaplotypeImportException</c>.</summary>
    DuplicateHaplotypes,

    /// <summary>The HLA Metadata Dictionary could not look up an HLA name of the file: <c>HlaMetadataDictionaryException</c>.</summary>
    HlaMetadataDictionary,

    /// <summary>
    /// The import message went to the dead-letter queue after its last delivery: an unexpected exception in the import, or a delivery
    /// that stopped before or outside the import, for example on the blob binding or a function timeout.
    /// </summary>
    Error
}

/// <summary>
/// Sends the failure of the import of a haplotype frequency set file to Application Insights as the "HF set import failed" custom event.
/// </summary>
internal interface IHaplotypeFrequencySetImportEvents
{
    /// <param name="uploadedDateTime">The upload time of the file. The event has no upload time when it is null.</param>
    void ImportFailed(string fileName, DateTimeOffset? uploadedDateTime, HaplotypeFrequencySetImportFailureType failureType);
}

/// <summary>
/// The event has no patient information, and never an exception message: only the file name, the upload time and a fixed failure type.
/// It goes through the plain <see cref="IAtlasLogger"/>, which adds no context properties.
/// <see cref="HaplotypeFrequencySetImportEventsTelemetryInitializer"/> keeps it out of sampling.
/// </summary>
internal class HaplotypeFrequencySetImportEvents : IHaplotypeFrequencySetImportEvents
{
    internal const string FailedEventName = "HF set import failed";

    private readonly IAtlasLogger logger;

    public HaplotypeFrequencySetImportEvents(IAtlasLogger logger)
    {
        this.logger = logger;
    }

    public void ImportFailed(string fileName, DateTimeOffset? uploadedDateTime, HaplotypeFrequencySetImportFailureType failureType)
    {
        var properties = new Dictionary<string, string>
        {
            { "FileName", fileName }
        };

        // With the file name, the upload time identifies one upload: a later upload can have the same file name.
        if (uploadedDateTime != null)
        {
            properties.Add("UploadedDateTime", FormatEventTime(uploadedDateTime.Value));
        }

        properties.Add("FailureType", failureType.ToString());

        logger.SendEvent(FailedEventName, LogLevel.Warn, properties);
    }

    /// <summary>
    /// The format of the times in the haplotype frequency set import events.
    /// </summary>
    internal static string FormatEventTime(DateTimeOffset time) => time.UtcDateTime.ToString(CultureInfo.InvariantCulture) + " UTC";
}

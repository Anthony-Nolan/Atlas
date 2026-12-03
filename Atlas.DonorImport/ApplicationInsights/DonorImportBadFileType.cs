namespace Atlas.DonorImport.ApplicationInsights;

internal enum DonorImportBadFileType
{
    EmptyFile,
    MalformedFile,
    DonorFormatError,
    DuplicateDonor,
    DonorNotFound,
    FullModeNotAllowed
}

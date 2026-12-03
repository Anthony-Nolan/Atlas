namespace Atlas.DonorImport.ApplicationInsights;

internal static class DonorImportFileName
{
    /// <summary>
    /// The name of the file: the part of the location after the last <c>/</c>.
    /// </summary>
    public static string FromLocation(string location)
    {
        var i = location.LastIndexOf('/');
        return location.Substring(i + 1);
    }
}

namespace Atlas.DonorImport.Data.Models;

/// <summary>
/// The number of donors of one registry and donor type in the donor store.
/// </summary>
public class RegistryDonorCount
{
    public string RegistryCode { get; set; }
    public DatabaseDonorType DonorType { get; set; }
    public long DonorCount { get; set; }
}

namespace Atlas.MultipleAlleleCodeDictionary.Services;

/// <summary>
/// A MAC as it goes into and comes out of <see cref="IMacStore"/>. The MAC's code is the store's key, so it is deliberately
/// not repeated here. The store does not hold this value as it is: it holds the HLA compactly, and builds the string again
/// on each read (see <see cref="MacStore"/>).
/// The public <see cref="ExternalInterface.Models.Mac"/> is reconstructed on the way out of the store.
/// </summary>
internal readonly record struct MacValue(string Hla, bool IsGeneric);

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata.ScoringMetadata;

internal static class ScoringInfoCollections
{
    /// <summary>
    /// A read-only copy of the items, or null for null. Scoring info objects are shared between cache entries, so no
    /// caller may change a collection of one - also not through a cast, or through the list that the object was made from.
    /// </summary>
    /// <remarks>
    /// Each call makes a new collection object, also for no items. The scoring info types hash the collection object, not
    /// its items, so with one shared empty collection, a LINQ set operation such as <c>Union</c> would merge equal alleles
    /// that have no serologies. <see cref="Array.AsReadOnly{T}"/> is not used, because it returns such a shared collection.
    /// </remarks>
    internal static ReadOnlyCollection<T> ReadOnlyCopy<T>(IEnumerable<T> items)
    {
        return items == null ? null : new ReadOnlyCollection<T>(items.ToArray());
    }
}

namespace Atlas.Functions.PublicApi.Models;

/// <summary>What chose a search's <c>UsePrecomputedGenotypeSets</c> value, when the Atlas Public API accepted it.</summary>
internal enum UsePrecomputedGenotypeSetsSource
{
    /// <summary>The request named the value. It is kept, and the switch is ignored.</summary>
    Request,

    /// <summary>The request left the value empty, so it took the value of the switch.</summary>
    FeatureFlag
}

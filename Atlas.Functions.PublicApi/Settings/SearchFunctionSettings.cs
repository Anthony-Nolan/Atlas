namespace Atlas.Functions.PublicApi.Settings
{
    public class SearchFunctionSettings
    {
        /// <summary>
        /// The switch for the parallel ACA Worker ("Containers") match prediction path. It applies only to requests that
        /// leave <c>ParallelMatchPrediction</c> empty (<c>null</c>); a request that sets the value is always kept. When
        /// <c>true</c>, such a request takes the parallel path. When <c>false</c> (the default), it takes the legacy
        /// sequential Durable orchestrator path.
        /// </summary>
        public bool DefaultParallelMatchPrediction { get; set; }

        /// <summary>
        /// The switch for precomputed donor genotype sets in match prediction (ATL-535). It applies only to requests that
        /// leave <c>UsePrecomputedGenotypeSets</c> empty; a request that sets the value is always kept. When <c>true</c>
        /// (the default), every such search uses the stored sets. When <c>false</c>, every such search calculates live.
        /// </summary>
        /// <remarks>
        /// This is the kill switch of the precomputed path. Set it to <c>false</c> in an installation that does not
        /// precompute donor genotype sets (<c>DonorGenotypePrecomputation:Enabled</c> is <c>false</c>).
        /// It is read when a search is accepted, so a change affects new searches only: a running search keeps its method.
        /// </remarks>
        public bool DefaultUsePrecomputedGenotypeSets { get; set; } = true;
    }
}

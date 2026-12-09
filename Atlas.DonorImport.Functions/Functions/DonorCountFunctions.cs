using System.Threading.Tasks;
using Atlas.DonorImport.Services.DonorCounts;
using Microsoft.Azure.Functions.Worker;

namespace Atlas.DonorImport.Functions.Functions;

public class DonorCountFunctions
{
    private readonly ISearchableDonorCountRecorder searchableDonorCountRecorder;

    public DonorCountFunctions(ISearchableDonorCountRecorder searchableDonorCountRecorder)
    {
        this.searchableDonorCountRecorder = searchableDonorCountRecorder;
    }

    /// <summary>
    /// Sends the number of searchable donors of each registry and donor type to Application Insights, as the metric
    /// <c>SearchableDonorCount</c>, so that support can see a large drop in the donors of a registry (ATL-590).
    /// </summary>
    [Function(nameof(RecordSearchableDonorCounts))]
    public async Task RecordSearchableDonorCounts(
        [TimerTrigger("%DonorImport:SearchableDonorCountCronSchedule%")] TimerInfo _)
    {
        await searchableDonorCountRecorder.RecordSearchableDonorCounts();
    }
}

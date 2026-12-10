using System.Threading.Tasks;
using Atlas.Functions.Services.DataState;
using Microsoft.Azure.Functions.Worker;

namespace Atlas.Functions.Functions;

internal class AtlasDataStateFunctions
{
    private readonly IAtlasDataStateReporter reporter;

    public AtlasDataStateFunctions(IAtlasDataStateReporter reporter)
    {
        this.reporter = reporter;
    }

    /// <summary>
    /// Sends the "Atlas data state" event to Application Insights every hour: the active matching database, the HLA nomenclature
    /// versions, and the times of the last data refresh, MAC import and haplotype frequency set import. The last refresh or import
    /// can be older than the log retention, so a one-off event is not sufficient: with the hourly event, a dashboard or an alert
    /// can always read the current state.
    /// </summary>
    [Function(nameof(RecordAtlasDataState))]
    public async Task RecordAtlasDataState([TimerTrigger("%AtlasDataState:CronSchedule%")] TimerInfo _)
    {
        await reporter.SendDataState();
    }
}

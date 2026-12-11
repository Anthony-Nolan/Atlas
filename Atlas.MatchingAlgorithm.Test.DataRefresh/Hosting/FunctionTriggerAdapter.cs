using System.Collections.Concurrent;
using System.Reflection;
using Azure.Core.Serialization;
using Azure.Messaging.ServiceBus;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NCrontab;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;

/// <summary>
/// Stands in for the Functions host: runs the Service Bus and timer functions of the catalog as their triggers would,
/// in the test process. HTTP functions are called by the test, through <see cref="InvokeHttp"/>.
/// <list type="bullet">
/// <item>Service Bus: one processor per trigger, the dead-letter queue of a subscription included. The message is
/// completed when the function returns and abandoned when it throws, so Service Bus counts the deliveries and
/// dead-letters as it does in Azure. Lock renewal, concurrency and prefetch come from the app's host.json. The function
/// gets the cancellation token of the host.</item>
/// <item>Timers: each runs on its six-field CRON schedule from the app's settings; an invocation does not overlap the
/// one before.</item>
/// </list>
/// Every function invocation gets its own scope and its own instance of the function class, as in the Functions host.
/// A function that throws is recorded in <see cref="Failures"/>.
/// </summary>
internal sealed class FunctionTriggerAdapter : IHostedService, IAsyncDisposable
{
    private readonly IReadOnlyList<FunctionDefinition> functions;
    private readonly IServiceProvider services;
    private readonly IConfiguration configuration;
    private readonly HostJson hostJson;
    private readonly ObjectSerializer bodySerializer;
    private readonly ILogger<FunctionTriggerAdapter> logger;
    private readonly Dictionary<string, ServiceBusClient> clients = new();
    private readonly List<ServiceBusProcessor> processors = [];
    private readonly List<Task> timers = [];
    private readonly CancellationTokenSource stopping = new();

    public FunctionTriggerAdapter(
        IReadOnlyList<FunctionDefinition> functions,
        IServiceProvider services,
        IConfiguration configuration,
        HostJson hostJson,
        ObjectSerializer bodySerializer,
        ILogger<FunctionTriggerAdapter> logger)
    {
        var unsupported = functions.OfType<UnsupportedFunction>().ToList();
        if (unsupported.Count != 0)
        {
            throw new NotSupportedException(
                "The trigger adapter cannot run: " + string.Join("; ", unsupported.Select(f => $"{f.Name} {f.Reason}")));
        }

        this.functions = functions;
        this.services = services;
        this.configuration = configuration;
        this.hostJson = hostJson;
        this.bodySerializer = bodySerializer;
        this.logger = logger;
    }

    public ConcurrentQueue<FunctionFailure> Failures { get; } = new();

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var function in functions.OfType<ServiceBusFunction>())
        {
            var processor = Client(function.ConnectionSetting).CreateProcessor(function.Topic, function.Subscription, new ServiceBusProcessorOptions
            {
                SubQueue = function.DeadLetterQueue ? SubQueue.DeadLetter : SubQueue.None,
                AutoCompleteMessages = false,
                MaxAutoLockRenewalDuration = hostJson.MaxAutoLockRenewalDuration,
                MaxConcurrentCalls = hostJson.MaxConcurrentCalls,
                PrefetchCount = hostJson.PrefetchCount,
            });
            processor.ProcessMessageAsync += args => OnMessage(function, args);
            processor.ProcessErrorAsync += args =>
            {
                // Errors of the processor itself, such as a lost connection: the processor recovers from them on its own.
                logger.LogWarning(args.Exception, "Service Bus processor of {Function}: {Source}", function.Name, args.ErrorSource);
                return Task.CompletedTask;
            };
            processors.Add(processor);
            await processor.StartProcessingAsync(cancellationToken);
        }

        foreach (var function in functions.OfType<TimerFunction>())
        {
            timers.Add(RunTimer(function, stopping.Token));
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await stopping.CancelAsync();

        foreach (var processor in processors)
        {
            await processor.StopProcessingAsync(cancellationToken);
        }

        await Task.WhenAll(timers).WaitAsync(cancellationToken);
    }

    /// <summary>Calls an HTTP function with a POST of <paramref name="body"/>, as the Functions host would route it.</summary>
    public async Task<FunctionHttpResponse> InvokeHttp(string functionName, string body)
    {
        var function = functions.OfType<HttpFunction>().SingleOrDefault(f => f.Name == functionName)
                       ?? throw new ArgumentException($"There is no HTTP function {functionName}.", nameof(functionName));

        await using var scope = services.CreateAsyncScope();
        return await FunctionHttpInvoker.Invoke(function, scope.ServiceProvider, body, stopping.Token);
    }

    private async Task OnMessage(ServiceBusFunction function, ProcessMessageEventArgs args)
    {
        try
        {
            await Invoke(function, parameter => BindServiceBusParameter(parameter, function, args));
            // The catalog has only triggers that complete their messages automatically.
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
        }
        catch (Exception exception)
        {
            Failures.Enqueue(new FunctionFailure(function.Name, exception));
            logger.LogError(exception, "Function {Function} failed for message {MessageId}", function.Name, args.Message.MessageId);

            if (!args.CancellationToken.IsCancellationRequested)
            {
                await args.AbandonMessageAsync(args.Message, cancellationToken: CancellationToken.None);
            }
        }
    }

    private object BindServiceBusParameter(ParameterInfo parameter, ServiceBusFunction function, ProcessMessageEventArgs args)
    {
        if (parameter == function.MessageParameter)
        {
            return parameter.ParameterType == typeof(ServiceBusReceivedMessage)
                ? args.Message
                : bodySerializer.Deserialize(args.Message.Body.ToStream(), parameter.ParameterType, args.CancellationToken);
        }

        return BindCommonParameter(parameter, args.CancellationToken, function);
    }

    private async Task RunTimer(TimerFunction function, CancellationToken cancellationToken)
    {
        // Six fields, with seconds, as the Functions host reads them: the catalog accepts no other schedule.
        var schedule = CrontabSchedule.Parse(function.Schedule, new CrontabSchedule.ParseOptions { IncludingSeconds = true });

        var runNow = function.RunOnStartup;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!runNow)
            {
                var now = DateTime.UtcNow;
                var delay = schedule.GetNextOccurrence(now) - now;
                try
                {
                    await Task.Delay(delay, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            runNow = false;
            try
            {
                await Invoke(function, parameter => BindCommonParameter(parameter, cancellationToken, function));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                Failures.Enqueue(new FunctionFailure(function.Name, exception));
                logger.LogError(exception, "Timer function {Function} failed", function.Name);
            }
        }
    }

    private static object BindCommonParameter(ParameterInfo parameter, CancellationToken cancellationToken, FunctionDefinition function)
    {
        if (parameter.ParameterType == typeof(CancellationToken))
        {
            return cancellationToken;
        }

        if (parameter.ParameterType == typeof(TimerInfo))
        {
            return new TimerInfo();
        }

        throw new NotSupportedException($"The trigger adapter cannot bind the parameter {parameter.Name} of {function.Name}.");
    }

    private async Task Invoke(FunctionDefinition function, Func<ParameterInfo, object> bind)
    {
        await using var scope = services.CreateAsyncScope();
        var instance = function.Method.IsStatic
            ? null
            : ActivatorUtilities.CreateInstance(scope.ServiceProvider, function.Method.DeclaringType!);
        var arguments = function.Method.GetParameters().Select(bind).ToArray();

        await FunctionMethod.Invoke(function.Method, instance, arguments);
    }

    private ServiceBusClient Client(string connectionSetting)
    {
        if (!clients.TryGetValue(connectionSetting, out var client))
        {
            var connection = configuration[connectionSetting]
                             ?? throw new InvalidOperationException($"The setting {connectionSetting} is not set.");
            client = new ServiceBusClient(connection);
            clients[connectionSetting] = client;
        }

        return client;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var processor in processors)
        {
            await processor.DisposeAsync();
        }

        foreach (var client in clients.Values)
        {
            await client.DisposeAsync();
        }

        stopping.Dispose();
    }
}

internal sealed record FunctionFailure(string FunctionName, Exception Exception)
{
    public override string ToString() => $"{FunctionName}: {Exception}";
}

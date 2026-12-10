using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;

/// <summary>
/// The functions of a function app, read from their attributes as the Functions host reads them, with each
/// <c>%setting%</c> in a binding resolved from the app's configuration. The trigger adapter runs the functions from this
/// catalog only, so a function that it cannot run is found here, not missed.
/// </summary>
internal static partial class FunctionCatalog
{
    public static IReadOnlyList<FunctionDefinition> Read(Assembly assembly, IConfiguration configuration, HostJson hostJson)
    {
        return assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(method => (Method: method, Function: method.GetCustomAttribute<FunctionAttribute>()))
            .Where(pair => pair.Function != null)
            .Select(pair => Define(pair.Function.Name, pair.Method, configuration, hostJson))
            .ToList();
    }

    private static FunctionDefinition Define(string name, MethodInfo method, IConfiguration configuration, HostJson hostJson)
    {
        var triggerParameters = method.GetParameters()
            .Select(parameter => (Parameter: parameter, Trigger: parameter.GetCustomAttributes()
                .FirstOrDefault(attribute => attribute is HttpTriggerAttribute or TimerTriggerAttribute or ServiceBusTriggerAttribute)))
            .Where(pair => pair.Trigger != null)
            .ToList();

        if (triggerParameters.Count != 1)
        {
            return new UnsupportedFunction(name, method, $"has {triggerParameters.Count} trigger parameters the adapter knows");
        }

        var (parameter, trigger) = triggerParameters.Single();

        return trigger switch
        {
            HttpTriggerAttribute => new HttpFunction(name, method),
            TimerTriggerAttribute timer => DefineTimer(name, method, timer, configuration),
            ServiceBusTriggerAttribute serviceBus => DefineServiceBus(name, method, parameter, serviceBus, configuration, hostJson),
            _ => throw new InvalidOperationException($"Unexpected trigger {trigger.GetType().Name}"),
        };
    }

    /// <summary>
    /// The Functions host also takes a TimeSpan as a schedule, on an App Service plan; the adapter runs only the six-field
    /// CRON expressions that the app uses.
    /// </summary>
    private static FunctionDefinition DefineTimer(string name, MethodInfo method, TimerTriggerAttribute timer, IConfiguration configuration)
    {
        var schedule = Resolve(timer.Schedule, configuration);
        if (schedule.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length != 6)
        {
            return new UnsupportedFunction(name, method, $"has the schedule \"{schedule}\", which is not a six-field CRON expression");
        }

        return new TimerFunction(name, method, schedule, timer.RunOnStartup);
    }

    private static FunctionDefinition DefineServiceBus(
        string name,
        MethodInfo method,
        ParameterInfo messageParameter,
        ServiceBusTriggerAttribute trigger,
        IConfiguration configuration,
        HostJson hostJson)
    {
        if (trigger.QueueName != null || trigger.IsSessionsEnabled || trigger.IsBatched)
        {
            return new UnsupportedFunction(name, method, "is a queue, session or batch Service Bus trigger");
        }

        // A function that does not complete its messages settles them through ServiceBusMessageActions, which the adapter
        // does not bind: the message would never be settled.
        if (!AutoCompletesMessages(messageParameter, hostJson))
        {
            return new UnsupportedFunction(name, method, "does not complete its messages automatically");
        }

        var topic = Resolve(trigger.TopicName, configuration);
        var subscription = Resolve(trigger.SubscriptionName, configuration);
        var deadLetter = false;

        // A dead-letter trigger names the dead-letter queue of the subscription as its topic, and the subscription again.
        var deadLetterPath = DeadLetterPath().Match(topic);
        if (deadLetterPath.Success)
        {
            topic = deadLetterPath.Groups["topic"].Value;
            subscription = deadLetterPath.Groups["subscription"].Value;
            deadLetter = true;
        }

        return new ServiceBusFunction(
            name,
            method,
            messageParameter,
            topic,
            subscription,
            deadLetter,
            Resolve(trigger.Connection, configuration));
    }

    /// <summary>
    /// The <c>AutoCompleteMessages</c> of the trigger when the function sets it, and otherwise the
    /// <c>autoCompleteMessages</c> of host.json, as the Functions host reads them. The property of the attribute cannot
    /// tell the two apart: it is false when the function does not set it.
    /// </summary>
    private static bool AutoCompletesMessages(ParameterInfo messageParameter, HostJson hostJson)
    {
        var setOnTrigger = messageParameter.GetCustomAttributesData()
            .Single(attribute => attribute.AttributeType == typeof(ServiceBusTriggerAttribute))
            .NamedArguments
            .Where(argument => argument.MemberName == nameof(ServiceBusTriggerAttribute.AutoCompleteMessages))
            .Select(argument => (bool?)argument.TypedValue.Value)
            .SingleOrDefault();

        return setOnTrigger ?? hostJson.AutoCompleteMessages;
    }

    /// <summary>
    /// Replaces each <c>%name%</c> with the setting of that name, as the Functions host does. The <c>Connection</c> of a
    /// Service Bus trigger is a setting name without the percent signs.
    /// </summary>
    private static string Resolve(string value, IConfiguration configuration)
    {
        if (value == null)
        {
            return null;
        }

        return SettingReference().Replace(value, match =>
            configuration[match.Groups["name"].Value]
            ?? throw new InvalidOperationException($"The binding {value} names the setting {match.Groups["name"].Value}, which is not set."));
    }

    [GeneratedRegex("%(?<name>[^%]+)%")]
    private static partial Regex SettingReference();

    [GeneratedRegex(@"^(?<topic>.+)/Subscriptions/(?<subscription>[^/]+)/\$DeadLetterQueue$", RegexOptions.IgnoreCase)]
    private static partial Regex DeadLetterPath();
}

internal abstract record FunctionDefinition(string Name, MethodInfo Method);

internal sealed record HttpFunction(string Name, MethodInfo Method) : FunctionDefinition(Name, Method);

internal sealed record TimerFunction(string Name, MethodInfo Method, string Schedule, bool RunOnStartup)
    : FunctionDefinition(Name, Method);

/// <param name="ConnectionSetting">The name of the setting that holds the connection string.</param>
internal sealed record ServiceBusFunction(
    string Name,
    MethodInfo Method,
    ParameterInfo MessageParameter,
    string Topic,
    string Subscription,
    bool DeadLetterQueue,
    string ConnectionSetting) : FunctionDefinition(Name, Method);

internal sealed record UnsupportedFunction(string Name, MethodInfo Method, string Reason) : FunctionDefinition(Name, Method);

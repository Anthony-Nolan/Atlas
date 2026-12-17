namespace Atlas.Common.ServiceBus.Monitoring;

/// <summary>Settings of the <see cref="ServiceBusSubscriptionReader"/>.</summary>
public class ServiceBusSubscriptionReaderSettings
{
    /// <summary>
    /// The Azure Resource Manager resource id of the Service Bus namespace. The identity needs the Reader role on it.
    /// </summary>
    public string NamespaceResourceId { get; set; }

    /// <summary>
    /// The client id of the user-assigned managed identity that reads from Azure Resource Manager. When empty, the
    /// reader uses the developer's own Azure sign-in.
    /// </summary>
    public string ManagedIdentityClientId { get; set; }

    /// <summary>Connection string for the peek. The peek needs only the Listen right.</summary>
    public string PeekConnectionString { get; set; }
}

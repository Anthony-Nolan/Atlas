locals {
  atlas_match_prediction_function_name = "${var.general.environment}-ATLAS-MATCH-PREDICTION-FUNCTION"
}

// See the comment on the content shares in terraform/core/function.tf.
resource "azurerm_storage_share" "match_prediction_function_content" {
  name               = lower(local.atlas_match_prediction_function_name)
  storage_account_id = var.shared_function_storage.id
  quota              = 102400
}

resource "azurerm_windows_function_app" "atlas_match_prediction_function" {
  name                          = local.atlas_match_prediction_function_name
  resource_group_name           = var.app_service_plan.resource_group_name
  location                      = var.general.location
  service_plan_id               = var.app_service_plan.id
  client_certificate_mode       = "Required"
  https_only                    = true
  functions_extension_version   = "~4"
  storage_account_name          = var.shared_function_storage.name
  storage_uses_managed_identity = true
  builtin_logging_enabled       = false

  // Used to resolve the @Microsoft.KeyVault app settings and connection strings below. The role assignment that lets
  // this identity read the vault lives in the root module, so it is ordered by the depends_on on the module block.
  identity {
    type         = "UserAssigned"
    identity_ids = [var.function_apps_identity.id]
  }

  key_vault_reference_identity_id = var.function_apps_identity.id

  tags = var.general.common_tags

  app_settings = {
    "ApplicationInsights:LogLevel"              = var.APPLICATION_INSIGHTS_LOG_LEVEL
    "APPLICATIONINSIGHTS_AUTHENTICATION_STRING" = var.application_insights.authentication_string

    // Host storage with the apps' identity. The provider sets AzureWebJobsStorage__accountName.
    "AzureWebJobsStorage__credential" = "managedidentity"
    "AzureWebJobsStorage__clientId"   = var.function_apps_identity.client_id

    // See the comment on the content shares in terraform/core/function.tf.
    "WEBSITE_CONTENTAZUREFILECONNECTIONSTRING" = var.key_vault.secret_refs["function-storage-connection-string"]
    "WEBSITE_CONTENTSHARE"                     = azurerm_storage_share.match_prediction_function_content.name
    "WEBSITE_SKIP_CONTENTSHARE_VALIDATION"     = "1"

    "AzureStorage:ConnectionString"                    = var.key_vault.secret_refs["azure-storage-connection-string"]
    "AzureStorage:MatchPredictionResultsBlobContainer" = azurerm_storage_container.match_prediction_results_container.name

    "DistributedCache:ConnectionString"        = var.distributed_cache.connection_string
    "DistributedCache:Enabled"                 = var.distributed_cache.enabled
    "DistributedCache:ManagedIdentityClientId" = var.function_apps_identity.client_id

    "HlaMetadataDictionary:AzureStorageConnectionString"                          = var.key_vault.secret_refs["azure-storage-connection-string"]
    "HlaMetadataDictionary:SearchRelatedMetadata:CacheSlidingExpirationInSeconds" = var.SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC
    "HaplotypeFrequencySetCache:ActiveSetCacheExpiryMinutes"                      = var.ACTIVE_HF_SET_CACHE_EXPIRY_MINUTES
    // Read by the 4.1 code; 4.2 replaced it with MaxCachedFrequencySetMegabytes.
    "HaplotypeFrequencySetCache:MaxCachedFrequencySets"         = 10
    "HaplotypeFrequencySetCache:MaxCachedFrequencySetMegabytes" = var.MAX_CACHED_FREQUENCY_SET_MEGABYTES
    "HaplotypeFrequencySetCache:SetCacheExpiryMinutes"          = var.SET_CACHE_EXPIRY_MINUTES

    "GenotypeImputation:MaximumExpandedGenotypesPerInput" = var.MATCH_PREDICTION_MAX_EXPANDED_GENOTYPES_PER_INPUT

    "MacDictionary:AzureStorageConnectionString" = var.key_vault.secret_refs["azure-storage-connection-string"]
    "MacDictionary:TableName"                    = var.mac_import_table.name,

    "MessagingServiceBus:ConnectionString"         = var.key_vault.secret_refs["servicebus-manage-connection-string"]
    "MessagingServiceBus:ImportFileSubscription"   = azurerm_servicebus_subscription.haplotype-frequency-file-processor.name
    "MessagingServiceBus:ImportFileTopic"          = azurerm_servicebus_topic.haplotype-frequency-file-uploads.name
    "MessagingServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "MessagingServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "MatchPredictionRequests:RequestsSubscription" = azurerm_servicebus_subscription.match-prediction-request-runner.name
    "MatchPredictionRequests:RequestsTopic"        = azurerm_servicebus_topic.match-prediction-requests.name
    "MatchPredictionRequests:ResultsTopic"         = azurerm_servicebus_topic.match-prediction-results.name
    "MatchPredictionRequests:MaxParallelism"       = var.MATCH_PREDICTION_REQUESTS_MAX_PARALLELISM

    "NotificationsServiceBus:ConnectionString"         = var.key_vault.secret_refs["servicebus-write-only-connection-string"]
    "NotificationsServiceBus:AlertsTopic"              = var.servicebus_topics.alerts.name
    "NotificationsServiceBus:NotificationsTopic"       = var.servicebus_topics.notifications.name
    "NotificationsServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "NotificationsServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "WEBSITE_RUN_FROM_PACKAGE" = var.WEBSITE_RUN_FROM_PACKAGE
  }

  site_config {
    application_insights_connection_string = var.application_insights.connection_string
    application_stack {
      dotnet_version              = "v10.0"
      use_dotnet_isolated_runtime = true
    }
    cors {
      support_credentials = false
    }
    dynamic "ip_restriction" {
      for_each = var.IP_RESTRICTION_SETTINGS
      content {
        ip_address = ip_restriction
      }
    }

    health_check_path                 = "/api/HealthCheck"
    health_check_eviction_time_in_min = 10

    pre_warmed_instance_count = 1
    app_scale_limit           = 1

    use_32_bit_worker       = false
    ftps_state              = "AllAllowed"
    scm_minimum_tls_version = "1.2"
  }

  connection_string {
    name  = "MatchPredictionSql"
    type  = "SQLAzure"
    value = local.sql_kv_ref["match-prediction-sql-connection-string"]
  }

  lifecycle {
    ignore_changes = [
      site_config[0].health_check_eviction_time_in_min,
      site_config[0].cors,
      tags["hidden-link: /app-insights-resource-id"],
      // See the comment on the content shares in terraform/core/function.tf.
      app_settings["WEBSITE_CONTENTSHARE"],
    ]
  }
}

locals {
  atlas_function_app_name            = "${local.environment}-ATLAS-FUNCTIONS"
  atlas_public_api_function_app_name = "${local.environment}-ATLAS-API"
}

// Content shares (WEBSITE_CONTENTSHARE) for the function apps. Every function app in Atlas follows the same pattern.
// The apps connect to their host storage with an identity (storage_uses_managed_identity), and when an app is created that
// way the provider sets no content share settings, so Terraform names the share and creates it. The app setting
// WEBSITE_CONTENTSHARE is in each app's ignore_changes: it applies only when an app is created (a new environment, or the
// public API when ELASTIC_SERVICE_PLAN_FOR_PUBLIC_API changes). An existing app keeps the share it already has, which the
// provider carries over on update, so its content never moves. These shares stay empty in an existing environment.
// WEBSITE_SKIP_CONTENTSHARE_VALIDATION is needed because the content share connection string is a Key Vault reference,
// which the platform cannot resolve when it validates the share.
resource "azurerm_storage_share" "atlas_function_content" {
  name               = lower(local.atlas_function_app_name)
  storage_account_id = azurerm_storage_account.atlas_durable_function_storage.id
  // The quota the platform gives the content shares it creates.
  quota = 102400
}

resource "azurerm_storage_share" "atlas_public_api_function_content" {
  name               = lower(local.atlas_public_api_function_app_name)
  storage_account_id = azurerm_storage_account.function_storage.id
  quota              = 102400
}

resource "azurerm_windows_function_app" "atlas_function" {
  name                          = local.atlas_function_app_name
  resource_group_name           = azurerm_resource_group.atlas_resource_group.name
  location                      = local.location
  service_plan_id               = azurerm_service_plan.atlas-elastic-plan.id
  client_certificate_mode       = "Required"
  https_only                    = true
  functions_extension_version   = "~4"
  storage_account_name          = azurerm_storage_account.atlas_durable_function_storage.name
  storage_uses_managed_identity = true
  builtin_logging_enabled       = false

  // Used to resolve the @Microsoft.KeyVault app settings below.
  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.function_apps_identity.id]
  }

  key_vault_reference_identity_id = azurerm_user_assigned_identity.function_apps_identity.id

  tags = local.common_tags

  site_config {
    application_insights_connection_string = azurerm_application_insights.atlas.connection_string
    pre_warmed_instance_count              = 1
    use_32_bit_worker                      = false
    ftps_state                             = "AllAllowed"
    scm_minimum_tls_version                = "1.2"
    cors {
      support_credentials = false
    }
    application_stack {
      dotnet_version              = "v10.0"
      use_dotnet_isolated_runtime = true
    }
    dynamic "ip_restriction" {
      for_each = var.IP_RESTRICTION_SETTINGS
      content {
        ip_address = ip_restriction
      }
    }
    health_check_path                 = "/api/HealthCheck"
    health_check_eviction_time_in_min = 10
  }

  app_settings = {
    "ApplicationInsights:LogLevel"              = var.APPLICATION_INSIGHTS_LOG_LEVEL
    "APPLICATIONINSIGHTS_AUTHENTICATION_STRING" = local.application_insights_module_handoff.authentication_string

    // Host storage with the apps' identity. The provider sets AzureWebJobsStorage__accountName.
    "AzureWebJobsStorage__credential" = "managedidentity"
    "AzureWebJobsStorage__clientId"   = azurerm_user_assigned_identity.function_apps_identity.client_id

    // See the comment on the content shares above.
    "WEBSITE_CONTENTAZUREFILECONNECTIONSTRING" = local.kv_ref["durable-function-storage-connection-string"]
    "WEBSITE_CONTENTSHARE"                     = azurerm_storage_share.atlas_function_content.name
    "WEBSITE_SKIP_CONTENTSHARE_VALIDATION"     = "1"

    "AutoMapper:LicenseKey" = local.automapper_license_key_kv_ref

    "AzureFunctionsJobHost__extensions__durableTask__maxConcurrentActivityFunctions" = var.MAX_CONCURRENT_ACTIVITY_FUNCTIONS

    "AtlasDataState:CronSchedule" = var.ATLAS_DATA_STATE_CRON_SCHEDULE

    "AtlasFunction:AzureStorage:MatchingConnectionString"                 = local.kv_ref["azure-storage-connection-string"]
    "AtlasFunction:AzureStorage:MatchingResultsBlobContainer"             = module.matching_algorithm.azure_storage.search_results_container
    "AtlasFunction:AzureStorage:RepeatSearchMatchingResultsBlobContainer" = module.repeat_search.storage.repeat_search_matching_results_container_name
    "AtlasFunction:AzureStorage:RepeatSearchResultsBlobContainer"         = module.repeat_search.storage.repeat_search_results_container_name
    "AtlasFunction:AzureStorage:SearchResultsBlobContainer"               = azurerm_storage_container.search_results_blob_container.name
    "AtlasFunction:AzureStorage:MatchPredictionConnectionString"          = local.kv_ref["azure-storage-connection-string"]
    "AtlasFunction:AzureStorage:MatchPredictionRequestsBlobContainer"     = module.match_prediction.storage.match_prediction_requests_container_name
    "AtlasFunction:AzureStorage:MatchPredictionResultsBlobContainer"      = module.match_prediction.storage.match_prediction_results_container_name
    "AtlasFunction:AzureStorage:MatchPredictionDownloadBatchSize"         = var.MATCH_PREDICTION_DOWNLOAD_BATCH_SIZE
    "AtlasFunction:AzureStorage:MatchPredictionProcessingBatchSize"       = var.MATCHING_PREDICTION_PROCESSING_BATCH_SIZE
    "AtlasFunction:AzureStorage:ShouldBatchResults"                       = var.SHOULD_BATCH_RESULTS

    "AtlasFunction:MessagingServiceBus:ConnectionString"                           = local.kv_ref["servicebus-read-write-connection-string"]
    "AtlasFunction:MessagingServiceBus:MatchingResultsSubscription"                = azurerm_servicebus_subscription.match-prediction-orchestration-search-results-ready.name
    "AtlasFunction:MessagingServiceBus:MatchingResultsTopic"                       = module.matching_algorithm.service_bus.matching_results_topic.name
    "AtlasFunction:MessagingServiceBus:RepeatSearchMatchingResultsSubscription"    = module.repeat_search.service_bus.repeat_search_matching_results_subscription.name
    "AtlasFunction:MessagingServiceBus:RepeatSearchMatchingResultsTopic"           = module.repeat_search.service_bus.repeat_search_matching_results_topic.name
    "AtlasFunction:MessagingServiceBus:RepeatSearchResultsTopic"                   = module.repeat_search.service_bus.repeat_search_results_topic.name
    "AtlasFunction:MessagingServiceBus:SearchResultsTopic"                         = azurerm_servicebus_topic.search-results-ready.name
    "AtlasFunction:MessagingServiceBus:SendRetryCount"                             = var.SERVICE_BUS_SEND_RETRY_COUNT
    "AtlasFunction:MessagingServiceBus:SendRetryCooldownSeconds"                   = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS
    "AtlasFunction:MessagingServiceBus:ParallelMatchPredictionRequestsTopic"       = module.match_prediction.service_bus.parallel_match_prediction_requests_topic.name
    "AtlasFunction:MessagingServiceBus:ParallelMatchPredictionResultsTopic"        = module.match_prediction.service_bus.parallel_match_prediction_results_topic.name
    "AtlasFunction:MessagingServiceBus:ParallelMatchPredictionResultsSubscription" = module.match_prediction.service_bus.parallel_match_prediction_results_aggregator_subscription.name
    "AtlasFunction:Orchestration:MatchPredictionBatchSize"                         = var.ORCHESTRATION_MATCH_PREDICTION_BATCH_SIZE
    "AtlasFunction:Orchestration:ParallelMatchPredictionBatchSize"                 = var.ORCHESTRATION_PARALLEL_MATCH_PREDICTION_BATCH_SIZE
    "AtlasFunction:Orchestration:ParallelFinalisationCronSchedule"                 = var.ORCHESTRATION_PARALLEL_FINALISATION_CRON_SCHEDULE
    "AtlasFunction:Orchestration:ParallelBatchCleanupCronSchedule"                 = var.ORCHESTRATION_PARALLEL_BATCH_CLEANUP_CRON_SCHEDULE
    "AtlasFunction:Orchestration:ParallelBatchRetentionDays"                       = var.ORCHESTRATION_PARALLEL_BATCH_RETENTION_DAYS
    "AtlasFunction:Orchestration:AbandonBatchAfterMinutes"                         = var.ORCHESTRATION_PARALLEL_ABANDON_BATCH_AFTER_MINUTES
    "AtlasFunction:Orchestration:ParallelBatchAbandonmentCronSchedule"             = var.ORCHESTRATION_PARALLEL_ABANDONMENT_CRON_SCHEDULE

    "HlaMetadataDictionary:AzureStorageConnectionString"                          = local.kv_ref["azure-storage-connection-string"]
    "HlaMetadataDictionary:HlaNomenclatureSourceUrl"                              = var.WMDA_FILE_URL
    "HlaMetadataDictionary:SearchRelatedMetadata:CacheSlidingExpirationInSeconds" = var.ATLAS_FUNCTION_SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC

    "MacDictionary:AzureStorageConnectionString" = local.kv_ref["azure-storage-connection-string"]
    "MacDictionary:Import:CronSchedule"          = var.MAC_IMPORT_CRON_SCHEDULE
    "MacDictionary:Download:MacSourceUrl"        = var.MAC_SOURCE
    "MacDictionary:TableName"                    = module.multiple_allele_code_lookup.storage_table.name

    "Matching:AzureStorage:ConnectionString"           = local.kv_ref["azure-storage-connection-string"]
    "Matching:AzureStorage:SearchResultsBlobContainer" = module.matching_algorithm.azure_storage.search_results_container
    "Matching:MessagingServiceBus:ConnectionString"    = local.kv_ref["servicebus-read-write-connection-string"]
    "Matching:MessagingServiceBus:SearchRequestsTopic" = module.matching_algorithm.service_bus.matching_requests_topic.name
    "Matching:MessagingServiceBus:SearchResultsTopic"  = module.matching_algorithm.service_bus.matching_results_topic.name

    "DistributedCache:ConnectionString"        = local.distributed_cache_handoff.connection_string
    "DistributedCache:Enabled"                 = local.distributed_cache_handoff.enabled
    "DistributedCache:ManagedIdentityClientId" = azurerm_user_assigned_identity.function_apps_identity.client_id

    "HaplotypeFrequencySetCache:ActiveSetCacheExpiryMinutes" = var.MATCH_PREDICTION_ACTIVE_HF_SET_CACHE_EXPIRY_MINUTES
    // Read by the 4.1 code; 4.2 replaced it with MaxCachedFrequencySetMegabytes.
    "HaplotypeFrequencySetCache:MaxCachedFrequencySets"         = 10
    "HaplotypeFrequencySetCache:MaxCachedFrequencySetMegabytes" = var.MATCH_PREDICTION_MAX_CACHED_FREQUENCY_SET_MEGABYTES
    "HaplotypeFrequencySetCache:SetCacheExpiryMinutes"          = var.MATCH_PREDICTION_SET_CACHE_EXPIRY_MINUTES

    "MatchPrediction:GenotypeImputation:MaximumExpandedGenotypesPerInput" = var.MATCH_PREDICTION_MAX_EXPANDED_GENOTYPES_PER_INPUT
    "MatchPrediction:GenotypeSetReadRecording:Enabled"                    = var.MATCH_PREDICTION_RECORD_GENOTYPE_SET_READS

    "MatchPrediction:AzureStorage:ConnectionString"                    = local.kv_ref["azure-storage-connection-string"]
    "MatchPrediction:AzureStorage:MatchPredictionResultsBlobContainer" = module.match_prediction.storage.match_prediction_results_container_name

    "NotificationsServiceBus:AlertsTopic"               = module.support.general.alerts_servicebus_topic.name
    "NotificationsServiceBus:ConnectionString"          = local.kv_ref["servicebus-read-write-connection-string"]
    "NotificationsServiceBus:NotificationsTopic"        = module.support.general.notifications_servicebus_topic.name
    "NotificationsServiceBus:SendRetryCount"            = var.SERVICE_BUS_SEND_RETRY_COUNT
    "NotificationsServiceBus:SendRetryCooldownSeconds"  = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS
    "SearchTrackingServiceBus:ConnectionString"         = local.kv_ref["servicebus-read-write-connection-string"]
    "SearchTrackingServiceBus:SearchTrackingTopic"      = module.search_tracking.service_bus.search_tracking_topic.name
    "SearchTrackingServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "SearchTrackingServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    // The app reads the message counts through Azure Resource Manager as this identity, which has the Reader role on
    // the namespace. The peek needs only the Listen right.
    "ServiceBusMonitoring:CronSchedule"            = var.SERVICE_BUS_MONITORING_CRON_SCHEDULE
    "ServiceBusMonitoring:IgnoredSubscriptions"    = var.SERVICE_BUS_MONITORING_IGNORED_SUBSCRIPTIONS
    "ServiceBusMonitoring:ManagedIdentityClientId" = azurerm_user_assigned_identity.function_apps_identity.client_id
    "ServiceBusMonitoring:NamespaceResourceId"     = azurerm_servicebus_namespace.general.id
    "ServiceBusMonitoring:PeekConnectionString"    = local.kv_ref["servicebus-read-write-connection-string"]

    "WEBSITE_RUN_FROM_PACKAGE" = var.WEBSITE_RUN_FROM_PACKAGE
  }

  lifecycle {
    ignore_changes = [
      site_config[0].health_check_eviction_time_in_min,
      site_config[0].cors,
      tags["hidden-link: /app-insights-resource-id"],
      // See the comment on the content shares above.
      app_settings["WEBSITE_CONTENTSHARE"],
    ]
  }

  // Terraform cannot infer this: without it the app can be created before its identity is allowed to read the vault,
  // in which case the Key Vault references resolve to their literal "@Microsoft.KeyVault(...)" string.
  depends_on = [azurerm_role_assignment.function_apps_identity_kv_secrets_user]

  connection_string {
    name  = "Matching:Sql:Persistent"
    type  = "SQLAzure"
    value = module.matching_algorithm.sql_database.persistent_database_kv_ref
  }

  connection_string {
    name  = "Matching:Sql:A"
    type  = "SQLAzure"
    value = module.matching_algorithm.sql_database.transient_a_database_kv_ref
  }

  connection_string {
    name  = "Matching:Sql:B"
    type  = "SQLAzure"
    value = module.matching_algorithm.sql_database.transient_b_database_kv_ref
  }

  connection_string {
    name  = "MatchPrediction:Sql"
    type  = "SQLAzure"
    value = module.match_prediction.sql_database.connection_string_kv_ref
  }
}

resource "azurerm_windows_function_app" "atlas_public_api_function" {
  name                          = local.atlas_public_api_function_app_name
  resource_group_name           = azurerm_resource_group.atlas_resource_group.name
  location                      = local.location
  service_plan_id               = var.ELASTIC_SERVICE_PLAN_FOR_PUBLIC_API ? azurerm_service_plan.atlas-public-api-elastic-plan[0].id : azurerm_service_plan.atlas-elastic-plan.id
  client_certificate_mode       = "Required"
  https_only                    = true
  functions_extension_version   = "~4"
  storage_account_name          = azurerm_storage_account.function_storage.name
  storage_uses_managed_identity = true
  builtin_logging_enabled       = false

  // Used to resolve the @Microsoft.KeyVault app settings below.
  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.function_apps_identity.id]
  }

  key_vault_reference_identity_id = azurerm_user_assigned_identity.function_apps_identity.id

  tags = local.common_tags

  site_config {
    application_insights_connection_string = azurerm_application_insights.atlas.connection_string
    pre_warmed_instance_count              = 1
    use_32_bit_worker                      = false
    ftps_state                             = "AllAllowed"
    scm_minimum_tls_version                = "1.2"
    cors {
      support_credentials = false
    }
    application_stack {
      dotnet_version              = "v10.0"
      use_dotnet_isolated_runtime = true
    }
    dynamic "ip_restriction" {
      for_each = var.IP_RESTRICTION_SETTINGS
      content {
        ip_address = ip_restriction
      }
    }
    health_check_path                 = "/api/HealthCheck"
    health_check_eviction_time_in_min = 10
  }

  app_settings = {
    "ApplicationInsights:LogLevel"              = var.APPLICATION_INSIGHTS_LOG_LEVEL
    "APPLICATIONINSIGHTS_AUTHENTICATION_STRING" = local.application_insights_module_handoff.authentication_string

    // Host storage with the apps' identity. The provider sets AzureWebJobsStorage__accountName.
    "AzureWebJobsStorage__credential" = "managedidentity"
    "AzureWebJobsStorage__clientId"   = azurerm_user_assigned_identity.function_apps_identity.client_id

    // See the comment on the content shares above.
    "WEBSITE_CONTENTAZUREFILECONNECTIONSTRING" = local.kv_ref["function-storage-connection-string"]
    "WEBSITE_CONTENTSHARE"                     = azurerm_storage_share.atlas_public_api_function_content.name
    "WEBSITE_SKIP_CONTENTSHARE_VALIDATION"     = "1"

    "AutoMapper:LicenseKey"                                            = local.automapper_license_key_kv_ref
    "AtlasFunction:Search:DefaultParallelMatchPrediction"              = var.DEFAULT_PARALLEL_MATCH_PREDICTION
    "AtlasFunction:Search:DefaultUsePrecomputedGenotypeSets"           = var.DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS
    "AtlasFunction:Search:UsePrecomputedGenotypeSetsRequestPercentage" = var.USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE

    "MatchingAlgorithmFunction:BaseUrl" = module.matching_algorithm.function_app.base_url
    "MatchingAlgorithmFunction:ApiKey"  = module.matching_algorithm.function_app.api_key

    "Matching:MessagingServiceBus:ConnectionString"         = local.kv_ref["servicebus-read-write-connection-string"]
    "Matching:MessagingServiceBus:SearchRequestsTopic"      = module.matching_algorithm.service_bus.matching_requests_topic.name
    "Matching:MessagingServiceBus:SearchResultsTopic"       = module.matching_algorithm.service_bus.matching_results_topic.name
    "Matching:MessagingServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "Matching:MessagingServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "RepeatSearch:MessagingServiceBus:ConnectionString"          = local.kv_ref["servicebus-read-write-connection-string"]
    "RepeatSearch:MessagingServiceBus:RepeatSearchRequestsTopic" = module.repeat_search.service_bus.repeat_search_requests_topic.name
    "RepeatSearch:MessagingServiceBus:SendRetryCount"            = var.SERVICE_BUS_SEND_RETRY_COUNT
    "RepeatSearch:MessagingServiceBus:SendRetryCooldownSeconds"  = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "SearchTracking:SearchTrackingServiceBus:ConnectionString"         = local.kv_ref["servicebus-read-write-connection-string"]
    "SearchTracking:SearchTrackingServiceBus:SearchTrackingTopic"      = module.search_tracking.service_bus.search_tracking_topic.name
    "SearchTracking:SearchTrackingServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "SearchTracking:SearchTrackingServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "NotificationsServiceBus:AlertsTopic"              = module.support.general.alerts_servicebus_topic.name
    "NotificationsServiceBus:ConnectionString"         = local.kv_ref["servicebus-write-only-connection-string"]
    "NotificationsServiceBus:NotificationsTopic"       = module.support.general.notifications_servicebus_topic.name
    "NotificationsServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "NotificationsServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "WEBSITE_RUN_FROM_PACKAGE" = var.WEBSITE_RUN_FROM_PACKAGE
  }

  lifecycle {
    ignore_changes = [
      site_config[0].health_check_eviction_time_in_min,
      site_config[0].cors,
      tags["hidden-link: /app-insights-resource-id"],
      // See the comment on the content shares above.
      app_settings["WEBSITE_CONTENTSHARE"],
    ]

    replace_triggered_by = [
      # Recreate the entire functions app if the service plan changes.
      # This is necessary in case of updating var from `true` to `false`, as terraform attempts to destroy the public API service plan /before/ modifying the function app's service_plan_id.
      # This causes a 409 conflict error as the old service plan is still in use by the function app.
      # Adding a `depends_on` to the service plan does not work, so the only option is to recreate the app.
      # WARNING: recreating the app will cause the app host keys to be regenerated.
      terraform_data.elastic_service_plan_for_public_api
    ]
  }

  // Terraform cannot infer this: without it the app can be created before its identity is allowed to read the vault,
  // in which case the Key Vault references resolve to their literal "@Microsoft.KeyVault(...)" string.
  depends_on = [azurerm_role_assignment.function_apps_identity_kv_secrets_user]
}

resource "terraform_data" "elastic_service_plan_for_public_api" {
  input = var.ELASTIC_SERVICE_PLAN_FOR_PUBLIC_API
}

data "azurerm_function_app_host_keys" "atlas_public_api_function_keys" {
  name                = azurerm_windows_function_app.atlas_public_api_function.name
  resource_group_name = azurerm_resource_group.atlas_resource_group.name
}

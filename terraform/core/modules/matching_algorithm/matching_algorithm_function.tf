locals {
  matching_func_app_settings = {
    "ApplicationInsights:LogLevel"              = var.APPLICATION_INSIGHTS_LOG_LEVEL
    "APPLICATIONINSIGHTS_AUTHENTICATION_STRING" = var.application_insights.authentication_string

    // Host storage with the apps' identity. The provider sets AzureWebJobsStorage__accountName.
    "AzureWebJobsStorage__credential" = "managedidentity"
    "AzureWebJobsStorage__clientId"   = var.function_apps_identity.client_id

    // See the comment on the content shares in terraform/core/function.tf.
    "WEBSITE_CONTENTAZUREFILECONNECTIONSTRING" = local.kv_ref["matching-function-storage-connection-string"]
    "WEBSITE_CONTENTSHARE"                     = azurerm_storage_share.matching_algorithm_function_content.name
    "WEBSITE_SKIP_CONTENTSHARE_VALIDATION"     = "1"

    "AutoMapper:LicenseKey" = var.key_vault.secret_refs["automapper-license-key"]

    "AzureFunctionsJobHost__extensions__serviceBus__messageHandlerOptions__maxConcurrentCalls" = var.MAX_CONCURRENT_SERVICEBUS_FUNCTIONS

    "AzureAppConfiguration:ConnectionString" = var.azure_app_configuration.primary_read_key[0].connection_string

    "AzureStorage:ConnectionString"           = var.key_vault.secret_refs["azure-storage-connection-string"]
    "AzureStorage:SearchResultsBlobContainer" = azurerm_storage_container.search_matching_results_blob_container.name
    "AzureStorage:SearchResultsBatchSize"     = var.RESULTS_BATCH_SIZE

    "AzureWebJobs.GCCollect.Disabled" = var.MAINTENANCE_GCCOLLECT_DISABLED

    "HlaMetadataDictionary:AzureStorageConnectionString"                          = var.key_vault.secret_refs["azure-storage-connection-string"],
    "HlaMetadataDictionary:HlaNomenclatureSourceUrl"                              = var.WMDA_FILE_URL,
    "HlaMetadataDictionary:SearchRelatedMetadata:CacheSlidingExpirationInSeconds" = var.SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC

    "MacDictionary:AzureStorageConnectionString" = var.key_vault.secret_refs["azure-storage-connection-string"]
    "MacDictionary:TableName"                    = var.mac_import_table.name,

    "Maintenance:GCCollect:CronSchedule" = var.MAINTENANCE_GCCOLLECT_CRON_SCHEDULE

    "MatchingConfiguration:MatchingBatchSize" = var.MATCHING_BATCH_SIZE,

    "ScoringCache:MaximumEntries" = var.MATCHING_SCORING_CACHE_MAXIMUM_ENTRIES,

    "MessagingServiceBus:ConnectionString"               = var.key_vault.secret_refs["servicebus-read-write-connection-string"]
    "MessagingServiceBus:SearchRequestsMaxDeliveryCount" = azurerm_servicebus_subscription.matching-requests-matching-algorithm.max_delivery_count
    "MessagingServiceBus:SearchRequestsSubscription"     = azurerm_servicebus_subscription.matching-requests-matching-algorithm.name
    "MessagingServiceBus:SearchRequestsTopic"            = azurerm_servicebus_topic.matching-requests.name
    "MessagingServiceBus:SearchResultsTopic"             = azurerm_servicebus_topic.matching-results-ready.name
    "MessagingServiceBus:SendRetryCount"                 = var.SERVICE_BUS_SEND_RETRY_COUNT
    "MessagingServiceBus:SendRetryCooldownSeconds"       = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "NotificationsServiceBus:ConnectionString"         = var.key_vault.secret_refs["servicebus-write-only-connection-string"]
    "NotificationsServiceBus:AlertsTopic"              = var.servicebus_topics.alerts.name
    "NotificationsServiceBus:NotificationsTopic"       = var.servicebus_topics.notifications.name
    "NotificationsServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "NotificationsServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "SearchTrackingServiceBus:ConnectionString"         = var.key_vault.secret_refs["servicebus-write-only-connection-string"]
    "SearchTrackingServiceBus:SearchTrackingTopic"      = var.servicebus_topics.search_tracking.name
    "SearchTrackingServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "SearchTrackingServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "Wmda:WmdaFileUri" = var.WMDA_FILE_URL

    "WEBSITE_RUN_FROM_PACKAGE" = var.WEBSITE_RUN_FROM_PACKAGE

    "WEBSITE_PROACTIVE_AUTOHEAL_ENABLED" = false
  }
  matching_algorithm_function_app_name = "${var.general.environment}-ATLAS-MATCHING-ALGORITHM-FUNCTIONS"
}

// See the comment on the content shares in terraform/core/function.tf.
resource "azurerm_storage_share" "matching_algorithm_function_content" {
  name               = lower(local.matching_algorithm_function_app_name)
  storage_account_id = azurerm_storage_account.matching_function_storage.id
  quota              = 102400
}

resource "azurerm_windows_function_app" "atlas_matching_algorithm_function" {
  name                          = local.matching_algorithm_function_app_name
  resource_group_name           = var.resource_group.name
  location                      = var.general.location
  service_plan_id               = var.elastic_app_service_plan.id
  client_certificate_mode       = "Required"
  https_only                    = true
  functions_extension_version   = "~4"
  storage_account_name          = azurerm_storage_account.matching_function_storage.name
  storage_uses_managed_identity = true
  builtin_logging_enabled       = false

  // Used to resolve the @Microsoft.KeyVault app settings and connection strings below. The role assignment that lets
  // this identity read the vault lives in the root module, so it is ordered by the depends_on on the module block.
  identity {
    type         = "UserAssigned"
    identity_ids = [var.function_apps_identity.id]
  }

  key_vault_reference_identity_id = var.function_apps_identity.id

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
    app_scale_limit           = var.MAX_SCALE_OUT

    use_32_bit_worker       = false
    ftps_state              = "AllAllowed"
    scm_minimum_tls_version = "1.2"
  }

  tags = var.general.common_tags

  app_settings = local.matching_func_app_settings

  connection_string {
    name  = "SqlA"
    type  = "SQLAzure"
    value = local.kv_ref["matching-transient-a-sql-connection-string"]
  }
  connection_string {
    name  = "SqlB"
    type  = "SQLAzure"
    value = local.kv_ref["matching-transient-b-sql-connection-string"]
  }
  connection_string {
    name  = "PersistentSql"
    type  = "SQLAzure"
    value = local.kv_ref["matching-persistent-sql-connection-string"]
  }

  connection_string {
    name  = "DonorSql"
    type  = "SQLAzure"
    value = local.kv_ref["matching-donor-sql-connection-string"]
  }

  lifecycle {
    ignore_changes = [
      site_config[0].cors,
      tags["hidden-link: /app-insights-resource-id"],
      // See the comment on the content shares in terraform/core/function.tf.
      app_settings["WEBSITE_CONTENTSHARE"],
    ]
  }
}

data "azurerm_function_app_host_keys" "atlas_matching_algorithm_function_keys" {
  name                = azurerm_windows_function_app.atlas_matching_algorithm_function.name
  resource_group_name = var.resource_group.name
}

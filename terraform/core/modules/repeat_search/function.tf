locals {
  atlas_repeat_search_function_name = "${var.general.environment}-ATLAS-REPEAT-SEARCH-FUNCTION"
}

// See the comment on the content shares in terraform/core/function.tf.
resource "azurerm_storage_share" "repeat_search_function_content" {
  name               = lower(local.atlas_repeat_search_function_name)
  storage_account_id = var.shared_function_storage.id
  quota              = 102400
}

resource "azurerm_windows_function_app" "atlas_repeat_search_function" {
  name                          = local.atlas_repeat_search_function_name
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
    "WEBSITE_CONTENTSHARE"                     = azurerm_storage_share.repeat_search_function_content.name
    "WEBSITE_SKIP_CONTENTSHARE_VALIDATION"     = "1"

    "AzureFunctionsJobHost__extensions__serviceBus__messageHandlerOptions__maxConcurrentCalls" = var.MAX_CONCURRENT_SERVICEBUS_FUNCTIONS

    "AzureAppConfiguration:ConnectionString" = var.azure_app_configuration.primary_read_key[0].connection_string

    "AzureStorage:ConnectionString"             = var.key_vault.secret_refs["azure-storage-connection-string"]
    "AzureStorage:MatchingResultsBlobContainer" = azurerm_storage_container.repeat_search_matching_results_container.name
    "AzureStorage:SearchResultsBatchSize"       = var.RESULTS_BATCH_SIZE

    "HlaMetadataDictionary:AzureStorageConnectionString"                          = var.key_vault.secret_refs["azure-storage-connection-string"]
    "HlaMetadataDictionary:SearchRelatedMetadata:CacheSlidingExpirationInSeconds" = var.SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC

    "MacDictionary:AzureStorageConnectionString" = var.key_vault.secret_refs["azure-storage-connection-string"]
    "MacDictionary:TableName"                    = var.mac_import_table.name

    "MatchingConfiguration:MatchingBatchSize" = var.MATCHING_BATCH_SIZE

    "ScoringCache:MaximumEntries" = var.MATCHING_SCORING_CACHE_MAXIMUM_ENTRIES

    "MessagingServiceBus:ConnectionString"                     = var.key_vault.secret_refs["servicebus-read-write-connection-string"]
    "MessagingServiceBus:OriginalSearchRequestsSubscription"   = azurerm_servicebus_subscription.original-search-results-ready-repeat-search-listener.name
    "MessagingServiceBus:OriginalSearchRequestsTopic"          = var.original-search-matching-results-topic.name
    "MessagingServiceBus:RepeatSearchRequestsSubscription"     = azurerm_servicebus_subscription.repeat-search-repeat-search-requests.name
    "MessagingServiceBus:RepeatSearchRequestsMaxDeliveryCount" = azurerm_servicebus_subscription.repeat-search-repeat-search-requests.max_delivery_count
    "MessagingServiceBus:RepeatSearchRequestsTopic"            = azurerm_servicebus_topic.repeat-search-requests.name
    "MessagingServiceBus:RepeatSearchMatchingResultsTopic"     = azurerm_servicebus_topic.repeat-search-matching-results-ready.name
    "MessagingServiceBus:SendRetryCount"                       = var.SERVICE_BUS_SEND_RETRY_COUNT
    "MessagingServiceBus:SendRetryCooldownSeconds"             = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS
    "NotificationsServiceBus:AlertsTopic"                      = var.servicebus_topics.alerts.name
    "NotificationsServiceBus:ConnectionString"                 = var.key_vault.secret_refs["servicebus-write-only-connection-string"]
    "NotificationsServiceBus:NotificationsTopic"               = var.servicebus_topics.notifications.name
    "NotificationsServiceBus:SendRetryCount"                   = var.SERVICE_BUS_SEND_RETRY_COUNT
    "NotificationsServiceBus:SendRetryCooldownSeconds"         = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS
    "RepeatSearch:MaxWaitForOriginalResultsMinutes"            = var.MAX_WAIT_FOR_ORIGINAL_RESULTS_MINUTES
    "RepeatSearch:OriginalResultsWaitIntervalSeconds"          = var.ORIGINAL_RESULTS_WAIT_INTERVAL_SECONDS
    "RepeatSearch:ResultsDeleteBatchSize"                      = var.RESULTS_DELETE_BATCH_SIZE
    "RepeatSearch:ResultsDeleteCronSchedule"                   = var.RESULTS_DELETE_CRON_SCHEDULE
    "RepeatSearch:ResultsDeleteMaxRunMinutes"                  = var.RESULTS_DELETE_MAX_RUN_MINUTES
    "RepeatSearch:ResultsRetentionDays"                        = var.RESULTS_RETENTION_DAYS
    "SearchTrackingServiceBus:ConnectionString"                = var.key_vault.secret_refs["servicebus-write-only-connection-string"]
    "SearchTrackingServiceBus:SearchTrackingTopic"             = var.servicebus_topics.search_tracking.name
    "SearchTrackingServiceBus:SendRetryCount"                  = var.SERVICE_BUS_SEND_RETRY_COUNT
    "SearchTrackingServiceBus:SendRetryCooldownSeconds"        = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS
    "StoreOriginalSearchResultsBulkCopy:BatchSize"             = var.STORE_ORIGINAL_SEARCH_RESULTS_BULKCOPY_BATCHSIZE
    "StoreOriginalSearchResultsBulkCopy:ChunkSize"             = var.STORE_ORIGINAL_SEARCH_RESULTS_CHUNK_SIZE
    "StoreOriginalSearchResultsBulkCopy:Timeout"               = var.STORE_ORIGINAL_SEARCH_RESULTS_BULKCOPY_TIMEOUT

    "WEBSITE_RUN_FROM_PACKAGE" = "1"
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

    // maximum running instances of the algorithm = maximum_worker_count * maxConcurrentCalls (in host.json).
    // together, alongside the non-repeat matching processes, these must ensure that the number of allowed concurrent SQL connections to the matching SQL DB is not exceeded.
    // See README_Integration.md for more details on concurrency configuration.
    pre_warmed_instance_count = 1
    app_scale_limit           = var.MAX_SCALE_OUT

    use_32_bit_worker       = false
    ftps_state              = "AllAllowed"
    scm_minimum_tls_version = "1.2"
  }

  connection_string {
    name  = "RepeatSearchSql"
    type  = "SQLAzure"
    value = local.sql_kv_ref["repeat-search-sql-connection-string"]
  }

  connection_string {
    name  = "MatchingPersistentSql"
    type  = "SQLAzure"
    value = var.matching_persistent_database_kv_ref
  }

  connection_string {
    name  = "MatchingSqlA"
    type  = "SQLAzure"
    value = var.matching_transient_a_database_kv_ref
  }

  connection_string {
    name  = "MatchingSqlB"
    type  = "SQLAzure"
    value = var.matching_transient_b_database_kv_ref
  }

  connection_string {
    name  = "DonorSql"
    type  = "SQLAzure"
    value = var.donor_database_kv_ref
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

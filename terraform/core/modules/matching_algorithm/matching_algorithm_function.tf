locals {
  matching_func_app_settings = {
    "ApplicationInsights:LogLevel" = var.APPLICATION_INSIGHTS_LOG_LEVEL

    "AutoMapper:LicenseKey" = var.key_vault.secret_refs["automapper-license-key"]

    "AzureFunctionsJobHost__extensions__serviceBus__messageHandlerOptions__maxConcurrentCalls" = var.MAX_CONCURRENT_SERVICEBUS_FUNCTIONS

    "AzureAppConfiguration:ConnectionString" = var.azure_app_configuration.primary_read_key[0].connection_string

    // ATL-605: in 3.4 the data refresh functions live in this app, not in the separate data refresh app, so it reads these
    // settings at start-up. Values match the data refresh app. The data refresh is never run on this branch:
    // AutoRunDataRefresh is off, and the data refresh app is stopped by hand after the deployment.
    "AzureManagement:Authentication:ClientId"     = var.AZURE_CLIENT_ID
    "AzureManagement:Authentication:ClientSecret" = var.key_vault.secret_refs["azure-client-secret"]
    "AzureManagement:Authentication:OAuthBaseUrl" = var.AZURE_OAUTH_BASEURL
    "AzureManagement:Authentication:TenantId"     = var.AZURE_TENANT_ID

    "AzureManagement:Database:ServerName"                       = local.data_refresh_sql_server_name
    "AzureManagement:Database:PollingRetryIntervalMilliseconds" = var.DATABASE_OPERATION_POLLING_INTERVAL_MILLISECONDS
    "AzureManagement:Database:ResourceGroupName"                = local.data_refresh_sql_rg_name
    "AzureManagement:Database:SubscriptionId"                   = local.data_refresh_sql_subscription

    "AzureStorage:ConnectionString"           = var.key_vault.secret_refs["azure-storage-connection-string"]
    "AzureStorage:SearchResultsBlobContainer" = azurerm_storage_container.search_matching_results_blob_container.name
    "AzureStorage:SearchResultsBatchSize"     = var.RESULTS_BATCH_SIZE

    "AzureWebJobs.GCCollect.Disabled" = var.MAINTENANCE_GCCOLLECT_DISABLED

    "DataRefresh:ActiveDatabaseAutoPauseTimeout"                                            = var.DATA_REFRESH_DB_AUTO_PAUSE_ACTIVE
    "DataRefresh:ActiveDatabaseSize"                                                        = var.DATA_REFRESH_DB_SIZE_ACTIVE
    "DataRefresh:AutoRunDataRefresh"                                                        = false
    "DataRefresh:RequestsTopic"                                                             = azurerm_servicebus_topic.data-refresh-requests.name
    "DataRefresh:RequestsTopicSubscription"                                                 = azurerm_servicebus_subscription.data-refresh-data-refresh-requests.name
    "DataRefresh:CompletionTopic"                                                           = azurerm_servicebus_topic.completed-data-refresh-jobs.name
    "DataRefresh:CronTab"                                                                   = var.DATA_REFRESH_CRONTAB
    "DataRefresh:DatabaseAName"                                                             = local.data_refresh_database_a_name
    "DataRefresh:DatabaseBName"                                                             = local.data_refresh_database_b_name
    "DataRefresh:DataRefreshDonorUpdatesShouldBeFullyTransactional"                         = var.DONOR_WRITE_TRANSACTIONALITY__DATA_REFRESH
    "DataRefresh:DonorManagement:BatchSize"                                                 = var.MESSAGING_BUS_DONOR_BATCH_SIZE
    "DataRefresh:DonorManagement:CronSchedule"                                              = "NotActuallyUsedInThisFunction"
    "DataRefresh:DonorManagement:OngoingDifferentialDonorUpdatesShouldBeFullyTransactional" = var.DONOR_WRITE_TRANSACTIONALITY__DONOR_UPDATES
    "DataRefresh:DonorManagement:SubscriptionForDbA"                                        = azurerm_servicebus_subscription.matching_transient_a.name
    "DataRefresh:DonorManagement:SubscriptionForDbB"                                        = azurerm_servicebus_subscription.matching_transient_b.name
    "DataRefresh:DonorManagement:Topic"                                                     = var.servicebus_topics.updated-searchable-donors.name
    "DataRefresh:DormantDatabaseAutoPauseTimeout"                                           = var.DATA_REFRESH_DB_AUTO_PAUSE_DORMANT
    "DataRefresh:DormantDatabaseSize"                                                       = var.DATA_REFRESH_DB_SIZE_DORMANT
    "DataRefresh:RefreshDatabaseSize"                                                       = var.DATA_REFRESH_DB_SIZE_REFRESH
    "DataRefresh:SendRetryCount"                                                            = var.SERVICE_BUS_SEND_RETRY_COUNT
    "DataRefresh:SendRetryCooldownSeconds"                                                  = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "HlaMetadataDictionary:AzureStorageConnectionString"                          = var.key_vault.secret_refs["azure-storage-connection-string"],
    "HlaMetadataDictionary:HlaNomenclatureSourceUrl"                              = var.WMDA_FILE_URL,
    "HlaMetadataDictionary:SearchRelatedMetadata:CacheSlidingExpirationInSeconds" = var.SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC

    "MacDictionary:AzureStorageConnectionString" = var.key_vault.secret_refs["azure-storage-connection-string"]
    "MacDictionary:TableName"                    = var.mac_import_table.name,

    "Maintenance:GCCollect:CronSchedule" = var.MAINTENANCE_GCCOLLECT_CRON_SCHEDULE

    "MatchingConfiguration:MatchingBatchSize" = var.MATCHING_BATCH_SIZE,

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

resource "azurerm_windows_function_app" "atlas_matching_algorithm_function" {
  name                        = local.matching_algorithm_function_app_name
  resource_group_name         = var.resource_group.name
  location                    = var.general.location
  service_plan_id             = var.elastic_app_service_plan.id
  client_certificate_mode     = "Required"
  https_only                  = true
  functions_extension_version = "~4"
  storage_account_access_key  = azurerm_storage_account.matching_function_storage.primary_access_key
  storage_account_name        = azurerm_storage_account.matching_function_storage.name

  // Used to resolve the @Microsoft.KeyVault app settings and connection strings below. The role assignment that lets
  // this identity read the vault lives in the root module, so it is ordered by the depends_on on the module block.
  identity {
    type         = "UserAssigned"
    identity_ids = [var.function_apps_identity.id]
  }

  key_vault_reference_identity_id = var.function_apps_identity.id

  site_config {
    application_insights_key = var.application_insights.instrumentation_key
    application_stack {
      dotnet_version              = "v8.0" // ATL-605: the 3.4 code targets net8.0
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
    value = local.sql_kv_ref["matching-transient-a-sql-connection-string"]
  }
  connection_string {
    name  = "SqlB"
    type  = "SQLAzure"
    value = local.sql_kv_ref["matching-transient-b-sql-connection-string"]
  }
  connection_string {
    name  = "PersistentSql"
    type  = "SQLAzure"
    value = local.sql_kv_ref["matching-persistent-sql-connection-string"]
  }

  connection_string {
    name  = "DonorSql"
    type  = "SQLAzure"
    value = local.sql_kv_ref["matching-donor-sql-connection-string"]
  }

  lifecycle {
    ignore_changes = [
      site_config[0].cors,
      tags["hidden-link: /app-insights-resource-id"],
    ]
  }
}

data "azurerm_function_app_host_keys" "atlas_matching_algorithm_function_keys" {
  name                = azurerm_windows_function_app.atlas_matching_algorithm_function.name
  resource_group_name = var.resource_group.name
}

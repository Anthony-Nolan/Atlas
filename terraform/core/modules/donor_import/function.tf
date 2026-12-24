locals {
  donor_import_function_name = "${var.general.environment}-ATLAS-DONOR-IMPORT-FUNCTION"
}

// See the comment on the content shares in terraform/core/function.tf.
resource "azurerm_storage_share" "donor_import_function_content" {
  name               = lower(local.donor_import_function_name)
  storage_account_id = var.shared_function_storage.id
  quota              = 102400
}

resource "azurerm_windows_function_app" "atlas_donor_import_function" {
  name                          = local.donor_import_function_name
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
    "WEBSITE_CONTENTSHARE"                     = azurerm_storage_share.donor_import_function_content.name
    "WEBSITE_SKIP_CONTENTSHARE_VALIDATION"     = "1"

    "AzureStorage:ConnectionString"                     = var.key_vault.secret_refs["azure-storage-connection-string"],
    "AzureStorage:DonorFileBlobContainer"               = azurerm_storage_container.donor_blob_storage.name
    "AzureStorage:DonorIdCheckerResultsBlobContainer"   = local.donor_id_checker_results_container_name
    "AzureStorage:DonorInfoCheckerResultsBlobContainer" = local.donor_info_checker_results_container_name

    "DonorImport:FileCheckCronSchedule"            = var.STALLED_FILE_CHECK_CRONTAB
    "DonorImport:HoursToCheckStalledFiles"         = var.STALLED_FILE_DURATION
    "DonorImport:AllowFullModeImport"              = var.ALLOW_FULL_MODE_IMPORT
    "DonorImport:SearchableDonorCountCronSchedule" = var.SEARCHABLE_DONOR_COUNT_CRONTAB

    "MessagingServiceBus:ConnectionString"             = var.key_vault.secret_refs["servicebus-read-write-connection-string"]
    "MessagingServiceBus:ImportFileSubscription"       = azurerm_servicebus_subscription.donor-import-file-processor.name
    "MessagingServiceBus:ImportFileTopic"              = azurerm_servicebus_topic.donor-import-file-uploads.name
    "MessagingServiceBus:UpdatedSearchableDonorsTopic" = azurerm_servicebus_topic.updated-searchable-donors.name
    "MessagingServiceBus:DonorIdCheckerTopic"          = azurerm_servicebus_topic.donor-id-checker-requests.name
    "MessagingServiceBus:DonorIdCheckerSubscription"   = azurerm_servicebus_subscription.donor-id-checker.name
    "MessagingServiceBus:DonorIdCheckerResultsTopic"   = azurerm_servicebus_topic.donor-id-checker-results.name
    "MessagingServiceBus:DonorInfoCheckerTopic"        = azurerm_servicebus_topic.donor-info-checker-requests.name
    "MessagingServiceBus:DonorInfoCheckerSubscription" = azurerm_servicebus_subscription.donor-info-checker.name
    "MessagingServiceBus:DonorInfoCheckerResultsTopic" = azurerm_servicebus_topic.donor-info-checker-results.name
    "MessagingServiceBus:DonorImportResultsTopic"      = azurerm_servicebus_topic.donor-import-results.name
    "MessagingServiceBus:SendRetryCount"               = var.SERVICE_BUS_SEND_RETRY_COUNT
    "MessagingServiceBus:SendRetryCooldownSeconds"     = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "NotificationConfiguration:NotifyOnAttemptedDeletionOfUntrackedDonor" = var.NOTIFICATIONS_ON_DELETION_OF_INVALID_DONOR

    "NotificationsServiceBus:AlertsTopic"              = var.servicebus_topics.alerts.name
    "NotificationsServiceBus:ConnectionString"         = var.key_vault.secret_refs["servicebus-write-only-connection-string"]
    "NotificationsServiceBus:NotificationsTopic"       = var.servicebus_topics.notifications.name
    "NotificationsServiceBus:SendRetryCount"           = var.SERVICE_BUS_SEND_RETRY_COUNT
    "NotificationsServiceBus:SendRetryCooldownSeconds" = var.SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS

    "PublishDonorUpdates:DeletionCronSchedule"              = var.DELETE_PUBLISHED_DONOR_UPDATES_CRONTAB
    "PublishDonorUpdates:PublishCronSchedule"               = var.PUBLISH_DONOR_UPDATES_CRONTAB
    "PublishDonorUpdates:PublishedUpdateExpiryInDays"       = var.PUBLISHED_UPDATE_EXPIRY_IN_DAYS
    "PublishDonorUpdates:PublishedUpdatesToDeleteCap"       = var.PUBLISHED_UPDATES_TO_DELETE_CAP
    "PublishDonorUpdates:PublishedUpdatesToDeleteBatchSize" = var.PUBLISHED_UPDATES_TO_DELETE_BATCH_SIZE

    "FailureLogs:DeletionCronSchedule" = var.FAILURE_LOGS_CRONTAB
    "FailureLogs:ExpiryInDays"         = var.FAILURE_LOGS_EXPIRY_IN_DAYS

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

    pre_warmed_instance_count = 1
    app_scale_limit           = var.MAX_INSTANCES

    use_32_bit_worker       = false
    ftps_state              = "AllAllowed"
    scm_minimum_tls_version = "1.2"
  }

  connection_string {
    name  = "DonorStoreSql"
    type  = "SQLAzure"
    value = local.sql_kv_ref["donor-import-sql-connection-string"]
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

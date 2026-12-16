locals {
  atlas_search_tracking_function_name = "${var.general.environment}-ATLAS-SEARCH-TRACKING-FUNCTION"
}

// See the comment on the content shares in terraform/core/function.tf.
resource "azurerm_storage_share" "search_tracking_function_content" {
  name               = lower(local.atlas_search_tracking_function_name)
  storage_account_id = var.shared_function_storage.id
  quota              = 102400
}

resource "azurerm_windows_function_app" "atlas_search_tracking_function" {
  name                          = local.atlas_search_tracking_function_name
  resource_group_name           = var.app_service_plan.resource_group_name
  location                      = var.general.location
  service_plan_id               = var.app_service_plan.id
  client_certificate_mode       = "Required"
  https_only                    = true
  functions_extension_version   = "~4"
  storage_account_name          = var.shared_function_storage.name
  storage_uses_managed_identity = true
  builtin_logging_enabled       = false

  // Used to resolve the @Microsoft.KeyVault app settings below. The role assignment that lets this identity read the
  // vault lives in the root module, so it is ordered by the depends_on on the module block.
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
    "WEBSITE_CONTENTSHARE"                     = azurerm_storage_share.search_tracking_function_content.name
    "WEBSITE_SKIP_CONTENTSHARE_VALIDATION"     = "1"

    "AutoMapper:LicenseKey" = var.key_vault.secret_refs["automapper-license-key"]

    "AzureFunctionsJobHost__extensions__serviceBus__messageHandlerOptions__maxConcurrentCalls" = 3

    "AzureAppConfiguration:ConnectionString" = var.azure_app_configuration.primary_read_key[0].connection_string

    // Deliberately an app setting rather than a connection_string block: Program.cs reads it with
    // Environment.GetEnvironmentVariable("ConnectionStrings:PersistentSql"), and a connection_string block would expose
    // it as SQLAZURECONNSTR_PersistentSql instead.
    "ConnectionStrings:PersistentSql" = local.sql_kv_ref["search-tracking-sql-connection-string"]

    "MessagingServiceBus:ConnectionString"           = var.key_vault.secret_refs["servicebus-read-write-connection-string"]
    "MessagingServiceBus:SearchTrackingSubscription" = azurerm_servicebus_subscription.search-tracking.name
    "MessagingServiceBus:SearchTrackingTopic"        = azurerm_servicebus_topic.search-tracking-events.name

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

    app_scale_limit = 1

    use_32_bit_worker       = false
    ftps_state              = "AllAllowed"
    scm_minimum_tls_version = "1.0"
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

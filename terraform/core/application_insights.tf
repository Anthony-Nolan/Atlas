resource "azurerm_application_insights" "atlas" {
  application_type     = "web"
  daily_data_cap_in_gb = var.APPLICATION_INSIGHTS_DAILY_DATA_CAP_IN_GB
  // The apps send with Microsoft Entra ID (see the role assignment below). When this is false, telemetry sent with only
  // the connection string, such as from a local machine, is rejected.
  local_authentication_enabled = var.APPLICATION_INSIGHTS_LOCAL_AUTHENTICATION_ENABLED
  location                     = local.location
  name                         = "${local.environment}-ATLAS"
  resource_group_name          = azurerm_resource_group.atlas_resource_group.name
  workspace_id                 = azurerm_log_analytics_workspace.ai_workspace.id
}

resource "azurerm_log_analytics_workspace" "ai_workspace" {
  name                = "${local.environment}-ATLAS"
  location            = local.location
  resource_group_name = azurerm_resource_group.atlas_resource_group.name
  sku                 = var.LOG_ANALYTICS_SKU
  daily_quota_gb      = var.LOG_ANALYTICS_DAILY_QUOTA_GB
  retention_in_days   = 90
}

// Lets the apps send telemetry with Microsoft Entra ID. No propagation wait, unlike the Key Vault: until the role
// propagates, ingestion only rejects that telemetry, and a release redeploys every app after Terraform anyway.
resource "azurerm_role_assignment" "function_apps_identity_ai_metrics_publisher" {
  scope                = azurerm_application_insights.atlas.id
  role_definition_name = "Monitoring Metrics Publisher"
  principal_id         = azurerm_user_assigned_identity.function_apps_identity.principal_id
}

locals {
  application_insights_module_handoff = {
    connection_string = azurerm_application_insights.atlas.connection_string

    // APPLICATIONINSIGHTS_AUTHENTICATION_STRING on the function apps.
    authentication_string = "Authorization=AAD;ClientId=${azurerm_user_assigned_identity.function_apps_identity.client_id}"

    // ApplicationInsights:ManagedIdentityClientId on the Container Apps.
    managed_identity_client_id = azurerm_user_assigned_identity.function_apps_identity.client_id
  }
}

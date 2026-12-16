// shared storage account for non-performance critical functions apps.
// Documentation recommends a separate account for each functions app, for optimal performance - especially for durable functions 
// https://docs.microsoft.com/en-us/azure/azure-functions/storage-considerations 
resource "azurerm_storage_account" "function_storage" {
  // Lowercase only. Max = 24 characters, 8 reserved for environment
  name                            = "${lower(replace(local.environment, "/\\W/", ""))}atlasfuncstorage"
  resource_group_name             = azurerm_resource_group.atlas_resource_group.name
  location                        = var.LOCATION
  allow_nested_items_to_be_public = false
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  https_traffic_only_enabled      = true
  min_tls_version                 = "TLS1_2"
  tags                            = local.common_tags
}

// standalone storage account for the top level "ATLAS-FUNCTIONS" function app 
resource "azurerm_storage_account" "atlas_durable_function_storage" {
  // Lowercase only. Max = 24 characters, 8 reserved for environment
  name                            = "${lower(replace(local.environment, "/\\W/", ""))}atlasdurablefunc"
  resource_group_name             = azurerm_resource_group.atlas_resource_group.name
  location                        = var.LOCATION
  allow_nested_items_to_be_public = false
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  https_traffic_only_enabled      = true
  min_tls_version                 = "TLS1_2"
  tags                            = local.common_tags
}

resource "azurerm_storage_account" "azure_storage" {
  // Lowercase only. Max = 24 characters, 8 reserved for environment
  name                            = "${lower(replace(local.environment, "/\\W/", ""))}atlasstorage"
  resource_group_name             = azurerm_resource_group.atlas_resource_group.name
  location                        = var.LOCATION
  allow_nested_items_to_be_public = false
  account_tier                    = "Standard"
  account_kind                    = "StorageV2"
  account_replication_type        = "LRS"
  https_traffic_only_enabled      = true
  min_tls_version                 = "TLS1_2"
  tags                            = local.common_tags
}

resource "azurerm_storage_container" "search_results_blob_container" {
  name                  = "atlas-search-results"
  storage_account_id    = azurerm_storage_account.azure_storage.id
  container_access_type = "private"
}
// The roles the Functions host needs on its host storage account (AzureWebJobsStorage) when it connects with an identity,
// including Durable Functions' task hub on atlas_durable_function_storage.
// https://learn.microsoft.com/azure/azure-functions/functions-reference#connecting-to-host-storage-with-an-identity
// No time_sleep: nothing in the apply uses these roles. A host that restarts before its role takes effect fails its
// storage calls until it does, then recovers, and the release's code deployment restarts every app again anyway.
locals {
  function_host_storage_roles = toset([
    "Storage Blob Data Owner",
    "Storage Queue Data Contributor",
    "Storage Table Data Contributor",
  ])
}

resource "azurerm_role_assignment" "function_apps_identity_function_storage" {
  for_each = local.function_host_storage_roles

  scope                = azurerm_storage_account.function_storage.id
  role_definition_name = each.key
  principal_id         = azurerm_user_assigned_identity.function_apps_identity.principal_id
}

resource "azurerm_role_assignment" "function_apps_identity_durable_function_storage" {
  for_each = local.function_host_storage_roles

  scope                = azurerm_storage_account.atlas_durable_function_storage.id
  role_definition_name = each.key
  principal_id         = azurerm_user_assigned_identity.function_apps_identity.principal_id
}

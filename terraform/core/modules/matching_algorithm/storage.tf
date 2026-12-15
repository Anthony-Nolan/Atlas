// Documentation recommends a separate account for each functions app, for optimal performance - especially for durable functions 
// https://docs.microsoft.com/en-us/azure/azure-functions/storage-considerations
// matching is performance critical, so use independent storage
resource "azurerm_storage_account" "matching_function_storage" {
  // Lowercase only. Max = 24 characters, 8 reserved for environment
  name                            = "${lower(replace(var.general.environment, "/\\W/", ""))}atlasmatchfunc"
  resource_group_name             = var.resource_group.name
  location                        = var.general.location
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  allow_nested_items_to_be_public = false
  https_traffic_only_enabled      = true
  min_tls_version                 = "TLS1_2"
  tags                            = var.general.common_tags
}

resource "azurerm_storage_container" "search_matching_results_blob_container" {
  name                  = "matching-algorithm-results"
  storage_account_id    = var.azure_storage.id
  container_access_type = "private"
}
// The roles the Functions host needs on its host storage account (AzureWebJobsStorage) when it connects with an identity.
// See the equivalent comment in the root module's storage.tf, including why there is no time_sleep.
locals {
  function_host_storage_roles = toset([
    "Storage Blob Data Owner",
    "Storage Queue Data Contributor",
    "Storage Table Data Contributor",
  ])
}

resource "azurerm_role_assignment" "function_apps_identity_matching_function_storage" {
  for_each = local.function_host_storage_roles

  scope                = azurerm_storage_account.matching_function_storage.id
  role_definition_name = each.key
  principal_id         = var.function_apps_identity.principal_id
}

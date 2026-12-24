locals {
  // Secrets Terraform owns, because it owns the resources they are derived from. Their values are already held in
  // state via those resources, so storing them in the vault adds no new state exposure - it removes them from the
  // function apps' configuration, which is the point.
  shared_key_vault_secrets = {
    "azure-storage-connection-string"         = azurerm_storage_account.azure_storage.primary_connection_string
    "servicebus-read-write-connection-string" = azurerm_servicebus_namespace_authorization_rule.read-write.primary_connection_string
    "servicebus-read-only-connection-string"  = azurerm_servicebus_namespace_authorization_rule.read-only.primary_connection_string
    "servicebus-write-only-connection-string" = azurerm_servicebus_namespace_authorization_rule.write-only.primary_connection_string
    "servicebus-manage-connection-string"     = azurerm_servicebus_namespace_authorization_rule.manage.primary_connection_string

    // The function apps' content shares (WEBSITE_CONTENTAZUREFILECONNECTIONSTRING): Azure Files cannot be reached with an
    // identity, so these keep a key. AzureWebJobsStorage itself uses the apps' identity.
    "function-storage-connection-string"         = azurerm_storage_account.function_storage.primary_connection_string
    "durable-function-storage-connection-string" = azurerm_storage_account.atlas_durable_function_storage.primary_connection_string
  }
}

resource "azurerm_key_vault_secret" "shared" {
  for_each = local.shared_key_vault_secrets

  name         = each.key
  value        = each.value
  key_vault_id = azurerm_key_vault.atlas.id
  content_type = "connection-string"
  tags         = local.common_tags

  depends_on = [time_sleep.wait_for_key_vault_rbac]
}

locals {
  // Versioned SecretUri. When Terraform rotates a value it writes a new secret version and updates the app setting in
  // the same apply, so the app restarts and picks the new value up immediately rather than waiting out the platform's
  // 24 hour reference cache.
  kv_ref = {
    for name, secret in azurerm_key_vault_secret.shared :
    name => "@Microsoft.KeyVault(SecretUri=${secret.id})"
  }

  // Seeded outside Terraform - see "Key Vault bootstrap" in README_Deployment.md. Referenced by vault and secret name
  // so the values never enter Terraform state; a data "azurerm_key_vault_secret" would read them into state and defeat
  // the purpose. Unversioned, so a rotation is a vault write: the apps pick up the new version on restart, or when the
  // platform's 24 hour reference cache expires.
  // azure-client-secret is consumed by the matching algorithm module, not by the root function apps.
  azure_client_secret_kv_ref = "@Microsoft.KeyVault(VaultName=${azurerm_key_vault.atlas.name};SecretName=azure-client-secret)"
  // A vendor licence with its own renewal cycle, consumed by the root function apps and the matching algorithm and
  // search tracking modules.
  automapper_license_key_kv_ref = "@Microsoft.KeyVault(VaultName=${azurerm_key_vault.atlas.name};SecretName=automapper-license-key)"
}

locals {
  // Everything a component module needs to declare its own secrets and to reference them in app settings. The apps
  // resolve the references as function_apps_identity, which is passed to the modules separately.
  // Passing the references pre-built keeps the choice of a versioned SecretUri in one place, and makes each module's
  // app settings implicitly depend on the secrets existing.
  key_vault_module_handoff = {
    id = azurerm_key_vault.atlas.id
    secret_refs = merge(local.kv_ref, {
      "azure-client-secret"    = local.azure_client_secret_kv_ref
      "automapper-license-key" = local.automapper_license_key_kv_ref
    })

    // Container Apps take a Key Vault secret ID rather than an "@Microsoft.KeyVault(...)" string. Versioned, for the same
    // reason as local.kv_ref. Modules whose key_vault variable does not declare this attribute simply drop it.
    secret_ids = { for name, secret in azurerm_key_vault_secret.shared : name => secret.id }
  }
}

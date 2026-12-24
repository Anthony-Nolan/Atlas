// Variables that allow for dependency inversion of other terraformed resources.

variable "app_service_plan" {
  type = object({
    id                  = string
    resource_group_name = string
  })
}

variable "application_insights" {
  type = object({
    connection_string     = string
    authentication_string = string
  })
}

variable "azure_app_configuration" {
  type = object({
    id = string
    primary_read_key = list(object({
      connection_string = string
    }))
  })
}

variable "azure_storage" {
  type = object({
    id   = string
    name = string
  })
}

variable "donor_database_kv_ref" {
  type = string
}

variable "mac_import_table" {
  type = object({
    name = string
  })
}

variable "matching_persistent_database_kv_ref" {
  type = string
}

variable "matching_transient_a_database_kv_ref" {
  type = string
}

variable "matching_transient_b_database_kv_ref" {
  type = string
}

variable "original-search-matching-results-topic" {
  type = object({
    id   = string
    name = string
  })
}

variable "servicebus_namespace" {
  type = object({
    id   = string
    name = string
  })
}

// The host storage account (AzureWebJobsStorage) of the apps that do not have their own. The apps reach it with
// function_apps_identity, whose roles on it are granted in the root module's storage.tf. The id is for their content shares.
variable "shared_function_storage" {
  type = object({
    id   = string
    name = string
  })
}

variable "servicebus_topics" {
  type = object({
    alerts          = object({ name = string })
    notifications   = object({ name = string })
    search_tracking = object({ name = string })
  })
}

variable "sql_database" {
  type = object({
    name = string
  })
}

variable "sql_server" {
  type = object({
    id                          = string
    name                        = string
    fully_qualified_domain_name = string
  })
}

// The identity of the Atlas apps (identity.tf in the root module), with which they resolve Key Vault references and
// sign in to other resources with Microsoft Entra ID.
variable "function_apps_identity" {
  type = object({
    id           = string
    client_id    = string
    principal_id = string
  })
}

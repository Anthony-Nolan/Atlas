variable "APPLICATION_INSIGHTS_LOG_LEVEL" {
  type        = string
  default     = "Info"
  description = "Corresponds to the severity levels defined by application insights. Allowed values: Verbose, Info (maps to Information), Warn (maps to Warning), Error, Critical."
}

variable "APPLICATION_INSIGHTS_DAILY_DATA_CAP_IN_GB" {
  type        = number
  default     = 100
  description = "Daily data cap in GB for Application Insights. Use TF_VAR_APPLICATION_INSIGHTS_DAILY_DATA_CAP_IN_GB environment variable to override for specific environments."
}

variable "APPLICATION_INSIGHTS_LOCAL_AUTHENTICATION_ENABLED" {
  type        = bool
  default     = false
  description = "Whether Application Insights accepts telemetry sent with only the instrumentation key (local authentication). When false, it accepts only telemetry sent with Microsoft Entra ID, as the apps send it. Set TF_VAR_APPLICATION_INSIGHTS_LOCAL_AUTHENTICATION_ENABLED environment variable to true to turn it back on for specific environments."
}

variable "AZURE_CLIENT_ID" {
  type        = string
  description = "Client ID used for authenticating to manage Azure resources from code."
}

variable "AZURE_OAUTH_BASEURL" {
  type        = string
  description = "Base Url used for authenticating with Azure via OAuth, when managing Azure resources from code. Expected to be of form: 'https://login.microsoftonline.com/<domain>/oauth2/v2.0/token'"
}

variable "AZURE_TENANT_ID" {
  type        = string
  description = "Tenant id used for authenticating with Azure via OAuth, when querying log analytics workspace from code. Expected to be domain name or GUID"
}

variable "AZURE_SUBSCRIPTION_ID" {
  type        = string
  description = "ID of the Azure subscription into which the system will be deployed."
}

variable "DATABASE_SERVER_ADMIN_LOGIN" {
  type    = string
  default = "atlas-admin"
}

variable "DATABASE_SERVER_ADMIN_LOGIN_PASSWORD" {
  type      = string
  sensitive = true
}

variable "DATABASE_SERVER_AZUREAD_ADMINISTRATOR_LOGIN_USERNAME" {
  type        = string
  description = "Name of the AD group used to control admin access to the SQL server."
}

variable "DATABASE_SERVER_AZUREAD_ADMINISTRATOR_OBJECTID" {
  type        = string
  description = "Object ID of admin access AD group."
}

variable "DATABASE_SERVER_AZUREAD_ADMINISTRATOR_TENANTID" {
  type        = string
  description = "ID of Tenant where admin access AD group resides."
}

variable "DATABASE_SHARED_EDITION" {
  type        = string
  default     = "Standard"
  description = "Database edition. Defaults to 'Standard' for SKU (S0, P1, etc.) pricing model. For VCore (including Serverless) model, must be changed to 'GeneralPurpose'"
}

variable "DATABASE_SHARED_MAX_SIZE_GB" {
  type        = string
  default     = "30"
  description = "Maximum size in gigabytes, refer to Azure documentation for supported sizes."
}

variable "DATABASE_SHARED_SKU_SIZE" {
  type        = string
  default     = "S2"
  description = "Appropriate values determined by DATABASE_SHARED_EDITION. Defaults to 'Standard', where only standard sku sizes are appropriate e.g. S0, S2, S3. Updating to 'GeneralPurpose' instead allows VCore/Serverless tiers, e.g. GP_S_Gen5_2"
}

variable "DISTRIBUTED_CACHE_ENABLED" {
  type        = bool
  default     = true
  description = "Kill switch of the distributed cache: false sets DistributedCache:Enabled = false on every app that uses the cache, so no app connects to Redis. The Azure Managed Redis instance is kept either way. Changing it restarts the apps."
}

variable "DISTRIBUTED_CACHE_HIGH_AVAILABILITY_ENABLED" {
  type        = bool
  default     = false
  description = "Whether the Azure Managed Redis of the distributed cache has high availability (a replica and an SLA). Enable it in production. Note that changing this recreates the instance, losing its contents, so set it before the instance is first created."
}

variable "DISTRIBUTED_CACHE_SKU_NAME" {
  type        = string
  default     = "Balanced_B1"
  description = "SKU of the Azure Managed Redis of the distributed cache. Only the Balanced tier is appropriate, e.g. Balanced_B1 (1 GB), Balanced_B3 (3 GB). Scaling up is an in-place operation."

  validation {
    condition     = startswith(var.DISTRIBUTED_CACHE_SKU_NAME, "Balanced_B")
    error_message = "DISTRIBUTED_CACHE_SKU_NAME must be a Balanced tier SKU, e.g. Balanced_B1."
  }
}

variable "DONOR_DATABASE_PASSWORD" {
  type      = string
  sensitive = true
}

variable "DONOR_DATABASE_USERNAME" {
  type    = string
  default = "donors"
}

variable "DONOR_ID_CHECKER_RESULTS_SUBSCRIPTION_NAMES" {
  type        = list(string)
  default     = []
  description = "Subscription names for the donor-id-checker-results Service Bus topic (in addition to Audit subscription). If not provided, no additional subscriptions will be created."
}

variable "DONOR_INFO_CHECKER_RESULTS_SUBSCRIPTION_NAMES" {
  type        = list(string)
  default     = []
  description = "Subscription names for the donor-info-checker-results Service Bus topic (in addition to Audit subscription). If not provided, no additional subscriptions will be created."
}

variable "DONOR_IMPORT_DELETE_PUBLISHED_DONOR_UPDATES_CRONTAB" {
  type        = string
  default     = "0 0 0 * * *"
  description = "Crontab used to determine how often to delete expired, published donor updates."
}

variable "DONOR_IMPORT_MAX_INSTANCES" {
  type        = number
  default     = 1
  description = "Determines the number of instances of the donor import that can exist in parallel. Combined with the per-instance service bus concurrency settings in host.json, defines the maximum number of concurrent instances of the donor import. Can be larger with a larger database."
}

variable "DONOR_IMPORT_NOTIFICATIONS_ON_DELETION_OF_INVALID_DONOR" {
  type        = bool
  default     = true
  description = "When true, notifications will be sent on every attempt to delete a donor that does not exist in Atlas"
}

variable "DONOR_IMPORT_PUBLISH_DONOR_UPDATES_CRONTAB" {
  type        = string
  default     = "0 * * * * *"
  description = "Crontab used to determine how often to check for and publish new donor updates."
}

variable "DONOR_IMPORT_PUBLISHED_UPDATE_EXPIRY_IN_DAYS" {
  type        = number
  default     = 30
  description = "Number of days after publishing that a donor update will expire and be eligible for deletion."
}

variable "DONOR_IMPORT_PUBLISHED_UPDATES_TO_DELETE_CAP" {
  type        = number
  default     = 100000
  description = "When deleting expired published donor updates, the maximum number of published donors to delete in one run."
}

variable "DONOR_IMPORT_PUBLISHED_UPDATES_TO_DELETE_BATCH_SIZE" {
  type        = number
  default     = 10000
  description = "When deleting expired published donor updates, the batch size to use for deletions."
}

variable "DONOR_IMPORT_SEARCHABLE_DONOR_COUNT_CRONTAB" {
  type        = string
  default     = "0 0 * * * *"
  description = "CRON schedule (six-field NCrontab) for the timer that sends the number of searchable donors of each registry to Application Insights, as the metric SearchableDonorCount."
}

variable "DONOR_IMPORT_STALLED_FILE_CHECK_CRONTAB" {
  type    = string
  default = "0 */30 * * * *"
}

variable "DONOR_IMPORT_STALLED_FILE_DURATION" {
  type        = string
  default     = "2"
  description = "How long, in hours, a file must have been in the 'Started' state to be considered stalled"
}

variable "DONOR_IMPORT_ALLOW_FULL_MODE_IMPORT" {
  type        = bool
  default     = false
  description = "Controls whether Full mode donor import files will be accepted (true) or rejected (false)"
}

variable "DONOR_IMPORT_FAILURE_LOGS_CRONTAB" {
  type        = string
  default     = "0 0 0 * * *"
  description = "Crontab used to determine how often to delete expired donor import failure logs."
}

variable "DONOR_IMPORT_FAILURE_LOGS_EXPIRY_IN_DAYS" {
  type        = number
  default     = 60
  description = "Number of days after donor import failure logs will expire and be eligible for deletion."
}

variable "ELASTIC_SERVICE_PLAN_MAX_SCALE_OUT" {
  type        = number
  default     = 50
  description = "The maximum number of workers that can be scaled out on the service plan. Affects all functions apps - which can be further restricted, but can never exceed this limit."
}

variable "ELASTIC_SERVICE_PLAN_MAX_SCALE_OUT_PUBLIC_API" {
  type        = number
  default     = 10
  description = "The maximum number of workers that can be scaled out on the service plan for public functions api."
}

variable "ELASTIC_SERVICE_PLAN_SKU_SIZE" {
  type        = string
  default     = "EP1"
  description = "This database will be on the Elastic Premium tier, so only elastic premium sku sizes are appropriate e.g. EP1, EP2, EP3. Each tier represents a double in service plan price, and a corresponding halving of algorithm time."
}

variable "ELASTIC_SERVICE_PLAN_FOR_PUBLIC_API" {
  type        = bool
  default     = true
  description = "Should there be a separate elastic service plan for the public API functions app? If false, the public API will be hosted on the same elastic service plan as all other functions."
}

variable "ENVIRONMENT" {
  type        = string
  description = "Prepended to all ATLAS resources, to indicate which environment of the installation they represent. Some alphanumeric characters must be present, as non-alphanumeric characters will be stripped from the storage account name. Max 8 alphanumeric characters. e.g. DEV/UAT/LIVE"
}

// Note that there is another optional parameter, "subnet_id", allowed in function app ip_restriction blocks.
// However, terraform does not yet allow optional parameters in an object variable, so we have removed it - see https://github.com/hashicorp/terraform/issues/19898
variable "IP_RESTRICTION_SETTINGS" {
  type        = list(string)
  default     = []
  description = "List of IP addresses that are whitelisted for functions app access. If none are provided the resources will publicly available. Note that if using this feature, Azure Devops build agents will need to be whitelisted for setting up webhooks - follow the Azure documentation on how to find said IP ranges. Warning that they change weekly - as such a lot of maintenance would be necessary to use whitelisted function apps, and as such using this feature is not recommended."
}

variable "KEY_VAULT_SECRETS_OFFICER_OBJECTIDS" {
  type        = list(string)
  default     = []
  description = "Object IDs granted 'Key Vault Secrets Officer' on the Atlas Key Vault, so that secrets which are deliberately not managed by Terraform can be seeded and rotated by hand - typically an ops AD group, plus anyone who needs to run a plan that reads existing secrets. The principal running Terraform is granted the role separately and does not need listing here. Leave empty to grant nobody."
}

variable "KEY_VAULT_SECRETS_USER_OBJECTIDS" {
  type        = list(string)
  default     = []
  description = "Object IDs granted 'Key Vault Secrets User' (read only) on the Atlas Key Vault - typically the 'Atlas Key Vault Readers - <ENV>' AD group, whose members are the SPNs of the release pipeline's service connections, so that a Key Vault-linked ADO variable group can read the hand-seeded secrets. Leave empty to grant nobody."
}

variable "KEY_VAULT_PURGE_PROTECTION_ENABLED" {
  type        = bool
  default     = false
  description = "Whether purge protection is enabled on the Atlas Key Vault. Note that this cannot be turned off again once enabled, so it is left off until the vault has been proven in live."
}

variable "KEY_VAULT_SOFT_DELETE_RETENTION_DAYS" {
  type        = number
  default     = 7
  description = "Number of days a deleted Key Vault secret remains recoverable. The minimum of 7 keeps vault and secret names re-usable in lower environments."
}

variable "LOCATION" {
  type        = string
  default     = "uksouth"
  description = "GeoLocation of all Azure resources for this ATLAS installation."
}

variable "LOG_ANALYTICS_DAILY_QUOTA_GB" {
  type        = number
  default     = -1
  description = "The Log Analytics workspace daily quota for ingestion in GB. Default is -1 (unlimited)."
}

variable "LOG_ANALYTICS_SKU" {
  type        = string
  default     = "PerGB2018"
  description = "Log Analytics Workspace SKU. Default is Pay As You Go."
}

variable "MAC_IMPORT_CRON_SCHEDULE" {
  type        = string
  default     = "0 0 2 * * *"
  description = "Crontab used to determine when to run the ImportMacs Function."
}

variable "MAC_SOURCE" {
  type        = string
  default     = "https://hml.nmdp.org/mac/files/alpha.v3.zip"
  description = "The source of our Multiple Allele Codes"
}

variable "MATCH_PREDICTION_DATABASE_PASSWORD" {
  type      = string
  sensitive = true
}

variable "MATCH_PREDICTION_DATABASE_USERNAME" {
  type    = string
  default = "match_prediction"
}

variable "MATCH_PREDICTION_ACTIVE_HF_SET_CACHE_EXPIRY_MINUTES" {
  type        = number
  default     = 5
  description = "Absolute cache TTL, in minutes, for the active HaplotypeFrequencySets lookup in each app process. It is also how long an imported set can take to reach every process, and how often each process checks the row of each frequency set that it uses, to load again a set that a restore or a copy of the database replaced."
}

variable "MATCH_PREDICTION_MAX_CACHED_FREQUENCY_SET_MEGABYTES" {
  type        = number
  default     = 768
  description = "Memory limit, in MiB, of the match prediction service's per-set cache of haplotype frequency sets in each app process, estimated from the number of haplotypes of each set. Beyond this limit, the least-recently-used sets are evicted."
}

variable "MATCH_PREDICTION_SET_CACHE_EXPIRY_MINUTES" {
  type        = number
  default     = 60
  description = "Sliding cache TTL, in minutes, for a cached haplotype frequency set's full per-haplotype frequency collection used by the match prediction service: a set not used for this time is removed from the process."
}

variable "MATCH_PREDICTION_DOWNLOAD_BATCH_SIZE" {
  type        = number
  default     = 10
  description = "Batch size for downloading match prediction results"
}

variable "MATCH_PREDICTION_REQUESTS_MAX_PARALLELISM" {
  type        = number
  default     = 8
  description = "Maximum number of match prediction requests processed in parallel per function instance. Keep this aligned with worker batch sizing."
}

variable "MATCH_PREDICTION_MAX_EXPANDED_GENOTYPES_PER_INPUT" {
  type        = number
  default     = 2000
  description = "Genotype-truncation limit: the maximum number of expanded genotypes retained per patient/donor before match calculation. Must be identical across every host that runs imputation; increasing it beyond 2000 trades performance/memory for accuracy."
}

variable "MATCH_PREDICTION_RECORD_GENOTYPE_SET_READS" {
  type        = bool
  default     = false
  description = "When true, search batches record which donor inputs they would read precomputed genotype sets for, to blob storage, for the ATL-347 cache hit-rate measurement (ATL-571). A temporary measurement: switch it on only for the measurement window."
}

variable "MATCH_PREDICTION_WORKER_MAX_CONCURRENT_CALLS" {
  type        = number
  default     = 4
  description = "Maximum number of service bus messages (batches) the match prediction worker's ServiceBusProcessor handles concurrently per replica. Keep equal to MATCH_PREDICTION_CONTAINER_ACA_SCALE_RULE_MESSAGE_COUNT."
}

variable "MATCH_PREDICTION_WORKER_MAX_CACHED_FREQUENCY_SET_MEGABYTES" {
  type        = number
  default     = 832
  description = "Memory limit, in MiB, of the haplotype frequency sets the match prediction worker keeps in memory at once, estimated from the number of haplotypes of each set (least recently used evicted). Separate from MATCH_PREDICTION_MAX_CACHED_FREQUENCY_SET_MEGABYTES because a search load touches many sets, and with a limit of 10 sets each replica loaded the same sets again and again (ATL-476). 832 MiB holds the 30 sets that each worker replica used most in a DEV search load (at most 805 MiB), and about 35 sets of the average size. Check the memory of the match prediction container app (WorkingSetBytes) when changing it."
}

variable "MATCH_PREDICTION_WORKER_SET_CACHE_EXPIRY_MINUTES" {
  type        = number
  default     = 1440
  description = "Sliding cache TTL, in minutes, for a haplotype frequency set in the match prediction worker: a set not used for this time is removed. A day: sets change only on import, and the active set lookup (MATCH_PREDICTION_ACTIVE_HF_SET_CACHE_EXPIRY_MINUTES) picks up a new set. The other hosts, including the precompute worker, use MATCH_PREDICTION_SET_CACHE_EXPIRY_MINUTES."
}

variable "MATCH_PREDICTION_WORKER_PREFETCH_COUNT" {
  type        = number
  default     = 0
  description = "Number of service bus messages the match prediction worker prefetches in advance of processing. Set to 0 to disable prefetch."
}

variable "MATCH_PREDICTION_WORKER_MAX_AUTO_LOCK_RENEWAL_MINUTES" {
  type        = number
  default     = 5
  description = "Maximum total duration (in minutes) for which the match prediction worker's ServiceBusProcessor auto-renews a message lock while it is being processed."
}

variable "MATCHING_PREDICTION_PROCESSING_BATCH_SIZE" {
  type        = number
  default     = 1000
  description = "Batch size for processing match prediction requests. Batching will not be used if the value is less than or equal to 0."
}

variable "MATCHING_BATCH_SIZE" {
  type        = number
  default     = 250000
  description = "Batch size at which donors will be iterated in the matching algorithm. Larger = quicker, but higher memory footprint."
}

variable "MATCHING_DATA_REFRESH_AUTO_RUN" {
  type        = bool
  default     = true
  description = "When set, the data refresh job to update processed donor data will automatically run when a new nomenclature version is detected. Otherwise, it will be manual only."
}

variable "MATCHING_MAINTENANCE_GCCOLLECT_DISABLED" {
  type        = bool
  default     = true
  description = "Specifies whether forced garbage collection is enabled (required for sliding cache to take effect faster)"
}

variable "MATCHING_MAINTENANCE_GCCOLLECT_CRON_SCHEDULE" {
  type        = string
  default     = "*/30 * * * * *"
  description = "Specifies the schedule of the forced garbage collection (required for sliding cache to take effect faster)"
}

variable "MATCHING_MAX_CONCURRENT_PROCESSES_PER_INSTANCE" {
  type        = number
  default     = 3
  description = "The maximum number of concurrent search requests that can run on each instance of the matching algorithm."
}

variable "MATCHING_MAX_SCALE_OUT" {
  type        = number
  default     = 3
  description = "The maximum number of instances of the matching algorithm that can be scaled out."
}

variable "MATCHING_DATABASE_TRANSIENT_TIMEOUT" {
  type        = number
  default     = 1800
  description = "The timeout to be used in the connection string for the transient matching database. The default is half an hour - which may not be enough for particularly large ATLAS installations."
}


variable "MATCHING_DATA_REFRESH_DB_AUTO_PAUSE_ACTIVE" {
  type        = number
  default     = -1
  description = "The 'auto-pause' duration for the active matching database, in minutes. Only relevant for serverless database tier - will be ignored for other tiers, including provisioned General Purpose (GP_Gen5_*). -1 = auto-pause disabled. Minimum 60."
}

variable "MATCHING_DATA_REFRESH_DB_AUTO_PAUSE_DORMANT" {
  type        = number
  default     = -1
  description = "The 'auto-pause' duration for the dormant matching database, in minutes. Only relevant for serverless database tier - will be ignored for other tiers. -1 = auto-pause disabled. Minimum 60."
}

variable "MATCHING_DATA_REFRESH_DB_SIZE_ACTIVE" {
  type        = string
  default     = "S4"
  description = "Size of Azure Database used for active matching database. Allowed values according to the Azure DTU/GeneralPurpose (serverless GP_S_Gen5_*, or provisioned GP_Gen5_*) model service tiers. Provisioned is recommended for an active database that is busy every day; serverless for one that is idle most of the time, as it can auto-pause."

  validation {
    condition     = contains(keys(local.matching_database_tier_max_size_gb), var.MATCHING_DATA_REFRESH_DB_SIZE_ACTIVE)
    error_message = "MATCHING_DATA_REFRESH_DB_SIZE_ACTIVE must be one of the tiers the data refresh can scale to: ${join(", ", keys(local.matching_database_tier_max_size_gb))}."
  }
}

variable "MATCHING_DATA_REFRESH_DB_SIZE_DORMANT" {
  type        = string
  default     = "S0"
  description = "Size of Azure Database used for dormant matching database. Allowed values according to the Azure DTU/GeneralPurpose (serverless GP_S_Gen5_*, or provisioned GP_Gen5_*) model service tiers. Use the lowest tier that allows MATCHING_DATABASE_MAX_SIZE_GB. Do not use a provisioned tier (GP_Gen5_*): it cannot auto-pause, and it is billed for all its vCores."

  validation {
    condition     = contains(keys(local.matching_database_tier_max_size_gb), var.MATCHING_DATA_REFRESH_DB_SIZE_DORMANT)
    error_message = "MATCHING_DATA_REFRESH_DB_SIZE_DORMANT must be one of the tiers the data refresh can scale to: ${join(", ", keys(local.matching_database_tier_max_size_gb))}."
  }
}

variable "MATCHING_DATA_REFRESH_DB_SIZE_REFRESH" {
  type        = string
  default     = "P1"
  description = "Size to temporarily scale the dormant Azure Database to, whilst refreshing the matching database. Allowed values according to the Azure DTU model service tiers. Premium tier is recommended due to a large IO throughput."

  validation {
    condition     = contains(keys(local.matching_database_tier_max_size_gb), var.MATCHING_DATA_REFRESH_DB_SIZE_REFRESH)
    error_message = "MATCHING_DATA_REFRESH_DB_SIZE_REFRESH must be one of the tiers the data refresh can scale to: ${join(", ", keys(local.matching_database_tier_max_size_gb))}."
  }
}

variable "MATCHING_DATA_REFRESH_LEASE_DURATION_MINUTES" {
  type        = number
  default     = 30
  description = "How long the data refresh holds its run-level lease on a refresh record without renewing it. Long enough that ordinary GC or CPU contention cannot displace a healthy run; short enough that a run which has genuinely died does not block the next one for long."
}

variable "MATCHING_DATA_REFRESH_LEASE_RENEWAL_INTERVAL_SECONDS" {
  type        = number
  default     = 60
  description = "How often a running data refresh renews its lease. The lease must last at least two renewal intervals; at the defaults it lasts thirty, so a run survives 29 consecutive failed renewals."
}

variable "MATCHING_DATA_REFRESH_PRECOMPUTE_MAX_FAILED_DONOR_FRACTION" {
  type        = number
  default     = 0.001
  description = "The largest fraction of donors, from 0 to 1, that can fail in the donor genotype precomputation stage before the data refresh pauses for a manual decision. 0 pauses at any failure; 1 never pauses. See README_Support.md, the paused data refresh."

  validation {
    condition     = var.MATCHING_DATA_REFRESH_PRECOMPUTE_MAX_FAILED_DONOR_FRACTION >= 0 && var.MATCHING_DATA_REFRESH_PRECOMPUTE_MAX_FAILED_DONOR_FRACTION <= 1
    error_message = "MATCHING_DATA_REFRESH_PRECOMPUTE_MAX_FAILED_DONOR_FRACTION must be from 0 to 1."
  }
}

variable "MATCHING_DATA_REFRESH_CRONTAB" {
  type        = string
  default     = "0 0 0 * * Monday"
  description = "A crontab determining when the matching data refresh will be auto-attempted. It will only run to completion if new HLA nomenclature is detected."
}

variable "MATCHING_DATA_REFRESH_WATCHDOG_CRON_SCHEDULE" {
  type        = string
  default     = "0 */15 * * * *"
  description = "CRON schedule (six-field NCrontab) for the sweep that re-requests stalled data refreshes. Must be set: without it the watchdog function fails to index and never fires, while the rest of the Data Refresh app starts normally - so the gap is silent."
}

variable "MATCHING_DATA_REFRESH_WATCHDOG_GRACE_DURATION_MINUTES" {
  type        = number
  default     = 60
  description = "How long a refresh record that holds no lease must show no sign of life before the watchdog re-requests it. Must exceed MATCHING_DATA_REFRESH_LEASE_DURATION_MINUTES, so that a record whose request message is still on its way is never mistaken for a stalled one."
}

variable "MATCHING_DATA_REFRESH_WATCHDOG_LEASE_EXPIRY_MARGIN_MINUTES" {
  type        = number
  default     = 5
  description = "How long after the end of its lease a refresh record that still holds a lease counts as stalled, so that the watchdog re-requests it. Must be positive. Covers the difference between the clocks of two hosts."
}

variable "MATCHING_DATA_REFRESH_PRECOMPUTE_ABANDON_BATCHES_CRON_SCHEDULE" {
  type        = string
  default     = "0 */15 * * * *"
  description = "CRON schedule (six-field NCrontab) for the sweep that marks donor genotype precomputation batches abandoned once their lease has expired. Must be set: without it the function fails to index and the precomputation stage can wait forever."
}

variable "MATCHING_DATA_REFRESH_PRECOMPUTE_FINALISE_RUNS_CRON_SCHEDULE" {
  type        = string
  default     = "0 */5 * * * *"
  description = "CRON schedule (six-field NCrontab) for the sweep that finalises donor genotype precomputation runs whose batches have all finished. Must be set: without it the function fails to index and the precomputation stage can wait forever."
}

variable "MATCHING_DATA_REFRESH_PRECOMPUTE_MAX_BATCH_RETRIES" {
  type        = number
  default     = 3
  description = "How many times a failed or abandoned donor genotype precomputation batch is requeued before it is marked permanently failed."
}

variable "MATCHING_DATA_REFRESH_PRECOMPUTE_REQUEUE_BATCHES_CRON_SCHEDULE" {
  type        = string
  default     = "0 */5 * * * *"
  description = "CRON schedule (six-field NCrontab) for the sweep that requeues failed and abandoned donor genotype precomputation batches. Must be set: without it the function fails to index and the precomputation stage can wait forever."
}

variable "MATCHING_DATABASE_MAX_SIZE_GB" {
  type        = string
  default     = "250"
  description = "Maximum size in gigabytes of each transient matching database, refer to Azure documentation for supported sizes. It must allow for the matching data plus the stored donor genotype sets of the data refresh, and be no more than the limit of any of the active, dormant and refresh tiers: the data refresh changes the tier, not the max size."

  validation {
    condition     = can(tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB)) && try(tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB) > 0 && floor(tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB)) == tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB), false)
    error_message = "MATCHING_DATABASE_MAX_SIZE_GB must be a whole number of gigabytes."
  }

  validation {
    condition = !can(tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB)) || alltrue([
      for tier in values(local.matching_data_refresh_db_sizes) :
      tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB) <= lookup(local.matching_database_tier_max_size_gb, tier, tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB))
    ])
    error_message = "MATCHING_DATABASE_MAX_SIZE_GB (${var.MATCHING_DATABASE_MAX_SIZE_GB}) is more than a matching database tier allows, so the data refresh could not scale the database to it: ${join(", ", [for name, tier in local.matching_data_refresh_db_sizes : "${name} ${tier} allows ${local.matching_database_tier_max_size_gb[tier]}" if contains(keys(local.matching_database_tier_max_size_gb), tier) && try(tonumber(var.MATCHING_DATABASE_MAX_SIZE_GB) > local.matching_database_tier_max_size_gb[tier], false)])}. Raise the tier or lower the max size."
  }
}

variable "MATCHING_DATABASE_OPERATION_POLLING_INTERVAL_MILLISECONDS" {
  type        = string
  default     = "1000"
  description = "When scaling matching database from code, how long to wait between polling Azure for an updated status."
}

variable "MATCHING_DATABASE_PASSWORD" {
  type      = string
  sensitive = true
}

variable "MATCHING_DATABASE_STORAGE_ALERT_THRESHOLD_PERCENT" {
  type        = number
  default     = 85
  description = "Percentage of MATCHING_DATABASE_MAX_SIZE_GB used in a transient matching database above which the Atlas team is alerted, so the max size can be raised before the data refresh or search fills the database. No alert is created when USE_EXTERNAL_SQL is true."

  validation {
    condition     = var.MATCHING_DATABASE_STORAGE_ALERT_THRESHOLD_PERCENT > 0 && var.MATCHING_DATABASE_STORAGE_ALERT_THRESHOLD_PERCENT < 100
    error_message = "MATCHING_DATABASE_STORAGE_ALERT_THRESHOLD_PERCENT must be between 0 and 100."
  }
}

variable "MATCHING_DATABASE_USERNAME" {
  type    = string
  default = "matching"
}

variable "MATCHING_DEBUG_ALLOW_PRECOMPUTE_WRITES" {
  type        = bool
  default     = false
  description = "When set, the genotype set compute debug endpoint of the Data Refresh functions app can save genotype sets to the active matching database, where search reads them. Set it in test environments (DEV, UAT) only."
}

variable "MATCHING_DONOR_GENOTYPE_PRECOMPUTATION_ENABLED" {
  type        = bool
  default     = true
  description = "Turns donor genotype set precomputation on or off for the installation: Data Refresh stage 65 and the precomputation of imported donors. Set it to false in an installation that does not use match prediction. Where it is false, searches must not use precomputed sets: DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS must be false, or USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE must be 0. A change does not delete stored sets; the next data refresh removes them."

  validation {
    condition     = var.MATCHING_DONOR_GENOTYPE_PRECOMPUTATION_ENABLED || !var.DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS || var.USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE <= 0
    error_message = "When MATCHING_DONOR_GENOTYPE_PRECOMPUTATION_ENABLED is false, DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS must be false or USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE must be 0."
  }
}

variable "MATCHING_DONOR_WRITE_TRANSACTIONALITY__DATA_REFRESH" {
  type        = bool
  default     = false
  description = "Should the Write for a Donor be entirely Transactional when running DataRefresh. 'false' for greater performance. 'true' for greater reliability"
}

variable "MATCHING_DONOR_WRITE_TRANSACTIONALITY__DONOR_UPDATES" {
  type        = bool
  default     = true
  description = "Should the Write for a Donor be entirely Transactional when running DataRefresh. 'false' for greater performance. 'true' for greater reliability"
}

variable "MATCHING_MESSAGING_BUS_DONOR_BATCH_SIZE" {
  type        = number
  default     = 350
  description = "Batch size used for ongoing donor updates to the matching component."
}

variable "MATCHING_MESSAGING_BUS_DONOR_CRON_SCHEDULE" {
  type        = string
  default     = "0 */1 * * * *"
  description = "Crontab used to determine when to poll for new batches of donor updates to the matching component."
}

variable "MATCHING_PASSWORD_FOR_DONOR_IMPORT_DATABASE" {
  type      = string
  sensitive = true
}

variable "MATCHING_USERNAME_FOR_DONOR_IMPORT_DATABASE" {
  type    = string
  default = "matchingForDonorSchema"
}

variable "MAX_CONCURRENT_ACTIVITY_FUNCTIONS" {
  type        = number
  default     = 1
  description = "Maximum number of concurrent activity functions in the top level Atlas functions app. Notably affects match prediction concurrency per-instance."
}

variable "ORCHESTRATION_MATCH_PREDICTION_BATCH_SIZE" {
  type    = number
  default = 10
}

variable "ORCHESTRATION_PARALLEL_ABANDON_BATCH_AFTER_MINUTES" {
  type        = number
  default     = 360
  description = "Minutes after a parallel match-prediction run is initiated before a run with un-returned batches is abandoned (its lost batches and the run are marked Abandoned and a failure notification is sent)."
}

variable "ORCHESTRATION_PARALLEL_ABANDONMENT_CRON_SCHEDULE" {
  type        = string
  default     = "0 */5 * * * *"
  description = "CRON schedule (six-field NCrontab) for the timer that abandons parallel match-prediction runs whose batches never returned."
}

variable "ORCHESTRATION_PARALLEL_BATCH_CLEANUP_CRON_SCHEDULE" {
  type        = string
  default     = "0 0 3 * * *"
  description = "CRON schedule (six-field NCrontab) for the timer that purges per-batch rows of finalised parallel match-prediction runs."
}

variable "ORCHESTRATION_PARALLEL_BATCH_RETENTION_DAYS" {
  type        = number
  default     = 90
  description = "Number of days to retain per-batch rows after a parallel match-prediction run finalises. Parent run rows are always retained."
}

variable "ORCHESTRATION_PARALLEL_FINALISATION_CRON_SCHEDULE" {
  type        = string
  default     = "*/10 * * * * *"
  description = "CRON schedule (six-field NCrontab) for the timer that finalises completed parallel match-prediction runs."
}

variable "ORCHESTRATION_PARALLEL_MATCH_PREDICTION_BATCH_SIZE" {
  type        = number
  default     = 100
  description = "Donor batch size used when preparing blobs for the parallel ACA Worker match-prediction path."
}

variable "REPEAT_SEARCH_DATABASE_PASSWORD" {
  type      = string
  sensitive = true
}

variable "REPEAT_SEARCH_DATABASE_USERNAME" {
  type    = string
  default = "repeat_search"
}

variable "REPEAT_SEARCH_MATCHING_MAX_CONCURRENT_PROCESSES_PER_INSTANCE" {
  type        = number
  default     = 1
  description = "The maximum number of concurrent repeat search requests that can run on each instance of the matching algorithm."
}

variable "REPEAT_SEARCH_MATCHING_MAX_SCALE_OUT" {
  type        = number
  default     = 1
  description = "The maximum number of instances of the repeat search's matching algorithm that can be scaled out."
}

variable "REPEAT_SEARCH_MAX_WAIT_FOR_ORIGINAL_RESULTS_MINUTES" {
  type        = number
  default     = 1440
  description = "How long a repeat search waits for the results of its original search to be stored, from its first request, in minutes. After this time, the repeat search fails with a validation error. 0 turns the wait off."
}

variable "REPEAT_SEARCH_ORIGINAL_RESULTS_WAIT_INTERVAL_SECONDS" {
  type        = number
  default     = 300
  description = "While a repeat search waits for the results of its original search to be stored, how often it checks again, in seconds."
}

variable "REPEAT_SEARCH_RESULTS_DELETE_BATCH_SIZE" {
  type        = number
  default     = 4000
  description = "Number of donor codes that the repeat search retention job deletes in one statement. It must be 1 or more. Keep it below 5,000: at 5,000 locks in one statement, SQL Server tries to lock the whole SearchResults table, which would stop the stores and repeat searches that write to it."

  validation {
    condition     = var.REPEAT_SEARCH_RESULTS_DELETE_BATCH_SIZE >= 1
    error_message = "REPEAT_SEARCH_RESULTS_DELETE_BATCH_SIZE must be 1 or more. To turn the retention job off, set REPEAT_SEARCH_RESULTS_RETENTION_DAYS to 0."
  }
}

variable "REPEAT_SEARCH_RESULTS_DELETE_CRON_SCHEDULE" {
  type        = string
  default     = "0 0 3 * * *"
  description = "When the repeat search retention job runs (NCRONTAB, UTC). The default, 03:00 every day, keeps it away from the nightly WMDA repeat searches at about 01:00."
}

variable "REPEAT_SEARCH_RESULTS_DELETE_MAX_RUN_MINUTES" {
  type        = number
  default     = 180
  description = "The repeat search retention job stops after this number of minutes, at the end of a batch. The next run continues the set that it was deleting."
}

variable "REPEAT_SEARCH_RESULTS_RETENTION_DAYS" {
  type        = number
  default     = 0
  description = "The repeat search retention job deletes the stored result sets of original searches that have not been used (stored or repeated) for this number of days. A repeat search of a deleted set fails with a validation error. 0 turns the job off, which is the default: a delete cannot be undone, so set it only when the retention is agreed for the installation."
}

variable "RESULTS_BATCH_SIZE" {
  type        = number
  default     = 0
  description = "Batch size (number of results written per file) for saving search/matching results"
}

variable "SEARCH_RESULTS_READY_SUBSCRIPTION_NAMES" {
  type        = list(string)
  default     = []
  description = "Subscription names for the search-results-ready and repeat-search-results-ready Service Bus topics (in addition to Audit subscriptions). If not provided, no additional subscriptions will be created."
}

variable "SEARCH_TRACKING_DATABASE_PASSWORD" {
  type      = string
  sensitive = true
}

variable "SEARCH_TRACKING_DATABASE_USERNAME" {
  type    = string
  default = "search_tracking"
}

variable "SERVICE_BUS_MONITORING_CRON_SCHEDULE" {
  type        = string
  default     = "0 */5 * * * *"
  description = "CRON schedule (six-field NCrontab) for the timer that records the message counts of each Service Bus subscription as Application Insights metrics."
}

variable "SERVICE_BUS_MONITORING_IGNORED_SUBSCRIPTIONS" {
  type        = string
  default     = "audit,debug,local,testing-service,test-reader"
  description = "Comma-separated names of the Service Bus subscriptions that no app reads on purpose. The timer that records the message counts of each subscription sends no metrics for them, on any topic. Not case-sensitive."
}

variable "SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS" {
  type        = number
  default     = 20
  description = "When sending a service bus message, time to wait before retrying a failed message"
}

variable "SERVICE_BUS_SEND_RETRY_COUNT" {
  type        = number
  default     = 5
  description = "When sending a service bus message, the total number of retries to attempt"
}

variable "SHOULD_BATCH_RESULTS" {
  type        = bool
  default     = false
  description = "Indicates whether final search/repeat search results should be batched or not"
}

variable "DEFAULT_PARALLEL_MATCH_PREDICTION" {
  type        = bool
  default     = false
  description = "The switch for the parallel ACA Worker match prediction path, read by the Atlas Public API when it accepts a search or a repeat search. When true, a search that leaves ParallelMatchPrediction empty takes the parallel path. When false, it takes the legacy sequential Durable orchestrator path. A search request that sets ParallelMatchPrediction keeps its value."
}

variable "DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS" {
  type        = bool
  default     = false
  description = "The switch for precomputed donor genotype sets in match prediction, read by the Atlas Public API when it accepts a search. When false, every search is computed live. When true, USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE of searches use the stored sets. A change affects new searches only. A search request that sets UsePrecomputedGenotypeSets (QA only) keeps its value."
}

variable "USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE" {
  type        = number
  default     = 0
  description = "The share (0-100) of searches that use precomputed donor genotype sets while DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS is true. The rest are computed live. No effect when the switch is false. Defaults to 0, which is also off."

  validation {
    condition     = var.USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE >= 0 && var.USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE <= 100
    error_message = "USE_PRECOMPUTED_GENOTYPE_SETS_REQUEST_PERCENTAGE must be between 0 and 100."
  }
}

variable "STORE_ORIGINAL_SEARCH_RESULTS_BULKCOPY_BATCHSIZE" {
  type        = number
  default     = 10000
  description = "Batch size for bulk copying repeat search results to the database: the number of rows sent and committed at a time. Keep STORE_ORIGINAL_SEARCH_RESULTS_CHUNK_SIZE equal to it."
}

variable "STORE_ORIGINAL_SEARCH_RESULTS_BULKCOPY_TIMEOUT" {
  type        = number
  default     = 300
  description = "Timeout for bulk copying repeat search results to the database, in seconds. It applies to the bulk copy of each chunk of an original search result set (see STORE_ORIGINAL_SEARCH_RESULTS_CHUNK_SIZE), to the batched delete of the rows of a set that a new delivery takes over, to each delete batch of the retention job (see REPEAT_SEARCH_RESULTS_DELETE_BATCH_SIZE), and to the inserts of a repeat search. On a large SearchResults table, a chunk of 10,000 rows can take more than 30 seconds, because each new row is written to a random page of the unique index on (ExternalDonorCode, CanonicalResultSetId)."
}

variable "STORE_ORIGINAL_SEARCH_RESULTS_CHUNK_SIZE" {
  type        = number
  default     = 10000
  description = "Number of donor codes in each chunk when the repeat search app stores the results of an original search: how many donor codes the app holds in memory at once. Each chunk is inserted with its own bulk copy, which commits every STORE_ORIGINAL_SEARCH_RESULTS_BULKCOPY_BATCHSIZE rows. Keep the two equal, so that each chunk is one commit."
}

variable "TERRAFORM_RESOURCE_GROUP_NAME" {
  type        = string
  description = "Resource group in which the terraform backend is deployed."
}

variable "TERRAFORM_STORAGE_ACCOUNT_NAME" {
  type        = string
  description = "Name of the storage account in which the terraform backend is deployed."
}

variable "TERRAFORM_STORAGE_CONTAINER_NAME" {
  type        = string
  description = "Name of the container within the storage account in which the terraform backend is deployed."
}

variable "WMDA_FILE_URL" {
  type        = string
  default     = "https://raw.githubusercontent.com/ANHIG/IMGTHLA/"
  description = "A URL hosting HLA nomenclature in the expected format."
}

variable "WEBSITE_RUN_FROM_PACKAGE" {
  type    = string
  default = "1"
}

variable "ATLAS_DATA_STATE_CRON_SCHEDULE" {
  type        = string
  default     = "0 0 * * * *"
  description = "CRON schedule (six-field NCrontab) for the timer that sends the custom event \"Atlas data state\" to Application Insights: the active matching database, the HLA nomenclature versions, and the times of the last data refresh, MAC import and haplotype frequency set import."
}

variable "ATLAS_FUNCTION_SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC" {
  type     = number
  nullable = true
  default  = null
}

variable "MATCHING_ALGORITHM_SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC" {
  type     = number
  nullable = true
  default  = null
}

variable "MATCH_PREDICTION_SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC" {
  type     = number
  nullable = true
  default  = null
}

variable "REPEAT_SEARCH_SEARCH_RELATED_HLA_METADATA_CACHE_SLIDING_EXPIRATION_SEC" {
  type     = number
  nullable = true
  default  = null
}

variable "SUPPORT_DEADLETTER_ALERTS_ACTION_GROUP_ID" {
  type        = string
  default     = null
  description = "The ID of the action group to be used for deadletter alerts."
}

// Container Apps / ACR

variable "ACR_NAME" {
  type        = string
  default     = "ancontainerregistry"
  description = "Name of the shared Azure Container Registry."
}

variable "ACR_RESOURCE_GROUP_NAME" {
  type        = string
  default     = "AN-RESOURCE-GROUP"
  description = "Resource group of the shared Azure Container Registry."
}

variable "SHARED_SUBSCRIPTION_ID" {
  type        = string
  default     = "f37d6d06-4bc8-4146-add7-fe2911b47e11"
  description = "Subscription ID where shared organization-level resources reside (e.g., Container Registry)."
}

variable "MATCH_PREDICTION_CONTAINER_IMAGE_TAG" {
  type        = string
  default     = "latest"
  description = "Docker image tag for the match prediction container app."
}

variable "MATCH_PREDICTION_CONTAINER_CPU" {
  type        = number
  default     = 2.0
  description = "CPU cores allocated to the match prediction container app."
}

variable "MATCH_PREDICTION_CONTAINER_MEMORY" {
  type        = string
  default     = "4Gi"
  description = "Memory allocated to the match prediction container app."
}

variable "MATCH_PREDICTION_CONTAINER_MIN_REPLICAS" {
  type        = number
  default     = 0
  description = "Minimum replica count for the match prediction container app."
}

variable "MATCH_PREDICTION_CONTAINER_MAX_REPLICAS" {
  type        = number
  default     = 50
  description = "Maximum replica count for the match prediction container app."
}

variable "MATCH_PREDICTION_CONTAINER_ACA_SCALE_RULE_MESSAGE_COUNT" {
  type        = number
  default     = 4
  description = "Message threshold for the match prediction container ACA Service Bus custom scale rule. Keep equal to MATCH_PREDICTION_WORKER_MAX_CONCURRENT_CALLS (batches per replica). Override via TF_VAR_MATCH_PREDICTION_CONTAINER_ACA_SCALE_RULE_MESSAGE_COUNT."
}

variable "MATCH_PREDICTION_CONTAINER_SCALE_RULE_POLLING_INTERVAL_SECONDS" {
  type        = number
  default     = 10
  description = "The interval in seconds used by the match prediction container app for polling KEDA scale rules."
}

variable "MATCH_PREDICTION_CONTAINER_REQUESTS_MAX_PARALLELISM" {
  type        = number
  default     = 3
  description = "Maximum number of match prediction requests (threads) processed in parallel within one batch on a Container App replica. Override via TF_VAR_MATCH_PREDICTION_CONTAINER_REQUESTS_MAX_PARALLELISM."
}

variable "MATCHING_PRECOMPUTE_WORKER_CONTAINER_IMAGE_TAG" {
  type        = string
  default     = "latest"
  description = "Docker image tag for the donor genotype precompute worker container app."
}

variable "MATCHING_PRECOMPUTE_WORKER_CONTAINER_CPU" {
  type        = number
  default     = 2.0
  description = "CPU cores allocated to the donor genotype precompute worker container app."
}

variable "MATCHING_PRECOMPUTE_WORKER_CONTAINER_MEMORY" {
  type        = string
  default     = "4Gi"
  description = "Memory allocated to the donor genotype precompute worker container app."
}

variable "MATCHING_PRECOMPUTE_WORKER_CONTAINER_MAX_REPLICAS" {
  type        = number
  default     = 20
  description = "Maximum replica count for the donor genotype precompute worker container app. The minimum is always 0. Keep MATCHING_PRECOMPUTE_WORKER_MAX_CONCURRENT_CALLS times this within the worker and session limits of the transient database being refreshed."
}

variable "MATCHING_PRECOMPUTE_WORKER_CONTAINER_SCALE_RULE_MESSAGE_COUNT" {
  type        = number
  default     = 1
  description = "Message threshold for the donor genotype precompute worker's Service Bus scale rule. Each message is a whole batch, so the default adds a replica per waiting batch, up to the maximum."
}

variable "MATCHING_PRECOMPUTE_WORKER_CONTAINER_SCALE_RULE_POLLING_INTERVAL_SECONDS" {
  type        = number
  default     = 30
  description = "The interval in seconds used by the donor genotype precompute worker container app for polling KEDA scale rules."
}

variable "MATCHING_PRECOMPUTE_WORKER_MAX_CONCURRENT_CALLS" {
  type        = number
  default     = 4
  description = "Maximum number of batches each donor genotype precompute worker replica processes concurrently. A batch spends most of its time waiting on the database, so one batch per replica leaves most of the replica's CPU idle. The limit is the transient database at the refresh size: raise this only while its CPU and log write stay below about 80%."
}

variable "MATCHING_PRECOMPUTE_WORKER_PREFETCH_COUNT" {
  type        = number
  default     = 0
  description = "Number of messages the donor genotype precompute worker prefetches. Keep at 0, so that waiting batches stay available to other replicas."
}

variable "MATCHING_PRECOMPUTE_WORKER_MAX_AUTO_LOCK_RENEWAL_MINUTES" {
  type        = number
  default     = 60
  description = "Maximum total duration (in minutes) for which the donor genotype precompute worker auto-renews a message lock. A batch must finish within this and MATCHING_PRECOMPUTE_WORKER_BATCH_LEASE_MINUTES, or it is computed twice."
}

variable "MATCHING_PRECOMPUTE_WORKER_BATCH_LEASE_MINUTES" {
  type        = number
  default     = 60
  description = "How long a donor genotype precompute worker holds a batch before the abandon sweep may take it back. Keep no greater than MATCHING_PRECOMPUTE_WORKER_MAX_AUTO_LOCK_RENEWAL_MINUTES."
}

variable "MATCHING_PRECOMPUTE_WORKER_MAX_GROUP_FAILURES_PER_BATCH" {
  type        = number
  default     = 100
  description = "The permanent group failures (such as bad typings) that one donor genotype precomputation batch can have and still succeed. More than this fails the batch, which is then retried. Keep it well below the groups per batch of a run."
}

# --- External SQL variables (for retargeting function app connection strings) ---

variable "USE_EXTERNAL_SQL" {
  description = "When true, function app connection strings target an external SQL server instead of the Terraform-managed one."
  type        = bool
  default     = false

  validation {
    condition = !var.USE_EXTERNAL_SQL || (
      var.EXTERNAL_SQL_SERVER_NAME != "" &&
      var.EXTERNAL_SQL_DB_SHARED != "" &&
      var.EXTERNAL_SQL_DB_MATCHING_A != "" &&
      var.EXTERNAL_SQL_DB_MATCHING_B != "" &&
      var.EXTERNAL_SQL_RESOURCE_GROUP != ""
    )
    error_message = "USE_EXTERNAL_SQL is true but one of EXTERNAL_SQL_SERVER_NAME, EXTERNAL_SQL_DB_SHARED, EXTERNAL_SQL_DB_MATCHING_A, EXTERNAL_SQL_DB_MATCHING_B or EXTERNAL_SQL_RESOURCE_GROUP is empty. All must be set when targeting an external SQL server."
  }
}

variable "EXTERNAL_SQL_SERVER_NAME" {
  description = "Short name of the external Azure SQL server (without .database.windows.net suffix). Consumed via TF_VAR_EXTERNAL_SQL_SERVER_NAME."
  type        = string
  default     = ""
}

variable "EXTERNAL_SQL_DB_SHARED" {
  description = "Name of the external shared (atlas) database. Consumed via TF_VAR_EXTERNAL_SQL_DB_SHARED."
  type        = string
  default     = ""
}

variable "EXTERNAL_SQL_DB_MATCHING_A" {
  description = "Name of the external matching-a database. Consumed via TF_VAR_EXTERNAL_SQL_DB_MATCHING_A."
  type        = string
  default     = ""
}

variable "EXTERNAL_SQL_DB_MATCHING_B" {
  description = "Name of the external matching-b database. Consumed via TF_VAR_EXTERNAL_SQL_DB_MATCHING_B."
  type        = string
  default     = ""
}

variable "EXTERNAL_SQL_SERVER_ADMIN_LOGIN" {
  description = "Admin login for the external SQL server. Consumed via TF_VAR_EXTERNAL_SQL_SERVER_ADMIN_LOGIN."
  type        = string
  default     = ""
}

variable "EXTERNAL_SQL_RESOURCE_GROUP" {
  description = "Resource group of the external Azure SQL server. Consumed via TF_VAR_EXTERNAL_SQL_RESOURCE_GROUP."
  type        = string
  default     = ""
}

variable "EXTERNAL_SQL_SUBSCRIPTION_ID" {
  description = "Subscription ID of the external Azure SQL server. Falls back to the main subscription when empty. Consumed via TF_VAR_EXTERNAL_SQL_SUBSCRIPTION_ID."
  type        = string
  default     = ""
}

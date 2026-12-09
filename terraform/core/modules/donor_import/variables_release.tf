// Variables set at release time.

variable "APPLICATION_INSIGHTS_LOG_LEVEL" {
  type = string
}

variable "DATABASE_PASSWORD" {
  type      = string
  sensitive = true
}

variable "DATABASE_USERNAME" {
  type = string
}

variable "DELETE_PUBLISHED_DONOR_UPDATES_CRONTAB" {
  type = string
}

variable "DONOR_ID_CHECKER_RESULTS_SUBSCRIPTION_NAMES" {
  type    = list(string)
  default = []
}

variable "DONOR_INFO_CHECKER_RESULTS_SUBSCRIPTION_NAMES" {
  type    = list(string)
  default = []
}

variable "IP_RESTRICTION_SETTINGS" {
  type    = list(string)
  default = []
}

variable "MAX_INSTANCES" {
  type = number
}

variable "NOTIFICATIONS_ON_DELETION_OF_INVALID_DONOR" {
  type = bool
}

variable "PUBLISH_DONOR_UPDATES_CRONTAB" {
  type = string
}

variable "PUBLISHED_UPDATE_EXPIRY_IN_DAYS" {
  type = number
}

variable "PUBLISHED_UPDATES_TO_DELETE_BATCH_SIZE" {
  type = number
}

variable "PUBLISHED_UPDATES_TO_DELETE_CAP" {
  type = number
}

variable "SERVICE_BUS_SEND_RETRY_COOLDOWN_SECONDS" {
  type = number
}

variable "SERVICE_BUS_SEND_RETRY_COUNT" {
  type = number
}

variable "SEARCHABLE_DONOR_COUNT_CRONTAB" {
  type = string
}

variable "STALLED_FILE_CHECK_CRONTAB" {
  type = string
}

variable "STALLED_FILE_DURATION" {
  type = string
}

variable "FAILURE_LOGS_CRONTAB" {
  type = string
}

variable "FAILURE_LOGS_EXPIRY_IN_DAYS" {
  type = number
}

variable "ALLOW_FULL_MODE_IMPORT" {
  type = bool
}

// External SQL variables
variable "USE_EXTERNAL_SQL" {
  type    = bool
  default = false
}

variable "EXTERNAL_SQL_SERVER_NAME" {
  type    = string
  default = ""
}

variable "EXTERNAL_SQL_DB_SHARED" {
  type    = string
  default = ""
}

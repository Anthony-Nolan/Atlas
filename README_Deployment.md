# Deployment

This document covers deploying the resources required to run Atlas, but not necessarily fine tuning the configuration.

* PREVIOUS: N/A
* NEXT: [Configuration](./README_Configuration.md)

 _________

As much as possible of deployment of the ATLAS system has been scripted, via a combination of Terraform (using the Azure Resource Manager provider), and Azure Devops .yml scripts.
Atlas is supported in an Azure environment, built and deployed using Azure Devops - to change either would require some custom changes to the codebase.

## What code to deploy?

See [Versioning ADR](./ArchitecturalDecisionRecord/Phase2/005-Versioning.md) for details on what constitutes a "stable" copy of the Atlas codebase.

## Manual Steps

The following are the steps that are required to be taken manually when deploying ATLAS to a new environment.

### Azure Configuration

- An *Azure subscription* must exist into which the Atlas system will be deployed.
- An *Azure storage account* must be available for Terraform to use as a backend.
- An *App Registration* should be created within Azure Active Directory, to be used by Terraform for authentication.
    - It has no client secret: the release signs in as it through workload identity federation - see [Terraform authentication](#terraform-authentication).
    - It needs `Storage Blob Data Contributor` on the Terraform backend container, as the backend reads and writes state with Entra auth rather than the storage account key.
- A second *App Registration* should be created within Azure Active Directory, to be used by the code itself for managing azure resources at runtime.
    - e.g. The matching algorithm Data Refresh needs to be able to scale azure databases at runtime.
    - It also allows Terraform to fetch function keys.
    - This registration must have the role of `Contributor` and `App Configuration Data Owner` on the Atlas resource group (this can be set at the Azure subscription level before the resources are deployed).
    - App registration info must be provided via:
      - the `AZURE_CLIENT_ID` terraform release var;
      - the `azure-client-secret` Key Vault secret - see [Key Vault bootstrap](#key-vault-bootstrap).
- An *Azure Active Directory (AD) group* should be created to control admin access to the Atlas SQL Server (one AD group per release environment).
  - AD group info must be provided via the following terraform release vars:
    - `DATABASE_SERVER_AZUREAD_ADMINISTRATOR_LOGIN_USERNAME` - Name of the AD group used to control admin access to the Atlas SQL server, e.g., `DEV SQL Server Administrators`
    - `DATABASE_SERVER_AZUREAD_ADMINISTRATOR_OBJECTID` - Object ID of AD group
    - `DATABASE_SERVER_AZUREAD_ADMINISTRATOR_TENANTID` - ID of Tenant where AD group resides

### Azure Devops Configuration

#### 1. Create Variable Group
A variable group named "Terraform" should be created, with the following variables. None of them is a secret.

##### Azure Authentication
The client ID and tenant ID of the app registration created for Terraform:
  - `ARM_CLIENT_ID`
  - `ARM_TENANT_ID`

##### Terraform Backend
The storage container that hosts the Terraform backend:

- `BACKEND_RESOURCE_GROUP_NAME`
  - Resource group to which storage account belongs
- `BACKEND_STORAGE_ACCOUNT_NAME`
  - Storage account name
- `BACKEND_STORAGE_CONTAINER_NAME`
  - Name of storage container, e.g., `terraform-state`

The build pipeline does not use this group: it validates the Terraform with `terraform init -backend=false`, which
needs no state and no Azure credentials.

##### Terraform authentication
The release signs in to Azure as the Terraform app registration through workload identity federation, so there is no
client secret or storage account key to store or rotate:

- An Azure Resource Manager service connection, "Atlas Terraform WIF", uses the app registration (workload identity
  federation, manual). The app registration holds a federated credential
  with the issuer and subject that the service connection dialog shows. One connection serves every stage: the
  subscription comes from `TF_VAR_AZURE_SUBSCRIPTION_ID`.
- "Allow scripts to access the OAuth token" is ticked on the agent job of each stage that runs Terraform.
- Azure DevOps issues tokens for a service connection only to a job in which a task references it, and an environment
  variable doesn't count. So the first step of the "Atlas - Plan Terraform" and "Atlas - Apply Terraform" task groups,
  "Sign in check: Atlas Terraform WIF", is an Azure CLI task that uses the connection and runs `az account show`.
  Without it, `terraform init` fails with "There is no explicit reference to service connection".
- Every step that runs Terraform - the "terraform init", "select terraform workspace" and "plan terraform"/"apply
  terraform" steps of the "Atlas - Plan Terraform" and "Atlas - Apply Terraform" task groups, and the stage's "Make
  Terraform Output Variables Available to Azure" step - sets these environment variables:

| Environment variable | Value |
| --- | --- |
| `ARM_USE_OIDC` | `true` |
| `ARM_USE_AZUREAD` | `true`, so that the backend uses Entra auth instead of the storage account key |
| `ARM_ADO_PIPELINE_SERVICE_CONNECTION_ID` | The id of the "Atlas Terraform WIF" service connection |
| `ARM_OIDC_REQUEST_TOKEN` | `$(System.AccessToken)` |

With these, the provider and the backend request a fresh token from Azure DevOps whenever they need one, so a long
apply does not outlive its token.

People who run Terraform locally sign in with `az login`. By default, `terraform init` then reads the storage account
key, which needs a role on `novaterraform` that can list its keys, such as `Storage Account Key Operator Service Role`
or `Contributor`. To use Entra auth for the backend instead, add `-backend-config="use_azuread_auth=true"` to
`terraform init`, or set `ARM_USE_AZUREAD=true`. That needs a data-plane role, such as `Storage Blob Data
Contributor`, on the backend container. Local plans need Entra auth once shared key access is turned off on the
account.

#### 2. Remaining Steps
- New Devops build pipelines should be created, using the checked in `<pipeline>.yml` files.
- An Azure service connection should be set up to the target Azure subscription, scoped to the new resource group for this Atlas installation
  - Due to the restriction by resource group, terraform must be run before this can be set up - either via a partial release or manually
- A Devops release should be manually created.
  - The following steps should be defined:
    - Apply terraform
    - Run database migrations
      - Terraform will need to be run for the first time before these can be run, to set up the database server + databases.
      - The server connection details will need to be set manually once terraform has been run.
      - For login details, the server admin details required as release variables can be used.
    - Release azure function apps
  - Release variables should be set up for each target environment. Expected variables are defined in `variables.tf`. Those without default values are required.
    - A default host key will be automatically generated by azure, and is used via a `X-Functions-Key` header to authenticate HTTP triggered functions. New keys can also be generated.
      The key specified in the app settings will be exported as a Terraform output variable - consumers of this output via remote states will need to know how to use this api
      - **IMPORTANT** - on the _first release_ of Atlas, the release var, `WEBSITE_RUN_FROM_PACKAGE`, must be set to `0` (default value is `1`) to permit the generation of function keys ([see this link for more background](https://stackoverflow.com/a/64764453/20572924)). It is safe to use the default value of `1` on subsequent releases.
    - Set `TF_VAR_MATCH_PREDICTION_CONTAINER_IMAGE_TAG` and `TF_VAR_MATCHING_PRECOMPUTE_WORKER_CONTAINER_IMAGE_TAG` to `$(Build.BuildNumber)`.
      The build pushes each image with the build number and with `latest`. With the default `latest`, Terraform sees no change, so a release
      does not make the Container Apps run the new image.
  - The App Service deploy tasks create the release markers in Application Insights. See
    [Deployed version and release markers](README_Support.md#deployed-version-and-release-markers).

#### Function App IP Whitelisting

Via the terraform variable `IP_RESTRICTION_SETTINGS`, connection to ATLAS functions apps can be restricted by IP address.

This has a significant drawback that should be carefully considered before using this feature! The set-up of any webhooks during the `terraform/webhooks` script means 
that the build agent on Azure Devops itself will need access to the functions app, meaning that it must be added to the whitelist.

(Note that this webhooks job has since been removed. This warning is left for posterity, in case any new webhooks are re-introduced in future, as a warning.)

**Azure Devops agent IPs are not static!**

The following page has instructions on how to find the relevant IP addresses for your region. 

https://docs.microsoft.com/en-us/azure/devops/pipelines/agents/hosted?view=azure-devops&tabs=yaml#agent-ip-ranges

Note that they change *weekly*, so to enable IP whitelisting of functions
would require a manual weekly update of the `IP_RESTRICTION_SETTINGS` variable, to ensure Azure Devops remains whitelisted.

### Service connections

Each stage of the release signs in to Azure through the service connection named in its `AzureSubscriptionName` variable.
Terraform signs in through "Atlas Terraform WIF" (see [Terraform authentication](#terraform-authentication)). All the Azure
connections use workload identity federation, so they hold no secret.

| Service connection | Used by |
| --- | --- |
| Atlas Dev WIF | Release stage DEV, the "Atlas Key Vault - DEV" variable group, and the "[DEV-ATLAS] Atlas E2E Tests" pipeline |
| Atlas Uat WIF | Release stages UAT and WMDA UAT, and the "[UAT-ATLAS] Atlas E2E Tests" and "[WMDA-UAT-ATLAS] Atlas E2E Tests" pipelines |
| Atlas Live WIF | Release stages LIVE and WMDA LIVE |
| Atlas Terraform WIF | The "Atlas - Plan Terraform" and "Atlas - Apply Terraform" task groups (version 3) |
| AN Container Registry-Atlas | The "Atlas Build" pipeline, which pushes the Docker images |

Access to them is limited so that a new pipeline, or a YAML change on a feature branch, cannot reach UAT or LIVE:
- No connection grants access to all pipelines. Under the connection's Security > Pipeline permissions, only the YAML
  pipelines in the table are authorised. A new YAML pipeline that needs a connection waits for permission on its first
  run, and a project administrator can grant it there.
- Atlas Uat WIF has a "Branch control" check (the connection's Approvals and checks), which allows only `refs/heads/main`
  and `refs/heads/release/*`, the branches of the E2E tests in Atlas.Auto.Tests. A run from any other branch fails the
  check, so run E2E tests from a feature branch against DEV. No YAML pipeline is authorised on Atlas Live WIF, so it needs no
  check.
- The release ignores both of these, because Azure DevOps evaluates pipeline permissions and checks only for YAML runs.
  So the release checks the branch itself: the first job of the UAT, LIVE, WMDA UAT and WMDA LIVE stages, "Check release
  branch", runs the "Atlas - Check release branch" task group, which fails unless the build comes from `master`, `rc/*` or
  `hotfix/*`. The "Deploy" job runs only if it succeeds. The check is a job of its own because most tasks of the "Deploy"
  job run even after an earlier task has failed. Stage artifact filters would not do the same: they apply only to
  automatic deployments, and these stages are deployed manually.
- Because the connections are not open to all pipelines, each release task that uses one logs a warning: "Classic
  pipeline 1 is using service connection ... Classic pipelines have access to service connections by default and do not
  support pipeline-level authorization control." This is expected, and the task still runs.

Anyone who can edit the release definition can remove the "Check release branch" job, so it guards against mistakes, not
against a project administrator.

### Terraform Configuration

- You will also need to register any relevant resource providers. See notes in `.\terraform\main.tf`.
- All Atlas infrastructure is controlled via terraform scripts. If any specific naming or configuration changes are required for your installation, such changes should be made to the terraform scripts in 
a fork of the repository - changing them manually in Azure will lead to the changes being reverted on the next deployment to that environment.

### Key Vault bootstrap

Secrets shared by more than one Atlas component are held in an Azure Key Vault, one per environment, named
`an-<environment>-atlas-kv` (e.g. `an-dev-atlas-kv`) — the "an-" prefix is needed because Key Vault names are unique
across all of Azure, not just this tenant, and `<environment>-atlas-kv` alone collided with an unrelated tenant's
vault. The function apps read them through
`@Microsoft.KeyVault(...)` app settings, authenticating with the user-assigned identity that the Atlas apps share
(`<environment>-atlas-id-functions`, declared in `terraform/core/identity.tf`), which is granted **Key Vault Secrets
User** on the vault. The apps sign in to the [distributed cache](#distributed-cache-azure-managed-redis) with the same
identity, and send their telemetry to Application Insights (`<ENVIRONMENT>-ATLAS`) with it, as **Monitoring Metrics
Publisher**: the function apps through the `APPLICATIONINSIGHTS_AUTHENTICATION_STRING` app setting, the Container Apps
workers through `ApplicationInsights:ManagedIdentityClientId`. Local authentication is off on `<ENVIRONMENT>-ATLAS`, so
it accepts only this Entra ID telemetry, and rejects telemetry sent with only its connection string. To turn local
authentication back on in an environment, set `TF_VAR_APPLICATION_INSIGHTS_LOCAL_AUTHENTICATION_ENABLED` to `true`.
The same identity has **Reader** on the Service Bus namespace, so that the Atlas functions app can read the message
counts of the subscriptions through Azure Resource Manager.
The function apps reach their host storage account (`AzureWebJobsStorage`) with the same identity, which has the Storage
Blob, Queue and Table data roles on it. Only their content share (`WEBSITE_CONTENTAZUREFILECONNECTIONSTRING`) still uses
an account key, because Azure Files cannot be reached with an identity; the key is held in the vault (see the table
below).

The vault uses Azure RBAC rather than access policies, which means nobody - including the principal that created the
vault - has data-plane access unless it has been granted. Terraform grants itself **Key Vault Secrets Officer** so that
it can manage the secrets it owns.

Split of responsibility:

| Secret | Managed by |
| --- | --- |
| `azure-storage-connection-string` | Terraform (derived from the storage account it owns) |
| `servicebus-read-write-connection-string` | Terraform (derived from the Service Bus authorization rule it owns) |
| `servicebus-read-only-connection-string` | Terraform |
| `servicebus-write-only-connection-string` | Terraform |
| `servicebus-manage-connection-string` | Terraform |
| `function-storage-connection-string` | Terraform - the content share of the function apps on `<environment>atlasfuncstorage` |
| `durable-function-storage-connection-string` | Terraform - the content share of the Atlas functions app |
| `matching-function-storage-connection-string` | Terraform (matching algorithm module) - the content share of the matching algorithm functions app |
| `azure-client-secret` | **Seeded by hand** - read by the apps |
| `automapper-license-key` | **Seeded by hand** - read by the apps |
| `database-server-admin-login-password` | **Seeded by hand** - read by the release, see [Release variable group](#release-variable-group) |
| `donor-database-password` | **Seeded by hand** - read by the release |
| `matching-database-password` | **Seeded by hand** - read by the release |
| `matching-password-for-donor-import-database` | **Seeded by hand** - read by the release |
| `match-prediction-database-password` | **Seeded by hand** - read by the release |
| `repeat-search-database-password` | **Seeded by hand** - read by the release |
| `search-tracking-database-password` | **Seeded by hand** - read by the release |

The hand-seeded secrets are listed in `hand_seeded_key_vault_secret_names` in
`terraform/core/key_vault_hand_seeded_secrets.tf`.

- `azure-client-secret` is the client secret of the app registration used by Atlas at runtime, and
  `automapper-license-key` is the AutoMapper commercial licence key, which has its own renewal cycle. Terraform never
  reads either: app settings reference them by vault and secret name, so their values stay out of Terraform state.
- The SQL passwords are inputs to Terraform and to the database steps of the release. They reach Terraform as
  `TF_VAR_*` through the release variable group, and still end up in Terraform state inside the connection-string
  secrets that the component modules write.

Each secret is seeded once per environment, and must exist before the apply that needs it. Terraform reads every
hand-seeded secret as an ephemeral resource, so a missing or disabled one fails `terraform plan` with an error naming
the secret and the vault, instead of an app silently getting the literal `@Microsoft.KeyVault(...)` string at runtime.
Ephemeral values are never written to state or to the plan file.

```bash
read -rs SECRET_VALUE   # paste the value, then Enter - keeps it out of your shell history
az keyvault secret set \
  --vault-name an-<environment>-atlas-kv \
  --name <secret-name> \
  --value "$SECRET_VALUE" \
  --output none
unset SECRET_VALUE
```

To be able to run this, your object ID - or that of an AD group you belong to, such as
"Atlas Key Vault Officers - <DEV|UAT|LIVE>" - must be listed in the `KEY_VAULT_SECRETS_OFFICER_OBJECTIDS` terraform
variable; everything listed there is granted Key Vault Secrets Officer on the vault. The same applies if you want to
run a `terraform plan` locally: the plan refreshes the secrets Terraform manages and reads the hand-seeded ones, and
fails with a 403 if you cannot read them. If the list is left empty, only the deploy service principal that runs
Terraform can write secrets.

Principals that only need to read secrets go in the `KEY_VAULT_SECRETS_USER_OBJECTIDS` terraform variable instead, which
grants **Key Vault Secrets User**. Each release stage sets it to the Entra group "Atlas Key Vault Readers - <DEV|UAT|LIVE>",
whose members are the service principals of the stage's Azure service connections, so that a Key Vault-linked
variable group can read the hand-seeded secrets when a release starts.

A local plan also needs the SQL passwords as `TF_VAR_*`, from your local tfvars or from the vault, e.g.
`export TF_VAR_MATCHING_DATABASE_PASSWORD="$(az keyvault secret show --vault-name an-dev-atlas-kv --name matching-database-password --query value -o tsv)"`.

#### A brand-new environment

The vault is created by Terraform, but the release needs the hand-seeded secrets before Terraform runs. In a new
environment:

1. Apply only the vault and its role assignments, with the SQL password `TF_VAR_*` values set in your shell:
   `terraform apply -target=azurerm_key_vault.atlas -target=azurerm_role_assignment.terraform_kv_secrets_officer -target=azurerm_role_assignment.kv_secrets_officers -target=azurerm_role_assignment.kv_secrets_users`
2. Seed every hand-seeded secret, as above.
3. Create and link the [release variable group](#release-variable-group).
4. Run the release.

#### Rotation

| Secret | How to rotate |
| --- | --- |
| `azure-client-secret`, `automapper-license-key` | Write a new version to the vault. The platform caches resolved Key Vault references for up to 24 hours, so restart the function apps if the new value is needed immediately. |
| The SQL passwords | Write a new version to the vault, then run the release. Terraform writes new connection-string secret versions and Add DB Users runs `ALTER USER ... WITH PASSWORD`, so the apps can fail to sign in to SQL for the minutes between the two steps. Rotate outside busy hours. |
| Terraform-managed secrets | Rotated by the next apply, which updates the app setting to the new secret version and restarts the app automatically. |

No pipeline or variable edit is needed for any of them.

### Release variable group

The release reads the hand-seeded secrets from the vault, not from release variables. Each deploy stage has its own
variable group, "Atlas Key Vault - <ENV>", linked to `an-<environment>-atlas-kv` and scoped to that stage. It signs in
through the stage's Azure service connection, whose service principal is a member of the Entra group
"Atlas Key Vault Readers - <DEV|UAT|LIVE>". That group is listed in the `KEY_VAULT_SECRETS_USER_OBJECTIDS` terraform
variable for the stage, which grants it **Key Vault Secrets User** (read only) on the vault.

| Stage | Service connection | Readers group |
| --- | --- | --- |
| DEV | Atlas Dev WIF | Atlas Key Vault Readers - DEV |
| UAT, WMDA UAT | Atlas Uat WIF | Atlas Key Vault Readers - UAT |
| LIVE, WMDA LIVE | Atlas Live WIF | Atlas Key Vault Readers - LIVE |

Key Vault rejects underscores in secret names, so a linked group cannot expose a variable named `TF_VAR_*`. Variables
from a linked group are also secret, and ADO does not pass secret variables to tasks as environment variables unless
they are mapped explicitly. The mapping lives in the `environment` block of the "plan terraform" and "apply terraform"
steps of the "Atlas - Plan Terraform" and "Atlas - Apply Terraform" task groups:

| Environment variable | Variable group (vault secret) |
| --- | --- |
| `TF_VAR_DATABASE_SERVER_ADMIN_LOGIN_PASSWORD` | `$(database-server-admin-login-password)` |
| `TF_VAR_DONOR_DATABASE_PASSWORD` | `$(donor-database-password)` |
| `TF_VAR_MATCHING_DATABASE_PASSWORD` | `$(matching-database-password)` |
| `TF_VAR_MATCHING_PASSWORD_FOR_DONOR_IMPORT_DATABASE` | `$(matching-password-for-donor-import-database)` |
| `TF_VAR_MATCH_PREDICTION_DATABASE_PASSWORD` | `$(match-prediction-database-password)` |
| `TF_VAR_REPEAT_SEARCH_DATABASE_PASSWORD` | `$(repeat-search-database-password)` |
| `TF_VAR_SEARCH_TRACKING_DATABASE_PASSWORD` | `$(search-tracking-database-password)` |

"Add DB Users" and the five component Deploy task groups take the SQL passwords from the same variables, e.g.
`$(database-server-admin-login-password)`, rather than from Terraform outputs. The "Make Terraform Output Variables
Available to Azure" step publishes only non-sensitive outputs and logs their names, not their values. The
`sql-server-admin-login-password` output is deprecated and marked sensitive, and will be removed once every environment
has applied the version that marks it.

A task group version with these mappings must only be used by a stage that has its variable group linked: in a stage
without it, `$(secret-name)` is passed through as the literal string.

To add a new hand-seeded secret: add it to `hand_seeded_key_vault_secret_names`, seed it in every environment, select
it in each stage's variable group, and map it in the task group if Terraform needs it.

### Distributed cache (Azure Managed Redis)

Each environment has its own Azure Managed Redis, `an-<environment>-atlas-redis`, for the distributed cache. Cache keys
carry no environment prefix, so environments must never share one. Terraform creates it and sets
`DistributedCache:ConnectionString` (host and port, no secret) and `DistributedCache:ManagedIdentityClientId` on the six
apps that use the cache. The apps sign in with Microsoft Entra ID, as their shared identity
`<environment>-atlas-id-functions`, which has an access policy on the cache. Access keys are disabled. The cache is reached over its public endpoint with TLS, as Atlas
has no VNet; see [ADR 003](/ArchitecturalDecisionRecord/Phase3/003-Redis_Hosting_AMR_vs_ACA.md#network-posture--phased-deliberately).
Connection and sign-in events go to the `REDConnectionEvents` table of the environment's Log Analytics workspace.

Size it with two release variables: `DISTRIBUTED_CACHE_SKU_NAME` (default `Balanced_B1`) and
`DISTRIBUTED_CACHE_HIGH_AVAILABILITY_ENABLED` (default `false`). Changing the SKU is an in-place scale. **Changing high
availability recreates the instance**, so for a production environment set `DISTRIBUTED_CACHE_HIGH_AVAILABILITY_ENABLED`
to `true` *before* the first release that creates the cache. A recreated cache starts empty; the apps then read from
SQL and refill it.

**Kill switch.** The release variable `DISTRIBUTED_CACHE_ENABLED` (default `true`) turns the cache on or off for the
whole environment. Terraform sets it as the app setting `DistributedCache:Enabled` on the four function apps, and as the
environment variable `DistributedCache__Enabled` on the two container apps. When it is `false`, no app connects to
Redis, whatever the connection string is: every read misses, the apps read from SQL, and nothing is stored. The Redis
instance is created and kept either way, so the cache can be turned on again with no infrastructure change. Each app
reads the setting when it starts; changing the variable restarts the function apps and starts a new revision of each
container app. When the setting is missing, the cache is on.

### Manual Azure Configuration (Post-terraform)

Once terraform has created ATLAS resources for the first time, certain actions must be performed manually on these resources, as they are either not available or not recommended as part of the terraform scripting.

- Elastic Service Plan - minimum instance count. (optional)
    - TODO: ATLAS-667: Remove this once terraformed
    - This is currently not supported by terraform, but to allow a pre-warmed instance count, we must have a minimum instance count. 
    - Manually set the minimum instance count on all elastic app service plans to be at least as high as the pre-warmed instance count
- Azure SQL Permissions
  - Service Accounts
    - Each service (e.g. matching) within ATLAS should have a service account created on the appropriate databases. The username and password for such accounts should then be set as a variable in the release pipeline.
    - Passwords should be generated locally with a cryptographically secure random number generator, not by a third-party password-generator
      website — these are production database credentials, and a website has the value before you do. Either of the following produces a
      compliant password:

      ```bash
      # bash / Git Bash
      openssl rand -base64 64 | tr -dc 'A-Za-z0-9' | head -c 64; echo
      ```

      ```powershell
      # PowerShell (works in both Windows PowerShell 5.1 and PowerShell 7+)
      $bytes = [byte[]]::new(64)
      [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
      ([Convert]::ToBase64String($bytes) -replace '[^A-Za-z0-9]', '').Substring(0, 64)
      ```

      Both reduce the base64 alphabet to `A-Za-z0-9`, so every surviving character stays uniformly distributed (no modulo bias), and take the
      first 64. The constraints they satisfy, and why those constraints exist:

      - **64 characters.** 64 characters drawn from a 62-character alphabet is ~381 bits of entropy.
      - **Upper, lower and numbers only — no special characters.** The password is interpolated through three layers before it reaches SQL
        Server, and each is broken by a different character:
        - the ADO.NET connection string assembled by terraform (`;`, `=`, `"`);
        - the single-quoted SQL literal in `terraform/core/sql/createUsers/*.sql`, e.g. `WITH PASSWORD = '$(donorImportPassword)'` (`'`);
        - PowerShell `$env:` expansion and `sqlcmd` `$(...)` variable substitution in `terraform/core/scripts/migrate_users.ps1` (`$`).
      - **Check the generated value contains at least one digit, and re-run if it does not.** Azure SQL enforces password complexity: characters
        from at least three of upper / lower / digits / symbols, and the password must not contain the account name
        (see [Password policy](https://learn.microsoft.com/sql/relational-databases/security/password-policy#password-complexity)). With symbols
        ruled out, all three of upper, lower and digits are required, and a random 64-character alphanumeric string contains no digit only about
        one time in 77,000 — rare, but still worth checking.
    - By default, `db_datareader` and `db_datawriter` will be necessary for a given component to access its corresponding database(s)  
    - Note that the user for the matching component to access the *transient matching databases* (a and b) will need to be granted `db_owner` permission, as a `truncate table` command is used in the full data refresh, which requires elevated permissions

    - To ensure this happens add a Powershell task to your azure release pipeline. This should run `/terraform-atlas-core/scripts/migrate_users.ps1`, passing in the relevant variables as environment variables. Note that `terraform-atlas-core` is the name of the build artifact that `build-pipeline.yml` publishes `terraform/core` as, so that is the path on the release agent; in this repository the script itself lives at `terraform/core/scripts/migrate_users.ps1`.
    - This script will add appropriate roles to all accounts as listed in the table below. Note that it will not remove roles if they later should be revoked, so this should be done manually.

    Access Requirements:

      |Database             |User            |Permissions                 |
      |---------------------|----------------|----------------------------|
      |Matching - Transient |Matching        |db-owner/db-writer/db-reader|
      |Matching - Persistent|Matching        |db-owner/db-writer/db-reader|
      |Match Prediction     |Match Prediction|db-writer/db-reader         |
      |Donor Import         |Donor Import    |db-writer/db-reader         |
      |Donor Import         |Matching        |db-writer/db-reader         |

  - Active Directory (Optional)
        - If you would like to be able to access the database server using Active Directory authentication, this should be manually configured
  - IP Whitelisting (Optional)
    - By default, only other azure services will be allowed to access the database server through the firewall. For development access, any known IP addresses should be manually added to the IP whitelist in Azure.
  - Serverless database auto-pause
    - The default configuration will use the Standard SKU pricing model for Atlas databases. In some cases, when very varied load is expected, a "serverless" database tier may be appropriate, which auto-scales with load. In such cases, 
    terraform will automatically create a database with an "auto-pause" time of one hour - i.e. after one hour of inactivity, the database will shut off, saving on provisioned CPU cost. This comes with the trade-off that cold starts become
    much slower, and the first few requests to the database will fail as it "wakes up". To increase the auto-pause delay, or to disable it entirely, is not currently an available feature of terraform, so must be done manually.
    Any manual configuration of this setting will not be overridden by later terraform releases.    

## System Tests

The build pipeline ("build-pipeline.yml") runs the unit tests, the integration test suites and the matching validation tests:
- on every push to `master`, `rc/*` and `hotfix/*`;
- on every pull request into `master`, `rc/*` and `hotfix/*`. A pull request build does not run the Publish stage, so it pushes no Docker images.

These triggers are set in the pipeline's settings in Azure DevOps (Edit > ... > Triggers, "Override the YAML trigger from here"). The settings
override the `trigger` and `pr` sections of the YAML, so change the branches in the settings, and keep the YAML the same.
The "rc/hotfix branch rules" ruleset in GitHub requires the "Atlas Build" check to pass before a pull request into `rc/*` or `hotfix/*` can be merged.
To run the tests on another branch, run the pipeline manually, and choose the branch.

The pipeline does not build pull requests from forks. The repository is public, so a pull request from a fork can change the pipeline's
YAML and scripts, and a build of it could use the project's service connections and secrets. To build an outside contribution,
review it, push it to a branch in this repository, and open the pull request from that branch. Two settings in Azure DevOps keep it so:
- the pipeline's PR trigger settings (Edit > ... > Triggers > Pull request validation): "Build pull requests from forks of this repository" is off;
- the Atlas project's pipeline settings (Project settings > Pipelines > Settings): "Limit building pull requests from forked GitHub repositories" is
  set to "Securely build pull requests from forked repositories". So no pipeline in the project can give a fork build secrets or a full access
  token, and a fork build needs a team member's comment to start.

Its stages:
- Build, and Build Tests, run in parallel. Build Tests builds the unit and integration test projects once, and publishes them as the `Tests` artifact.
- Unit Tests and Integration Tests run the test projects from the `Tests` artifact, in parallel.
- Publish builds and pushes the Docker images, only once the build and every test have succeeded, and not for a pull request build.

The integration tests need no Azure resources, and no pipeline variables or secrets:
- Each job of the Integration Tests stage starts what its tests need in a container on the build agent (see "build-pipeline-run-tests.yml"):
  SQL Server, in its Developer edition, which supports the `ONLINE` index operations of the matching, donor import and repeat search migrations; Azurite, the Azure Storage emulator; or the Service Bus emulator.
  The Service Bus emulator has its own job. The tests do not use SQL, but the emulator stores its entities in a SQL Server container, so that job starts one. The other tests create and migrate their own databases, and create their own tables. The Service Bus tests create their own topics.
- Connection strings are passed as environment variables (e.g., `ConnectionStrings__SqlA`), which override the local defaults in each test project's `appsettings.json`.
- The matching validation tests read the HLA Metadata Dictionary, at version 3330, and the MAC Dictionary from the same files as the integration tests,
  so nothing needs to be prepared for them in advance. A MAC used by a new validation test must be added to `LargeMacDictionary.csv`.
- The jobs are sized to take about 4 minutes each, so that the tests use few of the organisation's parallel jobs without making the build much longer:
  the matching validation tests are split across two jobs, by namespace, and the smaller suites run one after the other in one job.
  The matching validation split has a shard named "Other", which runs every test that the other shard does not.

### E2E tests after a deploy (optional)

The [Atlas E2E tests](https://github.com/Anthony-Nolan/Atlas.Auto.Tests) run against a deployed Atlas, from their own pipeline.
A release stage can queue that pipeline once it has deployed, so a regression is found straight away and can be matched to the deploy.
`terraform/core/scripts/queue_e2e_tests.ps1` (published in the `terraform-atlas-core` artifact) does this:
1. It waits (`-MinimumWaitSeconds`, 120 by default), then until every URL in `-HealthCheckUrls` returns `Healthy` (the `/api/HealthCheck`
   endpoint of each function app, which needs no key). After `-HealthCheckTimeoutSeconds` (900) it warns, and queues the tests anyway.
2. It cancels the E2E pipeline's queued and running runs. The deploy restarted the functions under them, and two runs against one Atlas
   delete each other's test donors.
3. It queues a run of the E2E pipeline (`-PipelineId`, branch `-PipelineBranch`, `refs/heads/main` by default) for `-RequestedForId`,
   so that person gets Azure DevOps's "Build completes" email, and adds `-Tags`, plus `atlas-commit-<commit>` from `-Commit`.
   With `-AtlasBuildId`, the run gets the deployed build's id as its `atlasBuildId` parameter, and its in-process Data Refresh
   tests run from the "Tests" artifact of that build (see `Atlas.MatchingAlgorithm.Test.DataRefresh/README.md`). Pass
   `-AtlasBuildId` only when the E2E pipeline declares the `atlasBuildId` parameter.
   Without it (e.g. a manual or scheduled run), the E2E pipeline takes the build of the last successful DEV deployment:
   Atlas is deployed only by the release, so that is the build running on DEV.

`-DryRun` waits for the health checks and lists the runs, but cancels, queues and tags nothing.

To use it, add an agent job after the deploy job of the stage:
- Tick "Allow scripts to access the OAuth token". The script uses `SYSTEM_ACCESSTOKEN`.
- Give the job a condition if only some builds should be tested, e.g. `and(succeeded(), eq(variables['Build.SourceBranch'], 'refs/heads/master'))`.
- Add a PowerShell task that runs `$(System.DefaultWorkingDirectory)/$(Release.PrimaryArtifactSourceAlias)/terraform-atlas-core/scripts/queue_e2e_tests.ps1`,
  with "Continue on error" ticked, so a problem queuing the tests doesn't fail the deploy. For example:
  ```
  -PipelineId 277 -RequestedForId "$(Release.Deployment.RequestedForId)" -Commit "$(Build.SourceVersion)" -AtlasBuildId "$(Build.BuildId)"
  -HealthCheckUrls "https://<app>.azurewebsites.net/api/HealthCheck,..." -Tags "deployed-to-dev,atlas-build-$(Build.BuildNumber),$(Release.ReleaseName)"
  ```
- Give the job's identity (in a classic release, "Project Collection Build Service (<organisation>)", unless the job authorization
  scope is limited to the project) View builds, Queue builds, Stop builds and Update build information on the E2E pipeline.

## Releasing to multiple environments

The expected use case for multiple environments is a development -> uat -> live route.
This section details how to set up for such a case.

- (Optional) You may prefer each environment to exist on a different Azure subscription. If so, create this new subscription and use this subscription ID when running terraform
- A new terraform workspace should be created for each environment
- New release stages can be created within one Azure Devops release pipeline. This can be useful for ensuring the same build artifacts that were
tested in a test environment are deployed to live
- New service connections will need to be set up in Azure Devops for each resource group. Limit each one, and add the
  release stage's "Check release branch" job, as described in [Service connections](#service-connections)

## Releasing the donor genotype precomputation (Data Refresh stage 65)

Use this runbook one time in each environment: for the release that adds Data Refresh stage 65. For how the stage works,
see [the Matching Algorithm README](README_MatchingAlgorithm.md#donor-genotype-precomputation-data-refresh-stage-65).
For its alerts and the SQL for support, see [the Support README](README_Support.md#donor-genotype-precomputation-stage-65).

### Before the release

Do these steps before you release the code. The Terraform of [ATL-315](https://anthonynolan.atlassian.net/browse/ATL-315)
does steps 2 to 4.

1. **Search settings of the same release.** The release also has ATL-221: search reads and writes the stored genotype
   sets. Apply the Terraform of [ATL-438](https://anthonynolan.atlassian.net/browse/ATL-438) first. It adds these
   settings:
   - The Match Prediction Worker (`Atlas.MatchPrediction.Worker`): the connection strings `MatchingPersistentSql`,
     `MatchingTransientASql` and `MatchingTransientBSql`. Without them, the worker cannot get to the matching
     databases. The Atlas Functions app already has its matching connection strings.
   - The Atlas Public API app: the switch `AtlasFunction:Search:DefaultUsePrecomputedGenotypeSets` (Terraform variable
     `DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS`, ATL-535). It chooses the method once for each search.
   - Set the switch to `false` for this release. It is `true` by default (ATL-665), but the active database has no
     complete stored sets until the first full data refresh is complete. Turn the switch on after that (step 8 of the
     release steps). For the switch, see [the Match Prediction README](README_MatchPredictionAlgorithm.md#switching-it-on-and-off).
   - Deploy order: release match prediction (the Atlas Functions app and the Match Prediction Worker) first, or
     together with the Atlas Public API. Keep the switch at `false` until both are released. If the Public API is
     released first with the switch on, while match prediction still runs the old mode setting, the two settings
     decide together again.
   - Do not run QA tests that set `UsePrecomputedGenotypeSets` to `true` while match prediction is deployed. Before
     this version, `ForceLive` ignored that value. A test search that is still running when the new version starts
     calculates its first batches live and reads the stored sets for the rest.
   - In the release pipeline, remove the per-stage `TF_VAR_MATCH_PREDICTION_PRECOMPUTE_MODE` values: the variable is
     no longer declared.
   - Where precomputation is off (`MATCHING_DONOR_GENOTYPE_PRECOMPUTATION_ENABLED` is `false`), the switch must stay
     `false`: Terraform checks this.
2. **Service Bus.** Create the topic `donor-genotype-precomputation-requests` and its subscription `precomputation-worker`.
   - Use a long message time to live. On a full donor set, a batch message can wait on the topic for many hours.
   - The Data Refresh app reads the dead-letter queue of the subscription. If the subscription does not exist, that
     function cannot start.
3. **Worker.** Deploy the image of `Atlas.MatchingAlgorithm.PrecomputeWorker` to a Container App.
   - Scale the Container App on the message count of the `precomputation-worker` subscription.
   - Give it the settings of its `appsettings.json`: the connection strings `SqlA`, `SqlB`, `PersistentSql` and
     `MatchPredictionSql`, `MessagingServiceBus:ConnectionString`, the storage of the HLA Metadata Dictionary and of the
     MAC dictionary, Application Insights, `GenotypeImputation:*`, `HaplotypeFrequencySetCache:*` and
     `PrecomputeWorker:*`.
   - Keep `PrecomputeWorker:MaxConcurrentCalls` multiplied by the maximum replica count below the worker and session
     limits of the transient database at the refresh size (`MATCHING_DATA_REFRESH_DB_SIZE_REFRESH`).
4. **Data Refresh app settings.** Add `DataRefresh:Precompute:RequestsTopic`, `DataRefresh:Precompute:RequestsSubscription`,
   `DataRefresh:Precompute:FinaliseRunsCronSchedule`, `DataRefresh:Precompute:AbandonBatchesCronSchedule` and
   `DataRefresh:Precompute:RequeueBatchesCronSchedule`. These settings have no default. The timer and dead-letter
   functions of stage 65 cannot start without them. The other `DataRefresh:Precompute:*` settings have defaults.
   - Terraform sets `DataRefresh:Precompute:MaxFailedDonorFraction` from the variable
     `MATCHING_DATA_REFRESH_PRECOMPUTE_MAX_FAILED_DONOR_FRACTION` (0.001 by default, from 0 to 1). Above this fraction of
     failed donors, the refresh pauses for a manual decision.
   - Stage 80 also needs the Match Prediction settings of the Data Refresh app: `GenotypeImputation:*`,
     `HaplotypeFrequencySetCache:*` and the connection string `MatchPredictionSql`. Terraform sets them.
5. **Database size.** Stage 65 adds the stored genotype sets to the refreshed transient database. Make sure that
   `MATCHING_DATABASE_MAX_SIZE_GB` (250 by default) allows for them, in addition to the matching data. If the database
   reaches its maximum size, stage 65 fails, and so does the refresh.
   [ATL-452](https://anthonynolan.atlassian.net/browse/ATL-452) has the measurements.
   - An estimate for about 44 million donors (a DEV copy of the WMDA live donors, October 2026), for each transient
     database:
     - About 377 GB at the end of the stage. `SubjectGenotypeSetValues` holds about 353 GB of this.
     - About 367 GB stays after the stage, until the next refresh of that database. The stage truncates its two
       group tables when the run completes.
     - During a refresh, A and B together hold about 745 GB of sets: 367 GB in the active database and 377 GB in the
       refreshing database.
   - The estimate is a model of the row and page format. It is not a measurement. Measure the real size after the
     first full refresh in a test environment.
   - The matching data, measured in October 2026 (the data space used, the most in 30 days):
     - About 64 to 105 GB in each WMDA-sized database (WMDA LIVE, WMDA UAT and the DEV copy of WMDA LIVE). With the
       sets, that is about 450 to 480 GB at the end of stage 65.
     - Less than 8 GB in each Anthony Nolan database (LIVE, UAT and DEV). The sets grow with the number of donors, so
       expect less than 50 GB of sets there.
   - The max size for each environment:

     | Environment | `MATCHING_DATABASE_MAX_SIZE_GB` | How |
     |---|---|---|
     | WMDA LIVE, WMDA UAT | 500 | Release variable `TF_VAR_MATCHING_DATABASE_MAX_SIZE_GB`, scoped to the stage |
     | DEV (the DEV copy of WMDA LIVE) | 500 | By hand, see below |
     | LIVE, UAT | 250 (the default) | No change |

     If the real size of stage 65 is near 450 GB or more, raise the three WMDA-sized environments to 750.
   - The tiers must allow the max size. The data refresh changes the tier, but not the max size, and Azure does not
     scale a database to a tier whose limit is below its max size. The refresh tier and the active tier hold the sets.
     From the second refresh, the dormant tier holds them too: the database that was active is scaled down, and keeps
     its sets until its next refresh. Terraform checks that `MATCHING_DATABASE_MAX_SIZE_GB` is within the limit of the
     three tiers. The limits, in GB:
     - S0 to S2: 250. S3 to S12, and P1 to P6: 1024. P11 and P15: 4096.
     - GP_S_Gen5_1: 512. GP_S_Gen5_2 to GP_S_Gen5_6: 1024. GP_S_Gen5_8 and GP_S_Gen5_10: 2048.
       GP_S_Gen5_12 to GP_S_Gen5_20: 3072. GP_S_Gen5_24 to GP_S_Gen5_40: 4096.
     - GP_Gen5_2 and GP_Gen5_4: 1024. GP_Gen5_6: 1536. GP_Gen5_8 and GP_Gen5_10: 2048. GP_Gen5_12 to GP_Gen5_20: 3072.
       GP_Gen5_24 to GP_Gen5_40: 4096.
   - A paused refresh (see [the paused data refresh](README_Support.md#the-paused-data-refresh)) scales the refreshing
     database down to the dormant tier too, also at the first refresh. The database keeps its sets and the staging data
     of stage 65. If Azure refuses the scale-down, for example because the dormant tier is too small, the teardown
     failure alert comes, and the refresh still pauses.
   - Apply the change when no data refresh is in progress, so that it does not clash with a scaling operation of the
     refresh.
   - Terraform alerts the Atlas team when a transient database uses more than
     `MATCHING_DATABASE_STORAGE_ALERT_THRESHOLD_PERCENT` (85 by default) of its max size. With `USE_EXTERNAL_SQL`, it
     does not create the alert.
   - DEV uses `USE_EXTERNAL_SQL`, so Terraform does not set the max size of the databases that DEV uses. Set it by
     hand on `live-wmda-atlas-matching-a` and `live-wmda-atlas-matching-b` (server `dev-atlas-performance-testing`,
     resource group `DEV-ATLAS-RESOURCE-GROUP`):

     ```bash
     az account set --subscription "AN NOVA DEV Subscription"
     for db in live-wmda-atlas-matching-a live-wmda-atlas-matching-b; do
       az sql db update -g DEV-ATLAS-RESOURCE-GROUP -s dev-atlas-performance-testing -n $db --max-size 500GB
       az sql db show -g DEV-ATLAS-RESOURCE-GROUP -s dev-atlas-performance-testing -n $db \
         --query "{name:name, tier:currentServiceObjectiveName, maxSizeBytes:maxSizeBytes}" -o table
     done
     ```

     `maxSizeBytes` must be `536870912000`. DEV's own `MATCHING_DATABASE_MAX_SIZE_GB` stays 250: it sizes only the
     databases that DEV does not use.
6. **Haplotype frequency sets.** Make sure that the haplotype frequency sets are imported, with a global set. If no set
   applies to a donor, the donor fails stage 65.
7. **Debug endpoint setting.** The release also has the genotype set compute debug endpoint
   ([ATL-454](https://anthonynolan.atlassian.net/browse/ATL-454)) on the Data Refresh app. It uses the Match Prediction
   settings that the app already has for stage 80. Terraform adds one setting, `Debug:AllowPrecomputeWrites`.
   - Set `MATCHING_DEBUG_ALLOW_PRECOMPUTE_WRITES` to `true` in test environments (DEV, UAT) only. In LIVE it stays
     `false`, so the endpoint can only read there.

### Release steps

1. **No data refresh in progress.** Make sure that no record in `[MatchingAlgorithmPersistent].[DataRefreshHistory]`
   has `RefreshEndUtc` as `NULL`. If `DataRefresh:AutoRunDataRefresh` is on, make sure that no refresh starts during the
   release.
2. **Stop searches and donor updates.** This step is required. Do the release in off-hours.
   - Why: the persistent migration of this release drops the column `ShouldMarkAllDonorsAsUpdated` from
     `DataRefreshHistory` ([ATL-490](https://anthonynolan.atlassian.net/browse/ATL-490)). The 4.0 apps read the whole
     data refresh record to find the active transient database and the active HLA nomenclature version. Each search and
     each donor update batch does this read. After the migration runs, these reads fail with
     `Invalid column name 'ShouldMarkAllDonorsAsUpdated'` until the new apps run. The other order fails too: the new
     apps need the new columns of the migration (see step 3).
   - Stop searches before the persistent migration runs. Stop new search requests (the `Search` and `RepeatSearch`
     functions of the Public API app), then wait until the running searches are complete.
   - Pause donor update processing for the same time: stop the `ProcessDifferentialDonorUpdatesForMatchingDbA` and
     `ProcessDifferentialDonorUpdatesForMatchingDbB` functions of the Donor Management app. The donor updates stay on
     their subscriptions and are applied when the functions start again.
   - Start searches and donor update processing again when the new apps run (step 3).
   - Stage 65 itself does not need searches to stop: it writes only to the dormant database, and the swap at the end of
     the refresh is the same as for every refresh. Until the full data refresh is complete, the active database has
     stored genotype sets for some donors only, and search computes the other donors live, as it does today. While the
     Public API switch is off, search does not read the stored sets.
3. **Release.** Apply Terraform, run the database migrations, and release the function apps and the worker image.
   - Migrate the two transient databases (A and B) and the persistent database. The persistent database gets the
     columns `DonorGenotypePrecomputationCompleted`, `AwaitingManualDecisionSinceUtc` and `PendingManualDecision`,
     which the new Data Refresh code needs, and loses the column `ShouldMarkAllDonorsAsUpdated`. Run the persistent
     migration before the new apps start, and only after searches and donor updates are stopped (step 2).
   - If you stop the functions with app settings (`AzureWebJobs.<FunctionName>.Disabled`), apply Terraform first:
     a Terraform apply can remove app settings that it does not manage.
   - The new worker image can start before the migrations. It reads no database when it starts.
4. **Full data refresh.** Trigger `SubmitDataRefreshRequestManual` with `forceDataRefresh` set to `true`.
5. **Watch stage 65.** See [Normal progress](README_Support.md#normal-progress) in the Support README.
   - The build trace gives the counts of donors, groups and batches, and the time of each build step.
   - The count of done batches goes up, and the worker replicas scale out.
   - If a stall alert comes, follow the Support README.
   - If a medium-priority failure alert comes, the failed donors are at or below
     `DataRefresh:Precompute:MaxFailedDonorFraction`, and the refresh continues. Compare the failed donors with the
     failed donors that stage 50 reported. Find the cause. Search computes the failed donors live.
   - If the "Data refresh paused" alert comes, the failed donors are above the threshold. The refresh waits for your
     decision. See [the paused data refresh](README_Support.md#the-paused-data-refresh) in the Support README.
6. **Check the result.** The `notifications` topic reports the successful refresh, and the refresh record has a value in
   `DonorGenotypePrecomputationCompleted`. For the failed donors, read the completion log of stage 65 ("is complete
   with no failure", or "is complete with failures" with the count), or the failure alert. Do not count the rows of
   `DonorSubjectGenotypeSets`: a donor has no row, by design, for each combination of loci at which its typing is
   unambiguous at small g group (ATL-478), so many donors have fewer than four rows. To check single donors, use
   `CompareWithStored` (see [the Support README](README_Support.md#sql-for-support)).
7. **Turn searches back on**, if you stopped them in step 2.
8. **Turn the Public API switch on.** Where precomputation is on, remove the `false` value of
   `DEFAULT_USE_PRECOMPUTED_GENOTYPE_SETS` (the default is `true`), or set it to `true`, and apply Terraform. New
   searches then use the stored sets.

If the refresh fails, the active database does not change. Find the cause in the alerts, then request a new data
refresh, or continue the refresh (see [the Support README](README_Support.md#data-refresh)).

// AI Arena on Azure: one always-on App Service instance (a single channel, a single
// generator), PostgreSQL Flexible Server, Key Vault for secrets, Application Insights,
// a monthly Azure budget and an alert when the site is unhealthy.
//
// Deploy with scripts/deploy.ps1, or:
//   az deployment group create -g <group> -f infra/main.bicep -p alertEmail=... postgresAdminPassword=...

targetScope = 'resourceGroup'

@description('Azure region of every resource.')
param location string = resourceGroup().location

@description('Short prefix of resource names (letters and digits).')
@maxLength(8)
param namePrefix string = 'aiarena'

@description('Receives the budget and health alerts.')
param alertEmail string

@description('Azure spending (hosting, database, monitoring) that triggers alerts, in the billing currency, per month.')
param azureMonthlyBudget int = 100

@description('First day of the Azure budget period, yyyy-MM-01.')
param budgetStartDate string = utcNow('yyyy-MM-01')

param postgresAdminLogin string = 'arenaadmin'

@secure()
@minLength(16)
param postgresAdminPassword string

@description('Anthropic API key; leave empty while the roster only has simulated players.')
@secure()
param anthropicApiKey string = ''

@description('Players: "random" (free) or provider:model[@effort] with a relative weight.')
param roster array = [
  { model: 'random', weight: 1 }
]

@description('Model spending limits enforced by the arena itself, in USD.')
param arenaMonthlyUsd int = 30
param arenaDailyUsd int = 2
param arenaMaxPerMatchUsd string = '0.5'

var suffix = uniqueString(resourceGroup().id)
var names = {
  logs: '${namePrefix}-logs-${suffix}'
  insights: '${namePrefix}-ai-${suffix}'
  vault: take('${namePrefix}kv${suffix}', 24)
  postgres: '${namePrefix}-pg-${suffix}'
  plan: '${namePrefix}-plan-${suffix}'
  site: '${namePrefix}-${suffix}'
  actions: '${namePrefix}-alerts'
}
var keyVaultSecretsUser = '4633458b-17de-408a-b874-0445c86b69e6'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: names.logs
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: 1 }
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: names.insights
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
  }
}

resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: names.postgres
  location: location
  sku: { name: 'Standard_B1ms', tier: 'Burstable' }
  properties: {
    version: '16'
    administratorLogin: postgresAdminLogin
    administratorLoginPassword: postgresAdminPassword
    storage: { storageSizeGB: 32 }
    backup: { backupRetentionDays: 7, geoRedundantBackup: 'Disabled' }
    highAvailability: { mode: 'Disabled' }
    network: { publicNetworkAccess: 'Enabled' }
  }
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: postgres
  name: 'arena'
  properties: { charset: 'UTF8', collation: 'en_US.utf8' }
}

// Azure services only (TLS required by the server). A private network would close this
// further, at a higher price.
resource allowAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2024-08-01' = {
  parent: postgres
  name: 'AllowAzureServices'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: names.vault
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
  }
}

resource dbSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'db-connection'
  properties: {
    value: 'Host=${postgres.properties.fullyQualifiedDomainName};Database=${database.name};Username=${postgresAdminLogin};Password=${postgresAdminPassword};Ssl Mode=Require'
  }
}

resource anthropicSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (!empty(anthropicApiKey)) {
  parent: vault
  name: 'anthropic-api-key'
  properties: { value: anthropicApiKey }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: names.plan
  location: location
  kind: 'linux'
  sku: { name: 'B1', tier: 'Basic', capacity: 1 }
  properties: { reserved: true }
}

var rosterSettings = flatten(map(range(0, length(roster)), i => [
  { name: 'Arena__Roster__${i}__Model', value: roster[i].model }
  { name: 'Arena__Roster__${i}__Weight', value: string(roster[i].weight) }
]))

var baseSettings = [
  { name: 'Urls', value: 'http://+:8080' }
  { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insights.properties.ConnectionString }
  { name: 'Database__Provider', value: 'postgres' }
  { name: 'ConnectionStrings__Arena', value: '@Microsoft.KeyVault(VaultName=${vault.name};SecretName=${dbSecret.name})' }
  { name: 'Arena__Budget__MonthlyUsd', value: string(arenaMonthlyUsd) }
  { name: 'Arena__Budget__DailyUsd', value: string(arenaDailyUsd) }
  { name: 'Arena__Budget__MaxPerMatchUsd', value: arenaMaxPerMatchUsd }
]

var keySettings = empty(anthropicApiKey) ? [] : [
  { name: 'ANTHROPIC_API_KEY', value: '@Microsoft.KeyVault(VaultName=${vault.name};SecretName=anthropic-api-key)' }
]

resource site 'Microsoft.Web/sites@2023-12-01' = {
  name: names.site
  location: location
  kind: 'app,linux'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      appCommandLine: 'dotnet AiArena.Server.dll'
      alwaysOn: true
      webSocketsEnabled: true
      healthCheckPath: '/health'
      http20Enabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      appSettings: concat(baseSettings, keySettings, rosterSettings)
    }
  }
}

resource secretsReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, site.id, keyVaultSecretsUser)
  scope: vault
  properties: {
    principalId: site.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsUser)
  }
}

resource actions 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: names.actions
  location: 'global'
  properties: {
    groupShortName: 'aiarena'
    enabled: true
    emailReceivers: [ { name: 'owner', emailAddress: alertEmail, useCommonAlertSchema: true } ]
  }
}

// /health fails when the database is unreachable or the generator or channel is stuck.
resource unhealthy 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: '${names.site}-unhealthy'
  location: 'global'
  properties: {
    description: 'AI Arena health check failing.'
    severity: 1
    enabled: true
    scopes: [ site.id ]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'health'
          metricName: 'HealthCheckStatus'
          operator: 'LessThan'
          threshold: 100
          timeAggregation: 'Average'
          criterionType: 'StaticThresholdCriterion'
        }
      ]
    }
    actions: [ { actionGroupId: actions.id } ]
  }
}

resource budget 'Microsoft.Consumption/budgets@2023-05-01' = {
  name: '${namePrefix}-monthly'
  properties: {
    category: 'Cost'
    amount: azureMonthlyBudget
    timeGrain: 'Monthly'
    timePeriod: { startDate: budgetStartDate }
    notifications: {
      actual50: { enabled: true, operator: 'GreaterThan', threshold: 50, thresholdType: 'Actual', contactEmails: [ alertEmail ] }
      actual80: { enabled: true, operator: 'GreaterThan', threshold: 80, thresholdType: 'Actual', contactEmails: [ alertEmail ] }
      forecast100: { enabled: true, operator: 'GreaterThan', threshold: 100, thresholdType: 'Forecasted', contactEmails: [ alertEmail ] }
    }
  }
}

output siteName string = site.name
output siteUrl string = 'https://${site.properties.defaultHostName}'
output keyVaultName string = vault.name

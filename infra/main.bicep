// Everything calm-news needs, in one resource group. Run through deploy.sh.
targetScope = 'resourceGroup'

param location string = resourceGroup().location
@description('Who may deploy, as GitHub signs its tokens: repo:owner@id/name@id:ref:refs/heads/main. deploy.sh asks GitHub.')
param githubSubject string
@description('Image tag to run. deploy.sh passes the one that is already running.')
param imageTag string = 'none'
@secure()
param databasePassword string
@secure()
param adminKey string
@secure()
param workerKey string
@secure()
param anthropicApiKey string
@secure()
param openAiApiKey string

var suffix = take(uniqueString(resourceGroup().id), 6)
var appName = 'calm-news-${suffix}'
var databaseUser = 'calmnews'
var roles = {
  acrPull: '7f951dda-4ed3-4680-a7ca-43fe172d538d'
  acrPush: '8311e382-0749-4cb8-b61a-304f252e45ec'
  keyVaultSecretsUser: '4633458b-17de-408a-b874-0445c86b69e6'
  websiteContributor: 'de139f84-1756-47ae-9be6-808fbbe84772'
}

resource webIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-calmnews-web'
  location: location
}

// GitHub Actions sign in as this identity without any stored password, and only from the main branch.
resource deployIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-calmnews-deploy'
  location: location
  resource github 'federatedIdentityCredentials' = {
    name: 'github-main'
    properties: {
      issuer: 'https://token.actions.githubusercontent.com'
      subject: githubSubject
      audiences: ['api://AzureADTokenExchange']
    }
  }
}

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-calmnews'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: json('0.2') }
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-calmnews'
  location: location
  kind: 'web'
  properties: { Application_Type: 'web', WorkspaceResourceId: logs.id }
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: 'calmnews${suffix}'
  location: location
  sku: { name: 'Basic' }
  properties: { adminUserEnabled: false }
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: 'psql-calmnews-${suffix}'
  location: location
  sku: { name: 'Standard_B1ms', tier: 'Burstable' }
  properties: {
    version: '17'
    administratorLogin: databaseUser
    administratorLoginPassword: databasePassword
    storage: { storageSizeGB: 32, autoGrow: 'Disabled' }
    backup: { backupRetentionDays: 7, geoRedundantBackup: 'Disabled' }
    highAvailability: { mode: 'Disabled' }
  }
  resource extensions 'configurations' = {
    name: 'azure.extensions'
    properties: { value: 'VECTOR', source: 'user-override' }
  }
  resource calmnews 'databases' = {
    name: 'calmnews'
    dependsOn: [extensions]
  }
  // 0.0.0.0 stands for "services inside Azure"; the application has no fixed address on this plan.
  resource azureServices 'firewallRules' = {
    name: 'azure-services'
    properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
    dependsOn: [calmnews]
  }
}

resource emailService 'Microsoft.Communication/emailServices@2023-04-01' = {
  name: 'email-calmnews-${suffix}'
  location: 'global'
  properties: { dataLocation: 'Europe' }
  resource domain 'domains' = {
    name: 'AzureManagedDomain'
    location: 'global'
    properties: { domainManagement: 'AzureManaged', userEngagementTracking: 'Disabled' }
  }
}

resource communication 'Microsoft.Communication/communicationServices@2023-04-01' = {
  name: 'acs-calmnews-${suffix}'
  location: 'global'
  properties: { dataLocation: 'Europe', linkedDomains: [emailService::domain.id] }
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: 'kv-calmnews-${suffix}'
  location: location
  properties: {
    sku: { family: 'A', name: 'standard' }
    tenantId: tenant().tenantId
    enableRbacAuthorization: true
    enableSoftDelete: true
  }
  resource connectionString 'secrets' = {
    name: 'ConnectionStrings--Default'
    properties: {
      value: 'Host=${database.properties.fullyQualifiedDomainName};Database=calmnews;Username=${databaseUser};Password=${databasePassword};SSL Mode=VerifyFull;Maximum Pool Size=10'
    }
  }
  resource anthropic 'secrets' = {
    name: 'Anthropic--ApiKey'
    properties: { value: anthropicApiKey }
  }
  resource openAi 'secrets' = {
    name: 'OpenAI--ApiKey'
    properties: { value: openAiApiKey }
  }
  resource email 'secrets' = {
    name: 'Email--ConnectionString'
    properties: { value: communication.listKeys().primaryConnectionString }
  }
  resource admin 'secrets' = {
    name: 'Admin--Key'
    properties: { value: adminKey }
  }
  resource worker 'secrets' = {
    name: 'Worker--Key'
    properties: { value: workerKey }
  }
  // Only so that deploy.sh can be repeated without changing the password.
  resource password 'secrets' = {
    name: 'Database--Password'
    properties: { value: databasePassword }
  }
}

resource pullImages 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, webIdentity.id, roles.acrPull)
  scope: registry
  properties: {
    principalId: webIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.acrPull)
  }
}

resource readSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, webIdentity.id, roles.keyVaultSecretsUser)
  scope: vault
  properties: {
    principalId: webIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.keyVaultSecretsUser)
  }
}

resource pushImages 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, deployIdentity.id, roles.acrPush)
  scope: registry
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.acrPush)
  }
}

resource deployWeb 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(web.id, deployIdentity.id, roles.websiteContributor)
  scope: web
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.websiteContributor)
  }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: 'plan-calmnews'
  location: location
  kind: 'linux'
  sku: { name: 'B1' }
  properties: { reserved: true }
}

func secret(vaultName string, name string) string => '@Microsoft.KeyVault(VaultName=${vaultName};SecretName=${name})'

resource web 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  kind: 'app,linux,container'
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${webIdentity.id}': {} } }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    keyVaultReferenceIdentity: webIdentity.id
    siteConfig: {
      linuxFxVersion: 'DOCKER|${registry.properties.loginServer}/calm-news:${imageTag}'
      acrUseManagedIdentityCreds: true
      acrUserManagedIdentityID: webIdentity.properties.clientId
      alwaysOn: true
      healthCheckPath: '/health'
      http20Enabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      appSettings: [
        { name: 'WEBSITES_PORT', value: '8080' }
        { name: 'WEBSITES_ENABLE_APP_SERVICE_STORAGE', value: 'false' }
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insights.properties.ConnectionString }
        { name: 'BaseUrl', value: 'https://${appName}.azurewebsites.net' }
        { name: 'Email__From', value: 'DoNotReply@${emailService::domain.properties.mailFromSenderDomain}' }
        { name: 'ConnectionStrings__Default', value: secret(vault.name, vault::connectionString.name) }
        { name: 'Anthropic__ApiKey', value: secret(vault.name, vault::anthropic.name) }
        { name: 'OpenAI__ApiKey', value: secret(vault.name, vault::openAi.name) }
        { name: 'Email__ConnectionString', value: secret(vault.name, vault::email.name) }
        { name: 'Admin__Key', value: secret(vault.name, vault::admin.name) }
        { name: 'Worker__Key', value: secret(vault.name, vault::worker.name) }
      ]
    }
  }
  dependsOn: [readSecrets, pullImages]
}

// Goes to the owners of the subscription, so no address has to be written down here.
resource owners 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'ag-calmnews'
  location: 'global'
  properties: {
    groupShortName: 'calmnews'
    enabled: true
    armRoleReceivers: [{ name: 'owners', roleId: '8e3af657-a8ff-443c-a75c-2fe8c4bcb635', useCommonAlertSchema: true }]
  }
}

// Event names come from PipelineEvents.cs.
resource alert 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'calmnews-pipeline'
  location: location
  properties: {
    displayName: 'calm-news: news processing has a problem'
    description: 'Two hours without a new article, a source keeps failing, a processing step failed, the daily budget is running out, or articles have been waiting for the local worker for long.'
    severity: 2
    enabled: true
    scopes: [insights.id]
    evaluationFrequency: 'PT30M'
    windowSize: 'PT30M'
    autoMitigate: false
    muteActionsDuration: 'PT6H'
    criteria: {
      allOf: [
        {
          query: 'traces | extend name = tostring(customDimensions.EventName) | where name in ("SourceFailing", "NoNewArticles", "BudgetNearlySpent", "StepFailed", "WorkerMissing") | project timestamp, name, message'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: { actionGroups: [owners.id] }
  }
}

output webApp string = web.name
output url string = 'https://${web.properties.defaultHostName}'
output registry string = registry.name
output vault string = vault.name
output deployClientId string = deployIdentity.properties.clientId

@description('Azure region for all resources.')
param location string = resourceGroup().location

@description('Environment name used for resource naming.')
param environmentName string

@description('App Service plan SKU (e.g. B1, S1).')
param appServiceSkuName string = 'B1'

@description('Azure Static Web Apps SKU.')
param staticWebAppSku string = 'Free'

@description('Speech service SKU.')
param speechSkuName string = 'S0'

var nameSuffix = uniqueString(resourceGroup().id, environmentName)
var appInsightsName = 'appi-${environmentName}'
var hostingPlanName = 'asp-${environmentName}'
var apiAppName = 'api-${environmentName}'
var staticSiteName = 'swa-${nameSuffix}'
var keyVaultName = 'kv-${nameSuffix}'
var speechAccountName = 'speech-${nameSuffix}'

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  properties: {
    Application_Type: 'web'
    Flow_Type: 'Bluefield'
    Request_Source: 'azd'
  }
}

resource hostingPlan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: hostingPlanName
  location: location
  sku: {
    name: appServiceSkuName
  }
  properties: {
    reserved: true
  }
}

resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: keyVaultName
  location: location
  properties: {
    enableRbacAuthorization: true
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enabledForDeployment: true
    enabledForTemplateDeployment: true
    enabledForDiskEncryption: true
    publicNetworkAccess: 'Enabled'
  }
}

resource speech 'Microsoft.CognitiveServices/accounts@2023-05-01' = {
  name: speechAccountName
  location: location
  kind: 'SpeechServices'
  sku: {
    name: speechSkuName
  }
  properties: {
    customSubDomainName: 'speech-${nameSuffix}'
  }
}

resource speechKeySecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  name: '${keyVault.name}/speech-key'
  properties: {
    value: listKeys(speech.id, '2023-05-01').key1
  }
  dependsOn: [
    keyVault
    speech
  ]
}

resource apiApp 'Microsoft.Web/sites@2023-12-01' = {
  name: apiAppName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: hostingPlan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNET|8.0'
      appSettings: [
        {
          name: 'ASPNETCORE_ENVIRONMENT'
          value: 'Production'
        }
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: appInsights.properties.ConnectionString
        }
        {
          name: 'KeyVault:VaultUri'
          value: keyVault.properties.vaultUri
        }
        {
          name: 'Speech:Region'
          value: location
        }
        {
          name: 'Speech:SubscriptionSecretName'
          value: 'speech-key'
        }
        {
          name: 'Speech:VoiceName'
          value: 'en-US-JennyMultilingualNeural'
        }
        {
          name: 'Speech:OutputFormat'
          value: 'audio/wav'
        }
        {
          name: 'Speech:RecognitionLocale'
          value: 'en-US'
        }
        {
          name: 'Copilot:DirectLineSecretName'
          value: 'copilot-directline-secret'
        }
        {
          name: 'Copilot:DefaultLocale'
          value: 'en-US'
        }
        {
          name: 'Frontend:AllowedOrigin'
          value: 'https://${staticSite.properties.defaultHostname}'
        }
      ]
    }
  }
}

resource staticSite 'Microsoft.Web/staticSites@2022-09-01' = {
  name: staticSiteName
  location: location
  sku: {
    name: staticWebAppSku
    tier: staticWebAppSku
  }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    allowConfigFileUpdates: true
    enterpriseGradeCdnStatus: 'Disabled'
  }
}

resource keyVaultAccessForApi 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(keyVault.id, apiApp.id, 'keyvault-secrets-user')
  scope: keyVault
  properties: {
    principalId: apiApp.identity.principalId
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
    principalType: 'ServicePrincipal'
  }
}

output apiEndpoint string = 'https://${apiApp.properties.defaultHostName}'
output staticWebAppUrl string = 'https://${staticSite.properties.defaultHostname}'
output keyVaultUri string = keyVault.properties.vaultUri
output speechKeySecretName string = speechKeySecret.name
output speechKeyVaultSecretId string = speechKeySecret.id

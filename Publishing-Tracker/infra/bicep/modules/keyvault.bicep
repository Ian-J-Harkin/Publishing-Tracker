targetScope = 'resourceGroup'

param location string
param tags object
param keyVaultName string
param tenantId string

@secure()
@description('Optional Neon PostgreSQL connection string stored as secret NeonConnection.')
param neonConnectionString string = ''

@secure()
@description('Optional Google SSO OAuth client ID, stored as secret Sso--Providers--google--ClientId (Step 7.4).')
param ssoGoogleClientId string = ''

@secure()
@description('Optional Google SSO OAuth client secret, stored as secret Sso--Providers--google--ClientSecret (Step 7.4).')
param ssoGoogleClientSecret string = ''

@secure()
@description('Optional Microsoft SSO OAuth client ID, stored as secret Sso--Providers--microsoft--ClientId (Step 7.4).')
param ssoMicrosoftClientId string = ''

@secure()
@description('Optional Microsoft SSO OAuth client secret, stored as secret Sso--Providers--microsoft--ClientSecret (Step 7.4).')
param ssoMicrosoftClientSecret string = ''

resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: keyVaultName
  location: location
  tags: tags
  properties: {
    tenantId: tenantId
    sku: {
      name: 'standard'
      family: 'A'
    }
    enableRbacAuthorization: true
    enabledForDeployment: false
    enabledForTemplateDeployment: false
    enabledForDiskEncryption: false
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true
    publicNetworkAccess: 'Enabled'
  }

  resource neonConnectionSecret 'secrets@2023-07-01' = if (!empty(neonConnectionString)) {
    name: 'NeonConnection'
    properties: {
      value: neonConnectionString
    }
  }

  resource ssoGoogleClientIdSecret 'secrets@2023-07-01' = if (!empty(ssoGoogleClientId)) {
    name: 'Sso--Providers--google--ClientId'
    properties: {
      value: ssoGoogleClientId
    }
  }

  resource ssoGoogleClientSecretSecret 'secrets@2023-07-01' = if (!empty(ssoGoogleClientSecret)) {
    name: 'Sso--Providers--google--ClientSecret'
    properties: {
      value: ssoGoogleClientSecret
    }
  }

  resource ssoMicrosoftClientIdSecret 'secrets@2023-07-01' = if (!empty(ssoMicrosoftClientId)) {
    name: 'Sso--Providers--microsoft--ClientId'
    properties: {
      value: ssoMicrosoftClientId
    }
  }

  resource ssoMicrosoftClientSecretSecret 'secrets@2023-07-01' = if (!empty(ssoMicrosoftClientSecret)) {
    name: 'Sso--Providers--microsoft--ClientSecret'
    properties: {
      value: ssoMicrosoftClientSecret
    }
  }
}

output keyVaultId string = keyVault.id
output keyVaultName string = keyVault.name
output keyVaultUri string = keyVault.properties.vaultUri

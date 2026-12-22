targetScope = 'subscription'

// Reference-only template: every resource below uses `existing`, so this
// deployment creates, modifies and deletes nothing. It only reads the existing
// registry's login server so azd knows where to push the image.

// Required by azd; nothing is created from these.
@minLength(1)
@maxLength(64)
param environmentName string

@minLength(1)
param location string

@description('Existing resource group that holds the registry and the container app')
param resourceGroupName string

@description('Existing Azure Container Registry to push images to')
param containerRegistryName string = 'thinkschoolacr2026'

resource rg 'Microsoft.Resources/resourceGroups@2021-04-01' existing = {
  name: resourceGroupName
}

resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: containerRegistryName
  scope: rg
}

output AZURE_CONTAINER_REGISTRY_ENDPOINT string = acr.properties.loginServer

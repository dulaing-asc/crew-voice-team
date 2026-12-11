output "resource_group_name" {
  value = data.azurerm_resource_group.dev.name
}

output "location" {
  value = data.azurerm_resource_group.dev.location
}
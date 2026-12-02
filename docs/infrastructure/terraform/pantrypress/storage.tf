# PantryPress's own storage account (requirements 5.1, architecture 8.3). Entra ID only - no account keys exist to leak.

resource "azurerm_storage_account" "pantrypress" {
  name                            = local.storage_name
  resource_group_name             = azurerm_resource_group.pantrypress.name
  location                        = azurerm_resource_group.pantrypress.location
  account_kind                    = "StorageV2"
  account_tier                    = "Standard"
  account_replication_type        = var.storage_replication
  access_tier                     = "Hot"
  min_tls_version                 = "TLS1_2"
  shared_access_key_enabled       = false
  default_to_oauth_authentication = true
  allow_nested_items_to_be_public = false
  public_network_access           = "Enabled"
  tags                            = local.tags

  # Soft delete and versioning (OPS-008). The management policy below keeps versioning from doubling the bill.
  blob_properties {
    versioning_enabled = true

    delete_retention_policy {
      days = local.env == "prod" ? 30 : 7
    }

    container_delete_retention_policy {
      days = local.env == "prod" ? 30 : 7
    }
  }

  network_rules {
    default_action = local.network_default
    bypass         = ["AzureServices"]
    ip_rules       = local.operator_ips
  }
}

# media-staging holds uploads waiting for their scan (MED-001, PP6.2) and is never served; the lifecycle rule below removes
# anything left there after a week. media-public is private for now as well: it is served "through Front Door only", and that origin and route are
# still open item O-04. Front Door Standard cannot use Private Link, so when O-04 lands the account (or a separate
# public-media account) must admit Front Door - decide that there.
resource "azurerm_storage_container" "pantrypress" {
  for_each = toset(["media-staging", "media-originals", "media-public", "pagedata", "data-protection", "data-protection-gateway"])

  name                  = each.value
  storage_account_id    = azurerm_storage_account.pantrypress.id
  container_access_type = "private"
}

resource "azurerm_storage_management_policy" "pantrypress" {
  storage_account_id = azurerm_storage_account.pantrypress.id

  rule {
    name    = "expire-old-versions"
    enabled = true

    filters {
      blob_types = ["blockBlob"]
    }

    actions {
      version {
        delete_after_days_since_creation = local.env == "prod" ? 30 : 7
      }
    }
  }

  # An upload waits in staging only until its scan moves it to media-originals (PP6.3). One left behind - a save that failed
  # after its file landed, a photo never scanned - is removed after a week (MediaStorage.StagingRetentionDays), along with
  # its versions, so staging never keeps a file for good. A photo whose file is gone when it is scanned is refused.
  rule {
    name    = "expire-staged-uploads"
    enabled = true

    filters {
      blob_types   = ["blockBlob"]
      prefix_match = ["media-staging/"]
    }

    actions {
      base_blob {
        delete_after_days_since_creation_greater_than = 7
      }

      version {
        delete_after_days_since_creation = 7
      }
    }
  }
}

locals {
  # Each app reaches only the containers it works in (PP6.2 narrowed this from the whole account, once private uploads
  # arrived): ApiService writes uploads into staging, the Site API only reads page data, and the Worker - which scans
  # staging into the originals and builds derivatives and page data - keeps the account. The key rings are assigned below.
  blob_container_access = {
    apiservice-media-staging = { app = "apiservice", container = "media-staging", role = "Storage Blob Data Contributor" }
    site-pagedata            = { app = "site", container = "pagedata", role = "Storage Blob Data Reader" }
  }
}

resource "azurerm_role_assignment" "blob_access" {
  for_each = local.blob_container_access

  scope                = azurerm_storage_container.pantrypress[each.value.container].id
  role_definition_name = each.value.role
  principal_id         = azurerm_user_assigned_identity.app[each.value.app].principal_id
}

resource "azurerm_role_assignment" "worker_blob_access" {
  scope                = azurerm_storage_account.pantrypress.id
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = azurerm_user_assigned_identity.app["worker"].principal_id
}

# Two key rings, kept apart (PP1.12). ApiService's protects authenticator keys and signs the links in account email, and
# the Worker shares it because it makes those links (PP1.10b). The gateway's protects its session tickets and
# antiforgery tokens and nothing else: the gateway faces the internet and holds every session's account and stamp, so it
# must never be able to read the ring a password-reset link is signed with.
resource "azurerm_role_assignment" "data_protection_blob" {
  for_each = {
    gateway    = "data-protection-gateway"
    apiservice = "data-protection"
    worker     = "data-protection"
  }

  scope                = azurerm_storage_container.pantrypress[each.value].id
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = azurerm_user_assigned_identity.app[each.key].principal_id
}

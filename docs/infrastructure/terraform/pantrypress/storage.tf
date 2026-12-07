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

  lifecycle {
    # Enabling malware scanning on an account that admits selected networks only adds Defender's StorageDataScanner as a
    # resource instance rule (PP6.3). It is Defender's to keep: Terraform removing it would stop every scan, and every
    # upload would then be refused as not checked.
    ignore_changes = [network_rules[0].private_link_access]
  }
}

locals {
  blob_containers = ["media-staging", "media-originals", "media-normalized", "media-public", "pagedata", "data-protection", "data-protection-gateway"]
}

# media-staging holds uploads waiting for their scan (MED-001, PP6.2) and is never served; the lifecycle rule below removes
# anything left there after a week. media-originals holds what the scan passed, exactly as uploaded (PP6.3), and is never
# served either. media-normalized holds the copy each original is read into (PP6.4): upright, sRGB, with no metadata
# at all, a JPEG or a PNG; what readers are sent is made from it (PP6.5), and it is never served itself. media-public holds
# what readers are sent (PP6.5), under {siteId}/{folder}/{file} where the folder follows from the photo's own bytes, each
# written once with its image type and Cache-Control: public, max-age=31536000, immutable. It is private for now as well: it
# is served "through Front Door only", and that origin and route are still open item O-04. Front Door Standard cannot use
# Private Link, so when O-04 lands the account (or a separate public-media account) must admit Front Door - decide that there.
resource "azurerm_storage_container" "pantrypress" {
  for_each = toset(local.blob_containers)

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
  # Each app reaches only the containers it works in (PP6.2 narrowed ApiService and the Site API; PP6.3 the Worker, once its
  # work was known): ApiService writes uploads into staging and reads one file readers are sent as a photo's preview in the
  # library (PP6.9a, read only), the Site API only reads page data, and the Worker reads and
  # tidies staging, keeps the originals (PP6.3), reads them into their normalized copies (PP6.4), makes from those copies what
# readers are sent (PP6.5), and will write page data (PP7). The key rings are
  # assigned below. No role here can read or write a blob's tags: Storage Blob Data Contributor and Reader have no tag
  # permission, and the blob data owner role is never assigned, so Defender's scan result cannot be written by any app.
  blob_container_access = {
    apiservice-media-staging = { app = "apiservice", container = "media-staging", role = "Storage Blob Data Contributor" }
    apiservice-media-public  = { app = "apiservice", container = "media-public", role = "Storage Blob Data Reader" }
    site-pagedata            = { app = "site", container = "pagedata", role = "Storage Blob Data Reader" }
    worker-media-staging     = { app = "worker", container = "media-staging", role = "Storage Blob Data Contributor" }
    worker-media-originals   = { app = "worker", container = "media-originals", role = "Storage Blob Data Contributor" }
    worker-media-normalized  = { app = "worker", container = "media-normalized", role = "Storage Blob Data Contributor" }
    worker-media-public      = { app = "worker", container = "media-public", role = "Storage Blob Data Contributor" }
    worker-pagedata          = { app = "worker", container = "pagedata", role = "Storage Blob Data Contributor" }
  }
}

resource "azurerm_role_assignment" "blob_access" {
  for_each = local.blob_container_access

  scope                = azurerm_storage_container.pantrypress[each.value.container].id
  role_definition_name = each.value.role
  principal_id         = azurerm_user_assigned_identity.app[each.value.app].principal_id
}

# Malware scanning (MED-001, PSEC-006; PP6.3): Defender for Storage scans every file committed to media-staging and writes its
# result into the file's blob index tags, which the Worker reads. Every other container is excluded, so page data, originals,
# and derivatives are never scanned or billed again; the monthly cap bounds the bill, and past it Defender scans nothing and
# every upload is refused as not checked until the month turns. Defender removes nothing itself (automatedResponse None): a
# refused file is removed by the Worker, and stays recoverable to the operator for the soft-delete window (OPS-008). Results
# go to tags only, so no Event Grid topic is needed. The filters are not in the azurerm provider, so the setting is managed
# whole here, through the REST API's own resource, rather than half by each.
resource "azapi_resource" "malware_scanning" {
  type      = "Microsoft.Security/defenderForStorageSettings@2026-09-01"
  name      = "current"
  parent_id = azurerm_storage_account.pantrypress.id

  body = {
    properties = {
      isEnabled                         = true
      overrideSubscriptionLevelSettings = true
      malwareScanning = {
        onUpload = {
          isEnabled     = true
          capGBPerMonth = 1000
          filters = {
            excludeBlobsWithPrefix = [for container in local.blob_containers : "${container}/" if container != "media-staging"]
          }
        }
        blobScanResultsOptions = "BlobIndexTags"
        automatedResponse      = "None"
      }
      sensitiveDataDiscovery = {
        isEnabled = false
      }
    }
  }
}

# The Worker reads Defender's result from staged files' tags (PP6.3), and that is all this role lets it do: read tags, never
# write them, and nothing else. Scoped to media-staging alone.
resource "azurerm_role_definition" "blob_tag_reader" {
  name        = "PantryPress blob tag reader (${local.storage_name})"
  scope       = azurerm_resource_group.pantrypress.id
  description = "Reads blob index tags (Defender's malware scan result) and nothing else; never writes them (PP6.3)."

  permissions {
    actions      = []
    data_actions = ["Microsoft.Storage/storageAccounts/blobServices/containers/blobs/tags/read"]
  }

  assignable_scopes = [azurerm_resource_group.pantrypress.id]
}

resource "azurerm_role_assignment" "worker_scan_results" {
  scope              = azurerm_storage_container.pantrypress["media-staging"].id
  role_definition_id = azurerm_role_definition.blob_tag_reader.role_definition_resource_id
  principal_id       = azurerm_user_assigned_identity.app["worker"].principal_id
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

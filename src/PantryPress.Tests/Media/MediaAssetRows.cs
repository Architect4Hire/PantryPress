using System.Security.Cryptography;
using System.Text;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Tests.Media;

/// <summary>
/// Photos for the media table's tests (PP6.1), the site left to the save's stamp. Ids are fresh unless given, so two sites
/// can hold the same ids and still be told apart.
/// </summary>
internal static class MediaAssetRows
{
    public static readonly DateTimeOffset Created = new(2026, 12, 1, 9, 0, 0, 123, TimeSpan.Zero);

    /// <summary>
    /// A ready photo of <paramref name="site"/> with every field filled, so one change can break each check alone. The site
    /// only spells its blob's name, as a row written past the entity would; the row's own is stamped.
    /// </summary>
    public static MediaAsset NewReady(SiteId site, MediaAssetId? id = null)
    {
        var asset = NewStaged(id);
        Plant(asset, nameof(MediaAsset.OriginalBlob), MediaAsset.OriginalBlobName(site, asset.Id));
        Plant(asset, nameof(MediaAsset.Status), MediaStatus.Ready);
        Plant(asset, nameof(MediaAsset.Width), 4032);
        Plant(asset, nameof(MediaAsset.Height), 3024);
        (asset.AltText, asset.Caption, asset.Credit) = ("A lemon tart with a slice cut out", "Best the day it is made.", "Photo: Sam");
        (asset.FocalX, asset.FocalY) = (333, 667);
        asset.UpdatedAt = Created.AddMinutes(5);
        return asset;
    }

    /// <summary>A photo of <paramref name="site"/> as far as <paramref name="status"/> (PP6.1a), as the table takes one.</summary>
    public static MediaAsset NewIn(SiteId site, MediaStatus status, MediaAssetId? id = null)
    {
        if (status == MediaStatus.Ready)
        {
            return NewReady(site, id);
        }

        var asset = NewStaged(id);
        Plant(asset, nameof(MediaAsset.Status), status);
        if (status == MediaStatus.Accepted)
        {
            Plant(asset, nameof(MediaAsset.OriginalBlob), MediaAsset.OriginalBlobName(site, asset.Id));
        }

        return asset;
    }

    /// <summary>Sets what only the entity sets, so a row can be made in any state at once.</summary>
    public static void Plant(MediaAsset asset, string property, object? value) =>
        typeof(MediaAsset).GetProperty(property)!.SetValue(asset, value);

    /// <summary>The barest photo the table takes: just uploaded, not scanned, and nothing written about it.</summary>
    public static MediaAsset NewStaged(MediaAssetId? id = null) => new()
    {
        Id = id ?? new MediaAssetId(Guid.NewGuid()),
        FileName = "IMG_0042.jpg",
        Type = MediaType.Jpeg,
        SizeBytes = 2_345_678,
        ContentHash = Hash("lemon tart"),
        CreatedAt = Created,
        UpdatedAt = Created,
    };

    public static byte[] Hash(string content) => SHA256.HashData(Encoding.UTF8.GetBytes(content));
}

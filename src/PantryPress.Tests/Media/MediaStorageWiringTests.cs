using System.Text.RegularExpressions;
using PantryPress.Domain.Modules.Media;

namespace PantryPress.Tests.Media;

// PP6.2 (external.md): blob storage is one provider behind one gateway. Only Media's Gateways/ name the storage SDK, and only
// ApiService registers its client; and the staging container and how long it keeps a file are the same in the code, the
// AppHost that declares it locally, and the Terraform that declares it in Azure, which are kept in step by hand (OPS-001).
public sealed partial class MediaStorageWiringTests
{
    private static readonly string Source = DomainSource.Project.Parent!.FullName;

    // The files allowed to name the storage SDK, and the one package each project may carry for them.
    private static readonly string[] Allowed =
    [
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "AzureBlobMediaStaging.cs"),
        Path.Combine("PantryPress.ApiService", "Program.cs"),
    ];

    private static readonly Dictionary<string, string> Packages = new(StringComparer.OrdinalIgnoreCase)
    {
        [Path.Combine("PantryPress.Domain", "PantryPress.Domain.csproj")] = "Azure.Storage.Blobs",
        [Path.Combine("PantryPress.ApiService", "PantryPress.ApiService.csproj")] = "Aspire.Azure.Storage.Blobs",
    };

    [Fact]
    public void Only_medias_gateway_names_blob_storage()
    {
        var allowed = Allowed.Select(a => Path.Combine(Source, a)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(allowed, a => Assert.True(File.Exists(a), $"{a} is listed for blob storage but is not there."));
        var scanned = 0;

        foreach (var project in new DirectoryInfo(Source).GetDirectories("PantryPress.*").Where(d => d.Name is not ("PantryPress.Tests" or "PantryPress.AppHost")))
        {
            var generated = new[] { Path.Combine(project.FullName, "bin"), Path.Combine(project.FullName, "obj") };
            foreach (var file in project.EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(f => f.Extension is ".cs" or ".csproj")
                .Where(f => !generated.Any(g => f.FullName.StartsWith(g + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))))
            {
                scanned++;
                var text = File.ReadAllText(file.FullName);
                var relative = Path.GetRelativePath(Source, file.FullName);
                if (file.Extension == ".csproj")
                {
                    if (Packages.TryGetValue(relative, out var package))
                    {
                        var reference = $"<PackageReference Include=\"{package}\"";
                        Assert.Contains(reference, text, StringComparison.Ordinal);
                        text = text.Replace(reference, string.Empty, StringComparison.Ordinal);
                    }

                    Assert.DoesNotMatch(StoragePackage(), text);
                }
                else if (!allowed.Contains(file.FullName))
                {
                    Assert.False(StorageCode().IsMatch(text), $"{relative} names blob storage; reach it through a Media gateway.");
                }
            }
        }

        Assert.True(scanned > 100, "The scan found too few source files to be looking in the right place.");
    }

    [Theory]
    [InlineData("using Azure.Storage.Blobs;", true)]
    [InlineData("var client = new BlobServiceClient(connection);", true)]
    [InlineData("BlobContainerClient container", true)]
    [InlineData("builder.AddAzureBlobServiceClient(\"blobs\");", true)]
    [InlineData("using Azure;", true)]
    [InlineData("catch (RequestFailedException failure)", true)]
    [InlineData("options.Retry.Mode = Azure.Core.RetryMode.Exponential;", true)]
    [InlineData("catch (MediaStorageUnavailableException)", false)]
    [InlineData("await staging.StageAsync(site, id, upload, token);", false)]
    [InlineData("MediaAsset.OriginalBlobName(site, id)", false)]
    public void The_scan_sees_blob_storage_and_not_the_gateway(string code, bool storage) =>
        Assert.Equal(storage, StorageCode().IsMatch(code));

    [Fact]
    public void The_apphost_declares_the_staging_container_and_hands_it_to_the_api()
    {
        var appHost = File.ReadAllText(Path.Combine(Source, "PantryPress.AppHost", "AppHost.cs"));

        Assert.Contains($"storage.AddBlobContainer(\"{MediaStorage.StagingContainer}\")", appHost, StringComparison.Ordinal);

        // ApiService alone holds the reference: the public site and the gateway never reach the store.
        Assert.Single(Regex.Matches(appHost, @"\.WithReference\(blobs\)"));
        var api = ProjectDeclaration().Matches(appHost).Single(m => m.Groups["name"].Value == "apiservice").Value;
        Assert.Contains(".WithReference(blobs)", api, StringComparison.Ordinal);
    }

    [Fact]
    public void The_terraform_declares_the_staging_container_private_and_empties_it_after_the_same_week()
    {
        var storage = File.ReadAllText(Path.Combine(Source, "..", "docs", "infrastructure", "terraform", "pantrypress", "storage.tf"));

        var containers = ContainerList().Match(storage);
        Assert.True(containers.Success);
        Assert.Contains($"\"{MediaStorage.StagingContainer}\"", containers.Value, StringComparison.Ordinal);
        Assert.Contains("container_access_type = \"private\"", storage, StringComparison.Ordinal);

        // The account itself: no key to leak, and nothing in it may ever be made public.
        Assert.Contains("shared_access_key_enabled       = false", storage, StringComparison.Ordinal);
        Assert.Contains("allow_nested_items_to_be_public = false", storage, StringComparison.Ordinal);

        // Who reaches staging: ApiService writes it, the Worker (the scan, PP6.3) keeps the account, and the public site
        // reads page data alone - never an unscanned upload.
        var access = AccessMap().Match(storage);
        Assert.True(access.Success, "storage.tf has no per-container access map.");
        Assert.Contains(
            $"{{ app = \"apiservice\", container = \"{MediaStorage.StagingContainer}\", role = \"Storage Blob Data Contributor\" }}",
            access.Value,
            StringComparison.Ordinal);
        Assert.Contains("{ app = \"site\", container = \"pagedata\", role = \"Storage Blob Data Reader\" }", access.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("app = \"site\", container = \"media", access.Value, StringComparison.Ordinal);

        var rule = StagingRule().Match(storage);
        Assert.True(rule.Success, "storage.tf has no lifecycle rule for staged uploads.");
        Assert.Contains($"prefix_match = [\"{MediaStorage.StagingContainer}/\"]", rule.Value, StringComparison.Ordinal);
        Assert.Contains(
            $"delete_after_days_since_creation_greater_than = {MediaStorage.StagingRetentionDays}",
            rule.Value,
            StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\bAzure\.(?:Storage|Core|Identity)\b|\busing Azure(?:\.\w+)*;|\bRequestFailedException\b|\bBlob(?:Service|Container)?Client\b|\bAdd(?:Keyed)?AzureBlob\w*")]
    private static partial Regex StorageCode();

    [GeneratedRegex(@"Include=""[^""]*Azure\.Storage[^""]*""")]
    private static partial Regex StoragePackage();

    [GeneratedRegex(@"for_each = toset\(\[[^\]]*\]\)")]
    private static partial Regex ContainerList();

    [GeneratedRegex(@"name\s+= ""expire-staged-uploads""[\s\S]*?\n  \}")]
    private static partial Regex StagingRule();

    [GeneratedRegex(@"blob_container_access = \{[\s\S]*?\n  \}")]
    private static partial Regex AccessMap();

    [GeneratedRegex(@"AddProject<[^>]+>\(""(?<name>[a-z]+)""\)[\s\S]*?;")]
    private static partial Regex ProjectDeclaration();
}

using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Modules.Media;

namespace PantryPress.Tests.Media;

// PP6.2, PP6.3 (external.md): blob storage is one provider behind Media's gateways. Only those gateways name the storage SDK,
// and only ApiService and the Worker register its client; the containers and how long staging keeps a file are the same in
// the code, the AppHost that declares them locally, and the Terraform that declares them in Azure, which are kept in step by
// hand (OPS-001). Defender's scan result is believed because no PantryPress identity, and no PantryPress code, can write it.
public sealed partial class MediaStorageWiringTests
{
    private static readonly string Source = DomainSource.Project.Parent!.FullName;

    // The files allowed to name the storage SDK, and the one package each project may carry for them.
    private static readonly string[] Allowed =
    [
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "AzureBlobMediaStaging.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "AzureBlobMediaOriginals.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "AzureBlobMediaNormalized.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "AzureBlobMediaPublic.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "WriteOnceBlobContainer.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "DefenderMediaScanVerdicts.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "DevelopmentMediaScanVerdicts.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "BlobReadStream.cs"),
        Path.Combine("PantryPress.Domain", "Modules", "Media", "Gateways", "BlobStoreFailures.cs"),
        Path.Combine("PantryPress.ApiService", "Program.cs"),
        Path.Combine("PantryPress.Worker", "Program.cs"),
    ];

    private static readonly Dictionary<string, string> Packages = new(StringComparer.OrdinalIgnoreCase)
    {
        [Path.Combine("PantryPress.Domain", "PantryPress.Domain.csproj")] = "Azure.Storage.Blobs",
        [Path.Combine("PantryPress.ApiService", "PantryPress.ApiService.csproj")] = "Aspire.Azure.Storage.Blobs",
        [Path.Combine("PantryPress.Worker", "PantryPress.Worker.csproj")] = "Aspire.Azure.Storage.Blobs",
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
    public void The_apphost_declares_every_container_and_hands_the_store_to_the_api_and_the_worker()
    {
        var appHost = File.ReadAllText(Path.Combine(Source, "PantryPress.AppHost", "AppHost.cs"));

        Assert.Contains($"storage.AddBlobContainer(\"{MediaStorage.StagingContainer}\")", appHost, StringComparison.Ordinal);
        Assert.Contains($"storage.AddBlobContainer(\"{MediaStorage.OriginalsContainer}\")", appHost, StringComparison.Ordinal);
        Assert.Contains($"storage.AddBlobContainer(\"{MediaStorage.NormalizedContainer}\")", appHost, StringComparison.Ordinal);
        Assert.Contains($"storage.AddBlobContainer(\"{MediaStorage.PublicContainer}\")", appHost, StringComparison.Ordinal);

        // ApiService (uploads) and the Worker (the scan) hold the reference and wait for it: the public site and the gateway
        // never reach the store.
        Assert.Equal(2, Regex.Matches(appHost, @"\.WithReference\(blobs\)").Count);
        foreach (var name in new[] { "apiservice", "worker" })
        {
            var project = ProjectDeclaration().Matches(appHost).Single(m => m.Groups["name"].Value == name).Value;
            Assert.Contains(".WithReference(blobs)", project, StringComparison.Ordinal);
            Assert.Contains(".WaitFor(blobs)", project, StringComparison.Ordinal);
        }
    }

    // The stand-in scanner is a developer's machine's alone: the Worker registers it only in Development (and the stand-in
    // answers only against the emulator's account), so a deployed Worker reads Defender's result.
    [Fact]
    public void The_worker_uses_the_stand_in_scanner_in_development_alone()
    {
        var program = File.ReadAllText(Path.Combine(Source, "PantryPress.Worker", "Program.cs"));

        Assert.Single(Regex.Matches(program, @"AddMediaScanning\("));
        Assert.Contains(
            "builder.Services.AddMediaScanning(useDevelopmentScanner: builder.Environment.IsDevelopment());",
            program,
            StringComparison.Ordinal);
        Assert.Contains("settings => settings.DisableHealthChecks = true", program, StringComparison.Ordinal);
    }

    // PP6.4: the Worker alone reads photos, so it alone registers the reader - whose registration loads ImageMagick's security
    // policy - and no other host does.
    [Fact]
    public void The_worker_alone_reads_photos()
    {
        var program = File.ReadAllText(Path.Combine(Source, "PantryPress.Worker", "Program.cs"));
        Assert.Single(Regex.Matches(program, @"\bAddMediaNormalizing\(\)"));
        foreach (var host in new[] { "PantryPress.ApiService", "PantryPress.Site", "PantryPress.Gateway", "PantryPress.MigrationService" })
        {
            Assert.DoesNotContain("AddMediaNormalizing", File.ReadAllText(Path.Combine(Source, host, "Program.cs")), StringComparison.Ordinal);
        }
    }

    // PP6.5: the Worker alone makes what readers are sent, so it alone registers that work, and no other host does.
    [Fact]
    public void The_worker_alone_sends_photos_to_readers()
    {
        var program = File.ReadAllText(Path.Combine(Source, "PantryPress.Worker", "Program.cs"));
        Assert.Single(Regex.Matches(program, @"\bAddMediaDerivatives\(\)"));
        foreach (var host in new[] { "PantryPress.ApiService", "PantryPress.Site", "PantryPress.Gateway", "PantryPress.MigrationService" })
        {
            Assert.DoesNotContain("AddMediaDerivatives", File.ReadAllText(Path.Combine(Source, host, "Program.cs")), StringComparison.Ordinal);
        }
    }

    // PP6.7: the Worker alone sweeps what readers are sent, bound from Media:Sweep - so the switch an operator sets is the one it
    // reads - and no other host does.
    [Fact]
    public void The_worker_alone_sweeps_photos_from_its_own_section()
    {
        var program = File.ReadAllText(Path.Combine(Source, "PantryPress.Worker", "Program.cs"));
        Assert.Single(Regex.Matches(program, @"\bAddMediaSweep\(builder\.Configuration\.GetSection\(MediaSweepOptions\.Section\)\)"));
        Assert.Equal("Media:Sweep", MediaSweepOptions.Section);
        foreach (var host in new[] { "PantryPress.ApiService", "PantryPress.Site", "PantryPress.Gateway", "PantryPress.MigrationService" })
        {
            Assert.DoesNotContain("AddMediaSweep", File.ReadAllText(Path.Combine(Source, host, "Program.cs")), StringComparison.Ordinal);
        }
    }

    // ...and setting Media:Sweep:Remove is what turns its dry run off.
    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public void Media_Sweep_Remove_is_the_switch(string? value, bool removes)
    {
        var settings = new Dictionary<string, string?>();
        if (value is not null)
        {
            settings["Media:Sweep:Remove"] = value;
        }

        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddLogging();
        services.AddMediaSweep(configuration.GetSection(MediaSweepOptions.Section));
        using var provider = services.BuildServiceProvider();
        Assert.Equal(removes, provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<MediaSweepOptions>>().Value.Remove);
    }

    // PP6.4 (external.md): the image library is one provider behind one gateway. Only MagickPhotoNormalizer names it, and only
    // the Domain project carries its package, so nothing reaches ImageMagick around the security policy that gateway loads.
    [Fact]
    public void Only_the_photo_reader_names_the_image_library()
    {
        var reader = Path.Combine(Source, "PantryPress.Domain", "Modules", "Media", "Gateways", "MagickPhotoNormalizer.cs");
        Assert.True(File.Exists(reader));
        var domainProject = Path.Combine("PantryPress.Domain", "PantryPress.Domain.csproj");
        var scanned = 0;
        foreach (var project in new DirectoryInfo(Source).GetDirectories("PantryPress.*").Where(d => d.Name != "PantryPress.Tests"))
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
                    Assert.Equal(
                        string.Equals(relative, domainProject, StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                        MagickPackage().Matches(text).Count);
                }
                else if (!string.Equals(file.FullName, reader, StringComparison.OrdinalIgnoreCase))
                {
                    Assert.False(ImageLibrary().IsMatch(text), $"{relative} names the image library; read photos through IPhotoNormalizer.");
                }
            }
        }

        Assert.True(scanned > 100, "The scan found too few source files to be looking in the right place.");
    }

    [Theory]
    [InlineData("using ImageMagick;", true)]
    [InlineData("using ImageMagick.Formats;", true)]
    [InlineData("using var image = new MagickImage(bytes);", true)]
    [InlineData("MagickNET.Initialize(files);", true)]
    [InlineData("await reader.NormalizeAsync(original, type, token);", false)]
    [InlineData("services.TryAddSingleton<IPhotoNormalizer, MagickPhotoNormalizer>();", false)]
    public void The_image_library_scan_sees_the_library_and_not_the_gateway(string code, bool library) =>
        Assert.Equal(library, ImageLibrary().IsMatch(code));

    // Defender's result tag is believed because nothing PantryPress runs can write one (DefenderMediaScanVerdicts): no code
    // sets a blob's tags, on an upload or after it.
    [Fact]
    public void No_code_writes_a_blob_tag()
    {
        var scanned = 0;
        foreach (var project in new DirectoryInfo(Source).GetDirectories("PantryPress.*").Where(d => d.Name != "PantryPress.Tests"))
        {
            var generated = new[] { Path.Combine(project.FullName, "bin"), Path.Combine(project.FullName, "obj") };
            foreach (var file in project.EnumerateFiles("*.cs", SearchOption.AllDirectories)
                .Where(f => !generated.Any(g => f.FullName.StartsWith(g + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))))
            {
                scanned++;
                Assert.False(
                    TagWrite().IsMatch(File.ReadAllText(file.FullName)),
                    $"{Path.GetRelativePath(Source, file.FullName)} writes a blob tag; only Defender may.");
            }
        }

        Assert.True(scanned > 100, "The scan found too few source files to be looking in the right place.");
    }

    [Theory]
    [InlineData("await blob.SetTagsAsync(tags);", true)]
    [InlineData("blob.SetTags(tags);", true)]
    [InlineData("new BlobUploadOptions { Tags = tags }", true)]
    [InlineData("options.Tags = new Dictionary<string, string>();", true)]
    [InlineData("CopySourceTagsMode = BlobCopySourceTagsMode.Copy", true)]
    [InlineData("request.Headers.Add(\"x-ms-tags\", \"a=b\");", true)]
    [InlineData("var tags = (await blob.GetTagsAsync(cancellationToken: token)).Value.Tags;", false)]
    [InlineData("tags.TryGetValue(ResultTag, out var result)", false)]
    public void The_tag_scan_sees_a_write_and_not_a_read(string code, bool write) =>
        Assert.Equal(write, TagWrite().IsMatch(code));

    [Fact]
    public void The_terraform_declares_the_staging_container_private_and_empties_it_after_the_same_week()
    {
        var storage = File.ReadAllText(Path.Combine(Source, "..", "docs", "infrastructure", "terraform", "pantrypress", "storage.tf"));

        var containers = ContainerList().Match(storage);
        Assert.True(containers.Success);
        Assert.Contains($"\"{MediaStorage.StagingContainer}\"", containers.Value, StringComparison.Ordinal);
        Assert.Contains($"\"{MediaStorage.OriginalsContainer}\"", containers.Value, StringComparison.Ordinal);
        Assert.Contains($"\"{MediaStorage.NormalizedContainer}\"", containers.Value, StringComparison.Ordinal);
        Assert.Contains($"\"{MediaStorage.PublicContainer}\"", containers.Value, StringComparison.Ordinal);
        Assert.Contains("for_each = toset(local.blob_containers)", storage, StringComparison.Ordinal);
        Assert.Contains("container_access_type = \"private\"", storage, StringComparison.Ordinal);

        // The account itself: no key to leak, and nothing in it may ever be made public.
        Assert.Contains("shared_access_key_enabled       = false", storage, StringComparison.Ordinal);
        Assert.Contains("allow_nested_items_to_be_public = false", storage, StringComparison.Ordinal);

        // Who reaches staging: ApiService writes it, the Worker (the scan, PP6.3) reads it and keeps the originals, and the
        // public site reads page data alone - never an unscanned upload or an original. No app reaches the whole account.
        var access = AccessMap().Match(storage);
        Assert.True(access.Success, "storage.tf has no per-container access map.");
        Assert.Contains(
            $"{{ app = \"apiservice\", container = \"{MediaStorage.StagingContainer}\", role = \"Storage Blob Data Contributor\" }}",
            access.Value,
            StringComparison.Ordinal);
        foreach (var container in new[]
        {
            MediaStorage.StagingContainer,
            MediaStorage.OriginalsContainer,
            MediaStorage.NormalizedContainer,
            MediaStorage.PublicContainer,
        })
        {
            Assert.Contains(
                $"{{ app = \"worker\", container = \"{container}\", role = \"Storage Blob Data Contributor\" }}",
                access.Value,
                StringComparison.Ordinal);
        }

        Assert.Contains("{ app = \"site\", container = \"pagedata\", role = \"Storage Blob Data Reader\" }", access.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("app = \"site\", container = \"media", access.Value, StringComparison.Ordinal);

        // PP6.9a: ApiService reads what readers are sent, for the library's previews, and writes none of it; it never reaches an
        // original or a normalized copy.
        Assert.Contains(
            $"{{ app = \"apiservice\", container = \"{MediaStorage.PublicContainer}\", role = \"Storage Blob Data Reader\" }}",
            access.Value,
            StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(access.Value, "app = \"apiservice\"").Count);
        Assert.DoesNotContain("scope                = azurerm_storage_account.pantrypress.id", storage, StringComparison.Ordinal);

        var rule = StagingRule().Match(storage);
        Assert.True(rule.Success, "storage.tf has no lifecycle rule for staged uploads.");
        Assert.Contains($"prefix_match = [\"{MediaStorage.StagingContainer}/\"]", rule.Value, StringComparison.Ordinal);
        Assert.Contains(
            $"delete_after_days_since_creation_greater_than = {MediaStorage.StagingRetentionDays}",
            rule.Value,
            StringComparison.Ordinal);
    }

    // PP6.3: Defender scans uploads in staging and nothing else, writes its result into tags, removes nothing itself, and has a
    // cap; and the result is believed because no PantryPress identity can write a tag - the Worker's tag role reads, on
    // staging alone, and no role anywhere in the Terraform writes tags or is Storage Blob Data Owner.
    [Fact]
    public void The_terraform_scans_staging_alone_and_no_app_can_write_the_result()
    {
        var folder = Path.Combine(Source, "..", "docs", "infrastructure", "terraform", "pantrypress");
        var storage = File.ReadAllText(Path.Combine(folder, "storage.tf"));

        var scanning = ScanningSettings().Match(storage);
        Assert.True(scanning.Success, "storage.tf does not enable Defender's malware scanning.");
        foreach (var setting in new[]
        {
            "type      = \"Microsoft.Security/defenderForStorageSettings@2026-09-01\"",
            "parent_id = azurerm_storage_account.pantrypress.id",
            "isEnabled     = true",
            "capGBPerMonth = 1000",
            $"excludeBlobsWithPrefix = [for container in local.blob_containers : \"${{container}}/\" if container != \"{MediaStorage.StagingContainer}\"]",
            "blobScanResultsOptions = \"BlobIndexTags\"",
            "automatedResponse      = \"None\"",
        })
        {
            Assert.Contains(setting, scanning.Value, StringComparison.Ordinal);
        }

        Assert.Contains(
            "data_actions = [\"Microsoft.Storage/storageAccounts/blobServices/containers/blobs/tags/read\"]",
            storage,
            StringComparison.Ordinal);
        Assert.Contains(
            $"scope              = azurerm_storage_container.pantrypress[\"{MediaStorage.StagingContainer}\"].id",
            storage,
            StringComparison.Ordinal);
        var reader = TagReaderAssignment().Match(storage);
        Assert.True(reader.Success, "storage.tf assigns no tag reader.");
        Assert.Contains("principal_id       = azurerm_user_assigned_identity.app[\"worker\"].principal_id", reader.Value, StringComparison.Ordinal);
        Assert.Contains("    actions      = []", storage, StringComparison.Ordinal);

        foreach (var file in Directory.EnumerateFiles(folder, "*.tf", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Storage Blob Data Owner", text, StringComparison.Ordinal);
            Assert.DoesNotContain("tags/write", text, StringComparison.Ordinal);
            Assert.DoesNotContain("blobs/*", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Microsoft.Storage/*", text, StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"\bAzure\.(?:Storage|Core|Identity)\b|\busing Azure(?:\.\w+)*;|\bRequestFailedException\b|\bBlob(?:Service|Container)?Client\b|\bAdd(?:Keyed)?AzureBlob\w*")]
    private static partial Regex StorageCode();

    [GeneratedRegex(@"\bImageMagick\b|\bMagick(?:Image\w*|NET|ReadSettings|Format|Color\w*|\w*Exception)\b")]
    private static partial Regex ImageLibrary();

    [GeneratedRegex(@"Include=""Magick\.NET[^""]*""")]
    private static partial Regex MagickPackage();

    [GeneratedRegex(@"\bSetTags(?:Async)?\b|\bTags\s*=(?!=)|\bCopySourceTags\w*|(?i:x-ms-tags)")]
    private static partial Regex TagWrite();

    [GeneratedRegex(@"resource ""azurerm_role_assignment"" ""worker_scan_results"" \{[\s\S]*?\n\}")]
    private static partial Regex TagReaderAssignment();

    [GeneratedRegex(@"Include=""[^""]*Azure\.Storage[^""]*""")]
    private static partial Regex StoragePackage();

    [GeneratedRegex(@"blob_containers = \[[^\]]*\]")]
    private static partial Regex ContainerList();

    [GeneratedRegex(@"resource ""azapi_resource"" ""malware_scanning"" \{[\s\S]*?\n\}")]
    private static partial Regex ScanningSettings();

    [GeneratedRegex(@"name\s+= ""expire-staged-uploads""[\s\S]*?\n  \}")]
    private static partial Regex StagingRule();

    [GeneratedRegex(@"blob_container_access = \{[\s\S]*?\n  \}")]
    private static partial Regex AccessMap();

    [GeneratedRegex(@"AddProject<[^>]+>\(""(?<name>[a-z]+)""\)[\s\S]*?;")]
    private static partial Regex ProjectDeclaration();
}

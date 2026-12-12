using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Rendering.Business;
using PantryPress.Domain.Modules.Rendering.Contracts;
using PantryPress.Domain.Modules.Rendering.Contracts.PageData;

namespace PantryPress.Tests.Rendering;

// PP7.1 (ARCH-005, ARCH-006): a version of a site's page data is named by what it is built from - the page-data schema, the
// site, its settings, and the published revisions - and the same inputs always name the same version. The golden hashes
// below were worked out apart from this code (SHA-256 of the canonical text, written by hand); they are edited by hand, only
// with a reviewed PageDataSchema.Version bump, and never re-approved in bulk: PP7.2b's bump to 2 (the page-data contracts)
// edited the two below, each recomputed from its text alone.
public sealed class PageDataVersionTests
{
    private static readonly SiteId SiteA = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly SiteId SiteB = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly PostRevisionId RevisionA = new(Guid.Parse("0a0a0a0a-0a0a-0a0a-0a0a-0a0a0a0a0a0a"));
    private static readonly PostRevisionId RevisionB = new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));
    private static readonly PostRevisionId RevisionC = new(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));

    private static readonly SiteSettingsVersion Settings =
        SiteSettingsVersion.FromSettingsHash(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());

    [Fact]
    public void The_canonical_text_and_its_hash_are_pinned()
    {
        var version = new PageDataVersion(SiteA, Settings, [RevisionC, RevisionA, RevisionB]);

        Assert.Equal(
            "pantrypress-page-data-version\n"
            + "schema 2\n"
            + "site 11111111111111111111111111111111\n"
            + "settings 000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f\n"
            + "post-revision 0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a\n"
            + "post-revision bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\n"
            + "post-revision cccccccccccccccccccccccccccccccc\n",
            version.CanonicalText);
        Assert.Equal("54a459a856ec81178ba282389c4c8eb080d16285bb0a0bd382a9078d6f95c38a", version.Id.Value);
        Assert.Equal(Convert.FromHexString(version.Id.Value!), version.Hash.ToArray());
    }

    // A site with nothing published and no theme yet still has a version of its own.
    [Fact]
    public void A_site_with_nothing_published_and_no_settings_is_pinned_too()
    {
        var version = new PageDataVersion(SiteA, SiteSettingsVersion.None, []);

        Assert.Equal(
            "pantrypress-page-data-version\nschema 2\nsite 11111111111111111111111111111111\nsettings none\n",
            version.CanonicalText);
        Assert.Equal("54da5375daef4f9537665d7bb693961a31e005ad637aaf559897bd568d45610d", version.Id.Value);
        Assert.Empty(version.PublishedRevisions);
    }

    [Fact]
    public void The_name_is_the_sha256_of_the_canonical_text_in_utf8()
    {
        var version = new PageDataVersion(SiteB, Settings, [RevisionB]);

        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(version.CanonicalText))),
            version.Id.Value);
    }

    [Fact]
    public void The_same_inputs_in_any_order_name_the_same_version()
    {
        PostRevisionId[] revisions = [RevisionA, RevisionB, RevisionC];
        var expected = new PageDataVersion(SiteA, Settings, revisions).Id;

        foreach (var order in Permutations(revisions))
        {
            var version = new PageDataVersion(SiteA, Settings, order);
            Assert.Equal(expected, version.Id);
            Assert.Equal([RevisionA, RevisionB, RevisionC], version.PublishedRevisions);
        }
    }

    [Fact]
    public void Every_part_moves_the_name()
    {
        var baseline = new PageDataVersion(SiteA, Settings, [RevisionA, RevisionB]);
        var otherSettings = SiteSettingsVersion.FromSettingsHash(new byte[32]);

        PageDataVersion[] changed =
        [
            new(SiteB, Settings, [RevisionA, RevisionB]),
            new(SiteA, SiteSettingsVersion.None, [RevisionA, RevisionB]),
            new(SiteA, otherSettings, [RevisionA, RevisionB]),
            new(SiteA, Settings, [RevisionA]),
            new(SiteA, Settings, [RevisionA, RevisionB, RevisionC]),
            new(SiteA, Settings, [RevisionA, RevisionC]),
            new(SiteA, Settings, []),
        ];

        var names = changed.Select(v => v.Id).Append(baseline.Id).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    // Two sites holding exactly the same - nothing published, no theme - never share a version's name, so a name copied
    // from one site's pointer to another's names nothing there.
    [Fact]
    public void Two_sites_with_the_same_inputs_have_different_versions()
    {
        Assert.NotEqual(
            new PageDataVersion(SiteA, SiteSettingsVersion.None, []).Id,
            new PageDataVersion(SiteB, SiteSettingsVersion.None, []).Id);
        Assert.NotEqual(
            new PageDataVersion(SiteA, Settings, [RevisionA]).Id,
            new PageDataVersion(SiteB, Settings, [RevisionA]).Id);
    }

    // The schema is written from PageDataSchema.Version alone, so a bump moves every site's version at once.
    [Fact]
    public void The_schema_version_is_todays()
    {
        Assert.Equal(2, PageDataSchema.Version);
        Assert.Contains(
            $"\nschema {PageDataSchema.Version}\n",
            new PageDataVersion(SiteA, Settings, [RevisionA]).CanonicalText,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_revision_named_twice_is_a_bug()
    {
        var error = Assert.Throws<ArgumentException>(
            () => new PageDataVersion(SiteA, Settings, [RevisionA, RevisionB, RevisionA]));
        Assert.Equal("publishedRevisions", error.ParamName);
    }

    [Fact]
    public void Empty_ids_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new PageDataVersion(new SiteId(Guid.Empty), Settings, [RevisionA]));
        Assert.Throws<ArgumentException>(
            () => new PageDataVersion(SiteA, Settings, [RevisionA, new PostRevisionId(Guid.Empty)]));
        Assert.Throws<ArgumentNullException>(() => new PageDataVersion(SiteA, Settings, null!));
    }

    [Fact]
    public void Settings_are_content_addressed()
    {
        var bytes = Enumerable.Range(0, 32).Select(i => (byte)(255 - i)).ToArray();

        Assert.True(SiteSettingsVersion.None.IsNone);
        Assert.Equal(SiteSettingsVersion.None, default);
        Assert.Equal("none", SiteSettingsVersion.None.ToString());
        Assert.Equal(SiteSettingsVersion.FromSettingsHash(bytes), SiteSettingsVersion.FromSettingsHash(bytes.ToArray()));
        Assert.False(SiteSettingsVersion.FromSettingsHash(bytes).IsNone);
        Assert.Equal(Convert.ToHexStringLower(bytes), SiteSettingsVersion.FromSettingsHash(bytes).ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => SiteSettingsVersion.FromSettingsHash(new byte[31]));
        Assert.Throws<ArgumentOutOfRangeException>(() => SiteSettingsVersion.FromSettingsHash(new byte[33]));
    }

    [Fact]
    public void A_name_reads_back_only_in_its_own_spelling()
    {
        var name = new PageDataVersion(SiteA, Settings, [RevisionA]).Id;

        Assert.True(PageDataVersionId.TryParse(name.Value, out var read));
        Assert.Equal(name, read);
        Assert.Equal(name.Value, read.ToString());

        string?[] refused =
        [
            null,
            string.Empty,
            name.Value!.ToUpperInvariant(),
            name.Value[..^1],
            name.Value + "0",
            " " + name.Value[1..],
            name.Value[..^1] + "g",
            "sha256:" + name.Value[7..],
            new string('0', PageDataVersionId.Length - 1) + (char)0x0660, // an Arabic-Indic zero, a digit but not hex
        ];

        Assert.All(refused, text =>
        {
            Assert.False(PageDataVersionId.TryParse(text, out var none));
            Assert.Equal(default, none);
        });
        Assert.Null(default(PageDataVersionId).Value);
        Assert.Throws<InvalidOperationException>(() => default(PageDataVersionId).ToString());
    }

    // Nothing in the identity reads the time, chance, the machine, or the current culture, so the same inputs name the
    // same version on every machine and every day.
    [Fact]
    public void Rendering_business_reads_nothing_but_its_inputs()
    {
        var folder = Path.Combine(DomainSource.Modules.FullName, "Rendering", "Business");
        var files = Directory.GetFiles(folder, "*.cs");
        Assert.NotEmpty(files);

        const string Forbidden =
            @"\bDateTime\w*\b|\bIClock\b|\bTimeProvider\b|\bRandom\w*\b|\bNewGuid\b|\bEnvironment\b|\bCurrentCulture\b"
            + @"|\bCurrentUICulture\b";
        foreach (var file in files)
        {
            var code = Regex.Replace(File.ReadAllText(file), @"//.*$", string.Empty, RegexOptions.Multiline);
            var match = Regex.Match(code, Forbidden);
            Assert.False(match.Success, $"{Path.GetFileName(file)} names {match.Value}.");
        }
    }

    private static IEnumerable<PostRevisionId[]> Permutations(PostRevisionId[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (var i = 0; i < items.Length; i++)
        {
            var rest = items.Where((_, j) => j != i).ToArray();
            foreach (var tail in Permutations(rest))
            {
                yield return [items[i], .. tail];
            }
        }
    }
}

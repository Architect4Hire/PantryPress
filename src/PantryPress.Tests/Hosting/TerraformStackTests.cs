using System.Text.RegularExpressions;

namespace PantryPress.Tests.Hosting;

// PP6.10: the Terraform stack is checked here because nothing else runs `terraform validate` on it - no workflow does, and a
// developer's machine needs the CLI - and nothing did: PP6.3 folded the Worker's blob roles into `blob_access` and left
// `time_sleep.rbac_propagation` naming the resource it removed, so every plan of the stack would have failed. These are the
// two checks that slip cost: every resource or data source the stack names is one it declares, and every role an app's
// identity holds is waited out before the apps start.
public sealed partial class TerraformStackTests
{
    private static readonly DirectoryInfo Stack = new(
        Path.Combine(DomainSource.Project.Parent!.Parent!.FullName, "docs", "infrastructure", "terraform", "pantrypress"));

    [Fact]
    public void Every_resource_and_data_source_the_stack_names_is_declared()
    {
        var code = Code();
        var resources = Declared(ResourceDeclaration(), code);
        var data = Declared(DataDeclaration(), code);
        Assert.NotEmpty(resources);

        var undeclared = ResourceReference().Matches(code)
            .Select(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}")
            .Where(name => !resources.Contains(name))
            .Concat(DataReference().Matches(code)
                .Select(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}")
                .Where(name => !data.Contains(name))
                .Select(name => $"data.{name}"))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(undeclared.Count == 0, $"The stack names what it never declares: {string.Join(", ", undeclared)}.");
    }

    [Fact]
    public void Every_role_an_app_holds_is_waited_out_before_the_apps_start()
    {
        var code = Code();
        var held = RoleAssignment().Matches(code)
            .Where(m => m.Groups[2].Value.Contains("azurerm_user_assigned_identity.app[", StringComparison.Ordinal))
            .Select(m => $"azurerm_role_assignment.{m.Groups[1].Value}")
            .ToList();
        Assert.NotEmpty(held);
        Assert.Contains("azurerm_role_assignment.worker_scan_results", held);

        var wait = PropagationWait().Match(code);
        Assert.True(wait.Success, "The stack has no time_sleep.rbac_propagation for the apps to wait on.");
        var waited = WaitedFor().Matches(wait.Groups[1].Value).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

        var unwaited = held.Where(role => !waited.Contains(role)).ToList();
        Assert.True(
            unwaited.Count == 0,
            $"The apps start without waiting for these roles to be honored: {string.Join(", ", unwaited)}.");
    }

    // Every .tf file of the stack, with whole-line comments removed so a comment that mentions a resource names nothing.
    private static string Code()
    {
        var files = Stack.GetFiles("*.tf");
        Assert.NotEmpty(files);
        return string.Join(
            '\n',
            files.SelectMany(f => File.ReadAllLines(f.FullName))
                .Where(line => !line.TrimStart().StartsWith('#') && !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }

    private static HashSet<string> Declared(Regex declaration, string code) =>
        declaration.Matches(code).Select(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}").ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"^\s*resource\s+""(\w+)""\s+""(\w+)""", RegexOptions.Multiline)]
    private static partial Regex ResourceDeclaration();

    [GeneratedRegex(@"^\s*data\s+""(\w+)""\s+""(\w+)""", RegexOptions.Multiline)]
    private static partial Regex DataDeclaration();

    // A resource of one of the stack's four providers, named as `type.name` outside a declaration; `data.` and attribute
    // chains are passed over because the type must not follow a dot or a word character.
    [GeneratedRegex(@"(?<![\w.""])((?:azurerm|azapi|random|time)_\w+)\.(\w+)")]
    private static partial Regex ResourceReference();

    [GeneratedRegex(@"(?<![\w.])data\.(\w+)\.(\w+)")]
    private static partial Regex DataReference();

    [GeneratedRegex(@"resource ""azurerm_role_assignment"" ""(\w+)"" \{([\s\S]*?)\n\}")]
    private static partial Regex RoleAssignment();

    [GeneratedRegex(@"resource ""time_sleep"" ""rbac_propagation"" \{[\s\S]*?depends_on = \[([\s\S]*?)\]")]
    private static partial Regex PropagationWait();

    [GeneratedRegex(@"azurerm_role_assignment\.\w+")]
    private static partial Regex WaitedFor();
}

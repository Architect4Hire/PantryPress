using System.Text;
using PantryPress.ContractTypes;

// Writes the public site's page-data TypeScript (PP7.2b). Run from anywhere in the repository: `npm run generate:page-data` in
// src/web, or `dotnet run --project src/PantryPress.ContractTypes`.
var root = new DirectoryInfo(Directory.GetCurrentDirectory());
while (root is not null && !File.Exists(Path.Combine(root.FullName, "PantryPress.slnx")))
{
    root = root.Parent;
}

if (root is null)
{
    Console.Error.WriteLine("Run this inside the PantryPress repository: no PantryPress.slnx was found above the current folder.");
    return 1;
}

var folder = Path.Combine(root.FullName, PageDataTypeScript.Folder);
Directory.CreateDirectory(folder);
foreach (var (name, text) in PageDataTypeScript.Files())
{
    var path = Path.Combine(folder, name);
    File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    Console.WriteLine($"Wrote {Path.GetRelativePath(root.FullName, path)}");
}

return 0;

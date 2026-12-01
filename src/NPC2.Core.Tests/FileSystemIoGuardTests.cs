using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class FileSystemIoGuardTests
{
    private static readonly HashSet<string> BannedTypes = new(StringComparer.Ordinal)
    {
        "File", "Directory", "FileInfo", "DirectoryInfo", "FileStream",
    };

    [Fact]
    public void FileSystemIoGoesThroughTheFileAccessHelpers()
    {
        string src = Path.Combine(FindRepoRoot(), "src");
        List<string> violations = new();
        foreach (string project in new[] { "NPC2.Core", "NPC2.Gui", "NPC2.Cli" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(src, project), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(src, file).Replace('\\', '/');
                if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal)
                    || relative == "NPC2.Core/Services/CaseInsensitivePath.cs"
                    || relative == "NPC2.Core/Services/ModFolderScan.cs"
                    || relative.StartsWith("NPC2.Core/Services/FileAccess/", StringComparison.Ordinal))
                {
                    continue;
                }

                SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
                HashSet<string> names = new(BannedTypes, StringComparer.Ordinal);
                foreach (UsingDirectiveSyntax alias in root.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(u => u.Alias != null))
                {
                    if (BannedTypes.Contains(LastName(alias.Name!)))
                    {
                        names.Add(alias.Alias!.Name.Identifier.Text);
                    }
                }

                foreach (UsingDirectiveSyntax staticUsing in root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                             .Where(u => !u.StaticKeyword.IsKind(SyntaxKind.None) && LastName(u.Name!) is "File" or "Directory"))
                {
                    violations.Add($"{relative}:{staticUsing.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {staticUsing}");
                }

                foreach (SyntaxNode node in root.DescendantNodes())
                {
                    bool banned = node switch
                    {
                        MemberAccessExpressionSyntax { Expression: var receiver } member
                            => IsStaticIoMember(names, LastName(receiver), member.Name.Identifier.Text),
                        ObjectCreationExpressionSyntax creation => names.Contains(LastName(creation.Type)),
                        _ => false,
                    };
                    if (banned)
                    {
                        int line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                        violations.Add($"{relative}:{line}: {node.ToString().Split('\n')[0].Trim()}");
                    }
                }
            }
        }

        violations.Should().BeEmpty("file system access goes through AppFiles, OutputFiles, UserRoots, ResolvedFiles or CaseInsensitivePath");
    }

    private static readonly HashSet<string> FileMethods = StaticMethodNames(typeof(File));

    private static readonly HashSet<string> DirectoryMethods = StaticMethodNames(typeof(Directory));

    private static HashSet<string> StaticMethodNames(Type type)
        => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Select(m => m.Name).ToHashSet(StringComparer.Ordinal);

    private static bool IsStaticIoMember(HashSet<string> names, string receiver, string member)
        => names.Contains(receiver) && receiver is not ("FileInfo" or "DirectoryInfo" or "FileStream")
           && (FileMethods.Contains(member) && receiver != "Directory" || DirectoryMethods.Contains(member) && receiver != "File");

    private static string LastName(SyntaxNode node) => node switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        QualifiedNameSyntax q => q.Right.Identifier.Text,
        AliasQualifiedNameSyntax a => a.Name.Identifier.Text,
        IdentifierNameSyntax i => i.Identifier.Text,
        GenericNameSyntax g => g.Identifier.Text,
        _ => string.Empty,
    };

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NPC2.slnx")))
        {
            dir = dir.Parent;
        }

        return (dir ?? throw new InvalidOperationException("NPC2.slnx not found above the test binaries.")).FullName;
    }
}

#:package Microsoft.CodeAnalysis.CSharp@5.0.0
#:property ManagePackageVersionsCentrally=false
#:property TreatWarningsAsErrors=false
#:property PublishAot=false

// Precise code index for Ryzhuk Assistant (IMP-INDEX).
// Usage (from anywhere inside the repo): dotnet run scripts/code-index.cs [repoRoot]
// Parses every *.cs under src/ and tests/ syntactically with Roslyn (no compilation) and writes
//   .index/symbols.tsv : kind, name, container, file, start, end, signature
//   .index/files.tsv   : file, lines, bytes, types
// start/end are 1-based line numbers; the span includes attributes and the doc/comment block
// directly above the declaration, and ends at the closing brace or semicolon.
// Parsing defines DEBUG and TRACE so members under `#if DEBUG` / `#if TRACE` are indexed; members guarded by any
// other symbol (e.g. `#if WINDOWS`) are inactive text and are NOT indexed (known limit).
// This file is a standalone file-based app: it is not part of the solution and not built by verify.ps1.

using System.Diagnostics;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

var stopwatch = Stopwatch.StartNew();
var root = ResolveRoot(args.Length > 0 ? args[0] : Directory.GetCurrentDirectory());
var files = new List<string>();
foreach (var top in new[] { "src", "tests" })
{
    var dir = Path.Combine(root, top);
    if (!Directory.Exists(dir))
    {
        continue;
    }

    foreach (var path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
    {
        var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
        if (rel.Split('/').Any(static s => s is "bin" or "obj"))
        {
            continue;
        }

        files.Add(rel);
    }
}

files.Sort(StringComparer.Ordinal);

var results = new FileResult[files.Count];
Parallel.For(0, files.Count, i => results[i] = IndexFile(root, files[i]));

var outDir = Path.Combine(root, ".index");
Directory.CreateDirectory(outDir);
var utf8 = new UTF8Encoding(false);

var symbols = new StringBuilder("kind\tname\tcontainer\tfile\tstart\tend\tsignature\n");
var fileRows = new StringBuilder("file\tlines\tbytes\ttypes\n");
var rowCount = 0;
foreach (var result in results)
{
    foreach (var row in result.Rows.OrderBy(static r => r.Start).ThenByDescending(static r => r.End)
                 .ThenBy(static r => r.Container, StringComparer.Ordinal).ThenBy(static r => r.Name, StringComparer.Ordinal)
                 .ThenBy(static r => r.Kind, StringComparer.Ordinal))
    {
        symbols.Append(row.Kind).Append('\t').Append(row.Name).Append('\t').Append(row.Container).Append('\t')
            .Append(result.File).Append('\t').Append(row.Start).Append('\t').Append(row.End).Append('\t')
            .Append(row.Signature).Append('\n');
        rowCount++;
    }

    fileRows.Append(result.File).Append('\t').Append(result.Lines).Append('\t').Append(result.Bytes).Append('\t')
        .Append(string.Join(',', result.TopLevelTypes)).Append('\n');
}

WriteAtomic(Path.Combine(outDir, "symbols.tsv"), symbols.ToString(), utf8);
WriteAtomic(Path.Combine(outDir, "files.tsv"), fileRows.ToString(), utf8);

Console.WriteLine($"code-index: {rowCount} symbols in {files.Count} files -> .index/ ({stopwatch.Elapsed.TotalSeconds:F1}s)");
return 0;

static void WriteAtomic(string path, string content, Encoding encoding)
{
    var temp = $"{path}.tmp.{Environment.ProcessId}.{Guid.NewGuid():N}";
    try
    {
        File.WriteAllText(temp, content, encoding);
        File.Move(temp, path, overwrite: true);
    }
    finally
    {
        if (File.Exists(temp))
        {
            File.Delete(temp);
        }
    }
}

static string ResolveRoot(string start)
{
    var dir = new DirectoryInfo(Path.GetFullPath(start));
    for (var d = dir; d is not null; d = d.Parent)
    {
        if (Directory.Exists(Path.Combine(d.FullName, "src")) && Directory.Exists(Path.Combine(d.FullName, "tests"))
            && File.Exists(Path.Combine(d.FullName, "Directory.Build.props")))
        {
            return d.FullName;
        }
    }

    throw new InvalidOperationException($"Repository root (src/, tests/, Directory.Build.props) not found above '{start}'.");
}

static FileResult IndexFile(string root, string rel)
{
    var full = Path.Combine(root, rel);
    var bytes = File.ReadAllBytes(full);
    var text = SourceText.From(File.ReadAllText(full));
    var tree = CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithPreprocessorSymbols("DEBUG", "TRACE"), path: rel);
    var rootNode = tree.GetCompilationUnitRoot();
    var rows = new List<Row>();
    var topTypes = new List<string>();
    Walk(rootNode.Members, text, rows, topTypes, topLevel: true);
    return new FileResult(rel, text.Lines.Count, bytes.Length, topTypes, rows);
}

static void Walk(SyntaxList<MemberDeclarationSyntax> members, SourceText text, List<Row> rows, List<string> topTypes,
    bool topLevel)
{
    foreach (var member in members)
    {
        switch (member)
        {
            case BaseNamespaceDeclarationSyntax ns:
                Walk(ns.Members, text, rows, topTypes, topLevel);
                break;
            case BaseTypeDeclarationSyntax type:
                var typeName = type.Identifier.ValueText;
                rows.Add(MakeRow(TypeKind(type), typeName, type, type.AttributeLists, text, TypeSignatureEnd(type)));
                if (topLevel)
                {
                    topTypes.Add(typeName);
                }

                if (type is TypeDeclarationSyntax td)
                {
                    Walk(td.Members, text, rows, topTypes, topLevel: false);
                }

                break;
            case DelegateDeclarationSyntax del:
                rows.Add(MakeRow("delegate", del.Identifier.ValueText, del, del.AttributeLists, text, del.Span.End));
                if (topLevel)
                {
                    topTypes.Add(del.Identifier.ValueText);
                }

                break;
            case MethodDeclarationSyntax m:
                rows.Add(MakeRow(IsTest(m) ? "test" : "method", m.Identifier.ValueText, m, m.AttributeLists, text,
                    HeaderEnd(m, m.Body, m.ExpressionBody, m.SemicolonToken)));
                break;
            case ConstructorDeclarationSyntax c:
                rows.Add(MakeRow("ctor", c.Identifier.ValueText, c, c.AttributeLists, text,
                    HeaderEnd(c, c.Body, c.ExpressionBody, c.SemicolonToken)));
                break;
            case DestructorDeclarationSyntax d:
                rows.Add(MakeRow("dtor", d.Identifier.ValueText, d, d.AttributeLists, text,
                    HeaderEnd(d, d.Body, d.ExpressionBody, d.SemicolonToken)));
                break;
            case OperatorDeclarationSyntax o:
                rows.Add(MakeRow("operator", "operator " + o.OperatorToken.ValueText, o, o.AttributeLists, text,
                    HeaderEnd(o, o.Body, o.ExpressionBody, o.SemicolonToken)));
                break;
            case ConversionOperatorDeclarationSyntax co:
                rows.Add(MakeRow("operator", co.ImplicitOrExplicitKeyword.ValueText + " operator " + co.Type, co,
                    co.AttributeLists, text, HeaderEnd(co, co.Body, co.ExpressionBody, co.SemicolonToken)));
                break;
            case PropertyDeclarationSyntax p:
                rows.Add(MakeRow("property", p.Identifier.ValueText, p, p.AttributeLists, text,
                    PropertySignatureEnd(p), AccessorSuffix(p.AccessorList)));
                break;
            case IndexerDeclarationSyntax ix:
                rows.Add(MakeRow("indexer", "this[]", ix, ix.AttributeLists, text,
                    ix.AccessorList?.SpanStart ?? ix.ExpressionBody?.SpanStart ?? ix.Span.End, AccessorSuffix(ix.AccessorList)));
                break;
            case FieldDeclarationSyntax f:
                foreach (var v in f.Declaration.Variables)
                {
                    rows.Add(MakeRow("field", v.Identifier.ValueText, f, f.AttributeLists, text,
                        v.Initializer?.SpanStart ?? f.Declaration.Span.End,
                        signature: $"{f.Modifiers} {f.Declaration.Type} {v.Identifier.ValueText}"));
                }

                break;
            case EventFieldDeclarationSyntax ef:
                foreach (var v in ef.Declaration.Variables)
                {
                    rows.Add(MakeRow("event", v.Identifier.ValueText, ef, ef.AttributeLists, text,
                        ef.Declaration.Span.End));
                }

                break;
            case EventDeclarationSyntax ed:
                rows.Add(MakeRow("event", ed.Identifier.ValueText, ed, ed.AttributeLists, text,
                    ed.AccessorList?.SpanStart ?? ed.Span.End));
                break;
        }
    }
}

static string ChainOf(MemberDeclarationSyntax member)
{
    var names = new List<string>();
    for (SyntaxNode? n = member; n is not null; n = n.Parent)
    {
        if (n is BaseTypeDeclarationSyntax t)
        {
            names.Add(t.Identifier.ValueText);
        }
    }

    names.Reverse();
    return string.Join('.', names);
}

static string TypeKind(BaseTypeDeclarationSyntax type) => type switch
{
    RecordDeclarationSyntax => "record",
    ClassDeclarationSyntax => "class",
    StructDeclarationSyntax => "struct",
    InterfaceDeclarationSyntax => "interface",
    EnumDeclarationSyntax => "enum",
    _ => "type",
};

static bool IsTest(MethodDeclarationSyntax m)
{
    foreach (var list in m.AttributeLists)
    {
        foreach (var attr in list.Attributes)
        {
            var name = attr.Name switch
            {
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                SimpleNameSyntax s => s.Identifier.ValueText,
                _ => attr.Name.ToString(),
            };
            if (name.EndsWith("Fact", StringComparison.Ordinal) || name.EndsWith("FactAttribute", StringComparison.Ordinal)
                || name.EndsWith("Theory", StringComparison.Ordinal) || name.EndsWith("TheoryAttribute", StringComparison.Ordinal))
            {
                return true;
            }
        }
    }

    return false;
}

static int TypeSignatureEnd(BaseTypeDeclarationSyntax type) => type switch
{
    TypeDeclarationSyntax t when t.OpenBraceToken.RawKind != 0 => t.OpenBraceToken.SpanStart,
    _ when type.OpenBraceToken.RawKind != 0 => type.OpenBraceToken.SpanStart,
    _ => type.Span.End,
};

static int HeaderEnd(SyntaxNode node, BlockSyntax? body, ArrowExpressionClauseSyntax? expr, SyntaxToken semicolon)
{
    if (body is not null)
    {
        return body.SpanStart;
    }

    if (expr is not null)
    {
        return expr.SpanStart;
    }

    return semicolon.RawKind != 0 ? semicolon.SpanStart : node.Span.End;
}

static int PropertySignatureEnd(PropertyDeclarationSyntax p)
{
    if (p.AccessorList is not null)
    {
        return p.AccessorList.SpanStart;
    }

    if (p.ExpressionBody is not null)
    {
        return p.ExpressionBody.SpanStart;
    }

    return p.Span.End;
}

static string AccessorSuffix(AccessorListSyntax? list)
{
    if (list is null)
    {
        return string.Empty;
    }

    var parts = list.Accessors.Select(static a => (a.Modifiers.Count > 0 ? a.Modifiers + " " : string.Empty) + a.Keyword.ValueText + ";");
    return " { " + string.Join(' ', parts) + " }";
}

static Row MakeRow(string kind, string name, MemberDeclarationSyntax node, SyntaxList<AttributeListSyntax> attributes,
    SourceText text, int headerEnd, string suffix = "", string? signature = null)
{
    // Container: the dotted type chain for members of a type, the namespace for namespace-level types.
    var container = node.Parent switch
    {
        BaseTypeDeclarationSyntax parent => ChainOf(parent),
        BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
        _ => string.Empty,
    };

    var startLine = text.Lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
    var firstLine = IncludeLeadingComments(node, text, startLine);
    var endLine = text.Lines.GetLineFromPosition(Math.Max(node.SpanStart, node.Span.End - 1)).LineNumber + 1;
    var declStart = attributes.Count > 0 ? attributes[^1].GetLastToken().GetNextToken().SpanStart : node.SpanStart;
    var built = signature is null
        ? BuildSignature(text, declStart, Math.Max(declStart, headerEnd), suffix)
        : NormalizeSignature(signature, suffix);
    return new Row(kind, name, container, firstLine, endLine, built);
}

// Extends the start upwards over the contiguous block of comment / doc-comment lines directly above the declaration.
static int IncludeLeadingComments(SyntaxNode node, SourceText text, int startLine)
{
    var current = startLine;
    var leading = node.GetFirstToken().LeadingTrivia;
    for (var i = leading.Count - 1; i >= 0; i--)
    {
        var trivia = leading[i];
        switch (trivia.Kind())
        {
            case SyntaxKind.WhitespaceTrivia:
            case SyntaxKind.EndOfLineTrivia:
                continue;
            case SyntaxKind.SingleLineCommentTrivia:
            case SyntaxKind.MultiLineCommentTrivia:
            case SyntaxKind.SingleLineDocumentationCommentTrivia:
            case SyntaxKind.MultiLineDocumentationCommentTrivia:
                var span = trivia.Span;
                var first = text.Lines.GetLineFromPosition(span.Start).LineNumber + 1;
                var last = text.Lines.GetLineFromPosition(Math.Max(span.Start, span.End - 1)).LineNumber + 1;
                if (last < current - 1)
                {
                    return current; // blank line between the comment and the declaration: detached comment
                }

                current = Math.Min(current, first);
                continue;
            default:
                return current; // preprocessor directive etc.: stop
        }
    }

    return current;
}

static string BuildSignature(SourceText text, int start, int end, string suffix) =>
    NormalizeSignature(text.ToString(TextSpan.FromBounds(start, end)), suffix);

static string NormalizeSignature(string raw, string suffix = "")
{
    var sb = new StringBuilder(raw.Length);
    var space = false;
    foreach (var ch in raw)
    {
        if (char.IsWhiteSpace(ch))
        {
            space = sb.Length > 0;
            continue;
        }

        if (space)
        {
            sb.Append(' ');
            space = false;
        }

        sb.Append(ch);
    }

    sb.Append(suffix);
    var signature = sb.ToString().Trim();
    return signature.Length <= 160 ? signature : signature[..157] + "...";
}

internal sealed record Row(string Kind, string Name, string Container, int Start, int End, string Signature);

internal sealed record FileResult(string File, int Lines, int Bytes, List<string> TopLevelTypes, List<Row> Rows);

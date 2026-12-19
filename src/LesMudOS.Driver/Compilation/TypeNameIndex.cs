using LesMudOS.Api;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LesMudOS.Driver.Compilation;

/// <summary>
/// The type names declared by the mudlib's own source files, for the MudlibTypeNames efun (docs/DRIVER_API.md, "Administration").
///
/// A name is the identifier of every type that is not nested in another type: a class, struct, interface, enum, record or delegate
/// declared at the top of a file or in a namespace (block or file-scoped), read by the C# parser itself, so comments, strings,
/// character literals, verbatim and raw strings, <c>\uXXXX</c> escapes and <c>@</c> prefixes are what the compiler makes of them.
/// Those are the names that the whole-mudlib build needs to be unique; a nested type cannot clash in it.
///
/// Each file is parsed once and kept by its path, size and modification time; a file changed in the last two seconds is never
/// kept, so that a rewrite inside the file system's timestamp granularity cannot leave a stale answer. Every scan lists the tree
/// again, so a file added or removed is seen at once.
///
/// It fails closed: a .cs file that cannot be read, is over the size limit or does not parse ends the scan with a
/// <see cref="MudlibIndexException"/> that names it. Nothing is skipped silently except what the mudlib's own listing hides
/// (dot-names, symbolic links, bin and obj at the root) and the directories the caller names.
/// </summary>
internal sealed class TypeNameIndex
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    private readonly string _root;
    private readonly long _maxFileBytes;
    private Dictionary<string, Entry> _cache = new(StringComparer.Ordinal);

    private sealed record Entry(long Size, DateTime Modified, string[] Names);

    public TypeNameIndex(string mudlibRoot, long maxFileBytes)
    {
        _root = Path.GetFullPath(mudlibRoot).TrimEnd(Path.DirectorySeparatorChar);
        _maxFileBytes = maxFileBytes;
    }

    /// <summary>
    /// Type name to the mudlib path (without ".cs") of the first file that declares it, walking the tree as GetDir lists it:
    /// sub-directories first, then files, each in ordinal name order. <paramref name="skip"/> holds clean mudlib paths of
    /// directories left out ("/wiz", "/domains/x"); "/" may not be one of them.
    /// </summary>
    public Dictionary<string, string> Scan(IReadOnlyCollection<string> skip)
    {
        if (skip.Contains("/")) throw new MudRuntimeException("MudlibTypeNames: the whole mudlib cannot be skipped");
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var next = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var now = DateTime.UtcNow;

        void Walk(string fullDir, string mudDir)
        {
            var directory = new DirectoryInfo(fullDir);
            DirectoryInfo[] dirs;
            FileInfo[] files;
            try
            {
                dirs = directory.GetDirectories();
                files = directory.GetFiles();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Info($"type index: cannot list {fullDir}: {e.GetType().Name}");
                throw new MudlibIndexException(mudDir == "" ? "/" : mudDir, "the directory cannot be listed");
            }
            foreach (var d in dirs.Where(d => !d.Name.StartsWith('.') && !(mudDir == "" && d.Name is "bin" or "obj")).OrderBy(d => d.Name, StringComparer.Ordinal))
            {
                var mudPath = mudDir + "/" + d.Name;
                if (d.LinkTarget != null || skip.Contains(mudPath)) continue;
                Walk(d.FullName, mudPath);
            }
            foreach (var f in files.Where(f => !f.Name.StartsWith('.') && f.Name.EndsWith(".cs", StringComparison.Ordinal)).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                if (f.LinkTarget != null) continue;
                var mudPath = mudDir + "/" + f.Name;
                var program = mudPath[..^3];
                var names = NamesOf(f, mudPath, now, next);
                foreach (var name in names) owners.TryAdd(name, program);
            }
        }

        Walk(_root, "");
        _cache = next;
        return owners;
    }

    private string[] NamesOf(FileInfo file, string mudPath, DateTime now, Dictionary<string, Entry> next)
    {
        long size;
        DateTime modified;
        try
        {
            file.Refresh();
            size = file.Length;
            modified = file.LastWriteTimeUtc;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info($"type index: cannot stat {file.FullName}: {e.GetType().Name}");
            throw new MudlibIndexException(mudPath, "the file cannot be read");
        }
        if (size > _maxFileBytes) throw new MudlibIndexException(mudPath, $"the file is too large to read ({size} bytes; the limit is {_maxFileBytes})");
        if (_cache.TryGetValue(mudPath, out var cached) && cached.Size == size && cached.Modified == modified)
        {
            next[mudPath] = cached;
            return cached.Names;
        }

        string text;
        try { text = File.ReadAllText(file.FullName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info($"type index: cannot read {file.FullName}: {e.GetType().Name}");
            throw new MudlibIndexException(mudPath, "the file cannot be read");
        }
        var names = new List<string>();
        try
        {
            var root = CSharpSyntaxTree.ParseText(text, ParseOptions).GetCompilationUnitRoot();
            var error = root.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            if (error != null)
            {
                var line = error.Location.GetLineSpan().StartLinePosition.Line + 1;
                throw new MudlibIndexException(mudPath, $"the file does not parse (line {line}: {error.Id})");
            }
            Collect(root.Members, names);
        }
        catch (Exception e) when (e is not MudlibIndexException)
        {
            Log.Info($"type index: cannot parse {mudPath}: {e.GetType().Name}");
            throw new MudlibIndexException(mudPath, "the file could not be parsed");
        }
        var result = names.ToArray();
        // A file written in the last moments may be written again within the timestamp's granularity at the same size: not kept.
        if (now - modified > Settle) next[mudPath] = new Entry(size, modified, result);
        return result;
    }

    /// <summary>The types declared among these members, and in the namespaces among them; never a type nested in a type.</summary>
    private static void Collect(SyntaxList<MemberDeclarationSyntax> members, List<string> names)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax ns: Collect(ns.Members, names); break;
                case BaseTypeDeclarationSyntax type: names.Add(type.Identifier.ValueText); break; // class, struct, interface, enum, record
                case DelegateDeclarationSyntax del: names.Add(del.Identifier.ValueText); break;
            }
        }
    }
}

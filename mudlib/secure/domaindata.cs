/// <summary>
/// Domain data (docs/BUILDING.md, "Keeping data"): a small keyed store of strings for each domain, that belongs to the area and not to any
/// one character (an all-time score list), saved by this daemon in its own save file, /secure/domaindata, as the other daemons save theirs.
/// Domain code gets no file access: it calls Set, Query and Keys, and the domain is the caller's (PreviousObject(), never an argument): an
/// object whose program is under /domains/&lt;name&gt;/ reads and writes the store of &lt;name&gt; and no other.
///
/// Sandbox space is refused both ways (docs/SANDBOX.md): a restricted execution (a wizard's code anywhere on the call stack) and any caller
/// with a sandbox domain get nothing and change nothing, so nothing from a workshop survives here or reaches what players share.
/// The engine's own code (/std, /secure) may read any domain's store; the `domaindata` command of a level 10 wizard lists and clears it.
///
/// Limits, each refusing the write (false) with nothing changed: a key is 1 to 48 of a-z, 0-9, '.', '_' and '-'; a value at most
/// MaxValue characters; at most MaxKeys keys per domain; at most MaxTotal characters in the whole file. Every accepted change is saved at
/// once, as the other daemons save (the driver writes a temporary file and renames it, so a crash leaves the old file or the new one).
/// Blueprint only.
/// </summary>
public class DomainData : MudObject
{
    private const string SaveFile = "/secure/domaindata";
    public const int MaxKey = 48;
    public const int MaxValue = 4000;
    public const int MaxKeys = 32;
    public const int MaxTotal = 1_000_000;

    /// <summary>Domain name to its keys and values.</summary>
    [Saved] private Dictionary<string, Dictionary<string, string>> data = new();

    private bool persistent = true;

    public override void Create()
    {
        if (Self.IsClone) return;
        try { RestoreObject(SaveFile); }
        catch (MudRuntimeException) { persistent = false; }
    }

    /// <summary>False if the save file could not be read or written: then nothing kept here survives a restart.</summary>
    public bool QueryPersistent() => persistent;

    /// <summary>The domain the calling object belongs to ("town" for /domains/town/...), or null: not a domain's real object, or sandbox space.</summary>
    private string? CallerDomain()
    {
        var caller = PreviousObject();
        if (Self.IsClone || caller == null || !caller.IsAlive || RestrictedCaller() != null || caller.Domain != "" || FromSandboxSpace(caller)) return null;
        var path = caller.ProgramPath;
        if (!path.StartsWith("/domains/") || path.Contains("..")) return null;
        var rest = path.Substring("/domains/".Length);
        var slash = rest.IndexOf('/');
        return slash <= 0 ? null : rest.Substring(0, slash);
    }

    /// <summary>
    /// True if the caller stands in sandbox space or is carried by a character in the workshop, or the command being run is such a
    /// character's: a real thing used in a workshop acts for it, and what it does there must not last (docs/SANDBOX.md).
    /// </summary>
    private bool FromSandboxSpace(ObjectRef caller)
    {
        static bool Marked(ObjectRef ob) => ob.IsClone && ob.Domain == "" && ob.ProgramPath == "/std/player"
                                            && (ob.Call<bool>("QueryInWorkshop") || ob.Call<bool>("QueryLeavingWorkshop"));
        for (var e = caller; e != null; e = Environment(e))
            if (e.Domain != "" || Marked(e)) return true;
        return ThisPlayer() is { } actor && Marked(actor);
    }

    /// <summary>True if the caller is the engine's own code (/std, /secure), real and with no sandbox code on the stack.</summary>
    private bool EngineCaller()
    {
        var caller = PreviousObject();
        return !Self.IsClone && caller != null && caller.IsAlive && RestrictedCaller() == null && caller.Domain == ""
               && (caller.ProgramPath.StartsWith("/std/") || caller.ProgramPath.StartsWith("/secure/"));
    }

    private static bool KeyOk(string? key)
        => key != null && key.Length >= 1 && key.Length <= MaxKey && key.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-');

    private int Total() => data.Sum(d => d.Key.Length + d.Value.Sum(kv => kv.Key.Length + kv.Value.Length));

    private bool Save()
    {
        if (!persistent) return false;
        try { SaveObject(SaveFile); return true; }
        catch (MudRuntimeException) { persistent = false; return false; }
    }

    /// <summary>Keep a string under a key of the calling domain's store; an empty value removes the key. False, with nothing changed, if refused.</summary>
    public bool Set(string key, string value)
    {
        var domain = CallerDomain();
        if (domain == null || !KeyOk(key) || value == null || value.Length > MaxValue) return false;
        data.TryGetValue(domain, out var store);
        if (value == "")
        {
            if (store == null || !store.Remove(key)) return true;
            if (store.Count == 0) data.Remove(domain);
            Save();
            return true;
        }
        var old = store != null && store.TryGetValue(key, out var was) ? was : null;
        if (old == null && store != null && store.Count >= MaxKeys) return false;
        var grows = value.Length - (old?.Length ?? -key.Length) + (store == null ? domain.Length : 0);
        if (Total() + grows > MaxTotal) return false;
        if (store == null) data[domain] = store = new Dictionary<string, string>();
        store[key] = value;
        Save();
        return true;
    }

    /// <summary>The string under a key of the calling domain's store, or null.</summary>
    public string? Query(string key)
        => CallerDomain() is { } domain && data.TryGetValue(domain, out var store) && store.TryGetValue(key ?? "", out var value) ? value : null;

    /// <summary>The keys of the calling domain's store, sorted; empty for a caller that has none or may have none.</summary>
    public List<string> Keys()
        => CallerDomain() is { } domain && data.TryGetValue(domain, out var store) ? store.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList() : new List<string>();

    /// <summary>For the engine's own code: the domains that keep data, sorted.</summary>
    public List<string> QueryDomains() => EngineCaller() ? data.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList() : new List<string>();

    /// <summary>For the engine's own code: a copy of one domain's store, or null.</summary>
    public Dictionary<string, string>? QueryDomainStore(string domain)
        => EngineCaller() && data.TryGetValue(domain ?? "", out var store) ? new Dictionary<string, string>(store) : null;

    /// <summary>
    /// The domaindata command's clearing: one key of a domain, or all of them (key ""). Only a level 10 wizard's own body, for the command
    /// they are typing. Returns how many keys went, or -1 if refused.
    /// </summary>
    public int Clear(string domain, string key)
    {
        var caller = PreviousObject();
        if (!EngineCaller() || caller == null || !caller.IsClone || caller.ProgramPath != "/std/player" || ThisPlayer() != caller) return -1;
        if (LoadObject("/secure/wizlist").Call<int>("QueryLevel", caller.Call<string>("QueryName") ?? "") < 10) return -1;
        if (!data.TryGetValue(domain ?? "", out var store)) return 0;
        int gone;
        if (key == "") { gone = store.Count; data.Remove(domain!); }
        else
        {
            gone = store.Remove(key ?? "") ? 1 : 0;
            if (store.Count == 0) data.Remove(domain!);
        }
        if (gone > 0) Save();
        return gone;
    }
}

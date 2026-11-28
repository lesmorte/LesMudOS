/// <summary>
/// The engine's one way to the world's settings (docs/GAMES.md, "The world configuration"): QueryConfig() is the world's /world/config if
/// there is one that loads, else /std/world with its neutral defaults. Every engine file that needs a world setting asks here:
///     LoadObject("/secure/world").Call&lt;ObjectRef&gt;("QueryConfig")!.Call&lt;string&gt;("QueryStartRoom")
/// A world that fails to compile is logged once per attempt and the defaults are used, so the game still boots and a wizard can fix it.
/// Blueprint only; it holds nothing and saves nothing. Its functions only read, and are named so (Query, Has: docs/SANDBOX.md section 3),
/// so that code a wizard's sandbox runs (a quest line heard in a workshop, a death there) may reach the settings too.
/// </summary>
public class WorldSettings : MudObject
{
    public const string ConfigPath = "/world/config";
    private const string Defaults = "/std/world";

    public ObjectRef QueryConfig()
    {
        try { return LoadObject(ConfigPath); }
        catch (MudRuntimeException) { return LoadObject(Defaults); }
    }

    /// <summary>True when the world supplies its own configuration (false: the engine runs on the defaults).</summary>
    public bool HasConfig()
    {
        try { LoadObject(ConfigPath); return true; }
        catch (MudRuntimeException) { return false; }
    }
}

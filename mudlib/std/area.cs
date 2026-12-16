/// <summary>
/// The data of one area: its name and the region it belongs to, and the ranges and generators of its wandering creatures. A file called area.cs in an area's directory
/// inherits this class and sets the two names once; every room in that directory belongs to the area, and through it to
/// the region, without repeating the names (docs/WORLD.md). `score` shows them.
/// </summary>
public abstract class Area : MudObject
{
    /// <summary>"The Village of Vincent's Hollow".</summary>
    protected string AreaName = "";
    /// <summary>"Greenvale".</summary>
    protected string RegionName = "";

    /// <summary>
    /// The level band of the area's rooms: ground meant for characters of level BandLow to BandHigh (0 for none). A room that calls
    /// its own DangerBand keeps that instead. Entering a band whose low end is two or more above your level warns you once.
    /// </summary>
    protected int BandLow;
    protected int BandHigh;

    /// <summary>What the ground of this area is like, for clients that draw a map (GMCP): outdoors, indoors, underground, road or water. A room can say otherwise with its own Terrain. Default outdoors.</summary>
    protected string Terrain = "";

    public string QueryTerrain() => Terrain;

    public int QueryBandLow() => BandLow;

    public int QueryBandHigh() => BandHigh;

    /// <summary>A sealed area's rooms are never given away by what people know: no place is generated for them (docs/BUILDING.md, "What people know").</summary>
    protected bool Sealed;

    public bool QuerySealed() => Sealed;

    public string QueryAreaName() => AreaName;

    public string QueryRegionName() => RegionName;

    // ---- Ranges and generators (docs/BUILDING.md, "Wandering creatures, ranges and generators") ----

    private sealed class RangeDef { public string Name = ""; public List<string> Patterns = new(); public List<string> Except = new(); public int Crowd = 3; }

    private readonly List<RangeDef> ranges = new();

    /// <summary>
    /// The generators of this area: one small file each (inherit /std/generator), listed here so that one place says what lives in the area.
    /// The population register reads the list when a player first walks into a room of the area.
    /// </summary>
    protected List<string> Generators = new();

    /// <summary>
    /// A range: a named set of rooms creatures may wander in. patterns: room paths, comma-separated; a path ending in "*" is every room whose
    /// path starts so. except: paths or patterns left out. crowd: the most wanderers one room of the range may hold (default 3). Known
    /// everywhere as this area's directory and the name ("/domains/example/wood:meadow"); in this area the name alone is enough.
    /// </summary>
    protected void DefineRange(string name, string patterns, string[]? except = null, int crowd = 3)
    {
        name = (name ?? "").Trim().ToLowerInvariant();
        if (name == "" || name.Contains(':') || ranges.Any(r => r.Name == name)) return;
        ranges.Add(new RangeDef
        {
            Name = name,
            Patterns = Split(patterns),
            Except = (except ?? Array.Empty<string>()).SelectMany(Split).ToList(),
            Crowd = Math.Clamp(crowd, 1, 20),
        });
    }

    private static List<string> Split(string text) => (text ?? "").Split(',').Select(s => s.Trim()).Where(s => s != "").ToList();

    /// <summary>The ranges, each as name, patterns (comma-separated), exceptions (comma-separated) and crowd.</summary>
    public List<List<string>> QueryRanges() => ranges.Select(r => new List<string> { r.Name, string.Join(",", r.Patterns), string.Join(",", r.Except), r.Crowd.ToString() }).ToList();

    public List<string> QueryGenerators() => Generators.Select(g => g.Trim()).Where(g => g != "").Distinct().ToList();
}

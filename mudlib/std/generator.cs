/// <summary>
/// A spawn generator (docs/BUILDING.md, "Wandering creatures, ranges and generators"): one small file that keeps a population of creatures
/// alive in a range of its area: which kinds, how many, how soon a dead one is replaced, where a new one may appear, and the pace at which
/// they wander. It is never cloned and never put in a room; its area's area.cs lists it (Generators.Add), and the population register
/// (/secure/population) reads it and does the work, only while a player is in the range.
///
///   Range = "wood";                                   a range of this area, or a full name "/domains/x/y:name"
///   Population = 6;                                   how many it keeps alive, 1 to 50
///   RespawnSeconds = 420;                             a dead one's replacement is due this long after the death, give or take a quarter (30 or more)
///   Make("/domains/x/mob/wolf", weight: 5);           a kind it makes, its weight against the others, the most of it alive at once (0: no limit)
///   SpawnIn("/domains/x/y/thicket", ...);             the rooms a new one may appear in (default: the single rooms the range names)
///   Wander(60, 120);                                  the pace of what it makes; Wander(0, 0) keeps them still
///   MaxSteps = 4;                                     a leash: never more than this many steps from where it appeared
///   FullAtStart = false;                              begin empty and fill at the respawn rate
///   ArriveInSight = "{name} comes out of the trees."; if every SpawnIn room has a player, one may appear in front of them with this line
///
/// Creatures of a generator that replaces faster than a room's reset (300 seconds) can never carry a hidden class's summons: the register
/// sets that itself. Override Made, Died and Cleared to react (a horn in the distance, a quest's count); an error in one is logged and stops nothing.
/// </summary>
public abstract class Generator : MudObject
{
    private const string Register = "/secure/population";

    protected string Range = "";
    protected int Population;
    protected int RespawnSeconds = 300;
    protected int MaxSteps;
    protected bool FullAtStart = true;
    protected string ArriveInSight = "";

    private readonly List<(string Path, int Weight, int Max)> kinds = new();
    private readonly List<string> spawnIn = new();
    private int paceMin = -1, paceMax = -1, pacePercent = 100;

    /// <summary>A kind this generator makes: its weight against the other kinds, and the most of it alive at once (0: no limit).</summary>
    protected void Make(string path, int weight = 1, int max = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || kinds.Count >= 20) return;
        kinds.Add((path.Trim(), Math.Clamp(weight, 1, 1000), Math.Max(0, max)));
    }

    /// <summary>The rooms a new creature may appear in.</summary>
    protected void SpawnIn(params string[] rooms)
    {
        foreach (var room in rooms ?? Array.Empty<string>())
            if (!string.IsNullOrWhiteSpace(room) && !spawnIn.Contains(room.Trim()) && spawnIn.Count < 50) spawnIn.Add(room.Trim());
    }

    /// <summary>The pace of what it makes: a step every min to max seconds, with this chance at each turn. Wander(0, 0) keeps them still.</summary>
    protected void Wander(int minSeconds, int maxSeconds, int percent = 100)
    {
        paceMin = Math.Max(0, minSeconds);
        paceMax = Math.Max(paceMin, maxSeconds);
        pacePercent = Math.Clamp(percent, 1, 100);
    }

    public string QueryRange() => Range;
    public int QueryPopulation() => Population;
    public int QueryRespawnSeconds() => RespawnSeconds;
    public int QueryMaxSteps() => MaxSteps;
    public bool QueryFullAtStart() => FullAtStart;
    public string QueryArriveInSight() => ArriveInSight;

    /// <summary>The kinds: path, weight, max.</summary>
    public List<List<string>> QueryKinds() => kinds.Select(k => new List<string> { k.Path, k.Weight.ToString(), k.Max.ToString() }).ToList();

    public List<string> QuerySpawnIn() => new(spawnIn);

    /// <summary>The pace it sets: min, max and percent; min -1 means the creature's own.</summary>
    public List<int> QueryWander() => new() { paceMin, paceMax, pacePercent };

    /// <summary>A new creature of this generator has appeared in a room.</summary>
    protected virtual void Made(ObjectRef creature, ObjectRef room) { }

    /// <summary>One of its creatures has died; killer may be null.</summary>
    protected virtual void Died(ObjectRef creature, ObjectRef? killer) { }

    /// <summary>Its last living creature was killed by a player.</summary>
    protected virtual void Cleared(ObjectRef killer) { }

    private bool FromRegister()
    {
        var caller = PreviousObject();
        return caller != null && !caller.IsClone && caller.ProgramPath == Register;
    }

    /// <summary>The register tells the file what happened: "made", "died" or "cleared". Only the register may.</summary>
    public void Happened(string what, ObjectRef? creature, ObjectRef? other)
    {
        if (!FromRegister()) return;
        switch (what)
        {
            case "made" when creature != null && other != null: Made(creature, other); break;
            case "died" when creature != null: Died(creature, other); break;
            case "cleared" when other != null: Cleared(other); break;
        }
    }
}

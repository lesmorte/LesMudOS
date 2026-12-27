/// <summary>
/// The settings a world gives the engine (docs/GAMES.md, "The world configuration"). A game supplies ONE object, /world/config, that
/// inherits this class and sets in its Create() the fields it wants to change; the engine reads them through /secure/world, never from
/// here directly. Without a /world/config the engine runs on these defaults, which name no world: a new player starts in the Void.
///
/// Only a level 10 wizard can change /world (it is outside /domains and /wiz). Everything here is plain data or text: nothing is
/// called back into the world except the guidepost object, if the world names one.
/// </summary>
public class World : MudObject
{
    /// <summary>The game's name, in the first line a connection sees: "Welcome to {GameName}."</summary>
    protected string GameName = "a LesMudOS world";
    /// <summary>The world's own name, in the Chronicle's titles, the calling prompt and the default text of history ("the course of {WorldName} changed").</summary>
    protected string WorldName = "the world";

    /// <summary>Where a new character, and anyone whose room is gone, comes into the world.</summary>
    protected string StartRoom = "/std/void";
    /// <summary>Where a dead character wakes. "" = the start room.</summary>
    protected string RespawnRoom = "";
    /// <summary>What a dead character is told on waking there ({lost} is the healer's fee in gold).</summary>
    protected string RespawnText = "You wake, bruised but alive. Recovering costs you {lost} gold. Your belongings lie on your corpse in {room}.\n";
    /// <summary>The Void's way out (where objects wait while their room is rebuilt). "" = the start room.</summary>
    protected string VoidExit = "";
    /// <summary>Rooms and objects of the world loaded at boot, after the engine's own daemons.</summary>
    protected List<string> Preload = new();

    /// <summary>
    /// The object that holds the words that send a new character to their first work (help start, the hint under "You have no quests.", the
    /// line after the first look): it answers Welcome(), Hint() and Help() with text. "" = none: the engine then says nothing of the kind.
    /// </summary>
    protected string Guidepost = "";

    /// <summary>The Chronicle's hall of the greatest names.</summary>
    protected string HallName = "Hall of Legends";
    /// <summary>The Chronicle's calendar: twelve months of thirty days, then YearEnd of five days (six in a year with a real 29 February).</summary>
    private static readonly string[] DefaultMonths = { "the First Month", "the Second Month", "the Third Month", "the Fourth Month", "the Fifth Month", "the Sixth Month",
                                  "the Seventh Month", "the Eighth Month", "the Ninth Month", "the Tenth Month", "the Eleventh Month", "the Twelfth Month" };
    protected string[] Months = (string[])DefaultMonths.Clone();
    /// <summary>The days at the end of the year, after the twelve months ("the 2nd Day of {YearEnd}").</summary>
    protected string YearEnd = "the Turning";

    /// <summary>The title Renown gives at each of its nine tiers (the first is never given).</summary>
    private static readonly string[] DefaultRenownTitles = { "", "Local Hero", "Wanderer", "Champion", "Defender of the Realm", "Voice of the People", "Hero of the Realm", "Living Legend", "The Mythic" };
    protected string[] RenownTitles = (string[])DefaultRenownTitles.Clone();
    /// <summary>One sentence for each Renown tier, on the score sheet.</summary>
    private static readonly string[] DefaultRenownSentences =
    {
        "A stranger here.", "Known by sight to the folk nearby.", "Recognized throughout the neighbourhood.", "Acclaimed across the land.",
        "Renowned on every road.", "Famous in every tavern.", "A hero of the realm, and the songs say so.", "A living legend.", "A name the whole world tells its children.",
    };
    protected string[] RenownSentences = (string[])DefaultRenownSentences.Clone();

    /// <summary>What a character is told when lost property (the contents of a corpse at a shutdown) is handed back.</summary>
    protected string LostPropertyText = "Someone kept your belongings safe for you, and hands them back.\n";

    /// <summary>The world's own paragraph of "help ranks": where the trainers are. "" = none.</summary>
    protected string HelpRanks = "";
    /// <summary>The world's own line at the end of "help light": who sells light. "" = none.</summary>
    protected string HelpLight = "";

    /// <summary>Quests given before the quest journal was kept: quest id to the path of its giver. Old saves only.</summary>
    protected Dictionary<string, string> LegacyQuestGivers = new();

    /// <summary>
    /// The text file a wizard's workroom (/wiz/&lt;name&gt;/workroom.cs) is made from, once, when it does not exist (docs/BUILDING.md, "Your
    /// workroom"). In it $NAME$ is the wizard's name, $HOME$ their home directory and $OUT$ the start room. The engine's own is neutral.
    /// </summary>
    protected string WorkroomTemplate = DefaultWorkroomTemplate;
    private const string DefaultWorkroomTemplate = "/std/workroom_template.txt";

    /// <summary>
    /// The path of a program of the world (in a trusted tree) that is told of every piece of crafting as it is finished and may put its maker's mark on it: the crafting
    /// daemon calls CraftMark(who, recipe id, quality, how many), and a name in answer is written on each thing made that does not stack ("Made by Ann."). "" = nobody
    /// is told and nothing is marked. docs/BUILDING.md, "A maker's mark".
    /// </summary>
    protected string CraftMarks = "";

    // ---- Levels (docs/GAMES.md, "A world's own levels") ----

    /// <summary>Experience in all to reach levels 2 to 10 (nine numbers, rising), for a world that sets its own. Empty: the engine's table. Past level 10 the engine's power law through the level 10 number stays.</summary>
    protected int[] XpTable = new int[0];
    /// <summary>The version of XpTable. A character saves the version their experience was last reckoned under; when the world's is higher and PreviousXpTable is given, their experience is rescaled once at login.</summary>
    protected int XpTableVersion = 1;
    /// <summary>The table that XpTable replaced (nine numbers), used only for the one rescale. Empty: nobody is rescaled.</summary>
    protected int[] PreviousXpTable = new int[0];
    /// <summary>What a rescaled character is told, once.</summary>
    protected string XpRescaleText = "The reckoning of experience has changed; you stand where you stood.\n";
    /// <summary>What reaching a level does to Vitality: "full" (the maximum) or "next_half" (half the new maximum rounded up if below it, else the maximum). Once an award.</summary>
    protected string LevelHeal = "full";

    /// <summary>
    /// What a player is told, under a fork's two options, when one is chosen and has to be typed twice ("{name}" is the option's name): the world's own price
    /// of the choice. Empty: a plain reminder that only one of the two can be had.
    /// </summary>
    protected string ForkCostText = "";

    /// <summary>
    /// Experience for discoveries: an event type of the catalogue with xp=N pays it to each credited character, once for each subject, but never more
    /// than this share of what their present level costs (0.05: a twentieth). 0: events pay no experience.
    /// </summary>
    protected double DiscoveryXpShare = 0;

    private static int[] ValidTable(int[] table)
    {
        if (table == null || table.Length != 9 || table[0] <= 0) return new int[0];
        for (var i = 1; i < 9; i++) if (table[i] <= table[i - 1]) return new int[0];
        return (int[])table.Clone();
    }

    public int[] QueryXpTable() => ValidTable(XpTable);
    public int QueryXpTableVersion() => Math.Max(1, XpTableVersion);
    public int[] QueryPreviousXpTable() => ValidTable(PreviousXpTable);
    public string QueryXpRescaleText() => XpRescaleText.EndsWith("\n") ? XpRescaleText : XpRescaleText + "\n";
    public string QueryForkCostText(string name) => (ForkCostText == "" ? "You may take only one of the two" : ForkCostText).Replace("{name}", name ?? "");
    public string QueryLevelHeal() => LevelHeal == "next_half" ? "next_half" : "full";

    public double QueryDiscoveryXpShare() => DiscoveryXpShare > 0 ? Math.Min(1.0, DiscoveryXpShare) : 0;

    public string QueryGameName() => GameName;
    public string QueryWorldName() => WorldName;
    public string QueryStartRoom() => StartRoom;
    public string QueryRespawnRoom() => RespawnRoom == "" ? StartRoom : RespawnRoom;
    public string QueryRespawnText() => RespawnText;
    public string QueryVoidExit() => VoidExit == "" ? StartRoom : VoidExit;
    public List<string> QueryPreload() => new(Preload);
    public string QueryGuidepost() => Guidepost;
    public string QueryHallName() => HallName;
    public string[] QueryMonths() => Months.Length == 12 ? (string[])Months.Clone() : (string[])DefaultMonths.Clone();
    public string QueryYearEnd() => YearEnd;
    public string[] QueryRenownTitles() => RenownTitles.Length == 9 ? (string[])RenownTitles.Clone() : (string[])DefaultRenownTitles.Clone();
    public string[] QueryRenownSentences() => RenownSentences.Length == 9 ? (string[])RenownSentences.Clone() : (string[])DefaultRenownSentences.Clone();
    public string QueryLostPropertyText() => LostPropertyText;
    public string QueryHelpRanks() => HelpRanks;
    public string QueryHelpLight() => HelpLight;
    public Dictionary<string, string> QueryLegacyQuestGivers() => new(LegacyQuestGivers);
    public string QueryCraftMarks() => CraftMarks;
    public string QueryWorkroomTemplate() => WorkroomTemplate == "" ? DefaultWorkroomTemplate : WorkroomTemplate;
}

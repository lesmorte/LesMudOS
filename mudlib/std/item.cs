// @inherit /std/thing

/// <summary>
/// A portable object. Set Value (gold), QuestItem and ReadText in Create() as needed.
///
/// Every item also carries instance state, saved with it wherever it is kept (a character's inventory, the lost-property
/// store): a quality (0 Poor to 5 Legendary, default Common), a quantity (default 1; only stackable items have more) and a
/// few named string properties for later systems. Set Stackable = true in Create() for a material that stacks; Plural
/// overrides the plural name. See docs/BUILDING.md, "Quality and stacks".
/// </summary>
public class Item : Thing
{
    /// <summary>Worth in gold of one item of Common quality. Quality multiplies it (QueryValue). Shopkeepers pay half; 0 means they will not buy it.</summary>
    protected int Value;
    /// <summary>Quest items cannot be sold or given away.</summary>
    protected bool QuestItem;
    /// <summary>
    /// A bound item stays with its holder (docs/specs/hidden-classes.md section 5.6): it cannot be dropped or given, a death leaves it on
    /// the character, and it is also a quest item so no shop takes it. BoundLine is what the holder is told when they try.
    /// </summary>
    protected bool Bound;
    protected string BoundLine = "";
    /// <summary>
    /// The kinds of goods this is, as merchants with a trade name them (Shopkeeper.DealsIn): "gem", "fish". Empty (the default): what
    /// its type says ("weapon", "armor", "food" ...), else "misc". A file that sets it replaces its type's answer.
    /// </summary>
    protected List<string> GoodsKinds = new();
    /// <summary>No merchant buys it, whatever it is worth: it passes only from player to player.</summary>
    protected bool NoMerchant;
    /// <summary>Merchants buy it but never put it on their second-hand shelf: a one-of-a-kind thing each character is meant to earn.</summary>
    protected bool NoResale;
    /// <summary>If set, "read <thing>" shows this text.</summary>
    protected string? ReadText;
    /// <summary>A magical property, in words, that Magical Lore and Appraise reveal ("raises maximum Vitality by 5"). Empty for none.</summary>
    protected string Magic = "";
    /// <summary>A stackable item is one object with a quantity. Two stacks of the same file and quality merge when they come to rest together.</summary>
    protected bool Stackable;
    /// <summary>The plural name, used for a quantity above one ("3 wolf skins"). Default: the short description without its article, plus "s".</summary>
    protected string? Plural;
    /// <summary>What the item adds to its wearer's attributes while equipped ("grace" 2 is +2 Grace). No existing item has any.</summary>
    protected Dictionary<string, int> AttributeBonus = new();
    /// <summary>
    /// What the item adds to a derived statistic while equipped, in the statistic's own unit ("crit" 5 is +5% Critical Chance).
    /// Keys as Living.QueryStat: physical_power, precision, evasion, crit, spell_power, healing_power, mental_resistance,
    /// physical_resistance, carry_capacity, gathering, crafting.
    /// </summary>
    protected Dictionary<string, double> StatBonus = new();

    /// <summary>
    /// A perishable item (docs/BUILDING.md, "Perishable items"): the seconds it keeps from the moment it is made; 0 (default) never spoils.
    /// The time it spoils is written into the item's own property "spoils" (Unix seconds) when it is made, and saved with it, so it
    /// counts in real time, logged in or not, through a logout, a restart, a shop and a stack.
    /// </summary>
    protected int SpoilSeconds;
    /// <summary>How long a spoiled item lasts before it rots away entirely. Default a day.</summary>
    protected int SpoiledAfterSeconds = 86400;

    /// <summary>
    /// Armour and weapons by calling (docs/BUILDING.md, "Restricting a piece by calling"): the callings (ids such as "mage") that
    /// may wear or wield this piece. Empty means the weight category alone decides, as before. An advanced class counts as the
    /// calling it grew from.
    /// </summary>
    protected List<string> WornBy = new();
    /// <summary>The callings (ids) that may not wear or wield this piece. Combined with WornBy, both rules apply.</summary>
    protected List<string> NotWornBy = new();

    private string standingFaction = "", standingTier = "";

    /// <summary>
    /// Only those who stand at this tier ("trusted") or better with a faction may wield, wear or use it (docs/BUILDING.md, "Factions and standing"). What is
    /// already worn stays on if the standing falls, until it is taken off.
    /// </summary>
    protected void RequireStanding(string faction, string tier) { standingFaction = faction ?? ""; standingTier = tier ?? ""; }

    /// <summary>Does this character stand well enough to use it? True for a thing that asks nothing.</summary>
    public bool QueryAllowsStanding(ObjectRef who)
    {
        if (standingFaction == "") return true;
        try { return who != null && who.IsAlive && LoadObject("/secure/factions").Call<bool>("AtLeast", who.Call<string>("QueryName") ?? "", standingFaction, standingTier); }
        catch (MudRuntimeException) { return false; }
    }

    // "Trusted with the Anvil Company", as the one who is reading may be told it.
    private string StandingWords()
    {
        if (standingFaction == "") return "";
        try { return LoadObject("/secure/factions").Call<string>("RequirementText", ThisPlayer()?.Call<string>("QueryName") ?? "", standingFaction, standingTier) ?? ""; }
        catch (MudRuntimeException) { return ""; }
    }

    public List<string> QueryWornBy() => new(WornBy);

    public List<string> QueryNotWornBy() => new(NotWornBy);

    /// <summary>True if a character with these calling and class ids may wear or wield the piece as far as the calling rule goes.</summary>
    public bool QueryAllowsCalling(List<string> ids)
    {
        ids ??= new List<string>();
        if (WornBy.Count > 0 && !WornBy.Any(w => ids.Contains(w))) return false;
        return !NotWornBy.Any(n => ids.Contains(n));
    }

    private static string CallingWords(List<string> ids)
    {
        var names = ids.Select(i => Cap(i) + "s").ToList();
        return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];
    }

    /// <summary>The restriction in words, for look, appraise and the refusal of wear: "Only Mages and Priests can wear it." Empty for a piece nobody's calling bars.</summary>
    public string QueryCallingNote()
    {
        var verb = QuerySlot() == "weapon" ? "wield" : "wear";
        var parts = new List<string>();
        if (WornBy.Count > 0) parts.Add($"Only {CallingWords(WornBy)} can {verb} it.");
        if (NotWornBy.Count > 0) parts.Add($"{CallingWords(NotWornBy)} cannot {verb} it.");
        if (StandingWords() is { Length: > 0 } standing) parts.Add($"It is for those who are {standing}.");
        return string.Join(" ", parts);
    }

    /// <summary>The restriction in a few words, for a shop's list: "Mages and Priests only", "not for Mages". Empty if none.</summary>
    public string QueryCallingTag()
    {
        var parts = new List<string>();
        if (WornBy.Count > 0) parts.Add($"{CallingWords(WornBy)} only");
        if (NotWornBy.Count > 0) parts.Add($"not for {CallingWords(NotWornBy)}");
        if (StandingWords() is { Length: > 0 } standing) parts.Add(standing);
        return string.Join("; ", parts);
    }

    /// <summary>The item's bonus to an attribute while equipped (a type may let its quality add to it: a caster's staff does).</summary>
    public virtual int QueryAttributeBonus(string name) => AttributeBonus.TryGetValue(name ?? "", out var value) ? value : 0;

    /// <summary>The item's bonus to a derived statistic while equipped.</summary>
    public double QueryStatBonus(string key) => StatBonus.TryGetValue(key ?? "", out var value) ? value : 0;

    // ---- Quality: the one table ----

    public const int Poor = 0, Common = 1, Fine = 2, Excellent = 3, Masterwork = 4, Legendary = 5;

    /// <summary>The quality tiers in order, as the words players see and type.</summary>
    private static readonly string[] FrozenQualityNames = { "poor", "common", "fine", "excellent", "masterwork", "legendary" };
    /// <summary>A copy: the table itself cannot be changed from outside (docs/SANDBOX.md).</summary>
    public static string[] QualityNames => (string[])FrozenQualityNames.Clone();

    /// <summary>What each quality multiplies the base value by.</summary>
    private static readonly double[] FrozenQualityMultipliers = { 0.5, 1.0, 1.5, 2.5, 4.0, 8.0 };
    /// <summary>A copy: the table itself cannot be changed from outside (docs/SANDBOX.md).</summary>
    public static double[] QualityMultipliers => (double[])FrozenQualityMultipliers.Clone();

    // What quality does for something worn or wielded, one step per tier (Poor to Legendary). It never touches to hit or the armor value.
    // docs/BUILDING.md, "Quality on weapons and armor".
    private static readonly int[] WeaponMinSteps = { 0, 0, 0, 1, 1, 2 };
    private static readonly int[] WeaponMaxSteps = { -1, 0, 1, 1, 2, 2 };
    private static readonly int[] ArmorVitalitySteps = { 0, 0, 1, 2, 3, 3 };
    private static readonly int[] StaffAttributeSteps = { 0, 0, 0, 1, 2, 2 };

    /// <summary>
    /// Does this piece's quality change what it does when it is worn or wielded? True by default. A piece whose numbers are set by hand at a quality of its own
    /// says false in Create(); its worth still follows its quality.
    /// </summary>
    protected bool QualityCounts = true;

    /// <summary>What this item's quality adds to a weapon's least damage.</summary>
    protected int QualityDamageMin() => QualityCounts ? WeaponMinSteps[quality] : 0;
    /// <summary>What this item's quality adds to a weapon's most damage.</summary>
    protected int QualityDamageMax() => QualityCounts ? WeaponMaxSteps[quality] : 0;
    /// <summary>What this item's quality adds to a piece of armor's maximum Vitality.</summary>
    protected int QualityVitality() => QualityCounts ? ArmorVitalitySteps[quality] : 0;
    /// <summary>What this item's quality adds to the attribute a caster's weapon gives.</summary>
    protected int QualityAttribute() => QualityCounts ? StaffAttributeSteps[quality] : 0;

    /// <summary>The largest quantity one stack may hold.</summary>
    public const int MaxStack = 1000000;

    /// <summary>The value of one item of this base value at this quality: rounded, at least 1 (a base value of 0 stays 0).</summary>
    public static int ValueFor(int baseValue, int quality)
    {
        if (baseValue <= 0) return 0;
        var q = Math.Clamp(quality, Poor, Legendary);
        return Math.Max(1, (int)Math.Round(baseValue * QualityMultipliers[q], MidpointRounding.AwayFromZero));
    }

    /// <summary>The quality tier for a word ("fine"), or -1.</summary>
    public static int QualityOf(string word) => Array.IndexOf(QualityNames, word.ToLowerInvariant());

    // Code from these trees may change an item's state. Sandbox code (/wiz) may change only sandbox items.
    private static readonly string[] TrustedTrees = { "/std/", "/secure/", "/domains/", "/classes/", "/skills/", "/events/" };

    private const int MaxProperties = 16;
    private const int MaxPropertyLength = 256;

    private int quality = Common;
    private int quantity = 1;
    private readonly Dictionary<string, string> properties = new();

    // ---- Perishable items ----

    /// <summary>The property that holds the time a perishable item spoils.</summary>
    public const string SpoilsKey = "spoils";
    /// <summary>The property that holds the name of whoever made it, for a thing with a maker's mark (docs/BUILDING.md, "A maker's mark").</summary>
    public const string MakerKey = "maker";
    /// <summary>Properties that do not keep two stacks apart: when stacks merge, the earlier value is kept ("a stack spoils when its oldest piece does").</summary>
    private static readonly string[] MergeEarliest = { SpoilsKey };
    private readonly long madeAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private int spoilTimer;
    private bool spoiledSeen;
    private bool armed;

    public Item()
    {
        // After Create() and after any state restored at once (a save record, a split): a perishable item writes its time and sets
        // its one call-out. Nothing else is done for an item that never spoils.
        CallOut(ArmSpoil, 0);
    }

    /// <summary>Does this item spoil at all?</summary>
    public bool QueryPerishable() => SpoilSeconds > 0;

    public int QuerySpoilSeconds() => SpoilSeconds;

    /// <summary>The time it spoils (Unix seconds), or 0 for an item that never does.</summary>
    public long QuerySpoilsAt()
    {
        if (SpoilSeconds <= 0) return 0;
        EnsureSpoils();
        return long.TryParse(properties.GetValueOrDefault(SpoilsKey), out var at) ? at : madeAt + SpoilSeconds;
    }

    /// <summary>Has it spoiled?</summary>
    public bool QuerySpoiled() => SpoilSeconds > 0 && Time() >= QuerySpoilsAt();

    /// <summary>"fresh", "a few minutes left", "turning" (under a fifth of its time left), "spoiled"; "" for an item that never spoils.</summary>
    public string QueryFreshness()
    {
        if (SpoilSeconds <= 0) return "";
        var left = QuerySpoilsAt() - Time();
        if (left <= 0) return "spoiled";
        if (left * 5 < SpoilSeconds) return "turning";
        if (left < 900) return "a few minutes left";
        return "fresh";
    }

    /// <summary>The time written when the item was made, if it has none yet (the call-out that does it may not have run).</summary>
    private void EnsureSpoils()
    {
        if (SpoilSeconds <= 0 || properties.ContainsKey(SpoilsKey)) return;
        properties[SpoilsKey] = (madeAt + SpoilSeconds).ToString();
    }

    /// <summary>A time may be kept or brought earlier, never pushed later than a fresh one would be: nothing can make a perishable thing keep longer.</summary>
    private string? ClampSpoils(string value)
    {
        if (!long.TryParse(value, out var at)) return null;
        var latest = Time() + Math.Max(1, SpoilSeconds);
        return Math.Min(at, latest).ToString();
    }

    private void ArmSpoil()
    {
        if (SpoilSeconds <= 0 || !Self.IsAlive) return;
        EnsureSpoils();
        armed = true;
        Rearm(false);
    }

    /// <summary>Set the one call-out for the item's next moment: its spoiling, or, once spoiled, its rotting away.</summary>
    private void Rearm(bool told)
    {
        if (SpoilSeconds <= 0 || !armed) return;
        if (spoilTimer != 0) { RemoveCallOut(spoilTimer); spoilTimer = 0; }
        var now = Time();
        var at = QuerySpoilsAt();
        if (now < at)
        {
            spoilTimer = CallOut(() => { spoilTimer = 0; SpoilMoment(true); }, at - now);
            return;
        }
        SpoilMoment(told);
    }

    /// <summary>The item is (now, or already) spoiled: say so once to whoever holds it if it happened in their hands, then wait to rot away.</summary>
    private void SpoilMoment(bool tell)
    {
        if (!QuerySpoiled()) { Rearm(false); return; }
        if (!spoiledSeen)
        {
            spoiledSeen = true;
            var fresh = FreshName();
            try { Spoiled(); }
            catch (MudRuntimeException) { }
            if (tell && Environment() is { } holder && holder.Call<bool>("IsCreature"))
                TellObject(holder, $"Your {fresh} {(quantity > 1 ? "have" : "has")} spoiled.\n");
        }
        if (spoilTimer != 0) { RemoveCallOut(spoilTimer); spoilTimer = 0; }
        var rot = QuerySpoilsAt() + Math.Max(1, SpoiledAfterSeconds) - Time();
        if (rot <= 0) { RotAway(); return; }
        spoilTimer = CallOut(() => { spoilTimer = 0; RotAway(); }, rot);
    }

    private void RotAway()
    {
        if (!Self.IsAlive) return;
        if (Environment() is { } holder && holder.Call<bool>("IsCreature")) TellObject(holder, $"Your {StripArticle(Short() ?? Name, out _)} {(quantity > 1 ? "rot" : "rots")} away to nothing.\n");
        Destruct();
    }

    /// <summary>Called once when the item spoils (or is found spoiled when restored). The default does nothing more: the name, the value and the refusals follow from QuerySpoiled.</summary>
    protected virtual void Spoiled() { }

    /// <summary>The name in the line "Your rabbit meat has spoiled": the short description without its article or count.</summary>
    private string FreshName()
    {
        var single = StripArticle(ShortDesc ?? Name, out _);
        return quantity > 1 ? QueryPlural() : single;
    }

    /// <summary>How a spoiled item is named: "a spoiled loaf" by default (the word after the article). A type may say it better.</summary>
    protected virtual string SpoiledName(string single)
    {
        var rest = StripArticle(single, out var article);
        return (article == "" ? "" : (article.Equals("an", StringComparison.OrdinalIgnoreCase) ? "a" : article) + " ") + "spoiled " + rest;
    }

    /// <summary>The plural of a spoiled item: "spoiled loaves". A type may say it better.</summary>
    protected virtual string SpoiledPlural() => "spoiled " + QueryPlural();

    /// <summary>Spoil it now (a test hook for wizards: `spoil`). Trusted code only, as every change of state.</summary>
    public bool SpoilNow()
    {
        if (SpoilSeconds <= 0 || !MayChange()) return false;
        properties[SpoilsKey] = Time().ToString();
        armed = true;
        Rearm(true);
        return true;
    }

    public override bool CanGet() => true;

    public int QueryBaseValue() => Value;

    /// <summary>The value of one of these, quality included. A spoiled thing is worth nothing.</summary>
    public int QueryValue() => QuerySpoiled() ? 0 : ValueFor(Value, quality);

    /// <summary>The value of the whole stack.</summary>
    public long QueryTotalValue() => (long)QueryValue() * quantity;

    public bool QueryQuestItem() => QuestItem;

    public virtual string? QueryReadText() => ReadText;

    public bool QueryBound() => Bound;
    public virtual string QueryBoundLine() => BoundLine != "" ? BoundLine : "It is not a thing one parts with.";

    /// <summary>The kinds of goods this is, for a merchant's trade: GoodsKinds, or what its type says, or "misc".</summary>
    public List<string> QueryGoodsKinds()
    {
        var kinds = (GoodsKinds.Count > 0 ? GoodsKinds : TypeGoods()).Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
        return kinds.Count > 0 ? kinds : new List<string> { "misc" };
    }

    /// <summary>What the type of this item says it is as goods. A type overrides it; the default says nothing.</summary>
    protected virtual List<string> TypeGoods() => new();

    /// <summary>Does every merchant refuse it?</summary>
    public virtual bool QueryNoMerchant() => NoMerchant;

    /// <summary>Is it kept off second-hand shelves?</summary>
    public bool QueryNoResale() => NoResale || QuestItem || Bound;

    public bool QueryStackable() => Stackable;

    public int QueryQuality() => quality;

    public string QueryQualityName() => QualityNames[quality];

    public int QueryQuantity() => quantity;

    /// <summary>The name in its maker's mark, or "" for a thing with none.</summary>
    public string QueryMaker() => properties.GetValueOrDefault(MakerKey) ?? "";

    public string? QueryProperty(string key) => properties.GetValueOrDefault(key);

    public Dictionary<string, string> QueryProperties() => new(properties);

    // ---- Changing the state ----

    private static bool Trusted(ObjectRef? ob)
    {
        if (ob == null || ob.Domain != "" || ob.ProgramPath.Contains("..")) return false; // a sandbox object is never trusted (docs/SANDBOX.md)
        foreach (var tree in TrustedTrees) if (ob.ProgramPath.StartsWith(tree, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// May the calling object change this item's state? Trusted code may; sandbox code only on a sandbox item. The caller is
    /// taken from PreviousObject(), never from an argument.
    /// </summary>
    private bool MayChange() => !Trusted(Self) || Trusted(PreviousObject());

    /// <summary>Set the quality (0 to 5). False if refused.</summary>
    public bool SetQuality(int q)
    {
        if (!MayChange() || q < Poor || q > Legendary) return false;
        quality = q;
        return true;
    }

    /// <summary>Set the quantity of a stackable item (1 to MaxStack). False if refused or not stackable.</summary>
    public bool SetQuantity(int n)
    {
        if (!MayChange() || n < 1 || n > MaxStack || (!Stackable && n != 1)) return false;
        quantity = n;
        return true;
    }

    /// <summary>Set a named property (null or "" removes it). At most 16, of up to 256 characters each. False if refused.</summary>
    public bool SetProperty(string key, string? value)
    {
        if (!MayChange() || string.IsNullOrEmpty(key) || key.Length > 64) return false;
        if (!PropertyAllowed(key, value ?? "")) return false;
        if (key == SpoilsKey && SpoilSeconds > 0)
        {
            if (string.IsNullOrEmpty(value) || ClampSpoils(value) is not { } kept) return false; // a perishable thing always has its time
            value = kept;
        }
        if (string.IsNullOrEmpty(value)) { properties.Remove(key); StateChanged(); return true; }
        if (value.Length > MaxPropertyLength || (!properties.ContainsKey(key) && properties.Count >= MaxProperties)) return false;
        properties[key] = value;
        StateChanged();
        if (key == SpoilsKey) Rearm(true);
        return true;
    }

    /// <summary>
    /// May this property be given this value now? A type whose identity is a property (the generic skin and blood of /std/skin and
    /// /std/blood) overrides it to refuse some values to some callers; PreviousObject() is still the caller of SetProperty or
    /// RestoreState. Default: allowed.
    /// </summary>
    protected virtual bool PropertyAllowed(string key, string value) => true;

    /// <summary>Called after the quality, the quantity or a property changed through SetProperty, RestoreState or a split. Default: nothing.</summary>
    protected virtual void StateChanged() { }

    // ---- Saving the state ----

    /// <summary>
    /// The instance state as text, for save records: "" for the default state, otherwise "q=2&amp;n=5&amp;p.key=value" with
    /// '%', '&amp;', '=' and '?' in keys and values written as %XX. A record is the program path, then "?" and this.
    /// </summary>
    public string QueryState()
    {
        EnsureSpoils();
        var parts = new List<string>();
        if (quality != Common) parts.Add("q=" + quality);
        if (quantity != 1) parts.Add("n=" + quantity);
        foreach (var key in properties.Keys.OrderBy(k => k, StringComparer.Ordinal)) parts.Add("p." + Encode(key) + "=" + Encode(properties[key]));
        return string.Join("&", parts);
    }

    /// <summary>Restore state written by QueryState. Unknown or malformed parts are ignored. False if refused, or if a property was refused (PropertyAllowed).</summary>
    public bool RestoreState(string state)
    {
        if (!MayChange()) return false;
        var refused = false;
        foreach (var part in (state ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = part.Substring(0, eq);
            var value = part.Substring(eq + 1);
            if (key == "q" && int.TryParse(value, out var q) && q >= Poor && q <= Legendary) quality = q;
            else if (key == "n" && int.TryParse(value, out var n) && n >= 1 && n <= MaxStack && Stackable) quantity = n;
            else if (key.StartsWith("p.") && key.Length > 2)
            {
                var name = Decode(key.Substring(2));
                var text = Decode(value);
                if (name == SpoilsKey && SpoilSeconds > 0 && ClampSpoils(text) is { } kept) text = kept;
                if (!PropertyAllowed(name, text)) refused = true;
                else if (name.Length <= 64 && text.Length <= MaxPropertyLength && (properties.ContainsKey(name) || properties.Count < MaxProperties)) properties[name] = text;
            }
        }
        StateChanged();
        Rearm(false); // restored after its time: spoiled at once, and nobody told (it happened while it was put away)
        return !refused; // a property this type refuses to this caller (Goblin Blood from a shop) fails the whole restore
    }

    private static string Encode(string text)
    {
        var result = new StringBuilder();
        foreach (var c in text)
        {
            if (c is '%' or '&' or '=' or '?' || c < ' ') result.Append('%').Append(((int)c).ToString("X2"));
            else result.Append(c);
        }
        return result.ToString();
    }

    private static string Decode(string text)
    {
        if (text.IndexOf('%') < 0) return text;
        var result = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length && IsHex(text[i + 1]) && IsHex(text[i + 2]))
            {
                result.Append((char)Convert.ToInt32(text.Substring(i + 1, 2), 16));
                i += 2;
            }
            else result.Append(text[i]);
        }
        return result.ToString();
    }

    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'A' and <= 'F' or >= 'a' and <= 'f';

    // ---- Stacks ----

    /// <summary>Would this item and another merge into one stack: both stackable, same file, quality and properties?</summary>
    public bool CanStackWith(ObjectRef other)
    {
        if (!Stackable || other == Self || !other.IsAlive || other.ProgramPath != Self.ProgramPath) return false;
        if (!other.Call<bool>("QueryStackable") || other.Call<int>("QueryQuality") != quality) return false;
        var theirs = other.Call<Dictionary<string, string>>("QueryProperties") ?? new Dictionary<string, string>();
        if (SpoilSeconds > 0 && other.Call<bool>("QuerySpoiled") != QuerySpoiled()) return false; // spoiled and fresh never stack
        var mine = properties.Where(kv => !MergeEarliest.Contains(kv.Key)).ToList();
        var others = theirs.Where(kv => !MergeEarliest.Contains(kv.Key)).ToList();
        return others.Count == mine.Count && others.All(kv => properties.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    private static bool Equipped(ObjectRef? holder, ObjectRef item) => holder != null && holder.Call<bool>("IsEquipped", item);

    /// <summary>
    /// Merge this stack into a matching stack in the same container, if there is one. Returns the stack that holds the
    /// items afterwards: the other stack (this object is then destructed), or this one. Call it after moving a stackable
    /// item; the standard commands and the helpers in /std/thing do. Equipped items never merge.
    /// </summary>
    public ObjectRef Settle()
    {
        var env = Environment();
        if (!Stackable || env == null || Equipped(env, Self)) return Self;
        foreach (var other in AllInventory(env))
        {
            if (!CanStackWith(other) || Equipped(env, other)) continue;
            var theirs = other.Call<int>("QueryQuantity");
            if ((long)theirs + quantity > MaxStack) continue;
            var n = quantity;
            if (other.Call<bool>("ReceiveStack", n) != true) continue;
            quantity = 0;
            Destruct();
            return other;
        }
        return Self;
    }

    /// <summary>Part of Settle: another stack of the same file, in the same container, gives this one its items. Only that stack may call it.</summary>
    public bool ReceiveStack(int n)
    {
        var giver = PreviousObject();
        if (giver == null || giver == Self || !giver.IsAlive || giver.ProgramPath != Self.ProgramPath) return false;
        if (Environment(giver) != Environment() || giver.Call<int>("QueryQuantity") != n || !CanStackWith(giver)) return false;
        if (n < 1 || (long)quantity + n > MaxStack) return false;
        quantity += n;
        if (SpoilSeconds > 0)
        {
            var theirs = giver.Call<long>("QuerySpoilsAt");
            if (theirs > 0 && theirs < QuerySpoilsAt()) { properties[SpoilsKey] = theirs.ToString(); Rearm(false); }
        }
        return true;
    }

    /// <summary>
    /// Split n items off this stack into a new object of the same file and state, put beside it in the same container, and
    /// return the new object. With n at or above the quantity, returns this object. Null if refused (no container, n below
    /// 1, or a caller that may not change this item).
    /// </summary>
    public ObjectRef? Split(int n)
    {
        if (n < 1) return null;
        if (n >= quantity) return Self;
        var env = Environment();
        if (env == null || !MayChange()) return null;
        var part = CloneObject(Self.ProgramPath);
        if (part.Call<bool>("TakeSplit", quality, n, QueryState()) != true)
        {
            part.Call("Vanish");
            return null;
        }
        quantity -= n;
        MoveObject(part, env);
        return part;
    }

    /// <summary>Part of Split: a new object takes the state of the stack it is split from. Only an object of the same file may call it, once, at once.</summary>
    public bool TakeSplit(int q, int n, string state)
    {
        var from = PreviousObject();
        if (from == null || from == Self || from.ProgramPath != Self.ProgramPath || Environment() != null || !Stackable) return false;
        if (n < 1 || n >= from.Call<int>("QueryQuantity") || q != from.Call<int>("QueryQuality")) return false;
        properties.Clear();
        foreach (var part in state.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq > 2 && part.StartsWith("p.")) properties[Decode(part.Substring(2, eq - 2))] = Decode(part.Substring(eq + 1));
        }
        quality = q;
        quantity = n;
        StateChanged();
        Rearm(false);
        return true;
    }

    /// <summary>Use up one item of the stack (eaten, drunk, spent); the last one destructs the object.</summary>
    protected void UseOne()
    {
        if (quantity > 1) quantity--;
        else Destruct();
    }

    // ---- Names ----

    private static string StripArticle(string text, out string article)
    {
        foreach (var a in new[] { "a ", "an ", "the " })
            if (text.StartsWith(a, StringComparison.OrdinalIgnoreCase)) { article = text.Substring(0, a.Length - 1); return text.Substring(a.Length); }
        article = "";
        return text;
    }

    /// <summary>The plural name: Plural, or the short description without its article plus "s" ("es" after s, x, z, ch, sh).</summary>
    public string QueryPlural()
    {
        if (Plural != null) return Plural;
        var single = StripArticle(ShortDesc ?? Name, out _);
        return single + (single.EndsWith("s") || single.EndsWith("x") || single.EndsWith("z") || single.EndsWith("ch") || single.EndsWith("sh") ? "es" : "s");
    }

    /// <summary>How n of these are described: "a fine wolf skin", "3 fine wolf skins". Common has no prefix.</summary>
    public string DescribeCount(int n)
    {
        var spoiled = QuerySpoiled();
        if (n > 1) return $"{n} {(quality == Common || spoiled ? "" : QualityNames[quality] + " ")}{(spoiled ? SpoiledPlural() : QueryPlural())}";
        var single = ShortDesc ?? Name;
        if (spoiled) return SpoiledName(single);
        if (quality == Common) return single;
        var rest = StripArticle(single, out var article);
        var word = QualityNames[quality];
        if (article == "") return word + " " + rest;
        if (article.Equals("the", StringComparison.OrdinalIgnoreCase)) return article + " " + word + " " + rest;
        return ("aeiou".IndexOf(word[0]) >= 0 ? "an " : "a ") + word + " " + rest;
    }

    public override string? Short() => DescribeCount(quantity);

    /// <summary>
    /// Answers to its names, to their plurals ("skins", Plural) and to either with its own quality word in front ("fine
    /// wolf skin"). Every name it answered to before quality existed it still answers to.
    /// </summary>
    public override bool Id(string id)
    {
        if (base.Id(id) || IsNoun(id)) return true;
        if (id.StartsWith("spoiled ") && QuerySpoiled() && IsNoun(id.Substring(8))) return true;
        var space = id.IndexOf(' ');
        if (space <= 0) return false;
        var q = QualityOf(id.Substring(0, space));
        return q == quality && IsNoun(id.Substring(space + 1));
    }

    private bool IsNoun(string word)
    {
        if (base.Id(word)) return true;
        if (word == QueryPlural().ToLowerInvariant()) return true;
        if (word.EndsWith("es") && word.Length > 3 && base.Id(word.Substring(0, word.Length - 2))) return true;
        return word.EndsWith("s") && word.Length > 2 && base.Id(word.Substring(0, word.Length - 1));
    }

    /// <summary>The quality and count, in words, for look and appraise. Empty for one Common item that does not stack.</summary>
    protected string QualityNote()
    {
        if (!Stackable && quality == Common && quantity == 1) return "";
        return quantity > 1 ? $"There are {quantity} of them, of {QualityNames[quality]} quality." : $"It is of {QualityNames[quality]} quality.";
    }

    public override string Long()
    {
        var note = QualityNote();
        var calling = QueryCallingNote();
        var tags = TagSentence();
        var fresh = QueryFreshness() switch
        {
            "fresh" => "It is fresh.\n",
            "a few minutes left" => "It has a few minutes left.\n",
            "turning" => "It is turning.\n",
            "spoiled" => "It has spoiled.\n",
            _ => "",
        };
        return base.Long() + fresh + (note == "" ? "" : note + "\n") + (tags == "" ? "" : tags + "\n") + (calling == "" ? "" : calling + "\n") + (QueryMaker() is { Length: > 0 } maker ? $"Made by {Esc(maker)}.\n" : "");
    }

    /// <summary>
    /// Why this thing cannot be eaten, drunk or applied with that verb, in a sentence, or "" to let the command decide (raw meat: "You would
    /// rather cook it first."). A spoiled thing is refused by every one of them.
    /// </summary>
    public virtual string QueryUseRefusal(string verb) => QuerySpoiled() ? $"{Cap(Short() ?? Name)} has spoiled. You would not {verb} it now."
        : ThisPlayer() is { } who && !QueryAllowsStanding(who) && who.Call<int>("QueryWizLevel") < 1 ? $"You cannot {verb} {Short()}. {QueryCallingNote()}" : "";

    /// <summary>Skills this item grants while it is equipped (ids in /skills). None by default; a builder overrides it.</summary>
    public virtual List<string> QueryGrantedSkills() => new();

    /// <summary>The exact numbers, for Magical Lore and Appraise. Weapons and armor add their own lines.</summary>
    public virtual string Appraisal() => $"{Cap(Short() ?? Name)}. Worth {QueryValue()} gold{(quantity > 1 ? " each" : "")}." + (Magic != "" ? $" Magical property: {Magic}." : " It holds no magic.") + AppraisalQuality() + "\n";

    /// <summary>" Quality: fine." for Appraisal, or "" for an ordinary Common item; then whoever its calling rule bars, and its maker's mark.</summary>
    protected string AppraisalQuality() => (!Stackable && quality == Common ? "" : $" Quality: {QualityNames[quality]}.") + (QueryCallingNote() is { Length: > 0 } calling ? " " + calling : "") +
        (QueryMaker() is { Length: > 0 } maker ? $" Made by {Esc(maker)}." : "");

    /// <summary>The equipment slot this item goes in ("weapon", "head", ...), or "" if it cannot be worn or wielded.</summary>
    public virtual string QuerySlot() => "";

    /// <summary>What this item adds to the Reaction Time of whoever has it equipped. Weapons and armor override it.</summary>
    public virtual double QueryReactionMod() => 0;

    /// <summary>Called after a player has picked this item up. ThisPlayer() is the taker.</summary>
    protected virtual void OnGet(ObjectRef taker) { }

    /// <summary>Called by the "get" command after the item has been moved to the taker.</summary>
    public void Taken(ObjectRef taker)
    {
        if (Environment() == taker) OnGet(taker);
    }

    /// <summary>Remove this item (the whole stack) from the game (sold, eaten, handed in).</summary>
    public void Vanish() => Destruct();

    public override string Stat() => base.Stat() + $"  Value {Value} gold, quest item {QuestItem}\n" +
        $"  Quality {QualityNames[quality]}, quantity {quantity}, stackable {Stackable}, unit value {QueryValue()}" +
        (SpoilSeconds > 0 ? $", spoils in {QuerySpoilsAt() - Time()}s ({QueryFreshness()})" : "") +
        (properties.Count > 0 ? ", properties " + string.Join(", ", properties.Select(kv => kv.Key + "=" + kv.Value)) : "") + "\n" +
        (AttributeBonus.Count + StatBonus.Count > 0 ? "  Bonuses " + string.Join(", ", AttributeBonus.Select(kv => kv.Key + " " + (kv.Value >= 0 ? "+" : "") + kv.Value).Concat(StatBonus.Select(kv => $"{kv.Key} {Num(kv.Value)}"))) + "\n" : "");
}

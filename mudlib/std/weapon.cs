// @inherit /std/item

/// <summary>
/// A wieldable weapon. Set DamageMin, DamageMax and optionally ToHit in Create(), and its timing:
/// ReactionMod is added to the wielder's Reaction Time (heavy weapons are slow to bring to bear),
/// Recovery is the Recovery of its basic attack (time units of 2 seconds).
/// </summary>
public class Weapon : Item
{
    protected int DamageMin = 1;
    protected int DamageMax = 2;
    protected int ToHit;
    /// <summary>Added to the wielder's Reaction Time while wielded.</summary>
    protected double ReactionMod;
    /// <summary>Recovery of the basic attack with this weapon.</summary>
    protected double Recovery = 0.5;
    /// <summary>"dagger", "sword", "spear", "axe", "mace", "staff" or "bow". Which characters may wield it depends on this.</summary>
    protected string Category = "";

    public override string QuerySlot() => "weapon";

    /// <summary>"weapon" and its kind, so that a bowyer can deal in bows alone.</summary>
    protected override List<string> TypeGoods() => new() { "weapon", Category };

    // ---- Quality ----
    // A better blade hits harder: the quality's steps (Item) are added to the damage. A weapon that gives Insight or Spirit is a caster's: its quality
    // adds to that attribute instead, for its blows are not what it is for.

    /// <summary>The attribute a caster's weapon gives ("insight" or "spirit", the greater of the two), or "" for any other weapon.</summary>
    private string CasterAttribute()
    {
        var insight = AttributeBonus.GetValueOrDefault("insight");
        var spirit = AttributeBonus.GetValueOrDefault("spirit");
        return insight <= 0 && spirit <= 0 ? "" : insight >= spirit ? "insight" : "spirit";
    }

    /// <summary>The least damage, quality included.</summary>
    public int QueryDamageMin() => DamageMin + (CasterAttribute() == "" ? QualityDamageMin() : 0);

    /// <summary>The most damage, quality included; never under the least.</summary>
    public int QueryDamageMax() => Math.Max(QueryDamageMin(), DamageMax + (CasterAttribute() == "" ? QualityDamageMax() : 0));

    public override int QueryAttributeBonus(string name) => base.QueryAttributeBonus(name) + (name != null && name != "" && name == CasterAttribute() ? QualityAttribute() : 0);

    public int QueryToHit() => ToHit;

    public override double QueryReactionMod() => ReactionMod;

    public double QueryRecovery() => Recovery;

    public string QueryCategory() => Category;

    // ---- A coating ----
    // Something spread on the weapon that acts when a blow lands: an oil, a poison, a blessing. The property "coating" names the program that knows what it does
    // (an object in a trusted tree); whoever coats the weapon sets it, with whatever properties of its own it needs, and clears it when the coat is used up.
    // The properties are saved with the item. A weapon with no such property pays nothing for this.

    private const string CoatingKey = "coating";

    private static bool InTrustedTree(string path) => !path.Contains("..") && (path.StartsWith("/domains/") || path.StartsWith("/std/") || path.StartsWith("/secure/"));

    private ObjectRef? CoatingKeeper()
    {
        var path = QueryProperty(CoatingKey) ?? "";
        if (path == "" || !InTrustedTree(path)) return null;
        try { return LoadObject(path); }
        catch (MudRuntimeException) { return null; }
    }

    /// <summary>
    /// Called by the wielder's own attack for every blow of it that lands (not a glancing one), after its damage: tells the coating's program, as
    /// CoatedBlow(weapon, wielder, target, damage done). The target may be dead by then. Only the wielder may call it.
    /// </summary>
    public void BlowLanded(ObjectRef wielder, ObjectRef target, int applied)
    {
        if (PreviousObject() != wielder || Environment() != wielder) return;
        CoatingKeeper()?.Call("CoatedBlow", Self, wielder, target, applied);
    }

    /// <summary>The line about the coat for whoever looks at the weapon, from the coating's program (CoatLine(weapon)), or "".</summary>
    public string QueryCoatLine() => CoatingKeeper()?.Call<string>("CoatLine", Self) ?? "";

    /// <summary>What the quality of this weapon does, in a line for whoever looks at it, or "" when it does nothing.</summary>
    private string WorkmanshipLine()
    {
        var caster = CasterAttribute();
        if (caster != "") return QualityAttribute() == 0 ? "" : $"Its {QueryQualityName()} workmanship gives {QualityAttribute()} more {Cap(caster)}.\n";
        var (low, high) = (QualityDamageMin(), QualityDamageMax());
        if (low == 0 && high == 0) return "";
        return $"Its {QueryQualityName()} workmanship does {(low == high ? low.ToString() : low == 0 ? "up to " + Math.Abs(high) : $"{low} to {high}")} {(high < 0 ? "less" : "more")} damage.\n";
    }

    public override string Long() => base.Long() + WorkmanshipLine() + (QueryCoatLine() is { Length: > 0 } line ? line.TrimEnd('\n') + "\n" : "");

    protected override string TagCarrier() => "weapon";

    /// <summary>A weapon whose file states no kind has its Category as its kind (the runtime implies its reach and damage type from that, /secure/tags).</summary>
    protected override void CollectTags(List<string> tags)
    {
        if (Category == "") return;
        List<string> kinds;
        try { kinds = LoadObject("/secure/tags").Call<List<string>>("QueryWeaponKinds") ?? new List<string>(); }
        catch (MudRuntimeException) { return; }
        if (!tags.Any(t => kinds.Contains(t))) tags.Add(Category);
    }

    /// <summary>" (slashing, melee)" for a weapon with tags, else "".</summary>
    private string TagWords()
    {
        var damage = QueryTagIn("damage");
        var reach = QueryTagIn("reach");
        return damage == "" && reach == "" ? "" : " (" + string.Join(", ", new[] { damage, reach }.Where(x => x != "")) + ")";
    }

    public override string Appraisal() =>
        $"{Cap(Short() ?? Name)}: {(Category == "" ? "a weapon" : AOrAn(Category))}{TagWords()}. Damage {QueryDamageMin()}-{QueryDamageMax()}, to hit +{ToHit}, reaction modifier {Num(ReactionMod)}, recovery {Num(Recovery)}. Worth {QueryValue()} gold." + AppraisalQuality() +
        (CasterAttribute() is { Length: > 0 } attribute && QualityAttribute() > 0 ? $" The workmanship adds {QualityAttribute()} to {Cap(attribute)}." : "") +
        (Magic != "" ? $" Magical property: {Magic}." : " It holds no magic.") + "\n";

    public override string Stat() => base.Stat() + $"  Weapon: damage {QueryDamageMin()}-{QueryDamageMax()}, to hit {ToHit}, reaction {Num(ReactionMod)}, recovery {Num(Recovery)}\n";
}

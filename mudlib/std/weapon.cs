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

    public int QueryDamageMin() => DamageMin;

    public int QueryDamageMax() => DamageMax;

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

    public override string Long() => base.Long() + (QueryCoatLine() is { Length: > 0 } line ? line.TrimEnd('\n') + "\n" : "");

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
        $"{Cap(Short() ?? Name)}: {(Category == "" ? "a weapon" : AOrAn(Category))}{TagWords()}. Damage {DamageMin}-{DamageMax}, to hit +{ToHit}, reaction modifier {Num(ReactionMod)}, recovery {Num(Recovery)}. Worth {QueryValue()} gold." + AppraisalQuality() +
        (Magic != "" ? $" Magical property: {Magic}." : " It holds no magic.") + "\n";

    public override string Stat() => base.Stat() + $"  Weapon: damage {DamageMin}-{DamageMax}, to hit {ToHit}, reaction {Num(ReactionMod)}, recovery {Num(Recovery)}\n";
}

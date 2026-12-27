// @inherit /std/thing

/// <summary>
/// One thing a combatant can do: an attack, a potion, a special move. It is data.
/// Total delay = (final Reaction Time + ReactionMod + Recovery) x 2 seconds; the
/// first Preparation x 2 seconds of that are the wind-up, then the action resolves.
/// docs/COMBAT_TIMING.md section 2.
/// </summary>
public class CombatAction
{
    /// <summary>Short key a creature's ChooseAction uses to find it ("slash").</summary>
    public string Id = "";
    /// <summary>What the action is called in stat ("Axe Slash").</summary>
    public string Name = "";
    /// <summary>Wind-up before the effect, in time units (2 seconds each). 0 for basic attacks.</summary>
    public double Preparation;
    /// <summary>How long the action takes to complete and recover from, in time units.</summary>
    public double Recovery;
    /// <summary>Added to the combatant's Reaction Time for this action only.</summary>
    public double ReactionMod;
    /// <summary>Shown to the room when the wind-up begins: a verb phrase, "draws his axe far back".</summary>
    public string WindUp = "";
    /// <summary>Shown to the room when the blow lands, before the roll. Optional.</summary>
    public string Strike = "";
    /// <summary>Damage multiplier of an attack action.</summary>
    public int DamageMultiplier = 1;
    /// <summary>Endurance paid when the action begins.</summary>
    public int EnduranceCost;
    /// <summary>Focus paid when the action begins.</summary>
    public int FocusCost;
    /// <summary>"attack" (a to-hit roll and damage), "use" (a consumable), "skill" (a skill or spell file resolves it), or a builder's own kind handled in Special().</summary>
    public string Kind = "attack";
    /// <summary>Added to the attack roll of an attack action (Precision Strike: +5).</summary>
    public int ToHitBonus;
    /// <summary>Critical chance in percent that replaces the basic chance for this attack; -1 keeps the basic chance.</summary>
    public int CritChance = -1;
    /// <summary>Multiplier on the damage roll as a fraction (Shield Bash does 0.5). Applied after the integer multiplier.</summary>
    public double DamageFactor = 1.0;
    /// <summary>The reach tag of an attack action ("melee", "ranged", "thrown"); empty means the attacker's own (the wielded weapon's, else the creature's). docs/specs/tags-and-saves.md.</summary>
    public string Reach = "";
    /// <summary>The damage type of an attack action ("blunt", "slashing", "piercing"); empty means the attacker's own.</summary>
    public string Damage = "";
    /// <summary>The kind tag of an attack action ("bite", "club", "slam", ...: the wording and the weapon word it stands for); empty means the attacker's own.</summary>
    public string TagKind = "";
    /// <summary>The skill or spell file behind this action, if any. Its OnHit, OnMiss and Resolve are called.</summary>
    public ObjectRef? Skill;
    /// <summary>The consumable of a "use" action.</summary>
    public ObjectRef? Item;
    /// <summary>Blows an attack action makes, each with its own dodge, hit, critical and block rolls (Double Strike: 2).</summary>
    public int Hits = 1;
    /// <summary>Seconds after this action begins before the same skill may be used again by the same creature (Minor Heal: 15); 0: no wait. Set by UseSkill from the skill's data.</summary>
    public int WaitSeconds;
    /// <summary>Being hit while this action's Preparation runs spoils it and the cost stays spent (Aimed Shot). Set by UseSkill from the skill's data.</summary>
    public bool Spoilable;
    /// <summary>The action is the opener (the shot that starts the fight at its opener factor): its skill may cap the damage (Aimed Shot, level-scaled).</summary>
    public bool Opener;
    /// <summary>Enemies one use of an attack action strikes, the named target first (a skill's MaxTargets); 1: one.</summary>
    public int MaxTargets = 1;
    /// <summary>Against a target below LowShare percent of its maximum Vitality the damage factor is LowFactor in place of DamageFactor (0: no such rule).</summary>
    public double LowShare, LowFactor = 1.0;
    /// <summary>The element of the skill's damage ("fire", "frost", "shock", "holy", "shadow"), "" for none. The target's code sees it as the damage's kind; nothing else changes.</summary>
    public string Element = "";
    /// <summary>A fixed amount added to the weapon's blow, and the amount instead against a target carrying BonusTag (BonusVsAmount). Its element, when the skill has none of its own, is Element.</summary>
    public int BonusDamage, BonusVsAmount;
    public string BonusTag = "";
    /// <summary>The id of an item the skill uses up when it begins ("" for none).</summary>
    public string ConsumeItem = "";
    /// <summary>The blow cannot be dodged (a ward, the hit roll and a block still apply).</summary>
    public bool NoDodge;
    /// <summary>A skill that may be used once in a fight (Living.QueryFightUseSpent).</summary>
    public bool OncePerFight;
}

/// <summary>
/// A timed effect: one mechanism for every temporary change. It has an id (an effect with the same id replaces
/// the old one), a duration, and modifiers: a speed factor on Reaction Time (haste below 1, slow above 1), an
/// amount of damage it absorbs, and named additive modifiers (see Living.QueryMod for the keys).
/// </summary>
public class TimedEffect
{
    public string Id = "";
    public string Name = "";
    public long Until;
    public double SpeedFactor = 1.0;
    public int Absorb;
    public Dictionary<string, double> Mods = new();
    /// <summary>A ticking effect: every TickSeconds the bearer regains (TickAmount above 0) or loses (below 0) that much Vitality, TicksLeft more times. 0: no tick.</summary>
    public int TickSeconds, TickAmount, TicksLeft;
    /// <summary>The creature that placed a ticking effect: credited with a death it causes.</summary>
    public ObjectRef? TickFrom;
    /// <summary>The line the bearer reads at each tick ("{name}" and "{amount}" filled in); "" for the default.</summary>
    public string TickWording = "";
    /// <summary>The kind (an element) of a damage tick, "" for none.</summary>
    public string TickKind = "";
    /// <summary>Which placing of the effect a pending tick belongs to (a replaced effect's ticks do nothing).</summary>
    public int Generation;
    /// <summary>A one-shot: the event that uses up a charge ("incoming_blow", "outgoing_blow" or "lethal"), the charges left (0: not a one-shot), its numbers and its lines.</summary>
    public string Event = "";
    public int Charges;
    public Dictionary<string, double> Shot = new();
    public string ShotWording = "";
    /// <summary>The effect ends as soon as its bearer is in another room (EndEffectOnMove), with this line.</summary>
    public bool EndsOnMove;
    public string MoveLine = "";
}

/// <summary>
/// Anything that has Vitality and can fight: players, villagers, monsters.
/// Holds the numbers, the equipment slots and the combat engine, which runs on the
/// event clock of docs/COMBAT_TIMING.md: every combatant has a Reaction Time, every
/// action a Preparation and a Recovery, and a combatant's next step is one driver
/// call-out. Set the numbers in Create(); Vitality starts full by itself.
/// </summary>
public abstract class Living : Thing
{
    private const int ForgetMs = 30000; // an enemy that stays out of the room this long is forgotten
    private const int UnitMs = 2000; // one time unit of the brief is 2 seconds

    [Saved] protected int Level = 1;
    protected int MaxVitality = 10;
    // The three saved resource fields keep their old names, hp, stamina and mana: the names are the keys in the character files,
    // and every saved character must still load. They are private; nothing else sees them.
    [Saved] private int hp = -1; // current Vitality. -1: not yet set, meaning full
    protected int DamageMin = 1;
    protected int DamageMax = 2;
    protected int ToHit;
    protected int Armor;
    [Saved] protected int Gold;
    /// <summary>Base Reaction Time, 1.0 (fast) to 6.0 (slow) in steps of 0.5. When can I begin my next action?</summary>
    protected double BaseReaction = 2.5;

    // Resources (docs/CLASS_SYSTEM.md section 3). Creatures set these in Create(); players get them from their class.
    /// <summary>Maximum Endurance. Spent by physical skills.</summary>
    protected int MaxEndurance = 50;
    /// <summary>Maximum Focus. Spent by spells. Creatures default to none.</summary>
    protected int MaxFocus;
    /// <summary>Endurance regained per 10 seconds.</summary>
    protected double EnduranceRegen = 5;
    /// <summary>Focus regained per 10 seconds.</summary>
    protected double FocusRegen = 2;
    /// <summary>Natural chance in percent to dodge an attack (before any effect or trait).</summary>
    protected int Dodge;
    /// <summary>Natural chance in percent to block a hit with a shield the creature has by nature. Shield-bearers use the shield rule instead.</summary>
    protected int BlockNatural;
    /// <summary>Attack gained per level (Attack = round(AttackRate x Level) + bonuses). Creatures have 1.0 unless they say otherwise.</summary>
    protected double AttackRate = 1.0;
    [Saved] private double stamina = -1; // current Endurance. -1: not yet set, meaning full
    [Saved] private double mana = -1; // current Focus
    private long resourceTime;

    /// <summary>True once Die has run for a creature that does not come back.</summary>
    protected bool Dead;

    private readonly List<ObjectRef> enemies = new();
    // The damage each player has dealt to this creature, capped at the Vitality it actually lost (overkill does not count).
    // It is cleared when the creature is back at full Vitality with no fight in progress. See Experience below.
    private readonly Dictionary<ObjectRef, int> damageDealt = new();
    private readonly Dictionary<ObjectRef, long> absentSince = new();
    private readonly Dictionary<string, ObjectRef> equipment = new();
    private readonly List<CombatAction> actions = new();
    private readonly Dictionary<string, TimedEffect> effects = new();
    private bool wasFighting;

    // The combat clock. Exactly one call-out (timerId) drives a combatant; chain is its token.
    private string phase = "idle"; // idle, preparing (wind-up running), recovering
    private CombatAction? current;
    private ObjectRef? currentTarget;
    private CombatAction? queued;
    private ObjectRef? queuedTarget;
    private int paidEndurance; // what the current action cost when it began (half comes back if it is interrupted)
    private int paidFocus;
    private long actionStart;
    private long resolveAt;
    private long readyAt;
    private int timerId;
    private long timerDue;
    private int chain;
    private int actionsTaken;

    protected int Vitality
    {
        get
        {
            var max = QueryMaxVitality();
            if (hp < 0 || hp > max) hp = max;
            return hp;
        }
        set => hp = Math.Max(0, Math.Min(value, QueryMaxVitality()));
    }

    // ---- Queries other objects use ----

    public bool IsCreature() => true;

    public bool IsDead() => Dead;

    /// <summary>True for players; they cannot fight each other.</summary>
    public virtual bool IsPlayerCharacter() => false;

    public int QueryLevel() => Level;

    public int QueryVitality() => Vitality;

    // ---- Obsolete names ----
    // The resources were called Hp, Stamina and Mana. Content written against the old public names still loads: these forward to the
    // new ones. OBSOLETE: do not use in new content; they will go when no content file uses them.
    /// <summary>OBSOLETE name of MaxVitality.</summary>
    protected int MaxHp { get => MaxVitality; set => MaxVitality = value; }
    /// <summary>OBSOLETE name of Vitality.</summary>
    protected int Hp { get => Vitality; set => Vitality = value; }
    /// <summary>OBSOLETE name of MaxEndurance.</summary>
    protected int MaxStamina { get => MaxEndurance; set => MaxEndurance = value; }
    /// <summary>OBSOLETE name of MaxFocus.</summary>
    protected int MaxMana { get => MaxFocus; set => MaxFocus = value; }
    /// <summary>OBSOLETE name of EnduranceRegen.</summary>
    protected double StaminaRegen { get => EnduranceRegen; set => EnduranceRegen = value; }
    /// <summary>OBSOLETE name of FocusRegen.</summary>
    protected double ManaRegen { get => FocusRegen; set => FocusRegen = value; }
    /// <summary>OBSOLETE name of QueryVitality.</summary>
    public int QueryHp() => QueryVitality();
    /// <summary>OBSOLETE name of QueryMaxVitality.</summary>
    public int QueryMaxHp() => QueryMaxVitality();
    /// <summary>OBSOLETE name of QueryEndurance.</summary>
    public int QueryStamina() => QueryEndurance();
    /// <summary>OBSOLETE name of QueryMaxEndurance.</summary>
    public int QueryMaxStamina() => QueryMaxEndurance();
    /// <summary>OBSOLETE name of QueryFocus.</summary>
    public int QueryMana() => QueryFocus();
    /// <summary>OBSOLETE name of QueryMaxFocus.</summary>
    public int QueryMaxMana() => QueryMaxFocus();

    public virtual int QueryMaxVitality() => MaxVitality + EquipmentVitalityBonus();

    public int QueryGold() => Gold;

    public virtual bool QueryPeaceful() => false;

    /// <summary>
    /// Why this creature may not be attacked by that one just now, as a whole sentence for the attacker to read ("The gate is between you."), or
    /// null if it may. Override it for a creature that is out of reach for a time: behind its guards, across a chasm. It is asked whenever a fight
    /// would start (kill, a skill or spell aimed at it, the pick of something unseen in the dark, a creature that would join in). It does not end a
    /// fight that is already on, and it does not stop TakeDamage, which is no fight. For one that can never be attacked use Peaceful.
    /// </summary>
    public virtual string? FightRefusal(ObjectRef attacker) => null;

    // ---- Factions (docs/BUILDING.md, "Factions and standing") ----

    /// <summary>The faction this one belongs to (the id of a file in /factions), or "". To talk to a member is to learn of the faction; to attack or kill one costs standing with it.</summary>
    protected string Faction = "";
    /// <summary>True for a member its own faction would not miss: a deserter, an extremist. Attacking and killing it costs nothing.</summary>
    protected bool FactionOutcast;
    private readonly List<string> factionEnemies = new();

    /// <summary>
    /// Killing this creature pleases a faction: everyone who shares in the death gains this much standing. key ("bounty.wolves") makes it worth less the more
    /// often it is done in a day; "" is always worth the whole.
    /// </summary>
    protected void EnemyOf(string faction, int amount, string key = "") => factionEnemies.Add(faction + "|" + amount + "|" + key);

    public string QueryFaction() => Faction;
    public bool QueryFactionOutcast() => FactionOutcast;
    public List<string> QueryFactionEnemies() => new(factionEnemies);

    /// <summary>Tell the standing ledger who shared in this creature's death. Best effort: it never stops a death.</summary>
    protected void ReportSlain(List<ObjectRef> by)
    {
        if (by.Count == 0 || (Faction == "" && factionEnemies.Count == 0)) return;
        try { LoadObject("/secure/factions").Call("Slain", by); }
        catch (MudRuntimeException) { }
    }

    /// <summary>How this creature is named in combat messages: "a large rat", "Keith".</summary>
    public virtual string QueryLabel() => Short() ?? Name;

    public int QueryArmor()
    {
        var total = Armor + (int)Math.Round(QueryMod("armor")) + MarkArmor();
        foreach (var item in QueryEquipment()) total += item.Call<int>("QueryArmorValue");
        return total;
    }

    /// <summary>Bonuses to the attack roll other than level: natural, weapon, effects and traits, and Precision (Grace).</summary>
    public int QueryToHit()
    {
        var weapon = QueryEquipped("weapon");
        return ToHit + (weapon?.Call<int>("QueryToHit") ?? 0) + (int)Math.Round(QueryMod("tohit") + (weapon != null ? QueryMod("tohit_armed") : 0)) + QueryPrecision();
    }

    /// <summary>Attack gained per level. Players take it from their class.</summary>
    public virtual double QueryAttackRate() => AttackRate;

    /// <summary>Attack = round(attack rate x level) + QueryToHit(). The only place the rate is applied.</summary>
    public int QueryAttack() => (int)Math.Floor(QueryAttackRate() * Level + 0.5 + 1e-9) + QueryToHit();

    /// <summary>The defender's side of the hit roll besides armor: one point per level for everyone, plus Evasion (equipment and traits; nothing from Grace since section 8 of docs/ATTRIBUTES.md).</summary>
    public int QueryDefense() => Math.Max(0, Level - 1) + QueryEvasion();

    // ---- Rolls ----

    private static int Clamp(int value, int low, int high) => Math.Max(low, Math.Min(high, value));

    /// <summary>Chance in percent to dodge an attack.</summary>
    public int QueryDodge() => Clamp(Dodge + (int)Math.Round(QueryMod("dodge") + EquipmentStat("dodge")), 0, 75);

    /// <summary>Chance in percent to block a hit: 15 with a shield (or the creature's own), plus effects. 0 without one.</summary>
    public int QueryBlock()
    {
        var basis = QueryEquipped("shield") != null ? 15 : BlockNatural;
        if (basis <= 0) return 0;
        return Clamp(basis + (int)Math.Round(QueryMod("block")), 0, 90);
    }

    /// <summary>Chance in percent that a basic hit is a critical hit: 5 plus effects, traits and Critical Chance (Grace).</summary>
    public double QueryCrit() => QueryCritFor(-1);

    /// <summary>
    /// The critical chance of an attack, in percent: the action's own chance (a skill's 15) or the basic 5, plus effects and
    /// traits, plus Critical Chance from Grace and equipment; class modifiers apply to the total. The one place it is worked out.
    /// </summary>
    public double QueryCritFor(int actionChance)
    {
        var chance = (actionChance >= 0 ? actionChance : BaseCritChance) + Math.Round(QueryMod("crit")) + StatRaw("crit");
        chance *= 1 + ClassModifier("crit") / 100.0;
        return Math.Max(0, Math.Min(100, chance));
    }

    /// <summary>The defender's dodge roll, made before the attacker's hit roll. True if the attack is dodged.</summary>
    public bool RollDodge() => Random(100) < QueryDodge();

    private ObjectRef? UsedWeapon() => QueryMod("ignore_weapon") > 0 ? null : QueryEquipped("weapon");

    public int QueryDamageMin() => UsedWeapon() is { } w ? w.Call<int>("QueryDamageMin") : DamageMin + (int)Math.Round(QueryMod("unarmed_min"));

    public int QueryDamageMax() => UsedWeapon() is { } w ? w.Call<int>("QueryDamageMax") : DamageMax + (int)Math.Round(QueryMod("unarmed_max"));

    /// <summary>The category of the wielded weapon ("sword"), or "" when unarmed.</summary>
    public string QueryWeaponCategory() => QueryEquipped("weapon") is { } w ? w.Call<string>("QueryCategory") ?? "" : "";

    // ---- What an attack is: reach, damage type and kind (docs/specs/tags-and-saves.md sections 4 and 7) ----
    // The wielded weapon's tag if it has one, else the creature's own (a creature's tags describe its basic attack). A player's own tags are
    // empty, so an unarmed player has none and the readers below answer with their defaults.

    private string AttackTag(string family)
    {
        if (QueryEquipped("weapon") is { } w && w.Call<string>("QueryTagIn", family) is { Length: > 0 } fromWeapon) return fromWeapon;
        return QueryTagIn(family);
    }

    /// <summary>"melee", "ranged" or "thrown": the wielded weapon's reach, else the creature's own; "melee" for anything without one (a player's fists).</summary>
    public string QueryAttackReach() => AttackTag("reach") is { Length: > 0 } r ? r : "melee";

    /// <summary>"blunt", "slashing" or "piercing": the wielded weapon's, else the creature's own; "blunt" for fists.</summary>
    public string QueryAttackDamage() => AttackTag("damage") is { Length: > 0 } d ? d : "blunt";

    /// <summary>The kind of the wielded weapon ("sword"), else the creature's own ("bite"); "" for an unarmed player.</summary>
    public string QueryAttackKind() => AttackTag("kind");

    /// <summary>Does the attack come from a distance (a ranged or a thrown weapon)? Where "the wielded weapon is a bow" was asked.</summary>
    public bool QueryAtRange() => QueryAttackReach() is "ranged" or "thrown";

    /// <summary>Does the wielded weapon carry this tag? Skills that need a certain kind of weapon ask it (Aimed Shot: "ranged").</summary>
    public bool QueryWeaponHasTag(string tag) => QueryEquipped("weapon") is { } w && w.Call<bool>("HasTag", tag);

    private bool ActionAtRange(CombatAction action) => action.Reach != "" ? action.Reach is "ranged" or "thrown" : QueryAtRange();

    public bool QueryHasShield() => QueryEquipped("shield") != null;

    /// <summary>
    /// Healing from a spell: the base amount plus what the caster's traits add (Divine Knowledge) and Healing Power (Spirit and
    /// Insight), the percentages added together. Potions and food are not scaled. The one place spell healing is scaled.
    /// </summary>
    /// <summary>As ScaleHealing, for healing given to someone: to another than oneself the trait mod healing_others_pct adds its percentage as well.</summary>
    public int ScaleHealingFor(int amount, ObjectRef? target)
    {
        var scaled = ScaleHealing(amount);
        if (target != null && target != Self) scaled = Math.Max(1, (int)Math.Round(scaled * (1 + QueryMod("healing_others_pct") / 100.0), MidpointRounding.AwayFromZero));
        // What the one healed carries: the mod healing_received_pct (from an effect on them, say) adds its percentage to a healing that is scaled here.
        var received = target == null || target == Self ? QueryMod("healing_received_pct") : target.IsAlive ? target.Call<double>("QueryMod", "healing_received_pct") : 0;
        return Math.Abs(received) < 0.0001 ? scaled : Math.Max(1, (int)Math.Round(scaled * (1 + received / 100.0), MidpointRounding.AwayFromZero));
    }

    /// <summary>The seconds a named skill's effect lasts for this user: the skill's number, longer by the trait mod duration_pct_SKILLID (100 is twice as long). A skill asks it for each effect it places.</summary>
    public int QueryScaledDuration(string skillId, int seconds) =>
        Math.Max(1, (int)Math.Round(seconds * (1 + QueryMod("duration_pct_" + (skillId ?? "")) / 100.0), MidpointRounding.AwayFromZero));

    public int ScaleHealing(int amount) => Math.Max(1, (int)Math.Round(amount * (1 + (QueryMod("healing_pct") + QueryStat("healing_power")) / 100.0), MidpointRounding.AwayFromZero));

    /// <summary>
    /// Damage from a spell: the base amount plus what the caster's traits add (Arcane Mastery) and Spell Power (Insight and
    /// Spirit), the percentages added together. The one place spell damage is scaled.
    /// </summary>
    public int ScaleSpellDamage(int amount) => Math.Max(1, (int)Math.Round(amount * (1 + (QueryMod("spell_damage_pct") + QueryStat("spell_power")) / 100.0), MidpointRounding.AwayFromZero));

    /// <summary>
    /// Weapon and unarmed damage after the roll: Physical Power (Might) adds its percentage. The one place physical damage is
    /// scaled; the hit roll, multipliers, critical and block follow.
    /// </summary>
    public int ScalePhysicalDamage(int amount) => Math.Max(1, (int)Math.Round(amount * (1 + QueryStat("physical_power") / 100.0), MidpointRounding.AwayFromZero));

    protected int EquipmentVitalityBonus()
    {
        var total = 0;
        foreach (var item in QueryEquipment()) total += item.Call<int>("QueryMaxVitalityBonus");
        return total;
    }

    /// <summary>One line on how hurt this creature looks.</summary>
    public string HealthLine()
    {
        var percent = Vitality * 100 / Math.Max(1, QueryMaxVitality());
        var state = percent >= 100 ? "is unhurt"
            : percent >= 70 ? "has a few scratches"
            : percent >= 40 ? "is wounded"
            : percent >= 15 ? "is badly wounded"
            : "is near death";
        return $"{Cap(QueryLabel())} {state}.\n";
    }

    public override string Long() => base.Long() + HealthLine();

    public override string Stat() =>
        base.Stat() +
        $"  Level {Level}, Vitality {Vitality}/{QueryMaxVitality()}, gold {Gold}\n" +
        $"  Endurance {QueryEndurance()}/{QueryMaxEndurance()}, Focus {QueryFocus()}/{QueryMaxFocus()}\n" +
        $"  Regeneration per 10 s: Vitality {Num2(QueryVitalityRegen())}, Endurance {Num2(QueryEnduranceRegen())}, Focus {Num2(QueryFocusRegen())}\n" +
        $"  Damage {QueryDamageMin()}-{QueryDamageMax()}, attack {QueryAttack()} (rate {Num(QueryAttackRate())}), defense {QueryDefense()}, armor {QueryArmor()}, dodge {QueryDodge()}%, block {QueryBlock()}%, crit {Pct(QueryCrit())}%\n" +
        "  Attributes " + string.Join(", ", AttributeNames.Select(a => $"{a} {QueryAttribute(a)}")) + "\n" +
        $"  Effects of them: damage +{Pct(QueryStat("physical_power"))}%, to hit +{QueryPrecision()}, evasion +{QueryEvasion()}, crit +{Pct(StatRaw("crit"))}%, spell +{Pct(QueryStat("spell_power"))}%, healing +{Pct(QueryStat("healing_power"))}%, physical resistance {Pct(QueryStat("physical_resistance"))}%, mental resistance {Pct(QueryStat("mental_resistance"))}%\n" +
        EffectsStat() +
        $"  Peaceful {QueryPeaceful()}, enemies {enemies.Count(e => e.IsAlive)}\n" +
        TimingStat();

    /// <summary>Send text to this creature itself. Safe to call from any execution context.</summary>
    protected void Tell(string message) => TellObject(Self, message);

    // ---- Attributes (docs/ATTRIBUTES.md) ----
    // Six attributes on every living thing: Might, Grace, Vigor, Insight, Spirit, Resolve. Each derived statistic acts through how
    // far the attributes behind it stand above 5, the value every character starts from, so that a new character plays as before.
    // The rules read them only through QueryStat and the helpers beside it (QueryPrecision, QueryEvasion, QueryCritFor,
    // ScalePhysicalDamage, ScaleSpellDamage, ScaleHealing, RollPhysicalResistance), so that skill ranks, advanced classes and
    // equipment change a statistic in one place. The rule numbers are these constants.

    /// <summary>The six attributes, in the order they are shown.</summary>
    private static readonly string[] FrozenAttributeNames = { "might", "grace", "vigor", "insight", "spirit", "resolve" };
    /// <summary>A copy: the table itself cannot be changed from outside (docs/SANDBOX.md).</summary>
    public static string[] AttributeNames => (string[])FrozenAttributeNames.Clone();

    /// <summary>The value every character starts each attribute from; the derived effects count the points above it.</summary>
    public const int AttributeNeutral = 5;
    /// <summary>The basic critical chance in percent.</summary>
    public const double BaseCritChance = 5;
    private const double DamagePctPerMight = 2;      // Physical Power: weapon and unarmed damage +2% a point of Might above 5
    // Section 8 of docs/ATTRIBUTES.md (the owner's balance revision) set these three: Precision per 8 points, no Evasion from
    // Grace (the statistic stays, for equipment and traits), Critical Chance +0.25% a point.
    private const int GracePerPrecision = 8;         // Precision: +1 to hit for every 8 points of Grace above 5
    private const double CritPctPerGrace = 0.25;     // Critical Chance: +0.25% a point of Grace above 5
    private const double SpellPctPerInsight = 2, SpellPctPerSpirit = 1;   // Spell Power
    private const double HealPctPerSpirit = 2, HealPctPerInsight = 1;     // Healing Power
    private const double ResistPctPerPoint = 2, ResistPctMax = 75;        // Mental (Spirit, Resolve) and Physical (Vigor, Resolve) Resistance
    private const int CarryBase = 50, CarryPerMight = 5;                  // Carry Capacity in pounds (shown, not enforced)
    private const double GatherPerPoint = 1;         // Gathering Efficiency: harvest quality score +1 a point of Grace and of Insight above 5
    private const double CraftShiftPerPoint = 0.02;  // Crafting Aptitude: crafted quality shift +0.02 a point of Insight and of Resolve above 5
    /// <summary>A creature's attribute when its file names none: 4 + level / 2 (whole levels).</summary>
    private int CreatureAttribute() => 4 + Level / 2;

    /// <summary>A creature's own attributes, set in Create() (Attributes["might"] = 12): a bear is mighty, a spirit is not. Those not set follow the template by level.</summary>
    protected readonly Dictionary<string, int> Attributes = new();

    /// <summary>An attribute before equipment and effects. Creatures: their file's number or the template; players override it with their saved values.</summary>
    public virtual int QueryBaseAttribute(string name) =>
        !AttributeNames.Contains(name) ? 0 : Attributes.TryGetValue(name, out var value) ? value : CreatureAttribute();

    /// <summary>
    /// An attribute as the rules use it: the base, plus what equipment adds, plus what traits add (modifier key = the attribute's
    /// name). Timed effects do not change attributes: AddEffect is open to any object, and an attribute is not to be set from outside.
    /// </summary>
    public int QueryAttribute(string name)
    {
        if (!AttributeNames.Contains(name)) return 0;
        var total = QueryBaseAttribute(name) + (int)Math.Round(TraitMod(name));
        foreach (var item in QueryEquipment()) total += item.Call<int>("QueryAttributeBonus", name);
        return Math.Max(0, total);
    }

    /// <summary>All six, by name.</summary>
    public Dictionary<string, int> QueryAttributes() => AttributeNames.ToDictionary(a => a, QueryAttribute);

    /// <summary>Points of an attribute above the neutral 5 (never below 0).</summary>
    private int Above(string name) => Math.Max(0, QueryAttribute(name) - AttributeNeutral);

    /// <summary>A class modifier in percent for a key ("vitality", "crit"). Players sum their classes; creatures have none.</summary>
    protected virtual double ClassModifier(string key) => 0;

    private double EquipmentStat(string key)
    {
        var total = 0.0;
        foreach (var item in QueryEquipment()) total += item.Call<double>("QueryStatBonus", key);
        return total;
    }

    /// <summary>A derived statistic from the attributes and equipment, before class modifiers.</summary>
    private double StatRaw(string key)
    {
        var value = key switch
        {
            "physical_power" => DamagePctPerMight * Above("might"),
            "precision" => Above("grace") / GracePerPrecision,
            "evasion" => QueryMod("evasion"),                   // nothing from Grace (section 8); effects, traits and equipment may add
            "crit" => CritPctPerGrace * Above("grace"),
            "spell_power" => SpellPctPerInsight * Above("insight") + SpellPctPerSpirit * Above("spirit"),
            "healing_power" => HealPctPerSpirit * Above("spirit") + HealPctPerInsight * Above("insight"),
            "mental_resistance" => ResistPctPerPoint * (Above("spirit") + Above("resolve")),
            "authority" => Math.Max(Above("insight"), Above("resolve")),   // one point for each point above 5: lowers a target's save against a control effect (/secure/control); shown nowhere to players
            "physical_resistance" => ResistPctPerPoint * (Above("vigor") + Above("resolve")),
            "carry_capacity" => CarryBase + CarryPerMight * QueryAttribute("might"),
            "gathering" => GatherPerPoint * (Above("grace") + Above("insight")),
            "crafting" => CraftShiftPerPoint * (Above("insight") + Above("resolve")),
            _ => 0.0,
        };
        return value + EquipmentStat(key);
    }

    /// <summary>
    /// A derived statistic as the rules use it, in its own unit: physical_power, spell_power and healing_power in percent added to
    /// damage or healing; precision and evasion in points of the hit roll; crit in percent added to the critical chance;
    /// mental_resistance and physical_resistance in percent chance (at most 75); carry_capacity in pounds; gathering in points of
    /// the harvest quality score; crafting added to the crafted quality shift. Class modifiers apply after the formula.
    /// </summary>
    public double QueryStat(string key)
    {
        var value = StatRaw(key) * (1 + ClassModifier(key) / 100.0);
        if (key is "mental_resistance" or "physical_resistance") value = Math.Max(0, Math.Min(ResistPctMax, value));
        return value;
    }

    /// <summary>Precision: points added to the attack roll.</summary>
    public int QueryPrecision() => (int)Math.Floor(QueryStat("precision") + 1e-9);

    /// <summary>Evasion: points added to the defender's side of the hit roll.</summary>
    public int QueryEvasion() => (int)Math.Floor(QueryStat("evasion") + 1e-9);

    /// <summary>Carry Capacity in pounds. Shown, not enforced: there is no encumbrance yet.</summary>
    public int QueryCarryCapacity() => (int)Math.Round(QueryStat("carry_capacity"), MidpointRounding.AwayFromZero);

    /// <summary>A roll against a chance in percent, to a tenth of a percent.</summary>
    protected bool RollPercent(double chance) => chance > 0 && Random(1000) < (int)Math.Round(chance * 10, MidpointRounding.AwayFromZero);

    /// <summary>Physical Resistance: true if this creature resists a stagger, slow or knockdown. The one place it is rolled.</summary>
    public bool RollPhysicalResistance() => RollPercent(QueryStat("physical_resistance"));

    /// <summary>Mental Resistance: true if this creature shakes off fear, charm, confusion or another mind effect. Ready; nothing uses it yet.</summary>
    public bool RollMentalResistance() => RollPercent(QueryStat("mental_resistance"));

    /// <summary>The statistics as the owner's brief defines them, for display (score): name and value. The rules use QueryStat.</summary>
    public List<(string name, int value)> QueryStatDisplay()
    {
        var a = QueryAttributes();
        return new List<(string, int)>
        {
            ("Physical Power", a["might"] * 2 + Level / 2), ("Precision", a["grace"] * 2), ("Evasion", a["grace"] + Level / 2),
            ("Spell Power", a["insight"] * 2 + a["spirit"]), ("Healing Power", a["spirit"] * 2 + a["insight"]),
            ("Mental Resistance", a["spirit"] + a["resolve"]), ("Physical Resistance", a["vigor"] + a["resolve"]),
            ("Gathering Efficiency", a["grace"] + a["insight"]), ("Crafting Aptitude", a["insight"] + a["resolve"]),
        };
    }

    /// <summary>"his", "her", "its" or "their" for messages. Creatures say "its"; players override it.</summary>
    public virtual string QueryPossessive() => "its";

    /// <summary>A percentage to two decimals at most, without needless zeros: 5, 5.5, 5.25, 100.</summary>
    protected static string Pct(double value)
    {
        var text = Num2(value);
        if (text.EndsWith("0")) text = text.Substring(0, text.Length - 1);
        if (text.EndsWith("0")) text = text.Substring(0, text.Length - 1);
        return text.EndsWith(".") ? text.Substring(0, text.Length - 1) : text;
    }

    // ---- Vitality ----

    /// <summary>Restore Vitality, up to the maximum. Returns how many were restored.</summary>
    public int Heal(int amount)
    {
        if (Dead || amount <= 0) return 0;
        // The mod vitality_gain_pct (an effect or a trait): how much more, or less, of any Vitality given back stays. At -100 none does.
        if (QueryMod("vitality_gain_pct") is var gain && Math.Abs(gain) > 0.0001) amount = (int)Math.Round(amount * Math.Max(0, 1 + gain / 100.0), MidpointRounding.AwayFromZero);
        if (amount <= 0) return 0;
        var before = Vitality;
        Vitality = before + amount;
        ForgetDamageIfRecovered();
        return Vitality - before;
    }

    /// <summary>
    /// Lose Vitality from a source that tells its own story (damage over time, say). A creature that reaches 0 dies. The attacker,
    /// if any, becomes an enemy. A player with verbose on is shown the damage actually done: the one who dealt it "(+N damage)",
    /// the one who took it "(-N damage)", each on a line of its own, because the caller has no line to put it on.
    /// Attacks that have a combat line use ApplyDamage and FinishDamage and put DamageNote on that line instead.
    /// Armour does not apply (the damage is not a blow); a death by it is the ordinary death, with the call's source as the killer.  It does not look at the room: a caller
    /// that must not hurt anyone in a Safe room asks QuerySafe first (tests/damage_test.py).
    /// </summary>
    public void TakeDamage(int amount, ObjectRef? from) => TakeDamage(amount, from, "");

    /// <summary>As above, naming the damage's kind (an element: "fire", "frost", "shock", "holy", "shadow" or "poison"; see ApplyDamage).</summary>
    public void TakeDamage(int amount, ObjectRef? from, string kind)
    {
        if (Dead) return;
        var applied = ApplyDamage(amount, from, kind);
        if (applied >= 0)
        {
            if (from != null && from.IsAlive && from != Self && from.Call<string>("DamageNote", applied, true) is { Length: > 0 } dealt) TellObject(from, dealt.TrimStart() + "\n");
            if (DamageNote(applied, false) is { Length: > 0 } taken) Tell(taken.TrimStart() + "\n");
        }
        FinishDamage(from);
    }

    private readonly StringBuilder absorbed = new();

    /// <summary>
    /// The first half of taking damage: the Vitality are lost now and the result is returned, but a death waits for FinishDamage so
    /// that the caller can first say what happened. Returns the damage actually applied (after absorption, and no more than the
    /// Vitality the creature had), or -1 if nothing could be done (already dead, or no damage).
    /// </summary>
    public int ApplyDamage(int amount, ObjectRef? from) => ApplyDamage(amount, from, "");

    private string lastDamageKind = "";

    /// <summary>The kind of the damage this creature last took: an element ("fire"), a physical type ("slashing") or "" for damage that names none. Read-only.</summary>
    public string QueryLastDamageKind() => lastDamageKind;

    /// <summary>
    /// The damage's kind as the target may see it: a name of the element family ("fire", "frost", "shock", "holy", "shadow", "poison") or of the physical damage family
    /// ("blunt", "slashing", "piercing") of /secure/tags; anything else is read as "" (a kind is never a free word). It changes nothing about the damage: no creature
    /// has a weakness or a resistance to an element. The target's code sees it in OnDamaged and in QueryLastDamageKind.
    /// </summary>
    private string CleanKind(string? kind)
    {
        if (string.IsNullOrEmpty(kind) || kind.Length > 16) return "";
        var tags = LoadObject("/secure/tags");
        return tags.Call<string>("QueryFamilyOf", kind) is "element" or "damage" && tags.Call<bool>("QueryIsActive", kind) ? kind : "";
    }

    /// <summary>Called, after Vitality was lost, with what was lost, the kind of the damage ("" for none) and who dealt it. Override it to react to an element; it cannot change the damage.</summary>
    protected virtual void OnDamaged(int applied, string kind, ObjectRef? from) { }

    /// <summary>As above, naming the damage's kind (see CleanKind).</summary>
    public int ApplyDamage(int amount, ObjectRef? from, string kind)
    {
        if (Dead || amount <= 0) return -1;
        kind = CleanKind(kind);
        lastDamageKind = kind;
        ForgetDamageIfRecovered();
        if (from != null && from.IsAlive && from != Self && Environment(from) == Environment()) AddEnemy(from);
        amount = Absorb(amount);
        if (amount <= 0) return 0;
        var applied = Math.Min(amount, Vitality);
        if (amount >= Vitality && LiveEffects().Any(e => e.Event == "lethal" && e.Charges > 0))
        {
            // A one-shot against death: the bearer is left at a share of the maximum instead.
            var before = Vitality;
            var left = Math.Max(1, (int)Math.Round(QueryMaxVitality() * LiveEffects().First(e => e.Event == "lethal" && e.Charges > 0).Shot.GetValueOrDefault("share") / 100.0, MidpointRounding.AwayFromZero));
            Vitality = left;
            UseShot("lethal", "{name} holds death back: you are left with {vitality} Vitality.", Vitality.ToString());
            applied = Math.Max(0, before - Vitality);
            if (from != null && from.IsAlive && from != Self && from.Call<bool>("IsPlayerCharacter")) damageDealt[from] = damageDealt.GetValueOrDefault(from) + applied;
            Engaged();
            if (applied > 0) OnDamaged(applied, kind, from);
            return applied;
        }
        // A player's damage is recorded as the Vitality actually lost, for the sharing of experience.
        if (from != null && from.IsAlive && from != Self && from.Call<bool>("IsPlayerCharacter"))
            damageDealt[from] = damageDealt.GetValueOrDefault(from) + applied;
        Vitality -= amount;
        Engaged();
        if (applied > 0) OnDamaged(applied, kind, from);
        return applied;
    }

    /// <summary>The second half of taking damage: what absorbed damage has to say, then the death if the creature is out of Vitality.</summary>
    public void FinishDamage(ObjectRef? from)
    {
        if (absorbed.Length > 0) { var text = absorbed.ToString(); absorbed.Clear(); Tell(text); }
        if (!Dead && Vitality <= 0) Die(from); // the property, not the field: a creature whose Vitality was never read has hp -1, which means full
    }

    /// <summary>
    /// What verbose adds to a combat line for damage: " {green}(+2 damage){/}" for the one who dealt it, " {red}(-5 damage){/}" for the
    /// one who took it; "" when this creature has verbose off (creatures never have it on).
    /// </summary>
    public virtual string DamageNote(int applied, bool dealt) => "";

    /// <summary>What verbose adds to a line about healing received or given: " {green}(+4 Vitality){/}", or "".</summary>
    public virtual string HealNote(int healed) => "";

    // ---- Experience: shared by damage ----
    // Experience goes by the share of the damage each player dealt, among those still alive, in the room and awake when the
    // creature dies; a small bonus goes to the killing blow if it was a fair share of the work. The numbers are named here, once.

    /// <summary>The percent of a creature's experience that goes to the killing blow, if it earns it.</summary>
    protected const int KillingBlowPercent = 10;

    /// <summary>The killing blow earns its bonus only with at least this percent of an even share of the eligible damage (85 / the number of eligible players).</summary>
    protected const int KillingBlowFairPercent = 85;

    /// <summary>Is this creature too long without input to earn experience? Players override it; nothing else is ever idle.</summary>
    public virtual bool QueryIdle() => false;

    /// <summary>True while a player sits resting (docs/specs/rest.md). Creatures and NPCs never do.</summary>
    public virtual bool QueryResting() => false;

    /// <summary>Is this a body whose player's connection has dropped? Only a player's body can be; it takes no actions of its own.</summary>
    public virtual bool QueryLinkDead() => false;

    private void ForgetDamageIfRecovered()
    {
        if (damageDealt.Count > 0 && enemies.Count == 0 && Vitality >= QueryMaxVitality()) damageDealt.Clear();
    }

    /// <summary>
    /// The players who share this creature's death: those with damage recorded who are alive, in its room and not idle, with the
    /// damage each dealt. A player who struck the killing blow with no record (a wizard's "slay") counts alone, as before.
    /// </summary>
    protected List<(ObjectRef who, int damage)> EligibleDamage(ObjectRef? killer)
    {
        var room = Environment();
        var list = new List<(ObjectRef, int)>();
        if (room == null) return list;
        foreach (var kv in damageDealt)
            if (Eligible(kv.Key, room) && kv.Value > 0) list.Add((kv.Key, kv.Value));
        if (list.Count == 0 && killer != null && killer != Self && killer.Call<bool>("IsPlayerCharacter") && Eligible(killer, room)) list.Add((killer, 1));
        return list;
    }

    private bool Eligible(ObjectRef who, ObjectRef room) =>
        who.IsAlive && who.Call<bool>("IsPlayerCharacter") && !who.Call<bool>("IsDead") && who.Call<int>("QueryVitality") > 0 && Environment(who) == room && !who.Call<bool>("QueryIdle");

    /// <summary>
    /// Divide experience among the eligible players by damage. The killing blow (if it came from an eligible player who dealt at least
    /// 85 / N percent of the damage) gets 10% of the whole besides its share of the other 90%; otherwise all of it goes by damage.
    /// Each share is rounded down, at least 1. A lone contributor gets all of it.
    /// </summary>
    protected List<(ObjectRef who, int xp)> DivideExperience(int xp, ObjectRef? killer, List<(ObjectRef who, int damage)> eligible)
    {
        var result = new List<(ObjectRef, int)>();
        if (xp <= 0 || eligible.Count == 0) return result;
        long total = eligible.Sum(e => (long)e.damage);
        var bonusTo = eligible.FindIndex(e => e.who == killer);
        if (bonusTo >= 0 && (long)eligible[bonusTo].damage * eligible.Count * 100 < (long)KillingBlowFairPercent * total) bonusTo = -1;
        for (var i = 0; i < eligible.Count; i++)
        {
            long numerator = bonusTo >= 0
                ? (100 - KillingBlowPercent) * (long)eligible[i].damage + (i == bonusTo ? KillingBlowPercent * total : 0)
                : 100L * eligible[i].damage;
            result.Add((eligible[i].who, (int)Math.Max(1, xp * numerator / (100 * total))));
        }
        return result;
    }

    /// <summary>The creature dies. Monsters, players and bystanders override this.</summary>
    public virtual void Die(ObjectRef? killer)
    {
        if (Dead) return;
        Dead = true;
        ReportSlain(EligibleDamage(killer).Select(e => e.who).ToList());
        ResetCombat();
        Destruct();
    }

    // ---- Equipment ----

    /// <summary>
    /// Put an item from this creature's inventory into its slot. Replaces what was there. No messages. Not public: only the creature's
    /// own code (a player's wear and wield, which check who may use the piece; a creature's Create) dresses it, so no other object can
    /// dress a player in a piece its calling bars.
    /// </summary>
    protected bool Equip(ObjectRef item)
    {
        if (!item.IsAlive || Environment(item) != Self) return false;
        var slot = item.Call<string>("QuerySlot");
        if (string.IsNullOrEmpty(slot)) return false;
        equipment[slot] = item;
        return true;
    }

    public bool Unequip(string slot) => equipment.Remove(slot);

    /// <summary>The item in a slot, or null. Items that left the inventory are no longer equipped.</summary>
    public ObjectRef? QueryEquipped(string slot)
    {
        if (!equipment.TryGetValue(slot, out var item)) return null;
        if (item.IsAlive && Environment(item) == Self) return item;
        equipment.Remove(slot);
        return null;
    }

    public bool IsEquipped(ObjectRef item) => QueryEquipment().Contains(item);

    public List<ObjectRef> QueryEquipment()
    {
        var result = new List<ObjectRef>();
        foreach (var slot in equipment.Keys.ToList())
            if (QueryEquipped(slot) is { } item) result.Add(item);
        return result;
    }

    // ---- Reaction Time ----

    /// <summary>Add equipment's reaction modifiers here; pass 5 adds the load.</summary>
    protected virtual double Encumbrance() => 0;

    /// <summary>Base Reaction Time, before anything else.</summary>
    public double QueryBaseReaction() => BaseReaction;

    /// <summary>The sum of the reaction modifiers of everything equipped.</summary>
    public double QueryEquipmentReaction()
    {
        var total = 0.0;
        foreach (var item in QueryEquipment()) total += QueryItemReaction(item);
        return total;
    }

    /// <summary>One item's reaction modifier for this wearer: a weapon's is reduced by Improvised Combat, never below 0.</summary>
    public double QueryItemReaction(ObjectRef item)
    {
        var mod = item.Call<double>("QueryReactionMod");
        if (mod > 0 && item.Call<string>("QuerySlot") == "weapon") mod = Math.Max(0, mod - QueryMod("weapon_reaction_reduction"));
        return mod;
    }

    /// <summary>The product of all active haste and slow effects (and the traits that speed their owner). 1.0 when there are none.</summary>
    public double QuerySpeedFactor()
    {
        // Haste multiplies as it always did; the product of all the slows is held to 2.0, so no pile of slows stops a creature (docs/specs/tags-and-saves.md section 13).
        var factor = ExtraSpeedFactor();
        var slow = 1.0;
        foreach (var effect in LiveEffects())
        {
            if (effect.SpeedFactor > 1.0) slow *= effect.SpeedFactor;
            else factor *= effect.SpeedFactor;
        }
        return factor * Math.Min(2.0, slow);
    }

    /// <summary>A speed factor that does not come from a timed effect (a trait such as Battle Fury). 1.0 for none.</summary>
    protected virtual double ExtraSpeedFactor() => 1.0;

    /// <summary>Final Reaction Time = (base + equipment modifiers + encumbrance) x speed factor.</summary>
    public double QueryReaction() => (BaseReaction + QueryEquipmentReaction() + Encumbrance()) * QuerySpeedFactor();

    // ---- Timed effects ----

    private List<TimedEffect> LiveEffects()
    {
        var now = TimeMs();
        foreach (var id in effects.Keys.ToList())
        {
            var e = effects[id];
            if (e.Until <= now && e.Charges > 0) { ShotEnds(e, false); continue; } // a one-shot whose time ran out says so
            if ((e.Until <= now && e.TicksLeft <= 0) || (e.Mods.Count == 0 && e.Absorb <= 0 && Math.Abs(e.SpeedFactor - 1.0) < 0.0001 && e.TickSeconds <= 0 && e.Charges <= 0))
                effects.Remove(id);
        }
        return effects.Values.ToList();
    }

    /// <summary>
    /// A timed effect: the one mechanism for every temporary change. An effect with the same id replaces the old one;
    /// 0 seconds removes it. mods is "key=value;key=value" with keys tohit, tohit_armed, damage, armor, dodge, block, crit
    /// (additive; percentages for dodge, block and crit); speedFactor multiplies Reaction Time (0.8 is 20% haste);
    /// absorb is the number of damage points the effect soaks up before it is used up.
    /// </summary>
    public void AddEffect(string id, string name, int seconds, string mods, double speedFactor, int absorb)
    {
        if (Dead) return;
        if (seconds <= 0) { effects.Remove(id); return; }
        var effect = new TimedEffect
        {
            Id = id, Name = name, Until = TimeMs() + seconds * 1000L,
            SpeedFactor = Math.Max(0.1, Math.Min(10.0, speedFactor)), Absorb = Math.Max(0, absorb),
        };
        foreach (var part in mods.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=');
            if (pair.Length == 2 && ParseNumber(pair[1], out var value)) effect.Mods[pair[0].Trim()] = value;
        }
        effects[id] = effect;
    }

    /// <summary>Parse "-1" or "0.5" with a dot on every machine (mudlib code may not use cultures).</summary>
    private static bool ParseNumber(string text, out double value)
    {
        value = 0;
        text = text.Trim();
        var negative = text.StartsWith("-");
        if (negative) text = text.Substring(1);
        var parts = text.Split('.');
        if (parts.Length > 2 || parts[0].Length == 0 || !parts[0].All(char.IsDigit) || (parts.Length == 2 && (parts[1].Length == 0 || !parts[1].All(char.IsDigit)))) return false;
        var fraction = parts.Length == 2 ? double.Parse(parts[1]) / Math.Pow(10, parts[1].Length) : 0;
        value = (double.Parse(parts[0]) + fraction) * (negative ? -1 : 1);
        return true;
    }

    public void RemoveEffect(string id) => effects.Remove(id);

    /// <summary>
    /// Tie a running effect of this creature to the place it stands in: the effect ends the moment the creature is in another room, by whatever way (an exit, a
    /// flight, being moved), and the creature reads the line ("" for none). Only trusted code may; false if there is no such effect. Placing the effect again
    /// (AddEffect with the same id) unties it: call this again after it.
    /// </summary>
    public bool EndEffectOnMove(string id, string line = "")
    {
        if (Dead || !Self.IsAlive || !TrustedEffectCaller() || !effects.TryGetValue(id ?? "", out var effect) || (line ?? "").Length > 200) return false;
        effect.EndsOnMove = true;
        effect.MoveLine = line ?? "";
        return true;
    }

    public override void OnMoved(ObjectRef? from)
    {
        base.OnMoved(from);
        if (from == null || from == Environment()) return;
        foreach (var effect in LiveEffects().Where(e => e.EndsOnMove).ToList())
        {
            effects.Remove(effect.Id);
            if (effect.MoveLine != "") Tell(effect.MoveLine + "\n");
        }
        SettleWard();
    }

    /// <summary>
    /// End every running effect of a skill: the effect whose id is the skill's id and those whose ids begin with the skill's id and a dot ("guard.ward"),
    /// whatever kind (a timed effect, a tick, a one-shot). Returns how many were ended. Only trusted code may (a fork changed by a trainer calls it).
    /// </summary>
    public int EndEffectsOf(string skillId)
    {
        if (string.IsNullOrEmpty(skillId) || !TrustedEffectCaller()) return 0;
        var gone = effects.Keys.Where(k => k == skillId || k.StartsWith(skillId + ".", StringComparison.Ordinal)).ToList();
        foreach (var k in gone) effects.Remove(k);
        return gone.Count;
    }

    // ---- Effects that tick (damage or healing over time) ----

    private int tickGeneration;
    private const int MaxTicks = 200, MaxTickAmount = 10000, MaxTickDuration = 3600;

    /// <summary>
    /// An effect that ticks: every tickSeconds the bearer loses (amount below 0) or regains (above 0) that much Vitality, for seconds in all (a whole number of
    /// ticks: seconds / tickSeconds, the first after one tickSeconds). Damage goes through the normal damage path with armour NOT applied (an absorbing effect
    /// still takes its share), and the one who placed it, from, is credited with the kill and its experience as for any other damage (it shares experience only
    /// while in the room, alive and awake, as everyone does). A damage tick does nothing while the bearer stands in a Safe room, and a player's tick never
    /// hurts another player. One effect to an id: a new one replaces the old. Healing over time of every kind (food, a skill) shares one slot: a new
    /// healing effect replaces whatever healing effect the bearer has, whatever its id. Not saved; ends with the bearer's death. Only trusted code (a skill, an
    /// item, a daemon of the game's own trees) may place one; false if it was refused or the numbers are out of range.
    /// </summary>
    public bool AddTickEffect(string id, string name, int seconds, int tickSeconds, int amount, ObjectRef? from) =>
        AddTickEffect(id, name, seconds, tickSeconds, amount, from, "");

    /// <summary>As above, with the line the bearer reads at each tick: "{name}" and "{amount}" are filled in ("" for the default: "{name} soothes you. (+N Vitality)" or "{name} hurts you.").</summary>
    public bool AddTickEffect(string id, string name, int seconds, int tickSeconds, int amount, ObjectRef? from, string wording) =>
        AddTickEffect(id, name, seconds, tickSeconds, amount, from, wording, "");

    /// <summary>As above, with the damage's kind (an element; see ApplyDamage) for a damage tick.</summary>
    public bool AddTickEffect(string id, string name, int seconds, int tickSeconds, int amount, ObjectRef? from, string wording, string kind)
    {
        if (Dead || !Self.IsAlive || !TrustedEffectCaller() || string.IsNullOrEmpty(id) || id.Length > 40 || (name ?? "").Length > 60 || (wording ?? "").Length > 200) return false;
        if (amount == 0 || Math.Abs(amount) > MaxTickAmount || tickSeconds < 1 || seconds < tickSeconds || seconds > MaxTickDuration || seconds / tickSeconds > MaxTicks) return false;
        if (amount < 0 && from != null && from != Self && from.IsAlive && from.Call<bool>("IsPlayerCharacter") && IsPlayerCharacter()) return false; // players do not fight each other
        if (from != null && !from.IsAlive) from = null;
        if (amount > 0) foreach (var other in effects.Values.Where(e => e.TickAmount > 0).Select(e => e.Id).ToList()) effects.Remove(other); // one healing slot
        var effect = new TimedEffect
        {
            Id = id, Name = name ?? id, Until = TimeMs() + (seconds / tickSeconds) * tickSeconds * 1000L, TickSeconds = tickSeconds, TickAmount = amount,
            TicksLeft = seconds / tickSeconds, TickFrom = from, TickWording = wording ?? "", TickKind = amount < 0 ? CleanKind(kind) : "", Generation = ++tickGeneration,
        };
        effects[id] = effect;
        var generation = effect.Generation;
        CallOut(() => OnTickEffect(id, generation), tickSeconds);
        return true;
    }

    /// <summary>Ticks the effect on this id has left (0 if none).</summary>
    public int QueryTicksLeft(string id) => effects.TryGetValue(id ?? "", out var e) ? e.TicksLeft : 0;

    private void OnTickEffect(string id, int generation)
    {
        if (Dead || !Self.IsAlive) return;
        if (!effects.TryGetValue(id, out var effect) || effect.Generation != generation || effect.TicksLeft <= 0) return;
        effect.TicksLeft--;
        var name = Cap(effect.Name);
        var from = effect.TickFrom != null && effect.TickFrom.IsAlive ? effect.TickFrom : null;
        if (effect.TicksLeft <= 0) effects.Remove(id);
        else CallOut(() => OnTickEffect(id, generation), effect.TickSeconds);
        if (effect.TickAmount > 0)
        {
            var healed = Heal(effect.TickAmount);
            if (healed > 0)
            {
                var line = effect.TickWording != "" ? effect.TickWording.Replace("{name}", name).Replace("{amount}", healed.ToString()) : $"{name} soothes you. (+{healed} Vitality)";
                Tell(line + HealNote(healed) + "\n");
            }
            return;
        }
        if (Environment() is { } room && room.Call<bool>("QuerySafe")) return; // no damage in a place where nobody may be hurt
        var applied = ApplyDamage(-effect.TickAmount, from, effect.TickKind);
        if (applied >= 0)
        {
            var line = effect.TickWording != "" ? effect.TickWording.Replace("{name}", name).Replace("{amount}", applied.ToString()) : $"{name} hurts you.";
            Tell(line + DamageNote(applied, false) + "\n");
            if (from != null && from != Self && from.Call<string>("DamageNote", applied, true) is { Length: > 0 } dealt) TellObject(from, dealt.TrimStart() + "\n");
        }
        FinishDamage(from);
    }

    private void ClearTickEffects()
    {
        foreach (var id in effects.Where(kv => kv.Value.TickSeconds > 0 || kv.Value.Charges > 0).Select(kv => kv.Key).ToList()) effects.Remove(id);
    }

    // ---- One-shots: a timed effect with charges that an event uses up ----

    private const int MaxCharges = 20, MaxShotSeconds = 3600;
    private static readonly string[] ShotEvents = { "incoming_blow", "outgoing_blow", "lethal" };

    /// <summary>
    /// A one-shot: a timed effect with a number of charges that an event uses up, for at most seconds. The events: "incoming_blow" (the next blow that
    /// would land on the bearer: options "block=1" stops it whole, "miss=1" makes it miss), "outgoing_blow" (the next blow the bearer lands: "bonus=50"
    /// adds that percent to its damage, "crit=1" makes it a critical hit; either or both) and "lethal" (damage of any kind that would kill the bearer instead
    /// leaves them at "share=25" percent of their maximum Vitality). The blow events are used by blows only (what a hit roll decides, a creature's too), never by a
    /// tick or a spell's damage; "lethal" is used by any damage. An outgoing blow is used up by one that lands, not by a miss or a dodge. When the last charge
    /// is used or the time runs out the effect ends with a line to the bearer. One effect to an id: a new one replaces the old. Only trusted code may place
    /// one (as for a tick); false if refused or the options are wrong.
    /// </summary>
    public bool AddOneShot(string id, string name, int seconds, string eventName, int charges, string options) => AddOneShot(id, name, seconds, eventName, charges, options, "");

    /// <summary>As above, with lines: "when it is used|when its last charge is gone|when its time runs out" ("{name}" is filled in; an empty part keeps the default).</summary>
    public bool AddOneShot(string id, string name, int seconds, string eventName, int charges, string options, string wording)
    {
        if (Dead || !Self.IsAlive || !TrustedEffectCaller() || string.IsNullOrEmpty(id) || id.Length > 40 || (name ?? "").Length > 60 || (wording ?? "").Length > 300) return false;
        if (Array.IndexOf(ShotEvents, eventName ?? "") < 0 || charges < 1 || charges > MaxCharges || seconds < 1 || seconds > MaxShotSeconds) return false;
        var shot = new Dictionary<string, double>();
        foreach (var part in (options ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=');
            if (pair.Length != 2 || !ParseNumber(pair[1], out var value)) return false;
            shot[pair[0].Trim()] = value;
        }
        switch (eventName)
        {
            case "incoming_blow":
                if (shot.GetValueOrDefault("block") > 0 == shot.GetValueOrDefault("miss") > 0) return false; // exactly one of the two modes
                break;
            case "outgoing_blow":
                if (shot.GetValueOrDefault("bonus") <= 0 && shot.GetValueOrDefault("crit") <= 0) return false;
                if (shot.GetValueOrDefault("bonus") > 1000) return false;
                break;
            case "lethal":
                if (shot.GetValueOrDefault("share") < 1 || shot.GetValueOrDefault("share") > 100) return false;
                break;
        }
        var effect = new TimedEffect
        {
            Id = id, Name = name ?? id, Until = TimeMs() + seconds * 1000L, Event = eventName!, Charges = charges, Shot = shot, ShotWording = wording ?? "",
            Generation = ++tickGeneration,
        };
        effects[id] = effect;
        var generation = effect.Generation;
        CallOut(() => { if (effects.TryGetValue(id, out var e) && e.Generation == generation) LiveEffects(); }, seconds + 0.1);
        return true;
    }

    /// <summary>The charges the one-shot on this id has left (0 if none).</summary>
    public int QueryCharges(string id) => LiveEffects().FirstOrDefault(e => e.Id == (id ?? "") && e.Charges > 0)?.Charges ?? 0;

    private string ShotLine(TimedEffect effect, int part, string fallback, string vitality = "")
    {
        var words = effect.ShotWording.Split('|');
        var line = part < words.Length && words[part] != "" ? words[part] : fallback;
        return line.Replace("{name}", Cap(effect.Name)).Replace("{vitality}", vitality);
    }

    /// <summary>A one-shot ends: its last charge is gone (used) or its time ran out. The bearer is told.</summary>
    private void ShotEnds(TimedEffect effect, bool used)
    {
        effects.Remove(effect.Id);
        effect.Charges = 0;
        if (!Dead && Self.IsAlive) Tell(ShotLine(effect, used ? 1 : 2, used ? $"{Cap(effect.Name)} is spent." : $"{Cap(effect.Name)} fades.") + "\n");
    }

    /// <summary>Use a charge of the first live one-shot of this event, telling the bearer what it did; null if there is none. The effect ends if that was its last.</summary>
    private TimedEffect? UseShot(string eventName, string fallbackLine, string vitality = "")
    {
        var effect = LiveEffects().FirstOrDefault(e => e.Event == eventName && e.Charges > 0);
        if (effect == null) return null;
        effect.Charges--;
        if (!Dead && Self.IsAlive) Tell(ShotLine(effect, 0, fallbackLine, vitality) + "\n");
        if (effect.Charges <= 0) ShotEnds(effect, true);
        return effect;
    }

    /// <summary>
    /// The attacker's own call, from its Attack, once a blow has been rolled to land on this creature: "block" (the blow is stopped whole), "miss" (it is made to
    /// miss), or "" (nothing). One charge of an incoming_blow one-shot is used. Nothing else can use a charge.
    /// </summary>
    public string TakeIncomingShot(ObjectRef attacker)
    {
        if (Dead || !Self.IsAlive || attacker == null || PreviousObject() != attacker || !attacker.IsAlive) return "";
        var room = Environment();
        var dark = room != null && room.Call<string>("QueryLightState") == "dark";
        var by = dark ? "something" : attacker.Call<string>("QueryLabel") ?? "it";
        var effect = LiveEffects().FirstOrDefault(e => e.Event == "incoming_blow" && e.Charges > 0);
        if (effect == null) return "";
        var block = effect.Shot.GetValueOrDefault("block") > 0;
        UseShot("incoming_blow", block ? $"{Cap(effect.Name)} turns {by}'s blow aside." : $"{Cap(effect.Name)} turns {by}'s blow wide: it misses you.");
        return block ? "block" : "miss";
    }

    public bool QueryHasEffect(string id) => LiveEffects().Any(e => e.Id == id);

    /// <summary>
    /// Haste (factor below 1) or slow (above 1) on Reaction Time, for this many seconds. 20% haste is 0.8,
    /// 20% slow is 1.2. It is a timed effect like any other.
    /// </summary>
    public void AddSpeedEffect(string id, double factor, int seconds)
    {
        // Physical Resistance: a slow may be shaken off. (The wizard's speed command uses AddEffect, which never is.)
        if (factor > 1.0 && seconds > 0 && !Dead && RollPhysicalResistance())
        {
            if (Environment() is { } room) TellRoom(room, $"{Cap(QueryLabel())} shakes off the slowing.\n");
            return;
        }
        AddEffect(id, factor < 1.0 ? "Haste" : "Slow", seconds, "", factor, 0);
    }

    public void RemoveSpeedEffect(string id) => RemoveEffect(id);

    /// <summary>A named modifier: the sum over active effects and the owner's traits and class.</summary>
    public double QueryMod(string key)
    {
        var total = TraitMod(key);
        foreach (var effect in LiveEffects()) if (effect.Mods.TryGetValue(key, out var value)) total += value;
        return total;
    }

    /// <summary>A modifier that comes from the owner's traits and class rather than from an effect. Players override it.</summary>
    protected virtual double TraitMod(string key) => 0;

    private int Absorb(int amount)
    {
        foreach (var effect in LiveEffects())
        {
            if (effect.Absorb <= 0) continue;
            var soaked = Math.Min(effect.Absorb, amount);
            effect.Absorb -= soaked;
            amount -= soaked;
            absorbed.Append($"{effect.Name} absorbs {soaked} damage.\n");
            if (amount <= 0) break;
        }
        return amount;
    }

    /// <summary>The active effects with their remaining seconds, for score: "Blessing (42 s)". One with no name (the second half of another) is left out.</summary>
    public List<string> QueryEffectLines()
    {
        var now = TimeMs();
        return LiveEffects().Where(e => e.Name != "").Select(e => $"{e.Name} ({Math.Max(0, (e.Until - now + 999) / 1000)} s)").ToList();
    }

    private string EffectsStat()
    {
        var lines = QueryEffectLines();
        return lines.Count == 0 ? "" : "  Effects: " + string.Join(", ", lines) + "\n";
    }

    // ---- Resources ----

    public virtual int QueryMaxEndurance() => MaxEndurance;

    public virtual int QueryMaxFocus() => MaxFocus;

    public virtual double QueryEnduranceRegen() => EnduranceRegen;

    public virtual double QueryFocusRegen() => FocusRegen;

    /// <summary>Vitality regained per 10 seconds out of combat. Creatures do not regenerate; players override it.</summary>
    public virtual double QueryVitalityRegen() => 0;

    /// <summary>A number with two decimal places, the same on every machine: 9.90, 0.80.</summary>
    protected static string Num2(double value)
    {
        var hundredths = (long)Math.Round(value * 100, MidpointRounding.AwayFromZero);
        var sign = hundredths < 0 ? "-" : "";
        hundredths = Math.Abs(hundredths);
        return sign + (hundredths / 100) + "." + (hundredths % 100).ToString().PadLeft(2, '0');
    }

    /// <summary>
    /// Bring Endurance and Focus up to the present. Regeneration is lazy: nothing ticks, the amount regained since the last
    /// call is worked out here at the current rate (doubled in a safe room, faster out of combat for those with the trait).
    /// </summary>
    private void SettleResources()
    {
        BeforeSettle();
        SettleCore();
    }

    /// <summary>Called before regeneration is settled: a player uses it to notice that sitting down has ended (the room changed, a fight began).</summary>
    protected virtual void BeforeSettle() { }

    /// <summary>A multiplier on Endurance and Focus regeneration that comes from the character's own state: a seated player's recovery (docs/specs/rest.md).</summary>
    protected virtual double RegenStateFactor() => 1.0;

    /// <summary>Settle regeneration up to now at the rates in force until now. Call it before anything changes a rate.</summary>
    protected void SettleCore()
    {
        var now = TimeMs();
        var maxEndurance = QueryMaxEndurance();
        var maxFocus = QueryMaxFocus();
        if (stamina < 0 || stamina > maxEndurance) stamina = stamina < 0 ? maxEndurance : maxEndurance;
        if (mana < 0 || mana > maxFocus) mana = mana < 0 ? maxFocus : maxFocus;
        if (resourceTime == 0) resourceTime = now;
        var tens = (now - resourceTime) / 10000.0;
        resourceTime = now;
        if (tens <= 0) return;
        var factor = RegenStateFactor();
        var room = Environment();
        if (room != null && room.Call<bool>("QuerySafe")) factor *= 2;
        if (!QueryInCombat()) factor *= 1 + QueryMod("regen_out");
        stamina = Math.Min(maxEndurance, stamina + QueryEnduranceRegen() * factor * tens);
        mana = Math.Min(maxFocus, mana + QueryFocusRegen() * factor * tens);
    }

    public int QueryEndurance() { SettleResources(); return (int)Math.Floor(stamina + 1e-9); }

    public int QueryFocus() { SettleResources(); return (int)Math.Floor(mana + 1e-9); }

    /// <summary>Pay Endurance and Focus together. False, and nothing is paid, if either is short.</summary>
    public bool SpendResources(int enduranceCost, int focusCost)
    {
        SettleResources();
        if (stamina + 1e-9 < enduranceCost || mana + 1e-9 < focusCost) return false;
        stamina -= enduranceCost;
        mana -= focusCost;
        return true;
    }

    /// <summary>Give back resources (an interrupted action), up to the maximum.</summary>
    public void RefundResources(int enduranceAmount, int focusAmount)
    {
        SettleResources();
        stamina = Math.Min(QueryMaxEndurance(), stamina + enduranceAmount);
        mana = Math.Min(QueryMaxFocus(), mana + focusAmount);
    }

    /// <summary>Fill Endurance and Focus.</summary>
    public void FillResources()
    {
        stamina = QueryMaxEndurance();
        mana = QueryMaxFocus();
        resourceTime = TimeMs();
    }

    /// <summary>Set Endurance and Focus to exact values (wizard tools and tests).</summary>
    public void SetResources(int enduranceValue, int focusValue)
    {
        SettleResources();
        stamina = Clamp(enduranceValue, 0, QueryMaxEndurance());
        mana = Clamp(focusValue, 0, QueryMaxFocus());
    }

    /// <summary>The delay of an action in milliseconds: (final Reaction Time + action modifier + action Recovery) x 2 s.</summary>
    private long DelayMs(CombatAction a) => Math.Max(0, (long)Math.Round((QueryReaction() + a.ReactionMod + a.Recovery) * UnitMs));

    /// <summary>The preparation of an action in milliseconds, never longer than its total delay.</summary>
    private long PrepMs(CombatAction a) => Math.Min(DelayMs(a), Math.Max(0, (long)Math.Round(a.Preparation * UnitMs)));

    /// <summary>The delay in seconds of an action of this creature, as stat shows it.</summary>
    public double QueryDelay(CombatAction a) => DelayMs(a) / 1000.0;

    /// <summary>Seconds between this creature's basic actions (its first listed action, or the wielded weapon's attack). For "consider".</summary>
    public double QueryTypicalDelay() => QueryDelay(actions.Count > 0 ? actions[0] : BasicAttack());

    /// <summary>True if the creature has more than one kind of action.</summary>
    public bool QueryVariedAttacks() => actions.Count > 1;

    // ---- Actions ----

    /// <summary>
    /// Declare an action this creature can take. preparation and recovery are in time units (2 s each),
    /// windUp is a verb phrase shown when the preparation begins, damageMultiplier scales an attack.
    /// A creature with no declared action uses the plain attack of its weapon (or its fists).
    /// </summary>
    protected CombatAction AddCombatAction(string id, string name, double preparation = 0, double recovery = 0.5,
        string windUp = "", int damageMultiplier = 1, double reactionMod = 0, string strike = "", string kind = "attack",
        string reach = "", string damage = "", string tagKind = "")
    {
        var action = new CombatAction
        {
            Id = id, Name = name, Preparation = preparation, Recovery = recovery, WindUp = windUp,
            DamageMultiplier = damageMultiplier, ReactionMod = reactionMod, Strike = strike, Kind = kind,
            Reach = reach, Damage = damage, TagKind = tagKind,
        };
        actions.Add(action);
        return action;
    }

    /// <summary>A declared action by id, or null.</summary>
    protected CombatAction? FindAction(string id)
    {
        foreach (var action in actions) if (action.Id == id) return action;
        return null;
    }

    /// <summary>All declared actions.</summary>
    protected List<CombatAction> Actions() => actions;

    /// <summary>The plain attack with the wielded weapon, or unarmed (Recovery 0.5).</summary>
    protected CombatAction BasicAttack()
    {
        var weapon = QueryEquipped("weapon");
        var recovery = weapon != null ? weapon.Call<double>("QueryRecovery") : 0.5;
        return new CombatAction { Id = "attack", Name = weapon != null ? "Attack" : "Unarmed attack", Recovery = recovery };
    }

    /// <summary>
    /// How many actions this creature has chosen since this fight began (0 while choosing the first). Potions
    /// and other queued actions do not count. For patterns: "every third action" is ActionsTaken % 3 == 2.
    /// </summary>
    protected int ActionsTaken() => actionsTaken;

    /// <summary>
    /// The next action when this creature is ready and has an enemy. Players, and creatures with one declared action,
    /// need no override: the default is the first declared action, or the basic attack of the weapon.
    /// </summary>
    protected virtual CombatAction ChooseAction(ObjectRef target) => actions.Count > 0 ? actions[0] : BasicAttack();

    /// <summary>The effect of an action whose kind is not "attack" or "use". Own kinds (a battle cry, a summons) go here.</summary>
    protected virtual void Special(CombatAction action, ObjectRef? target) { }

    // ---- Combat: fights ----

    /// <summary>Why this creature cannot attack the target, or null if it can.</summary>
    public string? CanFight(ObjectRef enemy)
    {
        if (Dead) return "You are in no state to fight.";
        if (!enemy.IsAlive || enemy.Call<bool>("IsDead")) return "That is already dead.";
        if (!enemy.Call<bool>("IsCreature")) return "You cannot fight that.";
        if (enemy == Self) return "Attacking yourself would not help.";
        if (IsPlayerCharacter() && enemy.Call<bool>("IsPlayerCharacter")) return "Players cannot fight each other.";
        var room = Environment();
        if (room == null || Environment(enemy) != room) return "That is not here.";
        if (room.Call<bool>("QuerySafe")) return "A calm lies over this place; nobody may fight here.";
        if (enemy.Call<bool>("QueryPeaceful")) return $"{Cap(enemy.Call<string>("QueryLabel") ?? "It")} is no threat to you.";
        if (enemy.Call<string>("FightRefusal", Self) is { Length: > 0 } refusal) return refusal;
        return null;
    }

    /// <summary>
    /// Begin fighting. Both sides add each other as enemies. False if it is not allowed. A player's fight is started only by the player's own
    /// commands (kill, a skill): no other object can start a fight on a player's behalf, so none can claim the ranged opening for them either.
    /// </summary>
    public bool StartFight(ObjectRef enemy) => !IsPlayerCharacter() && BeginFight(enemy, false, false);

    /// <summary>
    /// The player's own choice to start a fight (the kill and skill commands). The one who starts it acts as soon as it is ready; a bow in
    /// their hands also delays the target's first action by RangedOpening seconds (docs/specs/hollow-expansion.md section 1).
    /// </summary>
    protected bool OpenFight(ObjectRef enemy) => BeginFight(enemy, false, true);

    /// <summary>
    /// Start a fight. The one who starts it acts as soon as it is ready. A creature that is drawn in (drawn is
    /// true: it joins a fight someone else started) and the one attacked cannot begin their first action
    /// until their own Reaction Time x 2 seconds have passed.
    /// </summary>
    protected bool BeginFight(ObjectRef enemy, bool drawn) => BeginFight(enemy, drawn, false);

    /// <summary>Seconds added to the first action of a creature that is attacked by someone with a bow in their hands, on top of its Reaction Time. Never when the creature starts the fight.</summary>
    protected const int RangedOpening = 2;

    // True only for the moment BeginFight asks the target to add this creature as an enemy, when this creature chose the fight with a bow.
    private bool openingShot;

    /// <summary>Is this creature, at this very moment, starting a fight by its own choice with a bow? Read by the target while it is being drawn in; always false otherwise.</summary>
    public bool QueryOpeningShot() => openingShot;

    // True only for the moment BeginFight asks the target to add this creature as an enemy, when this creature chose the fight while unnoticed
    // (a sneaking Scout: docs/specs/sneak.md). The target then loses a second Reaction Time before its first action.
    private bool surprising;

    /// <summary>Is this creature, at this very moment, starting a fight from hiding? Read by the target while it is being drawn in; always false otherwise.</summary>
    public bool QuerySurprising() => surprising;

    /// <summary>Is this creature unnoticed as it chooses to attack (sneaking)? Only a player character can be.</summary>
    protected virtual bool OpeningUnseen() => false;

    private bool BeginFight(ObjectRef enemy, bool drawn, bool chosen)
    {
        if (CanFight(enemy) != null) return false;
        var fresh = !enemies.Contains(enemy);
        var wasInCombat = QueryInCombat();
        if (drawn && !wasInCombat) DelayFirstAction();
        AddEnemyCore(enemy);
        openingShot = chosen && !drawn && fresh && !wasInCombat && QueryAtRange();
        surprising = chosen && !drawn && fresh && !wasInCombat && OpeningUnseen();
        try { enemy.Call("AddEnemy", Self); }
        finally { openingShot = false; surprising = false; }
        if (!fresh) return true;
        // A character's own choice to attack a faction's own. One who only answers a blow has chosen nothing.
        if (chosen && !drawn && IsPlayerCharacter() && enemy.Call<string>("QueryFaction") is { Length: > 0 })
            try { LoadObject("/secure/factions").Call("Struck", enemy); }
            catch (MudRuntimeException) { }

        var room = Environment()!;
        var unseen = room.Call<string>("QueryLightState") == "dark";
        var label = unseen ? "something" : QueryLabel();
        var theirs = unseen ? "something" : enemy.Call<string>("QueryLabel") ?? "it";
        Tell($"You attack {theirs}.\n");
        TellObject(enemy, $"{Cap(label)} attacks you!\n");
        TellRoom(room, $"{Cap(label)} attacks {theirs}!\n", Self, enemy);
        foreach (var other in AllInventory(room))
            if (other != Self && other != enemy) other.Call("JoinFight", Self, enemy);
        return true;
    }

    /// <summary>Another creature has made this one its enemy. Unless this one is already fighting, its first action is delayed by its Reaction Time.</summary>
    public void AddEnemy(ObjectRef enemy)
    {
        if (Dead || enemy == Self || !enemy.IsAlive || PreviousObject() != enemy || !enemy.Call<bool>("IsCreature")) return; // only a creature itself makes itself someone's enemy (BeginFight): no other object can start a fight for it
        if (!enemies.Contains(enemy) && !QueryInCombat())
        {
            DelayFirstAction();
            if (enemy.Call<bool>("QueryOpeningShot")) DelayActionBy(RangedOpening); // a bow in the attacker's hands: this one has to close the distance first
            if (enemy.Call<bool>("QuerySurprising")) readyAt += (long)Math.Round(QueryReaction() * UnitMs); // surprised: the first-action delay is doubled
            Ambushed(enemy);
        }
        AddEnemyCore(enemy);
    }

    /// <summary>Another creature has just made this one its enemy and no fight was on. A seated player gets up and loses a little more time.</summary>
    protected virtual void Ambushed(ObjectRef enemy) { }

    /// <summary>Put off this one's next action by a further number of seconds.</summary>
    protected void DelayActionBy(int seconds) => readyAt += seconds * 1000L;

    private void AddEnemyCore(ObjectRef enemy)
    {
        if (Dead || enemy == Self || !enemy.IsAlive) return;
        if (!enemies.Contains(enemy)) enemies.Add(enemy);
        absentSince.Remove(enemy);
        if (!wasFighting) fightSerial++; // a new fight: what may be done once in a fight may be done again
        wasFighting = true;
        Kick();
        Engaged();
    }

    /// <summary>
    /// Called when this creature has been drawn into a fight or has taken damage: it has something to recover from. Creatures use it to start
    /// their recovery watch (/std/npc); players do nothing.
    /// </summary>
    protected virtual void Engaged() { }

    /// <summary>
    /// Bring this creature back to its best after a fight: full Vitality, Endurance and Focus, no harmful timed effect or binding, and no memory
    /// of who hurt it. True if it had been wounded. Players are never restored this way (they heal and rest as characters do).
    /// </summary>
    protected bool RestoreAfterFight()
    {
        var wounded = Vitality < QueryMaxVitality();
        Vitality = QueryMaxVitality();
        FillResources();
        ClearHarmfulEffects();
        damageDealt.Clear();
        return wounded;
    }

    /// <summary>
    /// Remove what harms this creature: timed effects that slow it or lower a number, and the bars, restraints and movement bar placed on it by
    /// others. Its own boosts and a ward are left to run out.
    /// </summary>
    protected void ClearHarmfulEffects()
    {
        foreach (var effect in LiveEffects())
            if (effect.SpeedFactor > 1.0 + 0.0001 || effect.Mods.Values.Any(v => v < 0) || effect.TickAmount < 0) effects.Remove(effect.Id);
        ClearFightBars();
        moveBarUntil = 0;
    }

    private void DelayFirstAction()
    {
        var until = TimeMs() + (long)Math.Round(QueryReaction() * UnitMs);
        if (until > readyAt) readyAt = until;
    }

    /// <summary>Make this enemy the one attacked first. A player's "kill" uses it to switch targets. False if it is not an enemy.</summary>
    public bool Focus(ObjectRef enemy)
    {
        var index = enemies.IndexOf(enemy);
        if (index < 0) return false;
        if (index > 0)
        {
            enemies.RemoveAt(index);
            enemies.Insert(0, enemy);
        }
        return true;
    }

    public void ForgetEnemy(ObjectRef enemy)
    {
        enemies.Remove(enemy);
        absentSince.Remove(enemy);
        if (provokedBy == enemy) provokedBy = null;
        CheckFightOver();
    }

    // ---- Combat: a forced target ----

    private ObjectRef? provokedBy;
    private long provokedUntil;

    /// <summary>
    /// Make this creature turn on one enemy for this many seconds: it joins the fight with them if it was not in it, and every action it begins in that time is
    /// against them while they are here, whoever comes first in its list. A later provocation replaces the earlier. It says nothing and rolls nothing: the skill
    /// asks /secure/control first how strongly it holds. Never on a player. Only trusted code may; 0 seconds releases it. False if refused, or if the two may not fight.
    /// </summary>
    public bool Provoke(ObjectRef by, int seconds)
    {
        if (Dead || !Self.IsAlive || IsPlayerCharacter() || by == null || by == Self || !by.IsAlive || !TrustedEffectCaller() || seconds < 0 || seconds > 600) return false;
        if (seconds == 0) { if (provokedBy == by) provokedBy = null; return true; }
        if (!enemies.Contains(by) && !BeginFight(by, false, false)) return false;
        provokedBy = by;
        provokedUntil = TimeMs() + seconds * 1000L;
        return true;
    }

    /// <summary>The one this creature is made to fight now, or null.</summary>
    public ObjectRef? QueryProvokedBy()
    {
        if (provokedBy != null && (provokedUntil <= TimeMs() || !provokedBy.IsAlive || provokedBy.Call<bool>("IsDead") || !enemies.Contains(provokedBy))) provokedBy = null;
        return provokedBy;
    }

    /// <summary>Drop every enemy, and make them drop this creature.</summary>
    public void ClearEnemies()
    {
        foreach (var enemy in enemies.ToList())
            if (enemy.IsAlive) enemy.Call("ForgetEnemy", Self);
        enemies.Clear();
        absentSince.Clear();
        CheckFightOver();
    }

    /// <summary>Tell a room two versions of a line: the full one where there is light to see by, the other in the dark (docs/specs/light.md, section 5).</summary>
    protected void TellRoomLit(ObjectRef room, string fullText, string darkText, params ObjectRef[] exclude) =>
        TellRoom(room, room.Call<string>("QueryLightState") == "dark" ? darkText : fullText, exclude);

    /// <summary>How many of this creature's enemies are in the room with it (the dark look says "Something is fighting you" for each).</summary>
    public int QueryEnemiesHere() { var room = Environment(); return enemies.Count(e => e.IsAlive && Environment(e) == room); }

    /// <summary>Does this creature see in the dark as in a lit room? Players do not; a monster does unless its file says otherwise (docs/specs/light.md).</summary>
    public virtual bool QueryDarkSight() => false;

    /// <summary>Is there an enemy in the room right now?</summary>
    public bool QueryInCombat()
    {
        var room = Environment();
        return room != null && enemies.Any(e => e.IsAlive && Environment(e) == room);
    }

    public bool QueryFightingWith(ObjectRef other) => enemies.Contains(other);

    /// <summary>The enemies in the order they will be attacked.</summary>
    protected List<ObjectRef> Enemies() => enemies.Where(e => e.IsAlive).ToList();

    private ObjectRef? FirstPresentEnemy()
    {
        var room = Environment();
        if (room != null && provokedBy != null && QueryProvokedBy() is { } forced && Environment(forced) == room) return forced;
        return room == null ? null : enemies.FirstOrDefault(e => e.IsAlive && Environment(e) == room);
    }

    private void CheckFightOver()
    {
        if (enemies.Count == 0) ForgetDamageIfRecovered();
        if (enemies.Count > 0 || !wasFighting) return;
        wasFighting = false;
        provokedBy = null;
        actionsTaken = 0;
        ClearFightBars();
        FightEnded();
    }

    /// <summary>Drop dead enemies and enemies that have been away for 30 seconds; a safe room ends every fight.</summary>
    private void PruneEnemies()
    {
        var room = Environment();
        if (room != null && room.Call<bool>("QuerySafe")) { ClearEnemies(); return; }
        var now = TimeMs();
        foreach (var enemy in enemies.ToList())
        {
            if (!enemy.IsAlive || enemy.Call<bool>("IsDead")) { ForgetEnemy(enemy); continue; }
            if (room != null && Environment(enemy) == room) { absentSince.Remove(enemy); continue; }
            if (!absentSince.TryGetValue(enemy, out var since)) absentSince[enemy] = now;
            else if (now - since >= ForgetMs) ForgetEnemy(enemy);
        }
        CheckFightOver();
    }

    /// <summary>The last word on outgoing damage, after the roll and before it is applied.</summary>
    protected virtual int ModifyDamage(int damage, ObjectRef target) => damage;

    /// <summary>Called once when the last enemy is gone and the fight is over.</summary>
    protected virtual void FightEnded() { }

    /// <summary>Per-heartbeat work for subclasses (regeneration, idle actions). Combat does not use heartbeats.</summary>
    protected virtual void Tick() { }

    /// <summary>Should the heartbeat keep running?</summary>
    protected virtual bool NeedsHeartBeat() => false;

    /// <summary>Called when another living thing comes within reach. ThisPlayer() is that thing.</summary>
    protected virtual void Noticed(ObjectRef other) { }

    public override void Init()
    {
        var other = ThisPlayer();
        if (other == null || other == Self || !other.IsAlive) return;
        Noticed(other);
        if (enemies.Contains(other)) Kick(); // an enemy came back within the 30 seconds
    }

    public override void HeartBeat()
    {
        if (Dead) return;
        Tick();
        if (Self.IsAlive && !NeedsHeartBeat()) SetHeartBeat(false);
    }

    // ---- Combat: the clock ----

    /// <summary>A link-dead body drops what it had queued and what it was preparing (nothing comes back); it goes on with ordinary attacks only.</summary>
    protected void AbandonActions()
    {
        queued = null;
        queuedTarget = null;
        if (phase != "preparing") return;
        phase = "recovering";
        current = null;
        currentTarget = null;
        paidEndurance = 0;
        paidFocus = 0;
        readyAt = TimeMs();
        Schedule(readyAt);
    }

    /// <summary>Forget everything in progress: the call-out, the current and the queued action. A revived player starts clean.</summary>
    protected void ResetCombat()
    {
        chain++;
        if (timerId != 0) RemoveCallOut(timerId);
        timerId = 0;
        phase = "idle";
        current = null;
        currentTarget = null;
        queued = null;
        readyAt = TimeMs();
        actionsTaken = 0;
        ClearTickEffects(); // a burn or a healing does not outlast the death it follows
    }

    /// <summary>
    /// Make sure the one call-out of this combatant is set for the next thing that has to happen: the end of a wind-up,
    /// or the moment it is ready. Safe to call at any time and as often as you like; it never leaves two call-outs.
    /// </summary>
    private void Kick()
    {
        if (Dead || !Self.IsAlive) return;
        if (phase == "preparing") Schedule(resolveAt);
        else Schedule(readyAt);
    }

    private void Schedule(long at)
    {
        var now = TimeMs();
        var due = Math.Max(at, now);
        if (timerId != 0)
        {
            if (timerDue == due) return;
            RemoveCallOut(timerId);
            timerId = 0;
        }
        var token = ++chain;
        timerDue = due;
        timerId = CallOut(() => OnTimer(token), (due - now) / 1000.0);
    }

    private void OnTimer(int token)
    {
        if (token != chain) return; // an older chain, cancelled
        timerId = 0;
        if (Dead || !Self.IsAlive) return;
        var now = TimeMs();
        if (phase == "preparing")
        {
            var action = current!;
            var target = currentTarget;
            phase = "recovering";
            Resolve(action, target);
            if (Dead || !Self.IsAlive) return;
            Schedule(readyAt);
            return;
        }
        if (now < readyAt) { Schedule(readyAt); return; } // ready time was pushed back
        phase = "idle";
        current = null;
        currentTarget = null;
        TryBegin();
    }

    /// <summary>Ready: take the queued action if there is one, else, with an enemy present, whatever ChooseAction says.</summary>
    private void TryBegin()
    {
        if (Dead || !Self.IsAlive) return;
        PruneEnemies();
        if (Dead || !Self.IsAlive) return;
        var action = queued;
        queued = null;
        var target = FirstPresentEnemy();
        if (action != null && queuedTarget != null && queuedTarget.IsAlive && Environment(queuedTarget) == Environment()) target = queuedTarget;
        queuedTarget = null;
        if (action != null && action.Item != null && (!action.Item.IsAlive || Environment(action.Item) != Self))
        {
            Tell("You no longer have what you meant to use.\n");
            action = null;
        }
        if (action != null && action.WaitSeconds > 0 && action.Skill != null && QuerySkillWaitLeft(action.Id) > 0)
        {
            Tell(SkillWaitRefusal(action.Id, action.Name) + "\n");
            action = null;
        }
        if (action != null && action.OncePerFight && FightUseRefusal(action.Id, action.Name) is { } spent)
        {
            Tell(spent + "\n");
            action = null;
        }
        if (action != null && !CanPay(action))
        {
            Tell($"You no longer have the strength or the focus for {action.Name}.\n");
            action = null;
        }
        if (action == null)
        {
            if (target == null)
            {
                // Nothing to do. Remembered enemies that are away are forgotten after 30 seconds.
                if (absentSince.Count > 0) Schedule(absentSince.Values.Min() + ForgetMs);
                return;
            }
            action = ChooseAction(target);
            actionsTaken++;
        }
        var chosen = action;
        if (!ApplyBars(ref chosen, ref target)) return;
        Begin(chosen, target);
    }

    /// <summary>Start an action now: announce the wind-up, resolve at once if there is none, and set the Ready Time.</summary>
    private void Begin(CombatAction action, ObjectRef? target)
    {
        paidEndurance = 0;
        paidFocus = 0;
        if (action.EnduranceCost > 0 || action.FocusCost > 0)
        {
            if (!SpendResources(action.EnduranceCost, action.FocusCost)) { Tell($"You cannot pay for {action.Name}.\n"); return; }
            paidEndurance = action.EnduranceCost;
            paidFocus = action.FocusCost;
        }
        if (action.ConsumeItem != "" && !UseUpCarried(action.ConsumeItem))
        {
            RefundResources(paidEndurance, paidFocus);
            paidEndurance = 0;
            paidFocus = 0;
            Tell($"You have nothing to use for {action.Name}.\n");
            return;
        }
        var now = TimeMs();
        if (action.WaitSeconds > 0 && action.Skill != null) skillWaits[action.Id] = now + action.WaitSeconds * 1000L;
        if (action.OncePerFight) fightUses[action.Id] = (fightSerial, now);
        var prep = PrepMs(action);
        lastActionId = action.Id; lastActionName = action.Name; lastActionAt = now; lastActionSpecial = actions.Count > 1 && actions[0] != action && actions.Contains(action);
        current = action;
        currentTarget = target;
        actionStart = now;
        resolveAt = now + prep;
        readyAt = now + DelayMs(action);
        var room = Environment();
        if (prep > 0 && action.WindUp != "" && room != null) TellRoom(room, $"{Cap(QueryLabel())} {action.WindUp}...\n");
        if (prep > 0)
        {
            phase = "preparing";
            spoilForgiven = 0;
            Schedule(resolveAt);
            return;
        }
        phase = "recovering";
        Resolve(action, target);
        if (Dead || !Self.IsAlive) return;
        Schedule(readyAt);
    }

    /// <summary>The effect of an action. A target that died or left makes it wasted.</summary>
    private void Resolve(CombatAction action, ObjectRef? target)
    {
        var room = Environment();
        if (room == null) return;
        if (action.Kind == "use")
        {
            if (action.Item != null && action.Item.IsAlive && Environment(action.Item) == Self) action.Item.Call("Consume", Self);
            return;
        }
        var present = target != null && target.IsAlive && !target.Call<bool>("IsDead") && (Environment(target) == room || Environment(target) == Self);
        if (action.Kind == "attack" && present && action.MaxTargets <= 1 && StrayTarget(target!) is { } stray)
        {
            StrayBlow(stray, action);
            return;
        }
        if (action.Kind == "attack")
        {
            if (!present)
            {
                if (action.Preparation > 0) TellRoom(room, $"{Cap(QueryLabel())}'s blow finds nothing to hit.\n");
                PruneEnemies();
                return;
            }
            if (ActionReach(action) == "melee")
            {
                if (QueryRestrainedFrom(target!))
                {
                    // A melee bar placed while the blow was winding up still holds: the blow does not fall.
                    var line = $"You may not strike {target!.Call<string>("QueryLabel")} in melee.";
                    if (IsPlayerCharacter()) Tell(line + "\n"); else TellRoom(room, $"{Cap(QueryLabel())} starts toward {target!.Call<string>("QueryLabel")}, stops, and holds back.\n");
                    return;
                }
                target!.Call("LapseRestraintFrom", Self); // striking in person lifts a bar the other put on this one
            }
            if (action.Strike != "") TellRoom(room, $"{Cap(QueryLabel())} {action.Strike}\n");
            strikingSkill = action.Skill?.Call<string>("QueryId") ?? "";
            strikingMax = action.MaxTargets;
            try
            {
                // Several targets: the named one first, then the others in order (each one's blows are made before the next one's).
                var struck = new List<ObjectRef> { target! };
                if (action.MaxTargets > 1) struck.AddRange(JoinExtraTargets(target!, action.MaxTargets));
                foreach (var each in struck)
                {
                    if (each != target && (!each.IsAlive || each.Call<bool>("IsDead") || Environment(each) != room || Dead || !Self.IsAlive)) continue;
                    if (each != target && ActionReach(action) == "melee")
                    {
                        if (QueryRestrainedFrom(each)) continue; // a bar on melee against this one: it is passed over
                        each.Call("LapseRestraintFrom", Self);
                    }
                    for (var blow = 0; blow < Math.Max(1, action.Hits); blow++)
                    {
                        if (blow > 0 && (!each.IsAlive || each.Call<bool>("IsDead") || Environment(each) != room || Dead || !Self.IsAlive)) break;
                        Attack(each, action);
                    }
                    if (Dead || !Self.IsAlive) break;
                }
            }
            finally { strikingSkill = ""; strikingMax = 1; }
        }
        else if (action.Kind == "skill" && action.Skill != null && action.Skill.IsAlive)
        {
            strikingSkill = action.Skill.Call<string>("QueryId") ?? "";
            strikingMax = action.MaxTargets;
            try { action.Skill.Call("Resolve", Self, present ? target : null); }
            finally { strikingSkill = ""; strikingMax = 1; }
        }
        else Special(action, present ? target : null);
        if (!Dead && Self.IsAlive) PruneEnemies();
    }

    // ---- A blow gone astray (the mod misdirect) ----

    /// <summary>
    /// The mod misdirect (a percentage, from an effect): the chance that this creature's single-target attack is aimed at another creature in the room
    /// instead, its own friends included. Returns that creature, or null: no such mod, the roll kept the aim, or there is nobody else it could strike
    /// (CanFight: no Safe room, no protected or peaceful creature, no player for a player).
    /// </summary>
    private ObjectRef? StrayTarget(ObjectRef aimedAt)
    {
        var chance = QueryMod("misdirect");
        var room = Environment();
        if (chance <= 0 || room == null || !RollPercent(chance)) return null;
        var others = AllInventory(room).Where(e => e != Self && e != aimedAt && e.IsAlive && e.Call<bool>("IsCreature") && CanFight(e) == null).ToList();
        return others.Count == 0 ? null : others[Random(others.Count)];
    }

    /// <summary>One attack on somebody it was not meant for. It starts no fight: two creatures that were not enemies before it are not enemies after it.</summary>
    private void StrayBlow(ObjectRef stray, CombatAction action)
    {
        var room = Environment();
        if (room == null) return;
        var strangers = !enemies.Contains(stray);
        TellRoom(room, $"{Cap(QueryLabel())} lashes out at the wrong target!\n", Self);
        Tell("You lash out at the wrong target!\n");
        for (var blow = 0; blow < Math.Max(1, action.Hits); blow++)
        {
            if (Dead || !Self.IsAlive || !stray.IsAlive || stray.Call<bool>("IsDead") || Environment(stray) != room) break;
            Attack(stray, action);
        }
        if (strangers && !IsPlayerCharacter() && stray.IsAlive && !stray.Call<bool>("IsPlayerCharacter"))
        {
            enemies.Remove(stray);
            stray.Call("ForgiveStray", Self);
        }
        if (!Dead && Self.IsAlive) PruneEnemies();
    }

    /// <summary>A creature whose blow went astray asks the creature it struck to think no more of it. Only between creatures, and only the one that struck may ask.</summary>
    public void ForgiveStray(ObjectRef by)
    {
        if (PreviousObject() != by || by == Self || IsPlayerCharacter() || by.Call<bool>("IsPlayerCharacter")) return;
        enemies.Remove(by);
    }

    private string strikingSkill = "";
    private int strikingMax = 1;

    // ---- Several targets (a skill's MaxTargets) ----

    /// <summary>
    /// The other enemies a skill with several targets reaches after the named one, up to max in all: enemies already fighting this creature first, in the
    /// order they joined, then any other creature in the room that it may fight (CanFight: no Safe room, no protected or peaceful creature, no player for
    /// a player). A creature acting does not turn on other creatures that are not already its enemies, only on players. Nothing is changed.
    /// </summary>
    private List<ObjectRef> ExtraTargets(ObjectRef primary, int max)
    {
        var list = new List<ObjectRef>();
        var room = Environment();
        if (room == null || max <= 1) return list;
        bool Fits(ObjectRef e) => e != Self && e != primary && e.IsAlive && !list.Contains(e) && e.Call<bool>("IsCreature") && Environment(e) == room && CanFight(e) == null;
        foreach (var e in Enemies())
            if (list.Count < max - 1 && Fits(e)) list.Add(e);
        if (list.Count < max - 1)
            foreach (var e in AllInventory(room))
                if (list.Count < max - 1 && Fits(e) && (IsPlayerCharacter() || e.Call<bool>("IsPlayerCharacter"))) list.Add(e);
        return list;
    }

    /// <summary>The extra targets, each made an enemy now if it was not one (it joins the fight: "You attack X."), in order.</summary>
    private List<ObjectRef> JoinExtraTargets(ObjectRef primary, int max)
    {
        var extras = ExtraTargets(primary, max);
        foreach (var e in extras)
            if (!enemies.Contains(e)) BeginFight(e, false, false);
        return extras.Where(e => e.IsAlive && !e.Call<bool>("IsDead")).ToList();
    }

    /// <summary>
    /// For a spell or other skill that does its own work in Resolve: the targets of this use, the named one first and then up to MaxTargets - 1 others as
    /// above (each not yet fighting this creature joins the fight). Only the skill being resolved may ask, from real code in a trusted tree; anyone
    /// else, or a skill with no MaxTargets, gets the named target alone, or nothing if it is not present. Each target has its own rolls and saving throw: the skill makes them.
    /// </summary>
    public List<ObjectRef> TargetsForSkill(ObjectRef? primary)
    {
        var result = new List<ObjectRef>();
        var caller = PreviousObject();
        if (Dead || primary == null || !primary.IsAlive || primary.Call<bool>("IsDead") || Environment(primary) != Environment()) return result;
        result.Add(primary);
        if (strikingSkill == "" || strikingMax <= 1 || caller == null || !caller.IsAlive || caller.Call<string>("QueryId") != strikingSkill || !TrustedEffectCaller()) return result;
        result.AddRange(JoinExtraTargets(primary, strikingMax));
        return result;
    }

    /// <summary>
    /// The skill whose blow or spell this creature is landing at this moment ("arcane_bolt"), or "" for a plain attack or anything else.
    /// A creature that dies asks its killer, to count a killing blow struck with a skill (docs/specs/skill-ranks.md, Unlocks). Read-only.
    /// </summary>
    public string QueryStrikingSkill() => strikingSkill;

    /// <summary>
    /// The words of a blow (docs/specs/tags-and-saves.md section 6, /secure/blows): the ladder is chosen from the action's own reach, damage type and
    /// kind, else the attacker's (the wielded weapon's, else the creature's own); fists and an attack with no tags keep the plain words.
    /// </summary>
    private (string you, string them, string how) BlowWords(CombatAction action, int tier)
    {
        var blows = LoadObject("/secure/blows");
        var ladder = blows.Call<string>("QueryLadder", action.TagKind != "" ? action.TagKind : AttackTag("kind"), action.Reach != "" ? action.Reach : AttackTag("reach"),
            action.Damage != "" ? action.Damage : AttackTag("damage")) ?? "plain";
        var parts = (blows.Call<string>("QueryWords", ladder, tier) ?? "hit|hits|").Split('|');
        return (parts[0], parts.Length > 1 ? parts[1] : parts[0] + "s", parts.Length > 2 ? parts[2] : "");
    }

    /// <summary>
    /// The skill's own wording for this blow (/std/skill BlowWords), as the three views of the sentence (attacker after "You", target after the
    /// attacker's name, room after it), or null: the action has no skill, the skill gives none, or it does not give one for this rung.
    /// </summary>
    private string[]? SkillBlowWords(CombatAction action, int tier, string theirs, string possessive)
    {
        if (action.Skill == null || !action.Skill.IsAlive) return null;
        var lines = action.Skill.Call<List<string>>("QueryBlowWords");
        if (lines == null || lines.Count == 0) return null;
        var views = (lines.Count == 4 ? lines[Math.Clamp(tier, 0, 3)] : lines[0]).Split('|');
        if (views.Length != 3) return null;
        return new[]
        {
            views[0].Replace("{target}", theirs).Replace("{their}", possessive),
            views[1].Replace("{target}", "you").Replace("{their}", possessive),
            views[2].Replace("{target}", theirs).Replace("{their}", possessive),
        };
    }

    private void Attack(ObjectRef target, CombatAction action)
    {
        var room = Environment();
        if (room == null) return;
        // The light of the room (docs/specs/light.md): in the dark nobody is named, and a creature that cannot see fights worse.
        var light = LoadObject("/secure/light");
        var lightLevel = light.Call<int>("QueryLevel", room);
        var dark = lightLevel < 0;
        var label = dark ? "Something" : Cap(QueryLabel());
        var self_ = dark ? "something" : QueryLabel();
        var theirs = dark ? "something" : target.Call<string>("QueryLabel") ?? "it";

        // 0. A ward on the defender refuses the blow before anything is rolled.
        if (target.Call<int>("QueryWard") > 0 && target.Call<bool>("ConsumeWard", Self, ActionReach(action), RollPlainBlow())) return;

        // 1. The defender's dodge, before the hit roll.
        if (!action.NoDodge && target.Call<bool>("RollDodge"))
        {
            Tell($"{Cap(theirs)} dodges your attack.\n");
            TellObject(target, $"You dodge {self_}'s attack.\n");
            TellRoom(room, $"{Cap(theirs)} dodges {self_}'s attack.\n", Self, target);
            target.Call("NoteBlowAvoided", Self);
            action.Skill?.Call("OnMiss", Self, target);
            return;
        }

        // 2. d20 + Attack against 10 + Armor + Defense. A natural 20 always hits, a natural 1 always misses.
        var roll = Random(20) + 1;
        var need = 10 + target.Call<int>("QueryArmor") + target.Call<int>("QueryDefense");
        var lightPenalty = lightLevel >= 1 ? 0 : light.Call<int>("ToHitPenalty", lightLevel, ActionAtRange(action), QueryDarkSight());
        // What a skill adds against this very target, and what the marks on the target add for this attacker (a mark for a number of blows is used up here).
        var against = (action.Skill?.Call<int>("QueryToHitAgainst", Self, target) ?? 0) + target.Call<int>("TakeMarkToHit", Self);
        var hit = roll == 20 || (roll != 1 && roll + QueryAttack() + action.ToHitBonus + lightPenalty + against >= need);
        var forcedMiss = false;
        if (hit && target.Call<string>("TakeIncomingShot", Self) is { Length: > 0 } incoming)
        {
            if (incoming == "block")
            {
                // stopped whole: no damage and no rider
                Tell($"{Cap(theirs)} turns your blow aside entirely.\n");
                TellRoom(room, $"{Cap(theirs)} turns {self_}'s blow aside.\n", Self, target);
                return;
            }
            hit = false; // made to miss: it reads as any miss
            forcedMiss = true;
        }
        // A trait may turn a melee swing that failed its hit roll (not one made to miss, and never a dodge) into a glancing blow: a share of the damage,
        // never a critical hit, no rider.
        var glancing = 0.0;
        if (!hit && !forcedMiss && ActionReach(action) == "melee") glancing = Math.Clamp(QueryMod("glancing"), 0, 100);
        if (!hit && glancing <= 0)
        {
            Tell($"You miss {theirs}.\n");
            TellObject(target, $"{label} misses you.\n");
            TellRoom(room, $"{label} misses {theirs}.\n", Self, target);
            target.Call("NoteBlowAvoided", Self);
            action.Skill?.Call("OnMiss", Self, target);
            return;
        }

        // 3. Damage: the roll, flat bonuses, the creature's own rule, the action's multipliers.
        var low = QueryDamageMin();
        var high = Math.Max(low, QueryDamageMax());
        // A skill may add a fixed amount to the weapon's blow (a different one against targets with a tag), and a trait may add one while a named effect is on the user
        // (the mod "damage_while_EFFECTID"). Both are part of the roll, so Physical Power scales them with the rest.
        var flat = action.BonusDamage;
        if (action.BonusTag != "" && (target.Call<List<string>>("QueryTags") ?? new List<string>()).Contains(action.BonusTag)) flat = action.BonusVsAmount;
        flat += action.Skill?.Call<int>("QueryDamageAgainst", Self, target) ?? 0;
        foreach (var live in LiveEffects()) flat += (int)Math.Round(QueryMod("damage_while_" + live.Id));
        var damage = ScalePhysicalDamage(Math.Max(1, low + Random(high - low + 1) + (int)Math.Round(QueryMod("damage")) + flat));
        damage = Math.Max(1, ModifyDamage(damage, target)) * Math.Max(1, action.DamageMultiplier);
        // Against a target below a share of its Vitality a skill may have another factor (replacing its ordinary one).
        var factor = action.DamageFactor;
        if (action.LowShare > 0 && target.Call<int>("QueryVitality") * 100.0 < action.LowShare * target.Call<int>("QueryMaxVitality")) factor = action.LowFactor;
        // The skill's own word on its factor against this target (a mark it reads, say): 0 leaves the factor as it is.
        if (action.Skill?.Call<double>("QueryFactorAgainst", Self, target) is > 0 and var own_) factor = own_;
        if (Math.Abs(factor - 1.0) > 0.0001) damage = Math.Max(1, (int)Math.Round(damage * factor, MidpointRounding.AwayFromZero));
        // A trait may add a damage percentage against creatures with a tag (the mod "damage_vs_TAG").
        var versus = 0.0;
        foreach (var tag in target.Call<List<string>>("QueryTags") ?? new List<string>()) versus += QueryMod("damage_vs_" + tag);
        if (Math.Abs(versus) > 0.0001) damage = Math.Max(1, (int)Math.Round(damage * (1 + versus / 100.0), MidpointRounding.AwayFromZero));
        if (glancing > 0) damage = Math.Max(1, (int)Math.Round(damage * glancing / 100.0, MidpointRounding.AwayFromZero));
        // A one-shot of the bearer's next blow that lands: more damage, and/or a certain critical hit.
        var lucky = glancing > 0 ? null : UseShot("outgoing_blow", "{name} lends your blow its force.");
        if (lucky != null && lucky.Shot.GetValueOrDefault("bonus") > 0) damage = Math.Max(1, (int)Math.Round(damage * (1 + lucky.Shot["bonus"] / 100.0), MidpointRounding.AwayFromZero));

        // 4. Critical hit, then the defender's block.
        var critical = glancing <= 0 && ((lucky != null && lucky.Shot.GetValueOrDefault("crit") > 0) || RollPercent(QueryCritFor(action.CritChance)));
        if (critical) damage = Math.Max(1, (int)Math.Round(damage * 1.5, MidpointRounding.AwayFromZero));
        var blocked = Random(100) < target.Call<int>("QueryBlock");
        if (blocked) damage = Math.Max(1, damage / 2);

        // The opener's cap (Aimed Shot): after every other step, a share of the target's maximum Vitality that depends on the level difference.
        var capped = false;
        if (action.Opener && action.Skill != null)
        {
            var capPercent = action.Skill.Call<int>("QueryOpenerCapPercent", Level - target.Call<int>("QueryLevel"));
            var most = Math.Max(1, (int)((long)capPercent * target.Call<int>("QueryMaxVitality") / 100));
            if (capPercent > 0 && damage > most) { damage = most; capped = true; }
        }

        // The damage is applied first, so that the lines can say how much of it really was; the death waits until they are told.
        var applied = Math.Max(0, target.Call<int>("ApplyDamage", damage, Self, action.Element != "" ? action.Element : action.Damage != "" ? action.Damage : AttackTag("damage")));
        // The wording follows the damage really dealt (not what a dying target had left to lose beyond it) as a share of the target's
        // MAXIMUM Vitality: under 10% scratch/graze, under 25% hit/shoot, under 40% hit hard/shoot squarely, from 40% smash brutally/clean through.
        var share = applied * 100 / Math.Max(1, target.Call<int>("QueryMaxVitality"));
        var tier = share < 10 ? 0 : share < 25 ? 1 : share < 40 ? 2 : 3;
        var mine = DamageNote(applied, true);
        var theirNote = target.Call<string>("DamageNote", applied, false) ?? "";
        var (youWord, themWord, how) = BlowWords(action, tier);
        var youSays = $"You {youWord} {theirs}{how}.";
        var targetSays = $"{label} {themWord} you{how}.";
        var roomSays = $"{label} {themWord} {theirs}{how}.";
        if (SkillBlowWords(action, tier, theirs, dark ? "its" : QueryPossessive()) is { } own)
        {
            youSays = $"You {own[0]}.";
            targetSays = $"{label} {own[1]}.";
            roomSays = $"{label} {own[2]}.";
        }
        if (glancing > 0)
        {
            youSays = $"You strike a glancing blow on {theirs}.";
            targetSays = $"{label} strikes a glancing blow on you.";
            roomSays = $"{label} strikes a glancing blow on {theirs}.";
        }
        Tell(youSays + (critical ? " A critical hit!" : "") + (blocked ? $" {Cap(theirs)} blocks part of the blow." : "") + mine + "\n");
        TellObject(target, targetSays + (critical ? " A critical hit!" : "") + (blocked ? " You block part of the blow." : "") + theirNote + "\n");
        TellRoom(room, roomSays + (critical ? " A critical hit!" : "") + (blocked ? $" {Cap(theirs)} blocks part of the blow." : "") + "\n", Self, target);
        if (capped) Tell($"The shot is true, but {theirs} twists away at the last moment and takes only part of it.\n");
        target.Call("FinishDamage", Self);
        if (target.IsAlive && !target.Call<bool>("IsDead")) target.Call("SpoilPreparation", Self); // a shot being aimed at this moment is spoiled
        if (glancing <= 0) action.Skill?.Call("OnHit", Self, target, damage);
        // The weapon's own word on a blow that landed (a coating on the blade, say). Told of a killing blow too: the target may be dead or gone.
        if (glancing <= 0 && !Dead && Self.IsAlive) UsedWeapon()?.Call("BlowLanded", Self, target, applied);
        // A trait of the defender: a blow it blocked staggers the attacker.
        if (blocked && target.IsAlive && !target.Call<bool>("IsDead") && !Dead && target.Call<double>("QueryMod", "block_stagger") is > 0 and var shove)
        {
            TellObject(target, $"Your block throws {self_} off balance.\n");
            Stagger(shove, target);
        }
    }

    // ---- Combat: interrupts ----

    /// <summary>
    /// The first interrupt (docs/CLASS_SYSTEM.md section 4). An action in its Preparation is cancelled: half its resource
    /// cost is lost (the other half comes back) and half its Recovery is still paid. Otherwise the Ready Time is pushed
    /// back by the given seconds. Returns true if an action was interrupted.
    /// </summary>
    public bool Stagger(double seconds, ObjectRef? by)
    {
        if (Dead || !Self.IsAlive) return false;
        // Stagger immunity (the mod stagger_immune, from a trait or a timed effect "stagger_immune=1"): nothing takes hold, and whoever tried is told.
        if (QueryMod("stagger_immune") > 0)
        {
            if (by != null && by != Self && by.IsAlive) TellObject(by, $"{Cap(QueryLabel())} stands firm: the stagger does not take hold.\n");
            Tell("You stand firm.\n");
            return false;
        }
        // Physical Resistance: a blow from another creature may fail to stagger.
        if (by != null && by != Self && RollPhysicalResistance())
        {
            if (Environment() is { } steady) TellRoom(steady, $"{Cap(QueryLabel())} keeps {QueryPossessive()} footing.\n");
            return false;
        }
        var now = TimeMs();
        if (phase == "preparing")
        {
            var name = current?.Name ?? "action";
            var halfRecovery = Math.Max(0, readyAt - resolveAt) / 2;
            RefundResources(paidEndurance / 2, paidFocus / 2);
            paidEndurance = 0;
            paidFocus = 0;
            phase = "recovering";
            current = null;
            currentTarget = null;
            readyAt = now + halfRecovery;
            if (Environment() is { } room) TellRoom(room, $"{Cap(QueryLabel())} is thrown off balance, and the {name.ToLowerInvariant()} is interrupted!\n");
            Schedule(readyAt);
            return true;
        }
        readyAt = Math.Max(readyAt, now) + (long)Math.Round(seconds * 1000);
        if (phase == "idle") phase = "recovering";
        if (Environment() is { } here) TellRoom(here, $"{Cap(QueryLabel())} is staggered.\n");
        Kick();
        return false;
    }

    private int spoilForgiven; // blows forgiven in the preparation now under way (the mod spoil_forgive)

    /// <summary>
    /// Being hit spoils a shot being aimed: an action in its Preparation that its skill declares spoilable is cancelled, nothing of its cost
    /// comes back (unlike a stagger) and half its Recovery is still paid. Only the creature that landed the blow, an enemy of this one, may
    /// call it, from its own attack. Returns true if a shot was spoiled.
    /// </summary>
    public bool SpoilPreparation(ObjectRef by)
    {
        if (Dead || !Self.IsAlive || by == Self || PreviousObject() != by || !by.IsAlive || !by.Call<bool>("IsCreature") || !enemies.Contains(by)) return false;
        if (phase != "preparing" || current == null || !current.Spoilable) return false;
        // The mod spoil_forgive: that many blows per preparation do not spoil it (the first one that lands, with 1).
        if (QueryMod("spoil_forgive") > spoilForgiven)
        {
            spoilForgiven++;
            Tell($"The blow does not throw off your {current.Name.ToLowerInvariant()}.\n");
            return false;
        }
        var name = current.Name;
        var halfRecovery = Math.Max(0, readyAt - resolveAt) / 2;
        if (current.Kind == "search")
        {
            // A search is not a shot: the blow just breaks it off (the half Recovery is still paid; the search wait is not started).
            phase = "recovering"; current = null; currentTarget = null;
            readyAt = TimeMs() + halfRecovery;
            Tell("The blow breaks off your search.\n");
            Schedule(readyAt);
            return true;
        }
        paidEndurance = 0;
        paidFocus = 0;
        phase = "recovering";
        current = null;
        currentTarget = null;
        readyAt = TimeMs() + halfRecovery;
        Tell($"The blow throws off your aim: your {name.ToLowerInvariant()} is spoiled.\n");
        if (Environment() is { } room) TellRoom(room, $"{Cap(QueryLabel())}'s aim is spoiled by the blow.\n", Self);
        Schedule(readyAt);
        return true;
    }

    /// <summary>
    /// Give up an action of this kind that is still in its Preparation, with no refund and no penalty: nothing is paid back, the creature may act
    /// again when its Ready Time comes (a fight that has just begun has already put that off by the Reaction Time). Only a creature's own code can call it (protected);
    /// the search uses it when an attack breaks it off. True if there was such an action.
    /// </summary>
    protected bool AbandonPreparation(string kind)
    {
        if (phase != "preparing" || current == null || current.Kind != kind) return false;
        phase = "recovering";
        current = null;
        currentTarget = null;
        if (readyAt < TimeMs()) readyAt = TimeMs();
        Schedule(readyAt);
        return true;
    }

    // ---- Combat: bars, restraints, wards and interrupts ----
    // Generic effects of a binding kind (tests/effects_test.py). A skill from a real object applies them,
    // after /secure/control.Resolve has said how strongly: they are kept here, on the creature they bind, never saved, and no object from the
    // workshop (restricted code, a creature with a domain) can set, read for effect, or clear any of them on a real creature.

    private static readonly string[] EffectTrees = { "/std/", "/secure/", "/domains/", "/classes/", "/skills/", "/events/" };
    private readonly Dictionary<string, long> barredActions = new();                      // an action id or a kind -> until (ms)
    private readonly List<(ObjectRef from, long until, string wording)> restraints = new(); // cannot melee these, until
    private int wardCharges;
    private long wardUntil;
    private string wardWording = "";
    private ObjectRef? wardSkill, wardHold;  // the skill told of a refusal; the object the ward lasts no longer than
    private bool wardMelee;                  // refuses melee blows only
    private string wardEndLine = "";
    private long moveBarUntil;
    private string moveBarWording = "";
    private long lastBarLine;                // the last "holds back" line (at most one in six seconds)
    private string lastActionId = "", lastActionName = "";
    private long lastActionAt;
    private bool lastActionSpecial;

    /// <summary>
    /// May the caller bind this creature? A real creature only by real code in a trusted tree with no restricted code anywhere on the stack; a workshop's
    /// creature also by an object of the same workshop (a wizard may try the effects on its own objects, and never on a real creature or a player).
    /// </summary>
    protected bool TrustedEffectCaller()
    {
        var caller = PreviousObject();
        if (caller == null || !caller.IsAlive) return false;
        if (Self.Domain != "" && caller.Domain == Self.Domain) return true;
        return caller.Domain == "" && EffectTrees.Any(t => caller.ProgramPath.StartsWith(t, StringComparison.Ordinal)) && RestrictedCaller() == null;
    }

    private void PruneBars()
    {
        var now = TimeMs();
        if (barredActions.Count > 0) foreach (var key in barredActions.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) barredActions.Remove(key);
        if (restraints.Count > 0) restraints.RemoveAll(r => r.until <= now || !r.from.IsAlive || r.from.Call<bool>("IsDead"));
        if (wardCharges > 0 && wardUntil <= now) wardCharges = 0;
        SettleWard();
    }

    private void ClearFightBars() { barredActions.Clear(); restraints.Clear(); }

    private static string Fill(string text, params (string key, string value)[] values)
    {
        foreach (var (key, value) in values) text = text.Replace("{" + key + "}", value);
        return text.Length == 0 ? text : char.ToUpper(text[0]) + text.Substring(1);
    }

    /// <summary>The reach of an action: its own, else the attacker's (a weapon's, else melee).</summary>
    private string ActionReach(CombatAction action) => action.Reach != "" ? action.Reach : QueryAttackReach();

    /// <summary>
    /// Bar an action for this many seconds: by its id ("power"), by its kind ("summon" for any call for help), or "prepare" for every action that needs a wind-up. A barred action is never begun: a
    /// creature takes another (the first declared action that is not barred, else its plain attack, else it waits), a player is refused at the
    /// command. 0 seconds lifts the bar; a second bar keeps the longer. True if the bar was set.
    /// </summary>
    public bool BarAction(string idOrKind, int seconds)
    {
        if (Dead || !Self.IsAlive || !TrustedEffectCaller() || string.IsNullOrEmpty(idOrKind) || idOrKind.Length > 40 || seconds < 0 || seconds > 600) return false;
        if (seconds == 0) return barredActions.Remove(idOrKind);
        var until = TimeMs() + seconds * 1000L;
        barredActions[idOrKind] = barredActions.TryGetValue(idOrKind, out var old) && old > until ? old : until;
        return true;
    }

    /// <summary>Whole seconds (rounded up) left on the bar on this action id or kind; 0 if there is none.</summary>
    public int QueryBarLeft(string idOrKind)
    {
        if (idOrKind == null || !barredActions.TryGetValue(idOrKind, out var until)) return 0;
        var left = until - TimeMs();
        if (left <= 0) { barredActions.Remove(idOrKind); return 0; }
        return (int)((left + 999) / 1000);
    }

    /// <summary>Is this action id (or kind) barred now? Content that chooses its own special actions asks this ("summon").</summary>
    public bool QueryActionBarred(string idOrKind) => QueryBarLeft(idOrKind) > 0;

    private bool ActionBarred(CombatAction action) => BarLeftOn(action) > 0;

    /// <summary>Seconds left on whatever bars this action: its id, its kind, or "prepare" (any action with a wind-up).</summary>
    private int BarLeftOn(CombatAction action) =>
        Math.Max(Math.Max(QueryBarLeft(action.Id), QueryBarLeft(action.Kind)), action.Preparation > 0 ? QueryBarLeft("prepare") : 0);

    /// <summary>
    /// Bar this creature from making melee attacks against one creature (the one that served it) for this many seconds. The bar ends if that creature
    /// dies or leaves, when the fight ends, or at once if that creature strikes this one in melee. wording is optional: "line to the striker|line to the
    /// room" for the lapse, with {target} and {caster} for the two names. 0 seconds releases it. A second bar from the same creature keeps the longer.
    /// </summary>
    public bool RestrainMelee(ObjectRef from, int seconds, string wording = "")
    {
        if (Dead || !Self.IsAlive || from == null || from == Self || !from.IsAlive || !TrustedEffectCaller() || seconds < 0 || seconds > 600) return false;
        var old = restraints.FirstOrDefault(r => r.from == from);
        restraints.RemoveAll(r => r.from == from);
        if (seconds == 0) return old.from != null;
        var until = Math.Max(TimeMs() + seconds * 1000L, old.from != null ? old.until : 0);
        restraints.Add((from, until, (wording ?? "").Length > 400 ? "" : wording ?? ""));
        return true;
    }

    /// <summary>Is this creature barred from melee attacks against that one, now (and is that one here and alive)?</summary>
    public bool QueryRestrainedFrom(ObjectRef who)
    {
        if (who == null || restraints.Count == 0) return false;
        PruneBars();
        return restraints.Any(r => r.from == who) && who.IsAlive && Environment(who) == Environment();
    }

    /// <summary>Whole seconds left on the melee bar against that creature, 0 for none.</summary>
    public int QueryRestraintLeft(ObjectRef who)
    {
        if (who == null || !QueryRestrainedFrom(who)) return 0;
        var left = restraints.First(r => r.from == who).until - TimeMs();
        return left <= 0 ? 0 : (int)((left + 999) / 1000);
    }

    /// <summary>The striker's own call, from its own blow: a melee blow against a creature that has this creature barred from it lifts the bar at once.</summary>
    public bool LapseRestraintFrom(ObjectRef striker)
    {
        if (striker == null || PreviousObject() != striker || !striker.IsAlive || striker.Domain != Self.Domain) return false;
        var bar = restraints.FirstOrDefault(r => r.from == striker);
        if (bar.from == null) return false;
        restraints.RemoveAll(r => r.from == striker);
        var words = bar.wording.Split('|');
        var names = new[] { ("target", QueryLabel()), ("caster", striker.Call<string>("QueryLabel") ?? "it") };
        TellObject(striker, (words[0] != "" ? Fill(words[0], names) : $"Your hold on {QueryLabel()} lapses: you struck it in person.") + "\n");
        if (Environment() is { } room) TellRoom(room, (words.Length > 1 && words[1] != "" ? Fill(words[1], names) : $"{Cap(striker.Call<string>("QueryLabel") ?? "Someone")}'s hold on {QueryLabel()} lapses.") + "\n", striker);
        return true;
    }

    /// <summary>
    /// A ward on this creature: the next attacks (this many, each a blow rolled to hit through Attack) made against it are refused, until the seconds
    /// run out, whichever comes first. A ward replaces any ward it has (it never stacks). wording is optional: "line to the attacker|line to the bearer|line
    /// to the room" with {bearer} and {attacker}. What it does not stop: a spell that needs no hit roll (Arcane Bolt), a creature's special actions that are
    /// not attacks, damage over time. A blow of an action with several hits is refused one blow at a time.
    /// </summary>
    public bool GrantWard(int attacks, int seconds, string wording = "") => GrantWard(attacks, seconds, wording, null, false, null, "");

    /// <summary>
    /// As above, with more to it. skill: its OnWard(bearer, attacker, damage) is called after each blow the ward refuses, with the damage the blow would have
    /// rolled. meleeOnly: a blow from a distance is let through and uses no charge. hold: the ward lasts only while that object is in the bearer's room (a
    /// lamp, a banner); when it is gone, or the bearer leaves it, the ward ends and the bearer reads endLine ("" for none).
    /// </summary>
    public bool GrantWard(int attacks, int seconds, string wording, ObjectRef? skill, bool meleeOnly, ObjectRef? hold, string endLine)
    {
        if (Dead || !Self.IsAlive || !TrustedEffectCaller() || attacks < 0 || attacks > 20 || seconds < 0 || seconds > 600 || (endLine ?? "").Length > 200) return false;
        if (hold != null && (!hold.IsAlive || Environment(hold) != Environment())) return false;
        wardSkill = skill;
        wardMelee = meleeOnly;
        wardHold = hold;
        wardEndLine = endLine ?? "";
        wardCharges = seconds == 0 ? 0 : attacks;
        wardUntil = TimeMs() + seconds * 1000L;
        wardWording = (wording ?? "").Length > 400 ? "" : wording ?? "";
        return true;
    }

    /// <summary>Attacks the ward will still refuse (0 if none or lapsed).</summary>
    public int QueryWard()
    {
        PruneBars();
        return wardCharges;
    }

    /// <summary>End the ward if the object it was tied to is gone or no longer in the bearer's room. Safe for anyone to call: it only ever finds what is already so.</summary>
    public void SettleWard()
    {
        if (wardHold == null || (wardHold.IsAlive && Environment(wardHold) == Environment())) return;
        wardHold = null;
        var on = wardCharges > 0 && wardUntil > TimeMs();
        wardCharges = 0;
        if (on && wardEndLine != "" && !Dead && Self.IsAlive) Tell(wardEndLine + "\n");
    }

    /// <summary>What a plain blow of this creature would roll now, before any critical or block: what a ward's skill is told it refused.</summary>
    private int RollPlainBlow()
    {
        var low = QueryDamageMin();
        var high = Math.Max(low, QueryDamageMax());
        return ScalePhysicalDamage(Math.Max(1, low + Random(high - low + 1) + (int)Math.Round(QueryMod("damage"))));
    }

    /// <summary>
    /// The attacker's own call, from its Attack, before the dodge and the hit roll: true if the blow is refused (one charge used; the refusal is told to
    /// all three). Nothing else can use a charge.
    /// </summary>
    public bool ConsumeWard(ObjectRef attacker) => ConsumeWard(attacker, "melee", 0);

    /// <summary>As above, with the reach of the blow and the damage it would have rolled.</summary>
    public bool ConsumeWard(ObjectRef attacker, string reach, int rolled)
    {
        if (Dead || !Self.IsAlive || wardCharges <= 0 || attacker == null || PreviousObject() != attacker || !attacker.IsAlive || attacker.Domain != Self.Domain) return false;
        if (wardUntil <= TimeMs()) { wardCharges = 0; return false; }
        SettleWard();
        if (wardCharges <= 0 || (wardMelee && reach != "melee")) return false;
        wardCharges--;
        var room = Environment();
        var dark = room != null && room.Call<string>("QueryLightState") == "dark";
        var mine = dark ? "something" : QueryLabel();
        var theirs = dark ? "something" : attacker.Call<string>("QueryLabel") ?? "it";
        var words = wardWording.Split('|');
        var names = new[] { ("bearer", mine), ("attacker", theirs) };
        TellObject(attacker, (words[0] != "" ? Fill(words[0], names) : $"{Cap(mine)} is warded: your attack is refused.") + "\n");
        TellObject(Self, (words.Length > 1 && words[1] != "" ? Fill(words[1], names) : $"{Cap(theirs)}'s attack on you is refused.") + "\n");
        if (room != null) TellRoom(room, (words.Length > 2 && words[2] != "" ? Fill(words[2], names) : $"{Cap(theirs)}'s attack on {mine} is refused.") + "\n", attacker, Self);
        if (wardSkill != null && wardSkill.IsAlive) wardSkill.Call("OnWard", Self, attacker, Math.Max(0, rolled));
        return true;
    }

    /// <summary>Bar this creature from moving or fleeing for this many seconds (wording: the line it reads when it tries; 0 lifts it). The room's exits and flee ask QueryMovementBarred.</summary>
    public bool BarMovement(int seconds, string wording = "")
    {
        if (Dead || !Self.IsAlive || !TrustedEffectCaller() || seconds < 0 || seconds > 600) return false;
        moveBarUntil = seconds == 0 ? 0 : TimeMs() + seconds * 1000L;
        moveBarWording = (wording ?? "").Length > 200 ? "" : wording ?? "";
        return true;
    }

    /// <summary>Whole seconds left on the bar on moving and fleeing; 0 if free to go.</summary>
    public int QueryMovementBarred()
    {
        var left = moveBarUntil - TimeMs();
        return left <= 0 ? 0 : (int)((left + 999) / 1000);
    }

    /// <summary>What this creature reads when it tries to leave under that bar.</summary>
    public string QueryMovementBarLine() => moveBarWording != "" ? moveBarWording : "You are held fast and cannot leave.";

    /// <summary>The name of the action this creature is preparing now ("" if none): a skill that interrupts reads it for its own lines.</summary>
    public string QueryPreparing() => phase == "preparing" && current != null ? current.Name : "";

    /// <summary>The id of the action in preparation ("" if none).</summary>
    public string QueryPreparingId() => phase == "preparing" && current != null ? current.Id : "";

    /// <summary>"id|name" of the last special (not the first declared) action this creature began in the last this-many seconds, or "".</summary>
    public string QueryRecentSpecial(int seconds) => lastActionSpecial && TimeMs() - lastActionAt <= seconds * 1000L ? lastActionId + "|" + lastActionName : "";

    /// <summary>
    /// An interrupt that rolls nothing (the skill's own save has been rolled through /secure/control): the action in its Preparation is cancelled, what it
    /// cost is NOT refunded, half its Recovery is still paid, the Ready Time is pushed back by pushSeconds more, and that action is barred for barSeconds.
    /// The one interrupted reads that it was stopped. Returns true if an action was interrupted. A stagger (Physical Resistance, half the cost back) is a
    /// different thing and unchanged.
    /// </summary>
    public bool InterruptPreparation(ObjectRef by, double pushSeconds, int barSeconds = 0)
    {
        if (Dead || !Self.IsAlive || !TrustedEffectCaller() || phase != "preparing" || current == null || pushSeconds < 0 || pushSeconds > 60 || barSeconds < 0 || barSeconds > 600) return false;
        var action = current;
        var now = TimeMs();
        var halfRecovery = Math.Max(0, readyAt - resolveAt) / 2;
        paidEndurance = 0;
        paidFocus = 0;
        phase = "recovering";
        current = null;
        currentTarget = null;
        readyAt = now + halfRecovery + (long)Math.Round(pushSeconds * 1000);
        if (barSeconds > 0) barredActions[action.Id] = now + barSeconds * 1000L;
        var who = by != null && by.IsAlive ? by.Call<string>("QueryLabel") ?? "Something" : "Something";
        Tell($"{Cap(who)} stops your {action.Name.ToLowerInvariant()} mid-motion.\n");
        Schedule(readyAt);
        return true;
    }

    /// <summary>
    /// Before an action begins: apply the bars (a creature takes another action, a player's queued one is dropped) and the melee bar (a creature uses a
    /// declared ranged action on the same target, else turns on another enemy it is hostile to, else waits a Reaction Time, never longer than the bar and
    /// never losing its enemies). False if it waited instead and nothing is to begin.
    /// </summary>
    private bool ApplyBars(ref CombatAction action, ref ObjectRef? target)
    {
        if (barredActions.Count == 0 && restraints.Count == 0) return true;
        PruneBars();
        var player = IsPlayerCharacter();
        if (ActionBarred(action))
        {
            var left = BarLeftOn(action);
            var replacement = player ? null : actions.FirstOrDefault(a => !ActionBarred(a));
            if (replacement == null) { var basic = BasicAttack(); if (!ActionBarred(basic)) replacement = basic; }
            if (player) Tell($"You cannot use {action.Name} for {left} more second{(left == 1 ? "" : "s")}.\n");
            if (replacement == null) { WaitOut(target, 1000L * Math.Max(1, left), ""); return false; }
            action = replacement;
        }
        if (action.Kind == "attack" && target != null && QueryRestrainedFrom(target) && ActionReach(action) == "melee")
        {
            if (!player)
            {
                var ranged = actions.FirstOrDefault(a => a.Kind == "attack" && (a.Reach is "ranged" or "thrown") && !ActionBarred(a));
                if (ranged != null) { action = ranged; return true; }
                var room = Environment();
                var current_ = target;
                var other = enemies.FirstOrDefault(e => e != current_ && e.IsAlive && !e.Call<bool>("IsDead") && Environment(e) == room && !QueryRestrainedFrom(e));
                if (other != null) { target = other; return true; }
            }
            WaitOut(target, QueryRestraintLeft(target) * 1000L, $"You may not strike {target.Call<string>("QueryLabel")} in melee for {QueryRestraintLeft(target)} more second{(QueryRestraintLeft(target) == 1 ? "" : "s")}.");
            return false;
        }
        return true;
    }

    /// <summary>Do nothing for one Reaction Time, or until the bar ends if that is sooner; at most one line in six seconds.</summary>
    private void WaitOut(ObjectRef? target, long barLeftMs, string playerLine)
    {
        var now = TimeMs();
        var wait = Math.Max(1, (long)Math.Round(QueryReaction() * UnitMs));
        if (barLeftMs > 0) wait = Math.Min(wait, Math.Max(1, barLeftMs));
        phase = "recovering";
        current = null;
        currentTarget = null;
        readyAt = now + wait;
        if (now - lastBarLine >= 6000)
        {
            lastBarLine = now;
            if (IsPlayerCharacter()) { if (playerLine != "") Tell(playerLine + "\n"); }
            else if (target != null && Environment() is { } room) TellRoom(room, $"{Cap(QueryLabel())} starts toward {target.Call<string>("QueryLabel")}, stops, and holds back.\n");
        }
        Schedule(readyAt);
    }

    // ---- Combat: skill waits ----
    // A skill may name a wait (Minor Heal: 15 seconds) before the same creature may use it again. The wait is kept here, on the creature that
    // used it (not on the target, not saved, so it ends when the character leaves), and only Begin sets it: no other object can set or clear it.

    private readonly Dictionary<string, long> skillWaits = new();

    /// <summary>Whole seconds (rounded up) until this creature may use the skill again; 0 if it may now.</summary>
    public int QuerySkillWaitLeft(string skillId)
    {
        if (!skillWaits.TryGetValue(skillId ?? "", out var until)) return 0;
        var left = until - TimeMs();
        if (left <= 0) { skillWaits.Remove(skillId ?? ""); return 0; }
        return (int)((left + 999) / 1000);
    }

    private string? SkillWaitRefusal(string skillId, string title)
    {
        var left = QuerySkillWaitLeft(skillId);
        if (left <= 0) return null;
        return $"You cannot cast {title} again so soon: {left} second{(left == 1 ? "" : "s")} left before you may.";
    }

    // ---- Combat: what may be done once in a fight ----

    private const int FightUseGap = 60; // seconds that must pass between two uses in any case, so that ending a fight and starting another gains nothing
    private int fightSerial;
    private readonly Dictionary<string, (int fight, long at)> fightUses = new();

    /// <summary>Has this creature used that once-a-fight skill in the fight now on, or in the last minute?</summary>
    public bool QueryFightUseSpent(string skillId) => FightUseRefusal(skillId ?? "", "") != null;

    private string? FightUseRefusal(string skillId, string title)
    {
        if (!fightUses.TryGetValue(skillId, out var use)) return null;
        if (use.fight == fightSerial && wasFighting) return $"You have already used {title} in this fight.";
        var left = use.at + FightUseGap * 1000L - TimeMs();
        return left <= 0 ? null : $"You cannot use {title} again for {(left + 999) / 1000} more second{((left + 999) / 1000 == 1 ? "" : "s")}.";
    }

    // ---- Combat: marks held on a creature ----
    // A mark is one fighter's note on one creature: a number of steps, points to hit for its holder (or for every player), points of armour, for some
    // seconds and, if it says so, a number of the holder's blows. The one who holds it has one mark of each id, on one creature; a new one moves it. The
    // creature keeps it, so it goes with the creature. Nothing is saved.

    /// <summary>One mark on this creature.</summary>
    private sealed class HeldMark
    {
        public string Id = "";
        public ObjectRef? Holder;
        public long Until;
        public int Steps, ToHit, ArmorEach, Blows;
        public bool Everyone;
    }

    private readonly List<HeldMark> marksOnMe = new();
    private readonly Dictionary<string, ObjectRef> marksHeld = new();

    private void PruneMarks()
    {
        if (marksOnMe.Count == 0) return;
        var now = TimeMs();
        marksOnMe.RemoveAll(m => m.Until <= now || m.Holder == null || !m.Holder.IsAlive);
    }

    /// <summary>
    /// Put this creature's own mark on another, in place of any mark of the same id it holds elsewhere or there. steps is a number the holder's skills read back
    /// (QueryMarkSteps). options, all optional: "tohit=2" (points on a blow against the creature), "all=1" (for every player's blows, not the holder's alone),
    /// "armor=-1" (points of armour for each step), "blows=1" (gone after that many blows of the holder's that were rolled). Only trusted code may; false if refused.
    /// </summary>
    public bool PlaceMark(ObjectRef target, string id, int seconds, int steps, string options = "")
    {
        if (Dead || !Self.IsAlive || target == null || target == Self || !target.IsAlive || target.Domain != Self.Domain || !TrustedEffectCaller()) return false;
        if (string.IsNullOrEmpty(id) || id.Length > 40 || seconds < 1 || seconds > 3600 || steps < 0 || steps > 100 || marksHeld.Count > 20) return false;
        var o = new Dictionary<string, double>();
        foreach (var part in (options ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=');
            if (pair.Length != 2 || !ParseNumber(pair[1], out var value)) return false;
            o[pair[0].Trim()] = value;
        }
        if (marksHeld.TryGetValue(id, out var old) && old != target && old.IsAlive) old.Call("LoseMark", Self, id);
        if (!target.Call<bool>("ReceiveMark", Self, id, seconds, steps, (int)o.GetValueOrDefault("tohit"), (int)o.GetValueOrDefault("armor"), (int)o.GetValueOrDefault("blows"), o.GetValueOrDefault("all") > 0)) return false;
        marksHeld[id] = target;
        return true;
    }

    /// <summary>The creature this one's mark of that id is on, or null.</summary>
    public ObjectRef? QueryMarked(string id)
    {
        if (!marksHeld.TryGetValue(id ?? "", out var target)) return null;
        if (target.IsAlive && !target.Call<bool>("IsDead") && target.Call<int>("QueryMarkLeft", Self, id) > 0) return target;
        marksHeld.Remove(id ?? "");
        return null;
    }

    /// <summary>The steps of this creature's mark of that id (0 for none).</summary>
    public int QueryMarkSteps(string id) => QueryMarked(id)?.Call<int>("QueryMarkStepsBy", Self, id) ?? 0;

    /// <summary>Take this creature's mark of that id off whatever it is on. Only trusted code may.</summary>
    public bool ClearMark(string id)
    {
        if (!TrustedEffectCaller() || QueryMarked(id) is not { } target) return false;
        marksHeld.Remove(id);
        target.Call("LoseMark", Self, id);
        return true;
    }

    /// <summary>The holder's own call, from PlaceMark.</summary>
    public bool ReceiveMark(ObjectRef holder, string id, int seconds, int steps, int toHit, int armorEach, int blows, bool everyone)
    {
        if (Dead || !Self.IsAlive || holder == null || PreviousObject() != holder) return false;
        PruneMarks();
        marksOnMe.RemoveAll(m => m.Holder == holder && m.Id == id);
        marksOnMe.Add(new HeldMark { Id = id, Holder = holder, Until = TimeMs() + seconds * 1000L, Steps = steps, ToHit = Clamp(toHit, -20, 20), ArmorEach = Clamp(armorEach, -20, 20), Blows = Math.Max(0, blows), Everyone = everyone });
        return true;
    }

    /// <summary>The holder's own call: its mark of that id is gone from this creature.</summary>
    public void LoseMark(ObjectRef holder, string id)
    {
        if (holder != null && PreviousObject() == holder) marksOnMe.RemoveAll(m => m.Holder == holder && m.Id == id);
    }

    /// <summary>Whole seconds left on that one's mark of that id on this creature (0 for none).</summary>
    public int QueryMarkLeft(ObjectRef holder, string id)
    {
        PruneMarks();
        var mark = marksOnMe.FirstOrDefault(m => m.Holder == holder && m.Id == id);
        return mark == null ? 0 : (int)Math.Max(1, (mark.Until - TimeMs() + 999) / 1000);
    }

    public int QueryMarkStepsBy(ObjectRef holder, string id)
    {
        PruneMarks();
        return marksOnMe.FirstOrDefault(m => m.Holder == holder && m.Id == id)?.Steps ?? 0;
    }

    /// <summary>The points the marks on this creature add to a blow of that attacker. Read-only.</summary>
    public int QueryMarkToHit(ObjectRef attacker)
    {
        if (marksOnMe.Count == 0 || attacker == null || !attacker.IsAlive) return 0;
        PruneMarks();
        var player = attacker.Call<bool>("IsPlayerCharacter");
        return marksOnMe.Where(m => m.Holder == attacker || (m.Everyone && player)).Sum(m => m.ToHit);
    }

    /// <summary>The attacker's own call, from its Attack, as a blow is rolled: the points, and a blow off each of its marks that lasts a number of them.</summary>
    public int TakeMarkToHit(ObjectRef attacker)
    {
        if (marksOnMe.Count == 0) return 0;
        var points = QueryMarkToHit(attacker);
        if (PreviousObject() == attacker)
            foreach (var mark in marksOnMe.Where(m => m.Holder == attacker && m.Blows > 0).ToList())
                if (--mark.Blows == 0) marksOnMe.Remove(mark);
        return points;
    }

    /// <summary>The armour the marks take off (or add): for each id the one that changes it most, so that two holders of the same mark do not add up.</summary>
    private int MarkArmor()
    {
        if (marksOnMe.Count == 0) return 0;
        PruneMarks();
        return marksOnMe.GroupBy(m => m.Id).Sum(g => g.Select(m => m.ArmorEach * m.Steps).OrderByDescending(Math.Abs).First());
    }

    // ---- Combat: skills ----

    /// <summary>Can this action be paid for right now?</summary>
    private bool CanPay(CombatAction action)
    {
        if (action.EnduranceCost <= 0 && action.FocusCost <= 0) return true;
        return QueryEndurance() >= action.EnduranceCost && QueryFocus() >= action.FocusCost;
    }

    /// <summary>
    /// The Focus this creature is really charged for a skill at the rank it holds: the skill's cost, less the reduction its traits give spells
    /// (spell_cost_pct), at least 1. Casting, the check before it and the skills list all read this one number.
    /// </summary>
    public int QueryFocusCharge(ObjectRef skill)
    {
        var focus = skill.Call<int>("QueryFocusCostFor", Self);
        if (skill.Call<string>("QueryKind") == "spell" && focus > 0) focus = Math.Max(1, (int)Math.Round(focus * (1 + QueryMod("spell_cost_pct") / 100.0), MidpointRounding.AwayFromZero));
        // The trait mod cost_less_SKILLID takes a fixed amount off one named skill (Endurance and Focus), never below 1 for a cost that was above 0.
        if (focus > 0) focus = Math.Max(1, focus - (int)Math.Round(QueryMod("cost_less_" + (skill.Call<string>("QueryId") ?? ""))));
        return focus;
    }

    /// <summary>The Endurance this creature is really charged for a skill at the rank it holds. No trait reduces it today; the casting and the list ask here so that one that did would show.</summary>
    public int QueryEnduranceCharge(ObjectRef skill)
    {
        var cost = skill.Call<int>("QueryEnduranceCostFor", Self);
        return cost > 0 ? Math.Max(1, cost - (int)Math.Round(QueryMod("cost_less_" + (skill.Call<string>("QueryId") ?? "")))) : cost;
    }

    /// <summary>
    /// Use a skill or spell as an action on the clock. The skill file supplies the numbers (Preparation, Recovery, the costs,
    /// the attack modifiers). Returns a refusal, or null if the action began or was queued. Costs are paid when it begins.
    /// </summary>
    protected string? UseSkill(ObjectRef skill, ObjectRef? target, bool opening = false, bool ambush = false)
    {
        if (Dead) return "You are in no state to do that.";
        if (SkillWaitRefusal(skill.Call<string>("QueryId") ?? "", skill.Call<string>("QueryTitle") ?? "that") is { } waiting) return waiting;
        if (QueryBarLeft(skill.Call<string>("QueryId") ?? "") is > 0 and var barred) return $"You cannot use {skill.Call<string>("QueryTitle") ?? "that"} for {barred} more second{(barred == 1 ? "" : "s")}.";
        if (QueryBarLeft(skill.Call<bool>("QueryIsAttack") ? "attack" : "skill") is > 0 and var kept) return $"You cannot use {skill.Call<string>("QueryTitle") ?? "that"} for {kept} more second{(kept == 1 ? "" : "s")}.";
        if (skill.Call<double>("QueryPreparation") > 0 && QueryBarLeft("prepare") is > 0 and var unready) return $"You cannot prepare {skill.Call<string>("QueryTitle") ?? "that"} for {unready} more second{(unready == 1 ? "" : "s")}.";
        var once = skill.Call<bool>("QueryOncePerFight");
        if (once && FightUseRefusal(skill.Call<string>("QueryId") ?? "", skill.Call<string>("QueryTitle") ?? "that") is { } used) return used;
        var isSpell = skill.Call<string>("QueryKind") == "spell";
        if (isSpell && QueryMod("nospell") > 0) return "You cannot cast spells like this.";
        // Every number comes from the skill at the rank this creature holds (docs/specs/skill-ranks.md): the skill's one helper reads it.
        var enduranceCost = QueryEnduranceCharge(skill);
        var focusCost = QueryFocusCharge(skill);
        var isAttack = skill.Call<bool>("QueryIsAttack");
        var action = new CombatAction
        {
            Id = skill.Call<string>("QueryId") ?? "skill", Name = skill.Call<string>("QueryTitleFor", Self) ?? "Skill",
            Preparation = skill.Call<double>("QueryPreparation"), Recovery = skill.Call<double>("QueryRecovery"),
            ReactionMod = skill.Call<double>("QueryReactionMod"), WindUp = skill.Call<string>("QueryWindUp") ?? "",
            Kind = isAttack ? "attack" : "skill", EnduranceCost = enduranceCost, FocusCost = focusCost,
            ToHitBonus = skill.Call<int>("QueryToHitBonusFor", Self), CritChance = skill.Call<int>("QueryCritChanceFor", Self),
            DamageFactor = skill.Call<double>("QueryDamageFactorFor", Self), DamageMultiplier = Math.Max(1, skill.Call<int>("QueryDamageMultiplier")),
            Hits = Math.Max(1, skill.Call<int>("QueryHitsFor", Self)), Skill = skill, MaxTargets = Math.Max(1, skill.Call<int>("QueryMaxTargets")),
            Element = skill.Call<string>("QueryElement") is { Length: > 0 } el ? el : skill.Call<string>("QueryBonusElement") ?? "", BonusDamage = skill.Call<int>("QueryBonusDamage"), BonusVsAmount = skill.Call<int>("QueryBonusVsAmount"), BonusTag = skill.Call<string>("QueryBonusTag") ?? "", LowShare = skill.Call<double>("QueryLowShareFor", Self), LowFactor = skill.Call<double>("QueryLowFactorFor", Self), ConsumeItem = skill.Call<string>("QueryConsumesItem") ?? "",
            WaitSeconds = skill.Call<int>("QueryWaitSeconds", skill.Call<int>("QueryRankFor", Self)), Spoilable = skill.Call<bool>("QuerySpoilable"), NoDodge = skill.Call<bool>("QueryNoDodge"), OncePerFight = once,
        };
        // The action that starts a fight may hit harder (Aimed Shot x2.5): the skill's own opener factor replaces its usual one.
        if (opening && skill.Call<double>("QueryOpenerFactorFor", Self) is > 0 and var openerFactor) { action.DamageFactor = openerFactor; action.Opener = true; }
        // From hiding, as the blow that starts the fight (Precision Strike): the skill's own ambush factor replaces its usual one.
        if (ambush && skill.Call<double>("QueryAmbushFactorFor", Self) is > 0 and var ambushFactor) action.DamageFactor = ambushFactor;
        // A skill that may only be the blow that starts a fight from hiding: refused any other way, and it is an opener (its cap, if it has one, applies).
        if (skill.Call<bool>("QueryFromHidingOnly"))
        {
            if (!ambush) return $"{skill.Call<string>("QueryTitle") ?? "That"} can only be used from hiding, as the blow that starts a fight.";
            action.Opener = true;
        }
        if (action.ConsumeItem != "" && !QueryHasUsable(action.ConsumeItem)) return $"You have nothing to use for {action.Name}.";
        if (!CanPay(action))
            return QueryEndurance() < action.EnduranceCost ? "You are too tired for that." : "You do not have the focus for that.";
        if (skill.Call<bool>("QueryReaction")) return UseReaction(action, target);
        if (QueryReady())
        {
            queued = null;
            Begin(action, target ?? FirstPresentEnemy());
            return null;
        }
        var replaced = queued != null;
        queued = action;
        queuedTarget = target;
        Tell($"You are not ready yet. You will use {action.Name} as soon as you can" + (replaced ? ", instead of what you had planned" : "") + ". ({cmd}stop{/} cancels.)\n");
        Kick();
        return null;
    }

    // ---- Skill conditions: a blow that missed, an item used up ----

    private long avoidedAt;

    /// <summary>The attacker's own call, from its Attack, when its blow missed this creature or was dodged by it: the time is kept. Nothing else can set it.</summary>
    public bool NoteBlowAvoided(ObjectRef attacker)
    {
        if (Dead || attacker == null || PreviousObject() != attacker || !attacker.IsAlive) return false;
        avoidedAt = TimeMs();
        return true;
    }

    /// <summary>Did an enemy's blow miss this creature, or was it dodged by it, within this many seconds?</summary>
    public bool QueryAvoidedWithin(int seconds) => avoidedAt > 0 && TimeMs() - avoidedAt <= seconds * 1000L;

    private ObjectRef? CarriedUsable(string id) => string.IsNullOrEmpty(id) ? null : AllInventory(Self).FirstOrDefault(o => o.IsAlive && !IsEquipped(o) && o.Call<bool>("Id", id));

    /// <summary>Does this creature carry (not wear or wield) an item that answers to this id?</summary>
    public bool QueryHasUsable(string id) => CarriedUsable(id) != null;

    /// <summary>Use up one of the first carried item that answers to this id (one of a stack). False if there is none.</summary>
    private bool UseUpCarried(string id)
    {
        var item = CarriedUsable(id);
        if (item == null) return false;
        var one = item.Call<int>("QueryQuantity") > 1 ? item.Call<ObjectRef>("Split", 1) : item;
        if (one == null) return false;
        one.Call("Vanish");
        return true;
    }

    // ---- Combat: reactions ----
    // A reaction (a skill with Reaction = true, docs/BUILDING.md "A reaction") is used off the clock: while its user is ready or recovering it
    // resolves at once and leaves the Ready Time, the current action and the queued one alone. One lock is shared by every reaction of a
    // creature, and each reaction has a wait of its own (the skill wait). Players use it through their skill command, creatures through UseSkill.

    /// <summary>Seconds after any reaction before the same creature may use another (a different one: the same one has its own, longer wait).</summary>
    public const int ReactionGap = 3;

    private long reactionLockUntil;

    /// <summary>Whole seconds (rounded up) until this creature may use a reaction again; 0 if it may now.</summary>
    public int QueryReactionGapLeft()
    {
        var left = reactionLockUntil - TimeMs();
        return left <= 0 ? 0 : (int)((left + 999) / 1000);
    }

    private string? UseReaction(CombatAction action, ObjectRef? target)
    {
        if (Dead || QueryLinkDead()) return "You are in no state to do that.";
        if (phase == "preparing") return $"You are in the middle of your {(current?.Name ?? "action").ToLowerInvariant()}.";
        if (QueryReactionGapLeft() is > 0 and var gap) return $"You cannot react again so soon: {gap} second{(gap == 1 ? "" : "s")} left before you may.";
        if (action.Kind == "attack")
        {
            target ??= FirstPresentEnemy();
            if (target == null) return "You have no one to strike.";
            if (!QueryFightingWith(target))
            {
                // A creature's reaction against one it is not yet fighting (a player's command has made the fight already).
                if (CanFight(target) is { } no) return no;
                OpenFight(target);
            }
            Focus(target);
        }
        if (action.EnduranceCost > 0 || action.FocusCost > 0)
        {
            if (!SpendResources(action.EnduranceCost, action.FocusCost)) return "You cannot pay for that.";
        }
        if (action.ConsumeItem != "" && !UseUpCarried(action.ConsumeItem))
        {
            RefundResources(action.EnduranceCost, action.FocusCost);
            return $"You have nothing to use for {action.Name}.";
        }
        var now = TimeMs();
        reactionLockUntil = now + ReactionGap * 1000L;
        if (action.WaitSeconds > 0) skillWaits[action.Id] = now + action.WaitSeconds * 1000L;
        if (action.OncePerFight) fightUses[action.Id] = (fightSerial, now);
        Resolve(action, target);
        return null;
    }

    // ---- Combat: the queue ----

    /// <summary>Can this creature begin an action this very moment?</summary>
    public bool QueryReady() => phase != "preparing" && TimeMs() >= readyAt;

    /// <summary>
    /// Use a consumable as an action (Recovery from the item). If this creature is ready it begins at once;
    /// otherwise the action is queued, replacing any queued one, and happens at the next Ready Time in place of an attack.
    /// </summary>
    protected void UseAsAction(ObjectRef item)
    {
        var action = new CombatAction
        {
            Id = "use", Name = "Use " + (item.Call<string>("Short") ?? "item"), Kind = "use",
            Recovery = item.Call<double>("QueryRecovery"), Item = item,
        };
        if (BarLeftOn(action) is > 0 and var barred)
        {
            Tell($"You cannot use anything for {barred} more second{(barred == 1 ? "" : "s")}.\n");
            return;
        }
        if (QueryReady())
        {
            queued = null;
            Begin(action, FirstPresentEnemy());
            return;
        }
        var replaced = queued != null;
        queued = action;
        queuedTarget = null;
        Tell($"You are not ready yet. You will {item.Call<string>("QueryUseVerb")} {item.Call<string>("Short")} as soon as you can" +
             (replaced ? ", instead of what you had planned" : "") + ". ({cmd}stop{/} cancels.)\n");
        Kick();
    }

    /// <summary>
    /// An item's own verb, put on the clock like eat and drink: the item, carried by this creature, asks during that creature's command, and its Consume(user) is
    /// called when the action resolves (at once if ready, else at the next Ready Time in place of an attack). Its QueryRecovery is paid; QueryUseVerb is the
    /// word in "You will ... as soon as you can". Only the item itself may ask. True if it was begun or queued.
    /// </summary>
    public bool UseCarried(ObjectRef item)
    {
        if (Dead || item == null || !item.IsAlive || PreviousObject() != item || Environment(item) != Self || ThisPlayer() != Self) return false;
        BeforeCarriedUse();
        UseAsAction(item);
        return true;
    }

    /// <summary>Called before an item's own verb begins: a player who was resting gets up.</summary>
    protected virtual void BeforeCarriedUse() { }

    /// <summary>
    /// Do any action on the clock (its Kind is handled in Special, as for a builder's own kind): at once if ready, otherwise queued
    /// for the next Ready Time in place of an attack. waiting completes "You will ... as soon as you can" ("search").
    /// </summary>
    protected void ActAsAction(CombatAction action, string waiting)
    {
        if (QueryReady())
        {
            queued = null;
            Begin(action, null);
            return;
        }
        var replaced = queued != null;
        queued = action;
        queuedTarget = null;
        Tell($"You are not ready yet. You will {waiting} as soon as you can" + (replaced ? ", instead of what you had planned" : "") + ". ({cmd}stop{/} cancels.)\n");
        Kick();
    }

    /// <summary>
    /// Queue an action for the next Ready Time, replacing any queued one, without a message: the next step of a batch of work
    /// (crafting five salves). It begins when the current action's delay is over, like any queued action; stop clears it.
    /// </summary>
    protected void QueueAction(CombatAction action)
    {
        queued = action;
        queuedTarget = null;
        Kick();
    }

    /// <summary>Clear the queued action. True if there was one.</summary>
    protected bool ClearQueued()
    {
        var had = queued != null;
        queued = null;
        return had;
    }

    protected bool HasQueued() => queued != null;

    // ---- Combat: what stat shows ----

    /// <summary>The reach, damage type and kind an attack action has: its own, else the attacker's (empty parts left out). "" for an action that is not an attack.</summary>
    private string ActionTagWords(CombatAction a) =>
        a.Kind != "attack" ? "" : string.Join(" ", new[] { a.Reach != "" ? a.Reach : AttackTag("reach"), a.Damage != "" ? a.Damage : AttackTag("damage"), a.TagKind != "" ? a.TagKind : AttackTag("kind") }.Where(x => x != ""));

    /// <summary>For stat and tests: one entry per declared action, "id|name|action kind|reach damage kind" (the last part empty for an action that is not an attack).</summary>
    public List<string> QueryActionTags() => actions.Select(a => $"{a.Id}|{a.Name}|{a.Kind}|{ActionTagWords(a)}").ToList();

    private string ActionLine(CombatAction a) =>
        $"    {a.Name}: preparation {Num(a.Preparation)}, recovery {Num(a.Recovery)}, modifier {Num(a.ReactionMod)}, delay {Num(QueryDelay(a))} s" +
        (a.WindUp != "" ? $", wind-up \"{a.WindUp}\"" : "") + (a.DamageMultiplier > 1 ? $", damage x{a.DamageMultiplier}" : "") +
        (ActionTagWords(a) is { Length: > 0 } words ? $", {words}" : "") + "\n";

    private string TimingStat()
    {
        var text = new StringBuilder();
        text.Append($"  Reaction Time: base {Num(BaseReaction)}, equipment {Num(QueryEquipmentReaction())}, encumbrance {Num(Encumbrance())}, speed x{Num(QuerySpeedFactor())} = final {Num(QueryReaction())}\n");
        text.Append("  Actions:\n");
        if (actions.Count == 0) text.Append(ActionLine(BasicAttack()));
        foreach (var action in actions) text.Append(ActionLine(action));
        var now = TimeMs();
        var state = phase == "preparing" ? $"preparing {current?.Name}, resolves in {Num(Math.Max(0, resolveAt - now) / 1000.0)} s, ready in {Num(Math.Max(0, readyAt - now) / 1000.0)} s"
            : now < readyAt ? $"recovering, ready in {Num((readyAt - now) / 1000.0)} s"
            : "ready";
        text.Append($"  Now: {state}; queued: {(queued == null ? "nothing" : queued.Name)}; actions this fight {actionsTaken}\n");
        return text.ToString();
    }
}

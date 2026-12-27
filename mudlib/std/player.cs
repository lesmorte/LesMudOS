// @inherit /std/adventurer

/// <summary>
/// The player body. Its own commands are ordinary AddAction bindings, added
/// once at login. Everything else a player can do is offered by the room and
/// the objects around them.
/// </summary>
public class Player : Adventurer
{
    // Where a new character, or one who did not quit in a logout room, enters the game.
    /// <summary>Where a new character comes into the world, and anyone whose room is gone: the world's setting (docs/GAMES.md).</summary>
    private string StartRoom => WorldConfig().Call<string>("QueryStartRoom") ?? "/std/void";
    private const string WizList = "/secure/wizlist";
    private const string Roster = "/secure/roster";

    // Wizard level needed for each wizard command. Level 0 has none of them.
    private const int LevelFiles = 1; // pwd, cd, list, cat; and every changing command inside the wizard's own home
    private const int LevelEdit = 5; // mkdir, edit, copy, move, rename, delete, rmdir, update outside the wizard's own home (and in other wizards' homes)
    private const int LevelSystemFiles = 10; // the same under /secure and /std, and for /wiz itself and the home directories in it
    private const string WizRoot = "/wiz"; // every wizard has a home directory /wiz/<name>
    private const int MaxEditLines = 5000;
    private const int LevelMudstat = 1;
    private const int LevelClone = 3;
    private const int LevelUpdate = 5;
    private const int LevelShutdown = 10;
    private const int LevelAllPlayers = 10; // docs/specs/who-and-visibility.md, decision 1

    private const int MinPasswordLength = 8;
    private const int MaxPasswordChecks = 3;
    private const string LoginProgram = "/secure/login";

    [Saved] private string title = "the newcomer";
    [Saved] private int logins;
    [Saved] private long lastLogin;
    // When the character was made (seconds); 0 for a character saved before this was recorded ("before records began": /secure/roster).
    [Saved] private long created;
    // A wizard's own invisibility (docs/specs/who-and-visibility.md): only the `invis` and `vis` commands change it, and /secure/roster holds the set
    // everyone else asks. Saved, so it survives a reconnect. No function lets any other object read or change it.
    [Saved] private bool invisible;
    [Saved] private string cwd = "/"; // the mudlib directory a wizard is "in"
    // Made by the HashPassword efun. Empty for accounts saved before passwords
    // existed. No command may ever show it.
    [Saved] private string passwordHash = "";
    // ANSI colour. On by default, also for characters saved before this setting existed.
    [Saved] private bool colour = true;
    // The player's own time zone for `time` (an IANA name, "UTC" or "UTC-5"); "" until set. Only this player ever sees it.
    [Saved] private string timeZone = "";
    // `charset ascii`: every message to this player is turned into 7-bit ASCII (see Asciify). Off (UTF-8) by default, also for older saves.
    [Saved] private bool asciiOnly;

    // The last three addresses this character logged in from, as keyed hashes (never the addresses): a locked name still lets these addresses
    // try a few passwords (docs/specs/login-throttle.md). Written only by NoteAddress, read only by KnowsAddress, both for the login object.
    [Saved] private List<string> knownAddresses = new();

    // Keepsakes (docs/BUILDING.md, "Keeping data"): small strings a domain keeps on a character, saved with it. Key to value. Only
    // SetKeepsake and QueryKeepsake reach it, and they decide who may from the caller (KeepsakeRefusal); nothing shows it to anyone.
    [Saved] private Dictionary<string, string> keepsakes = new();

    private bool ready;
    // True only while WriteRaw is sending file text: CatchTell then passes it on exactly as stored.
    private bool rawOutput;

    // Login hand-shake with /secure/login, used only until the player is ready.
    private ObjectRef? loginObject; // the login object that called BeginLogin
    private string accountState = ""; // "new", "password" or "unset" after BeginLogin
    private bool authenticated;
    private bool returning; // a save file was restored
    private int failedChecks;

    // Editor session; edLines is null when the player is not in the editor.
    private List<string>? edLines;
    private string edPath = "";
    private bool edDirty;
    private int edInsertAt = -1; // >= 0 while typed lines are being inserted at that index

    // Counts every message sent to this player. delete compares it before and
    // after its question, so a "y" typed after anything else was shown (which
    // may have been another object's question) does not delete.
    private int messagesShown;

    public override void CatchTell(string message)
    {
        messagesShown++;
        base.CatchTell(asciiOnly ? Asciify(rawOutput ? message : Render(message)) : rawOutput ? message : Render(message));
    }

    // ---- Colour ----
    // Every message to a player passes CatchTell, which turns the {tags} of
    // the colour markup into ANSI sequences, or removes them with colour off.
    // See "Colour and command highlighting" in docs/BUILDING.md.

    /// <summary>The message as this player's connection should get it.</summary>
    private string Render(string text) => Markup(text, colour);

    /// <summary>
    /// Send text exactly as it is, with no rendering: for the contents of
    /// files, which a builder needs to see as stored.
    /// </summary>
    private void WriteRaw(string text)
    {
        rawOutput = true;
        try { Write(text); }
        finally { rawOutput = false; }
    }

    private string SaveFile => "/players/" + Name.ToLower();

    /// <summary>Record the carried items and the logout room, then write the save file.</summary>
    protected override void PersistNow() => Save();

    /// <summary>Called on every online player by the shutdown command, so that a planned stop loses nothing.</summary>
    public void SaveForShutdown()
    {
        if (ready && PreviousObject() is { ProgramPath: "/std/player" }) Save();
    }

    /// <summary>Called by the driver itself (nothing else on the call stack) when memory runs low, so that a kill loses little.</summary>
    public void SaveForLowMemory()
    {
        if (ready && PreviousObject() == null && RestrictedCaller() == null) Save();
    }

    /// <summary>
    /// Called by another player's body right after it gave this player something (the give command), so that both save
    /// files agree. Only a player body acting for its own command may ask.
    /// </summary>
    public void SaveAfterTrade()
    {
        var caller = PreviousObject();
        if (ready && caller is { IsClone: true, ProgramPath: "/std/player" } && caller != Self && caller == ThisPlayer()) Save();
    }

    /// <summary>
    /// Called by a find right after it paid this character (gold, and perhaps an item), so that the character reaches disk
    /// straight after the register of finds did. The register is written first on purpose: a driver killed between the two
    /// writes then loses the reward of one character rather than letting it be taken twice. Saving is harmless, so any object
    /// may ask, but only from the character's own command and from the room the character stands in.
    /// </summary>
    public void SaveAfterFind()
    {
        var caller = PreviousObject();
        if (ready && caller != null && Self == ThisPlayer() && Environment(caller) == Environment()) Save();
    }

    private void Save()
    {
        if (inWorkshop || leavingWorkshop) return; // the save file holds the workshop checkpoint (docs/SANDBOX.md)
        PrepareSave();
        SaveObject(SaveFile);
    }

    public override string? Short() => $"{Name} {Esc(title)}";

    public override string Long() => $"{Name} {Esc(title)}, who has visited {logins} time(s).\n" + HealthLine() + (linkDead ? $"{Name} stares at nothing, and does not answer.\n" : "");

    // ---- Login ----
    // These public methods decide who gets into an account, so each one checks
    // that it is called by the login object that started this login (or, for
    // BeginLogin, by a connected login object), and each one does nothing once
    // the player is set up.

    private static bool IsLoginObject(ObjectRef? ob) => ob != null && ob.IsClone && ob.ProgramPath == LoginProgram;

    private bool CalledByOurLogin() => !ready && loginObject != null && loginObject.IsAlive && PreviousObject() == loginObject;

    /// <summary>
    /// Step 1, called by /secure/login on a freshly cloned body: take the name
    /// and restore its save file. Returns "new" (no save file), "password"
    /// (the account has a password) or "unset" (an account saved before
    /// passwords existed). Returns "" if the call is refused. Works once.
    /// </summary>
    public string BeginLogin(string name)
    {
        var caller = PreviousObject();
        if (ready || loginObject != null || !IsLoginObject(caller) || !Interactive(caller!)) return "";
        if (name.Length < 2 || name.Length > 16 || !name.All(char.IsLetter)) return "";
        loginObject = caller;
        Name = name;
        returning = RestoreObject(SaveFile);
        accountState = !returning ? "new" : string.IsNullOrEmpty(passwordHash) ? "unset" : "password";
        return accountState;
    }

    /// <summary>
    /// Step 2 for an account with a password. True if it matches. After
    /// three wrong passwords every later check fails.
    /// </summary>
    public bool CheckPassword(string password)
    {
        if (!CalledByOurLogin() || accountState != "password" || authenticated || failedChecks >= MaxPasswordChecks) return false;
        if (VerifyPassword(password, passwordHash))
        {
            authenticated = true;
            return true;
        }
        failedChecks++;
        return false;
    }

    /// <summary>True if the keyed hash of an address is one of the last three this character logged in from. Only the login object, during its login.</summary>
    public bool KnowsAddress(string tag)
    {
        if (!CalledByOurLogin() || string.IsNullOrEmpty(tag)) return false;
        return knownAddresses.Contains(tag);
    }

    /// <summary>
    /// Remember the keyed hash of the address a login has just succeeded from (the last three are kept, the newest last). Only the login object that
    /// holds the connection: for a new body during its login, or for a body that lingered after its connection dropped.
    /// </summary>
    public void NoteAddress(string tag)
    {
        var caller = PreviousObject();
        if (string.IsNullOrEmpty(tag) || tag.Length > 32 || !IsLoginObject(caller) || !Interactive(caller!)) return;
        if (!ready && !CalledByOurLogin()) return;
        knownAddresses.Remove(tag);
        knownAddresses.Add(tag);
        while (knownAddresses.Count > 3) knownAddresses.RemoveAt(0);
    }

    /// <summary>
    /// Step 2 for a new account or one without a password: store the password
    /// and save at once, so a new name is reserved with its password. False if
    /// refused, including when the password breaks the rules in CheckNewPassword.
    /// </summary>
    public bool SetPassword(string password)
    {
        if (!CalledByOurLogin() || authenticated || accountState is not ("new" or "unset")) return false;
        if (CheckNewPassword(password) != null) return false;
        passwordHash = HashPassword(password);
        authenticated = true;
        if (accountState == "new" && created == 0) created = Time();
        Save();
        LoadObject("/secure/roster").Call("Note");
        return true;
    }

    /// <summary>Why a password may not be used for this player, or null if it may. Reveals nothing about the account.</summary>
    public string? CheckNewPassword(string password)
    {
        if (password.Length < MinPasswordLength) return $"A password needs at least {MinPasswordLength} characters.";
        if (string.Equals(password, Name, StringComparison.OrdinalIgnoreCase)) return "Your password cannot be your name.";
        return null;
    }

    /// <summary>
    /// Step 3, called by /secure/login once the connection has been handed
    /// over to this body: enter the game. Needs a successful step 2.
    /// </summary>
    public void SetupPlayer(string name)
    {
        if (ready || !authenticated || !CalledByOurLogin() || name != Name || !Interactive(Self)) return;
        ready = true;
        loginObject = null;

        if (!resuming) // a body made from the workshop checkpoint is the same visit
        {
            logins++;
            lastLogin = Time();
        }

        EnableCommands();
        if (invisible && !LoadObject(Roster).Call<bool>("SetInvisible", true)) invisible = false; // a saved state: only a wizard keeps it
        BindChannelVerbs(); // first, so that no channel name can take over a command the game already has
        BeginAdventure();
        AddAction("say", CmdSay);
        AddAction("'", CmdSay);
        AddAction("tell", a => ToComm("DoTell", a));
        AddAction("reply", a => ToComm("DoReply", a));
        AddAction("whisper", a => ToComm("DoWhisper", a));
        AddAction("shout", CmdShout);
        AddAction("ignore", CmdIgnore);
        AddAction("unignore", CmdUnignore);
        AddAction("channels", a => ToChannels("Listing", ""));
        AddAction("channel", a => ToChannels("Switch", a));
        AddAction("who", CmdWho);
        AddAction("invis", CmdInvis);
        AddAction("vis", CmdInvis);
        AddAction("all-players", CmdAllPlayers);
        AddAction("allplayers", CmdAllPlayers);
        AddAction("all", CmdAllPlayers);
        AddAction("title", CmdTitle);
        AddAction("renown", a => { Write(LoadObject("/secure/renown").Call<string>("RenownText", Name) ?? ""); return true; });
        AddAction("titles", a => { Write(LoadObject("/secure/renown").Call<string>("TitleCommand", a) ?? ""); return true; });
        foreach (var verb in new[] { "standing", "reputation", "factions" })
            AddAction(verb, a => { Write(LoadObject("/secure/factions").Call<string>("StandingText", Name, a) ?? ""); return true; });
        AddAction("date", CmdTime);
        AddAction("time", CmdTime); // the same as date
        AddAction("credit", CmdCredit);
        AddAction("credits", CmdCredit);
        AddAction("password", CmdPassword);
        AddAction("save", CmdSave);
        AddAction("quit", CmdQuit);
        AddAction("help", CmdHelp);
        BindPicker();
        AddAction("charset", CmdCharset);
        AddAction("ascii", CmdCharset);
        AddAction("ansi", CmdAnsi);
        AddAction("color", CmdAnsi);
        AddAction("colour", CmdAnsi);
        AddAction("sync", CmdSync);
        // Wizard commands. Each handler checks the caller's level on every use
        // and declines below it, so to a non-wizard these verbs do not exist.
        AddAction("promote", CmdPromote);
        AddAction("wizards", CmdWizards);
        AddAction("pwd", CmdPwd);
        AddAction("cd", CmdCd);
        AddAction("list", CmdList);
        AddAction("ls", CmdList);
        AddAction("cat", CmdCat);
        AddAction("mkdir", CmdMkdir);
        AddAction("edit", CmdEdit);
        AddAction("copy", CmdCopy);
        AddAction("move", CmdMove);
        AddAction("rename", CmdRename);
        AddAction("delete", CmdDelete);
        AddAction("rmdir", CmdRmdir);
        AddAction("update", CmdUpdate);
        AddAction("clone", CmdClone);
        AddAction("home", CmdHome);
        AddAction("mudstat", CmdMudstat);
        AddAction("shutdown", CmdShutdown);
        AddAction("submit", CmdSubmit);
        AddAction("submissions", CmdSubmissions);
        AddAction("submission", CmdSubmission);
        AddAction("approve", CmdApprove);
        AddAction("reject", CmdReject);
        AddAction("withdraw", CmdWithdraw);
        AddAction("revoke", CmdRevoke);
        AddAction("throttle", CmdThrottle);
        AddAction("domaindata", CmdDomainData);

        if (resuming)
        {
            Write("You leave the workshop as you entered it.\n");
            ResumeWhere();
            Look();
            return;
        }
        Write(returning ? $"\nWelcome back, {Name}. This is visit number {logins}.\n\n" : $"\nWelcome, {Name}. Type '{{cmd}}help{{/}}' for commands. If the boxes and bullets of {{cmd}}score{{/}} look wrong, type {{cmd}}charset ascii{{/}}.\n\n");
        EnsureHome(); // a wizard whose home is missing gets it back
        EnterWorld(StartRoom);
        ClaimLostProperty();
        ReckonExperience();
        LoadObject("/secure/factions").Call("Enter");
        LoadObject(Roster).Call("Note");
        SayToSeers($"{Name} enters the game.\n");
        if (invisible) Write("{yellow}You are invisible.{/} Type {cmd}vis{/} to be seen.\n");
        Look();
        if (!returning && QueryNeedsGuild() && Guidepost() is { } post) Write(post.Call<string>("Welcome") ?? "");
        PublishingNotice();
    }

    /// <summary>This player's wizard level, 0 to 10, as held by the wizard registry.</summary>
    public override int QueryWizLevel() => LoadObject(WizList).Call<int>("QueryLevel", Name);

    // ---- Player commands ----

    private bool CmdSay(string args) => ToComm("DoSay", args);

    /// <summary>A client aid: "sync TOKEN" answers with one line "[sync TOKEN]" (letters and digits only, 16 at most), so a client can tell where the reply to its earlier commands ends. It takes no game time.</summary>
    private bool CmdSync(string args)
    {
        var token = new string(args.Where(char.IsLetterOrDigit).Take(16).ToArray());
        Write($"[sync {token}]\n");
        return true;
    }

    // ---- Idle and timeout (server settings: see docs/DEPLOY.md) ----

    private bool idleWarned;

    /// <summary>True once the player has typed nothing for the server's idle time. Empty lines and telnet keep-alives are not typing.</summary>
    public override bool QueryIdle() => IdleSeconds(Self) >= IdleLimitSeconds();

    public int QueryIdleSeconds() => IdleSeconds(Self);

    /// <summary>How long before the disconnect the warning comes: two minutes, or half the timeout if that is shorter.</summary>
    private static int WarningLead(int timeout) => Math.Min(120, timeout / 2);

    protected override void IdleCheck()
    {
        if (inWorkshop && !leavingWorkshop && QueryWizLevel() < 1) ScheduleRestore(true); // no longer a wizard: out of the workshop
        if (!inWorkshop && !leavingWorkshop) SweepSandboxThings();
        var idle = IdleSeconds(Self);
        var timeout = TimeoutSeconds();
        var warnAt = timeout - WarningLead(timeout);
        if (idle < warnAt) { idleWarned = false; return; }
        if (QueryWizLevel() > 0) return; // wizards stay connected
        if (idle >= timeout)
        {
            Write("You have been idle for too long. Your character is saved and you are disconnected.\n");
            if (!DropConnection()) CmdQuit(""); // the connection ends like a dropped one: NetDead follows (the body lingers a minute)
            return;
        }
        if (idleWarned) return;
        idleWarned = true;
        var left = timeout - idle;
        Write($"You have been idle for a while. Type something in the next {(left >= 90 ? $"{(left + 30) / 60} minutes" : $"{left} seconds")} or you will be saved and disconnected.\n");
    }

    private static string IdleSuffix(int seconds) => seconds >= 120 ? $" (idle {seconds / 60}m)" : $" (idle {seconds}s)";

    private bool CmdWho(string args)
    {
        // Who is listed, and with which marks, is /secure/roster's to say for this viewer (docs/specs/who-and-visibility.md section 1).
        var roster = LoadObject(Roster);
        var users = new List<string>();
        foreach (var u in Users())
        {
            if (u.Call<string>("Short") == null) continue;
            if (roster.Call<string>("WhoMarks", Self, u) is not { } marks) continue;
            users.Add(u.Call<string>("Short") + (u.Call<int>("QueryWizLevel") > 0 ? $" [wizard {u.Call<int>("QueryWizLevel")}]" : "") + (u.Call<bool>("QueryIdle") ? IdleSuffix(u.Call<int>("QueryIdleSeconds")) : "") + marks);
        }
        foreach (var dropped in LoadObject("/secure/linkdead").Call<List<ObjectRef>>("All") ?? new List<ObjectRef>())
            if (roster.Call<string>("WhoMarks", Self, dropped) is { } marks) users.Add(dropped.Call<string>("Short") + " (link-dead)" + marks);
        Write($"{users.Count} player(s) online:\n  " + string.Join("\n  ", users) + "\n");
        return true;
    }

    /// <summary>When this character was made, in seconds; 0 if the save is older than the record. Not private: the date of a creation is shown by `all-players`.</summary>
    public long QueryCreated() => created;

    public long QueryLastLogin() => lastLogin;

    /// <summary>
    /// "invis" and "vis" (also "invis on" and "invis off"): a wizard, any level, hides from or shows themselves to everyone who is not a wizard of
    /// at least their level. Their own body only; the state is saved and told to /secure/roster, which everything else asks.
    /// </summary>
    private bool CmdInvis(string args)
    {
        if (QueryWizLevel() < 1) return false; // to anyone else these words do not exist
        var word = args.Trim().ToLowerInvariant();
        var wantInvisible = QueryVerb() == "invis";
        if (QueryVerb() == "vis" ? word != "" : word is not ("" or "on" or "off")) { NotifyFail("Usage: {cmd}invis{/} [on|off] or {cmd}vis{/}"); return false; }
        if (word == "off") wantInvisible = false;
        if (wantInvisible == invisible) { Write(invisible ? "You are already invisible.\n" : "You are already visible.\n"); return true; }
        invisible = LoadObject(Roster).Call<bool>("SetInvisible", wantInvisible) && wantInvisible;
        Save();
        Write(invisible ? "You are invisible: mortals and wizards of a lower level cannot see you, and cannot tell you anything unless you speak first. Type {cmd}vis{/} to be seen.\n"
                        : "You are visible again.\n");
        return true;
    }

    /// <summary>"all-players" (also "allplayers" and "all players"): level 10 only; the list is /secure/roster's. To anyone else it is not a command.</summary>
    private bool CmdAllPlayers(string args)
    {
        var rest = args.Trim();
        if (QueryVerb() == "all")
        {
            if (!rest.StartsWith("players", StringComparison.OrdinalIgnoreCase) || (rest.Length > 7 && rest[7] != ' ')) return false;
            rest = rest.Substring(7).Trim();
        }
        if (QueryWizLevel() < LevelAllPlayers) return false;
        if (LoadObject(Roster).Call<string>("AllPlayers", rest) is not { } text) return false;
        Write(text);
        return true;
    }

    /// <summary>Invisible, and still a wizard: a character who has lost their level is visible again, and stays so.</summary>
    protected override bool WizUnseen()
    {
        if (invisible && QueryWizLevel() < 1) invisible = false;
        return invisible;
    }

    /// <summary>An invisible wizard answers to no name asked by someone who cannot see them ("look at mina", "give sword to mina").</summary>
    public override bool Id(string id) => base.Id(id) && (!WizUnseen() || LoadObject(Roster).Call<bool>("Visible", ThisPlayer(), Self));

    private bool CmdTitle(string args)
    {
        if (args == "" || args.Length > 40) { NotifyFail("Usage: {cmd}title{/} <up to 40 characters>"); return false; }
        title = args;
        Write($"You are now {Short()}.\n");
        return true;
    }

    /// <summary>
    /// "password": change the password. Asks for the current one, then the new
    /// one twice, with echo off. Nothing typed here is ever written back.
    /// </summary>
    private bool CmdPassword(string args)
    {
        if (inWorkshop) { Write("Change your password outside the workshop: nothing done in the workshop is saved.\n"); return true; }
        Write("Current password: ");
        InputTo(PasswordCurrent, true);
        return true;
    }

    private void PasswordCurrent(string current)
    {
        if (!VerifyPassword(current, passwordHash))
        {
            Write("Wrong password. Your password is unchanged.\n");
            return;
        }
        Write($"New password (at least {MinPasswordLength} characters): ");
        InputTo(PasswordNew, true);
    }

    private void PasswordNew(string password)
    {
        var problem = CheckNewPassword(password);
        if (problem != null)
        {
            Write(problem + " Your password is unchanged.\n");
            return;
        }
        Write("Type it again: ");
        InputTo(again => PasswordConfirm(password, again), true);
    }

    private void PasswordConfirm(string password, string again)
    {
        if (again != password)
        {
            Write("The passwords do not match. Your password is unchanged.\n");
            return;
        }
        passwordHash = HashPassword(password);
        Save();
        Write("Password changed.\n");
    }

    private bool CmdSave(string args)
    {
        Save();
        Write("Saved.\n");
        return true;
    }

    private bool CmdQuit(string args)
    {
        // Quitting is not an escape: a fight is left by fleeing (the body of a dropped connection stays for a minute, so quit must not be
        // cheaper). In the workshop it is: nothing there is kept, and the save file is the checkpoint.
        if (QueryInCombat() && !inWorkshop) { Write("You cannot leave in the middle of a fight. Flee first.\n"); return true; }
        try
        {
            Save();
            if (inWorkshop) Write("The workshop's changes were left behind.\n");
            Write("Goodbye.\n");
            SayToSeers($"{Name} leaves the game.\n");
            LoadObject(Roster).Call("Note");
            ReleaseInventory(); // the carried items are saved as records (path and state) and come back at the next login
        }
        finally
        {
            Destruct(); // the connection closes, whatever happened above
        }
        return true;
    }

    /// <summary>`credit` / `credits`: who made the room, or a thing here or carried; `credits all` for everyone credited in this area (docs/BUILDING.md, "Credits").</summary>
    private bool CmdCredit(string args)
    {
        var word = args.Trim();
        var lower = word.ToLowerInvariant();
        var room = Environment();
        var daemon = LoadObject("/secure/credits");
        if (lower is "all" or "area") { Write(room == null ? "There is no area here.\n" : daemon.Call<string>("Roll", room) ?? ""); return true; }
        if (lower is "" or "here" or "room") { Write(room == null ? "There is nothing to credit.\n" : daemon.Call<string>("Show", room) ?? ""); return true; }
        var target = Present(word) ?? (room == null ? null : Present(word, room));
        if (target == null) { Write("You see no such thing here.\n"); return true; }
        Write(daemon.Call<string>("Show", target) ?? "");
        return true;
    }

    // ---- The picker (docs/BUILDING.md, "Offering a choice") ----

    /// <summary>
    /// The words a list takes: the numbers 0 to 99 (bound at login, before any room or item adds its own, so that a verb of theirs with the same word is tried first), cancel
    /// and choices. Each answers false when no list is open, so that the line is then what it always was. "help N" is taken in CmdHelp.
    /// </summary>
    private void BindPicker()
    {
        for (var n = 0; n <= 99; n++)
        {
            var number = n;
            AddAction(number.ToString(), a => a.Trim() == "" && LoadObject("/secure/picker").Call<bool>("Number", Self, number));
        }
        AddAction("cancel", a => a.Trim() == "" && LoadObject("/secure/picker").Call<bool>("Cancel", Self));
        AddAction("choices", a => LoadObject("/secure/picker").Call<bool>("Choices", Self));
    }

    private bool CmdHelp(string args)
    {
        if (LoadObject("/secure/picker").Call<bool>("Help", Self, args)) return true; // "help 2" with a list open
        if (args.Trim().ToLowerInvariant() is "home" or "workroom" && IsWizard(LevelFiles))
        {
            Write($"Home: {{cmd}}home{{/}} takes you to your workroom, {Esc(WorkroomPath)}.cs, a room of your own in your workshop: nothing done there is saved,\n" +
                  "  and you come out as you went in. It was made for you from a template when you became a wizard; nothing ever writes over it, and if you\n" +
                  "  delete it, {cmd}home{/} makes a fresh one. {cmd}read note{/} there is a first lesson in building.\n" +
                  "  {cmd}edit ~/workroom{/} changes it, {cmd}update ~/workroom{/} loads your change (you stay in the room and see it). If your change does not\n" +
                  "  compile, {cmd}home{/} says so, shows the errors and leaves you where you are.\n" +
                  "  Leave by its way out (the note there names it) or {cmd}goto{/} a room of the game. Not in the middle of a fight.\n" +
                  "  Another wizard's workshop is visited with {cmd}goto{/} one of its rooms; its text is marked as theirs.\n");
            return true;
        }
        if (args.Trim().ToLowerInvariant() is "credit" or "credits")
        {
            Write("Credits: {cmd}credit{/} says who made the room you are in, and the place it comes from if it comes from somewhere. {cmd}credit{/} THING says it of a creature, a person or an item here or carried;\n" +
                  "{cmd}credit here{/} and {cmd}credit room{/} mean the room. {cmd}credits all{/} lists everyone credited in the area you stand in, once each, with how many files they made.\n");
            return true;
        }
        // Crafting and gathering topics ("help crafting", "help skin"): answered by the crafting daemon.
        if (args.Trim() != "" && CraftHelp(args) is { } craftTopic) { Write(craftTopic); return true; }
        if (HeldHelp(args) is { } heldTopic) { Write(heldTopic); return true; }
        if (args.Trim().ToLowerInvariant() is "light" or "lights" or "dark" or "darkness" or "torch" or "torches" or "lantern" or "glow")
        {
            Write("Light: every room is lit, dim or dark. {cmd}look{/} tells you when it is not ({cmd}score{/} too, and the prompt token {cmd}light{/}).\n" +
                  "  Dim: you fight a little worse (-1 to hit, -2 with a bow), and your harvesting and crafting suffer a little.\n" +
                  "  Dark: you cannot see the room, its exits except the ways you know, the creatures or the things on the floor. You fight at -3 (-6 with a bow)\n" +
                  "  against what can see in the dark, you cannot get, loot, read, craft, harvest, skin or shop, and everyone is Someone. {cmd}kill something{/} still works.\n" +
                  "  A light adds to the room: a torch (+1) turns a dark room dim, a lantern (+2) or a torch with a Glow makes it lit. {cmd}light{/} THING and\n" +
                  "  {cmd}extinguish{/} THING (also {cmd}put out{/}) are quick actions; a light burns down, so {cmd}fill{/} a lantern from a flask of lamp oil. Water puts a torch out.\n" +
                  "  A Mage or a Priest has {cmd}glow{/} (about 20 Focus): a light that goes where you go, for a few minutes. A lit light is a beacon: sneaking past creatures is harder while you carry one.\n" +
                  WorldConfig().Call<string>("QueryHelpLight"));
            return true;
        }
        if (args.Trim().ToLowerInvariant() is "standing" or "standings" or "reputation" or "faction" or "factions" or "donate" or "donations" or "titles")
        {
            Write("Standing: what each power of the land thinks of you, from Hostile through Suspicious, Neutral, Friendly, Trusted, Honored and Exalted to Legendary.\n" +
                  "  {cmd}standing{/} lists the ones you know of (some you have to meet first); {cmd}standing{/} NAME says a little more of one. {cmd}reputation{/} and {cmd}factions{/} are the same.\n" +
                  "  Work done for a power raises it, and the same work many times in a day is worth less each time. A large favor to one may please its friends and annoy\n" +
                  "  its rivals. Attacking its people lowers it. Some of its people keep the figures: {cmd}ask{/} NPC {cmd}about standing{/}; and some take gifts:\n" +
                  "  {cmd}donate{/} N {cmd}gold to{/} NPC. A gift goes only so far in a day, and gold alone never makes you more than Friendly.\n" +
                  "  Good standing brings better prices in its shops, goods kept for its friends, and titles: {cmd}titles{/} lists yours, {cmd}titles{/} NAME uses one, {cmd}titles none{/} none.\n");
            return true;
        }
        if (args.Trim().ToLowerInvariant() is "ranks" or "rank" or "train" or "training")
        {
            Write("Ranks: every skill and spell with a command word has ranks, I, II, III and on. A higher rank is stronger and costs a\n" +
                  "little more; the command word stays the same. Rank II needs level 5, rank III level 10, IV level 15, V level 20.\n" +
                  (WorldConfig().Call<string>("QueryHelpRanks") is { Length: > 0 } where ? where :
                  "A rank is bought with gold from a trainer of your calling. At a trainer, {cmd}ranks{/} shows what you can learn ({cmd}lessons{/} does the same), the price\n" +
                  "and anything else a rank asks (some ask for creatures slain, a quest done or a standing with a faction);\n") +
                  "{cmd}train{/} SKILL buys the next rank. Ranks cannot be skipped. {cmd}skills{/} shows your rank in each and the next rank's level.\n");
            return true;
        }
        if (args.Trim().ToLowerInvariant() is "start" or "begin" or "beginning" or "guild" or "new" or "newbie")
        {
            Write(Guidepost() is { } post ? post.Call<string>("Help") ?? "" : "Look about you, read what you find and talk to the people you meet; {cmd}help{/} lists the commands.\n");
            return true;
        }
        if (args.Trim().ToLowerInvariant() is "weapons" or "weapon" or "reach" or "damage" or "kinds" or "tags" or "armour" or "armor" or "authority" or "binding" or "law")
        {
            Write("Weapons: every weapon and every creature's attack has a reach (melee, ranged or thrown) and a damage type (slashing, piercing or blunt), and a kind\n" +
                  "  (a sword, an axe, a mace, a bow and so on). {cmd}appraise{/} and {cmd}examine{/} say it in words, and so do the shops: \"a sword (slashing, melee)\".\n" +
                  "  The words of a blow follow the damage type: a sword cleaves and slashes, a mace crushes and bludgeons, a dagger or spear pierces, a bow loosed arrows\n" +
                  "  hit; a bite, a claw or a kick has words of its own. How much a blow does is the same as ever: the wording tells only how hard it landed.\n" +
                  "  Some skills ask for a kind of weapon: Aimed Shot needs a bow in your hands. Armour has its own kind (light cloth, leather, mail, plate) and a material.\n" +
                  "  Binding: some effects bind a creature (slow it, hold it, daze it). How well they take hold depends on the creature's level against yours and on its\n" +
                  "  resistance. A creature of rank (an elite) resists better. A boss is above the law: a binding effect only half holds, and is easily shrugged off, and you\n" +
                  "  read \"is above the law, and knows it\" when nothing holds. A creature far above you in level \"ignores your authority\" when it throws the effect off. The\n" +
                  "  same binding used twice within a minute holds less each time, and a creature can only be bound by so many effects in a minute.\n");
            return true;
        }
        if (args.Trim().ToLowerInvariant() == "search")
        {
            Write("Search: {cmd}search{/} looks the whole place over for hidden things (a way, a stash, a scrap of writing); {cmd}search{/} THING looks at one spot that a\n" +
                  "room's description points at ({cmd}search sacking{/}), which helps a little. It takes about three seconds, and an attack breaks it off. Your chance is\n" +
                  "higher with Insight (each point above 5 is 5 in a hundred) and a Scout's Keen Eye adds two points more. A search that finds nothing needs a minute's rest\n" +
                  "before you may search the same room again (leave and come back and the minute is still running). Searching is not quiet: it ends sneaking and gets you\n" +
                  "up from resting. A thing you find is found for you alone. Looking at what a room mentions may show you a hidden way at once.\n");
            return true;
        }
        if (args.Trim().ToLowerInvariant() is "reaction" or "reactions")
        {
            Write("Reactions: a reaction is a skill you use at once, even between your own actions: while you are ready or recovering, and without moving the time at which\n" +
                  "  you are next ready or changing what you are preparing. It has a wait of its own (the {cmd}skills{/} list shows it, \"reaction; ... every 20 s\"), after which you may use it\n" +
                  "  again, and you may use only one reaction every few seconds, whichever it is. It costs what it says, and it is refused while you are in the middle of preparing\n" +
                  "  another action. Some creatures have reactions too. {cmd}help{/} SKILL tells you more of one of yours.\n");
            return true;
        }
        if (args.Trim().ToLowerInvariant() is "choice" or "choices" or "fork" or "forks")
        {
            Write("Choices: at some levels your calling offers a choice of one of two: a skill, a spell or a trait on each side. Until you choose, you have neither. When one is\n" +
                  "  waiting, {cmd}skills{/} and {cmd}score{/} say so, and {cmd}choices{/} opens it: a list of the two, with what each does. Type the number of the one you want, then the same\n" +
                  "  number again to confirm it ({cmd}cancel{/} puts it off, and {cmd}choices{/} brings it back). {cmd}help{/} 1 or {cmd}help{/} 2 tells you more of that one first.\n" +
                  "  The one you take is yours and is saved. The world may let a trainer change it later; ask the trainers of your calling.\n");
            return true;
        }
        if (SkillHelp(args) is { } skillTopic) { Write(skillTopic); return true; }
        Write(
            "New here? {cmd}help start{/} says where to begin.\n" +
            "Commands: {cmd}look{/} [at THING], {cmd}say{/} TEXT, {cmd}get{/} [N|all] THING, {cmd}drop{/} [N|all] THING, {cmd}inventory{/} ({cmd}i{/}),\n" +
            "          {cmd}who{/} (who is in the game; idle players are marked), {cmd}title{/} TEXT, {cmd}password{/}, {cmd}save{/}, {cmd}quit{/}, {cmd}ansi{/} [on|off], {cmd}time{/} [-timezone [ZONE|REGION|none]] (your own time zone), {cmd}credit{/} [THING|all] (who made things), {cmd}charset{/} [ascii|utf8] (or {cmd}ascii{/} [on|off]: plain 7-bit characters if the boxes of {cmd}score{/} look wrong), {cmd}verbose{/} [on|off], {cmd}prompt{/} [TEXT|default|off], {cmd}sync{/} TOKEN (a client aid: answers [sync TOKEN]), and the exits of the room you are in.\n" +
            "          Objects nearby add their own verbs (try the lantern and the cat).\n" +
            "Fighting:  {cmd}kill{/} (or {cmd}attack{/}) TARGET, {cmd}flee{/} [DIRECTION], {cmd}consider{/} TARGET, {cmd}vitality{/}, {cmd}score{/} ({cmd}sc{/}), {cmd}exp{/} (experience, and what the next level needs; also {cmd}xp{/}), {cmd}stats{/} (only the numbers), {cmd}improve{/} [ATTRIBUTE] (place attribute points),\n" +
            "           {cmd}skills{/} (your skills, spells and traits; each skill has its own command word),\n" +
            "           {cmd}stop{/} (cancel a potion, meal or skill you queued while recovering)\n" +
            "           A bow in your hands gives you a head start when you choose the fight: the target's first action waits two seconds more (never when a creature attacks you first).\n" +
            "           A Scout's {cmd}aim{/} (Aimed Shot, bow only) hits hardest as the shot that starts a fight (never more than a share of the target's full Vitality, unless you are three levels above it), and is spoiled if a blow lands while you aim. A Priest cannot cast {cmd}heal{/} again for 15 seconds after one, and what it heals in the Priest who casts it is a third of what it gives another.\n" +
            "Sneaking:  a Scout's {cmd}sneak{/} [on|off] (turn it on before you enter a room): each room costs Endurance, and the creatures there may not notice you. Attacking, any skill but Tracking, picking things up, opening a door or chest, {cmd}search{/}, {cmd}say{/} and {cmd}shout{/} end it and wake the room;\n" +
            "           {cmd}look{/}, {cmd}rest{/}, {cmd}tell{/} and {cmd}track{/} do not. A creature that has seen you keeps you from sneaking until it dies or you leave. The {cmd}prompt{/} token for it is sneak.\n" +
            "Resting:   {cmd}rest{/} (or {cmd}sit{/}) sits you down: Vitality, Endurance and Focus return five times as fast, until you {cmd}stand{/}, move, fight, pick up, drop, wear, buy, sell or craft;\n" +
            "           a creature that finds you resting gets the first blow in (you lose two seconds more). Not while fighting. The {cmd}prompt{/} token for it is rest.\n" +
            "Names:     where a command takes a name you can say which one: {cmd}rat 2{/}, {cmd}2.rat{/}, {cmd}second rat{/}\n" +
            "           (while fighting you cannot get, loot or walk away: {cmd}flee{/})\n" +
            "Corpses:   {cmd}loot{/} [CORPSE], {cmd}get{/} THING (or all) from CORPSE, {cmd}look in{/} CORPSE\n" +
            "Gear:      {cmd}wield{/} THING, {cmd}unwield{/}, {cmd}wear{/} THING, {cmd}remove{/} THING, {cmd}eat{/}/{cmd}drink{/} THING\n" +
            "           {cmd}help weapons{/}: reach, damage types and kinds, and what \"above the law\" means\n" +
            "Speaking:  {cmd}say{/} TEXT (or {cmd}'{/} TEXT), {cmd}tell{/} PLAYER TEXT, {cmd}reply{/} TEXT, {cmd}whisper{/} TEXT {cmd}to{/} PLAYER, {cmd}shout{/} TEXT\n" +
            "           {cmd}shout off{/} / {cmd}shout on{/} (stop or hear shouts), {cmd}ignore{/} [PLAYER], {cmd}unignore{/} PLAYER,\n" +
            "           {cmd}channels{/} (your channels), {cmd}channel{/} NAME {cmd}on{/}|{cmd}off{/}, {cmd}shout{/} NAME TEXT or NAME TEXT to speak on one\n" +
            "People:    {cmd}talk{/} (or {cmd}greet{/}) NPC, {cmd}ask{/} NPC {cmd}about{/} TOPIC, {cmd}read{/} THING,\n" +
            "           {cmd}standing{/} (what the powers of the land think of you; {cmd}help standing{/}), {cmd}titles{/} (the titles you have earned),\n" +
            "           You can also ask where, who, what or how: {cmd}ask guard where is the inn{/}.\n" +
            "           {cmd}give{/} [N|all] THING {cmd}to{/} PLAYER, {cmd}search{/} [THING] (for hidden things; {cmd}help search{/})\n" +
            "Crafting:  {cmd}skin{/}, {cmd}bleed{/}, {cmd}butcher{/}, {cmd}harvest{/}, {cmd}craft{/}, {cmd}combine{/}, {cmd}recipes{/}, {cmd}recipe{/}, {cmd}proficiencies{/},\n" +
            "           {cmd}apply{/} THING; with a trainer: {cmd}lessons{/}, {cmd}learn{/} NAME ({cmd}help crafting{/}, or help with one of those words)\n" +
            "Light:     {cmd}light{/} THING, {cmd}extinguish{/} THING, {cmd}fill{/} LANTERN, and the spell {cmd}glow{/} ({cmd}help light{/}); the cellars are dark: bring a light\n" +
            "Ranks:     with a trainer of your calling: {cmd}ranks{/} (what you can learn and what it asks), {cmd}train{/} SKILL (buy the next rank; {cmd}help ranks{/})\n" +
            "Town:      {cmd}browse{/}, {cmd}buy{/} THING, {cmd}sell{/} THING, {cmd}value{/} THING (in a shop), {cmd}quests{/},\n" +
            "           {cmd}accept{/} QUEST and {cmd}report{/} (in the Adventurers Guild); {cmd}quest{/} NAME, {cmd}quests completed{/}, {cmd}abandon{/} QUEST\n" +
            "Colour:    command names like these are highlighted; {cmd}ansi off{/} turns colour off, {cmd}ansi on{/} turns it on.\n");

        var level = QueryWizLevel();
        if (level < 1) return true;
        Write($"Wizard commands at your level ({level}):\n" +
              "          {cmd}promote{/} <player> <level>   set a lower wizard's level, up to your own\n" +
              "          {cmd}wizards{/}                    list all wizards\n" +
              "          {cmd}pwd{/}                        show the mudlib directory you are in\n" +
              "          {cmd}cd{/} [<dir>]                 change directory (.. goes up, no argument goes to your home)\n" +
              "          {cmd}list{/} [<dir>]               list a directory (also: ls)\n" +
              "          {cmd}cat{/} <file>                 show a file with line numbers\n" +
              "          {cmd}goto{/} <room path or player> move yourself to a room or to a player\n" +
              "          {cmd}home{/}                       go to your own workroom, ~/workroom.cs ({cmd}help home{/})\n" +
              "          {cmd}stat{/} <thing|me|here>       show the numbers of a creature, item or room\n" +
              "          {cmd}lore{/} <subject> [who]|<npc>   what people know: a subject's rows, who would answer it, or one person's home and groups\n" +
              "          {cmd}invis{/} / {cmd}vis{/}                hide yourself from mortals and lower wizards / be seen again (saved; {cmd}score{/} reminds you)\n" +
              $"          Your home directory is {{cmd}}{HomePath}{{/}}; ~ in a path means it. In your home you may use every file\n" +
              "          command below, plus update and clone, at any wizard level.\n");
        if (level >= LevelMudstat) Write("          {cmd}mudstat{/}                    driver statistics\n");
        Write("          {cmd}clone{/} <path>               clone an object into your inventory or room (level 3 outside your home)\n" +
              "          {cmd}update{/} <path>              recompile a file and replace the loaded object (level 5 in other homes, 10 outside /wiz)\n" +
              "          {cmd}mkdir{/} <dir>                create a directory\n" +
              "          {cmd}edit{/} <file>                create or change a file in the line editor\n" +
              "          {cmd}copy{/} <from> <to>           copy a file (into a directory: same name)\n" +
              "          {cmd}move{/} <from> <to>           move a file to a new name or directory\n" +
              "          {cmd}rename{/} <file> <newname>    rename a file within its directory\n" +
              "          {cmd}delete{/} <file>              delete a file, after you confirm (cannot be undone)\n" +
              "          {cmd}rmdir{/} <dir>                remove an empty directory\n" +
              "                                     (those seven need level 5 in other wizards' homes, and level 10 anywhere\n" +
              "                                     outside /wiz, for /wiz itself and the home directories)\n" +
              "          {cmd}submit{/} <dir> [to /domains/<name>] [: note]   ask for a directory of your home to be published\n" +
              "          {cmd}submissions{/} [all], {cmd}submission{/} <n>, {cmd}withdraw{/} <n>   your requests (level 5: everyone's)\n");
        if (level >= 5) Write("          {cmd}approve{/} <n> [to /domains/<name>], {cmd}reject{/} <n> <reason>   decide another wizard's request\n");
        if (level >= 10) Write("          {cmd}revoke{/} <n> [: reason]       remove a publication from the game\n");
        if (level >= 5) Write("          {cmd}restore{/} [<target>]         restore a creature (or yourself) to full Vitality, Endurance and Focus\n");
        if (level >= 5) Write("          {cmd}speed{/} <target> <percent> [<seconds>]  haste (positive) or slow (negative) a creature's Reaction Time; 0 clears\n");
        if (level >= 10) Write("          {cmd}slay{/} <target>              kill a creature at once, with kill credit\n");
        if (level >= 10) Write("          {cmd}setlevel{/} <1-100>           set your level (experience, Vitality and resources follow)\n");
        if (level >= LevelSystemFiles) Write("          {cmd}update{/} <path>              recompile a file and replace the loaded object (anywhere)\n");
        if (level >= LevelAllPlayers) Write("          {cmd}all-players{/} [recent|new|PREFIX] [PAGE]  every character ever made: calling, level, dates, who is in the game\n");
        if (level >= LevelShutdown) Write("          {cmd}throttle{/} [clear <name>|<address>|all]  list the login locks, or lift one\n");
        if (level >= LevelDomainData) Write("          {cmd}domaindata{/} [<domain> [clear <key>|all]]  the data domains keep (docs/BUILDING.md, \"Keeping data\")\n");
        if (level >= LevelShutdown) Write("          {cmd}shutdown{/}                   stop the driver\n");
        return true;
    }

    /// <summary>"ansi" shows the colour setting; "ansi on" and "ansi off" change it. Also answers to "color" and "colour".</summary>
    private bool CmdAnsi(string args)
    {
        var word = args.Trim().ToLowerInvariant();
        if (word == "")
        {
            Write(colour ? "ANSI colour is on. Type {cmd}ansi off{/} to turn it off.\n" : "ANSI colour is off. Type {cmd}ansi on{/} to turn it on.\n");
            return true;
        }
        if (word != "on" && word != "off") { NotifyFail("Usage: {cmd}ansi{/} [{cmd}on{/}|{cmd}off{/}]"); return false; }
        colour = word == "on";
        Write(colour ? "ANSI colour is now on. Commands you can type, like {cmd}help{/}, are highlighted.\n" : "ANSI colour is now off.\n");
        return true;
    }

    /// <summary>`time` and `date`: the time in the player's zone. `time -timezone` lists zones, `time -timezone ZONE` sets one (see /secure/clock).</summary>
    private bool CmdTime(string args)
    {
        var word = args.Trim();
        var lower = word.ToLowerInvariant();
        var clock = LoadObject("/secure/clock");
        string rest;
        if (lower is "-timezone" or "-tz" or "timezone" or "zones" or "-zones" or "tz") rest = "";
        else if (lower.StartsWith("-timezone ") || lower.StartsWith("-tz ") || lower.StartsWith("timezone ") || lower.StartsWith("zones ") || lower.StartsWith("tz ")) rest = word.Substring(word.IndexOf(' ') + 1).Trim();
        else if (word == "") { Write(clock.Call<string>("Show", timeZone, LoadObject("/secure/chronicle").Call<string>("DateCommand") ?? "") ?? ""); return true; }
        else { NotifyFail("Usage: {cmd}time{/} [{cmd}-timezone{/} [ZONE|REGION|none]]"); return false; }
        if (rest == "") { Write(clock.Call<string>("Zones") ?? ""); return true; }
        var region = clock.Call<string>("Region", rest) ?? "";
        if (region != "") { Write(region); return true; }
        var answer = clock.Call<string>("Resolve", rest) ?? "MSG:Nothing comes of it.\n";
        if (answer.StartsWith("MSG:")) { Write(answer.Substring(4)); return true; }
        timeZone = answer.StartsWith("NONE:") ? "" : answer.Substring(5);
        Write(timeZone == "" ? "Your time zone is cleared: {cmd}time{/} shows UTC again.\n" : "Your time zone is set.\n");
        Write(clock.Call<string>("Show", timeZone, "") ?? "");
        return true;
    }

    /// <summary>"charset" shows the setting; "charset ascii" and "charset utf8" change it; "ascii on" and "ascii off" do the same.</summary>
    private bool CmdCharset(string args)
    {
        var word = args.Trim().ToLowerInvariant();
        var alias = QueryVerb() == "ascii";
        if (word == "")
        {
            Write(asciiOnly ? "Characters: plain ASCII (boxes drawn with + - |). Type {cmd}charset utf8{/} to use the full character set.\n"
                : "Characters: UTF-8 (boxes, bullets and dashes). If they look like garbage in your client, type {cmd}charset ascii{/}.\n");
            return true;
        }
        bool? want = alias ? (word == "on" ? true : word == "off" ? false : null)
            : word is "ascii" ? true : word is "utf8" or "utf-8" or "unicode" ? false : null;
        if (want == null) { NotifyFail(alias ? "Usage: {cmd}ascii{/} [{cmd}on{/}|{cmd}off{/}]" : "Usage: {cmd}charset{/} [{cmd}ascii{/}|{cmd}utf8{/}]"); return false; }
        asciiOnly = want.Value;
        Write(asciiOnly ? "Characters: plain ASCII from now on. Boxes are drawn with + - | and everything you see is 7-bit.\n"
            : "Characters: UTF-8 from now on.\n");
        return true;
    }

    // ---- Wizard commands ----

    /// <summary>
    /// "promote <player> <level>" sets another player's wizard level; the
    /// registry enforces who may set what. "promote <secret>" claims level 10
    /// with the driver's admin secret, which only works while no level-10
    /// wizard exists. To anyone who is not a wizard and does not know the
    /// secret, the command behaves as if it did not exist.
    /// </summary>
    private bool CmdPromote(string args)
    {
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var registry = LoadObject(WizList);
        var level = 0;
        var isPromotion = words.Length == 2 && int.TryParse(words[1], out level);

        // Anything that is not "<player> <number>" is treated as the secret, spaces and all.
        if (!isPromotion && args != "" && registry.Call<bool>("Bootstrap", args))
        {
            Write("The secret is accepted. You are now a level 10 wizard. Type '{cmd}help{/}'.\n");
            EnsureHome();
            return true;
        }
        if (!IsWizard(1)) return false;
        if (!isPromotion)
        {
            NotifyFail("Usage: {cmd}promote{/} <player> <level>");
            return false;
        }
        var refusal = registry.Call<string>("Promote", words[0], level);
        Write(refusal == null ? $"{Esc(words[0])} is now wizard level {level}.\n" : Esc(refusal) + "\n");
        if (refusal == null && level >= LevelFiles)
        {
            // The new wizard's own body makes the home, from its own name.
            var promoted = Users().FirstOrDefault(u => string.Equals(u.Call<string>("QueryName"), words[0], StringComparison.OrdinalIgnoreCase));
            promoted?.Call("PrepareHome");
        }
        return true;
    }

    /// <summary>
    /// Turn what a wizard typed into an absolute mudlib path: relative paths
    /// start from the current directory, and "." and ".." are resolved here so
    /// that the driver only ever sees a clean absolute path.
    /// </summary>
    protected override string ResolvePath(string path)
    {
        var parts = new List<string>();
        var start = path.StartsWith("/") ? "" : cwd;
        // "~" or "~/..." at the start is this player's own home, never anyone else's ("~bob" is just an odd relative name).
        if (path == "~" || path.StartsWith("~/")) { start = ""; path = HomePath + path.Substring(1); }
        foreach (var part in (start + "/" + path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return "/" + string.Join("/", parts);
    }

    private bool CmdPwd(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        Write(Esc(cwd) + "\n");
        return true;
    }

    private bool CmdCd(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var target = ResolvePath(args == "" ? "~" : args);
        if (GetDir(target) == null) { Write($"{Esc(target)}: no such directory.\n"); return true; }
        cwd = target;
        Write(Esc(cwd) + "\n");
        return true;
    }

    private bool CmdList(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var target = ResolvePath(args);
        var entries = GetDir(target);
        if (entries == null) { Write($"{Esc(target)}: no such directory.\n"); return true; }

        var text = new StringBuilder($"{Esc(target)}:\n");
        foreach (var entry in entries)
            text.Append(entry.IsDirectory ? $"  {Esc(entry.Name)}/\n" : $"  {Esc(entry.Name),-28} {entry.Size,8}\n");
        if (entries.Count == 0) text.Append("  (empty)\n");
        Write(text.ToString());
        return true;
    }

    // ---- Wizard commands: files ----

    /// <summary>A file name as typed, as an absolute mudlib path. ".cs" is assumed if no extension is given.</summary>
    private string ResolveFile(string name)
    {
        var path = ResolvePath(name);
        var last = path.Substring(path.LastIndexOf('/') + 1);
        return last == "" || last.Contains('.') ? path : path + ".cs";
    }

    // ---- Wizard homes and the one rule about changing files ----

    /// <summary>This player's home directory, /wiz/&lt;name&gt;. The name is the player's own, in lower case; it is never taken from typed text.</summary>
    private string HomePath => WizRoot + "/" + Name.ToLowerInvariant();

    /// <summary>
    /// Make sure /wiz and this wizard's home exist; tell the wizard in one
    /// line when the home is created. Does nothing below wizard level 1.
    /// The player body makes the directory because the master lets only
    /// player bodies call MakeDir.
    /// </summary>
    private void EnsureHome()
    {
        if (EnsureHomeDirectory()) EnsureWorkroom(out _); // a wizard without a workroom gets one; here a reason it cannot be made is not news
    }

    /// <summary>The directory part of EnsureHome: true if the home is there (or has just been made).</summary>
    private bool EnsureHomeDirectory()
    {
        if (!ready || QueryWizLevel() < LevelFiles) return false;
        try
        {
            MakeDir(WizRoot);
            if (MakeDir(HomePath))
                TellObject(Self, $"Your wizard home directory, {{cmd}}{Esc(HomePath)}{{/}}, has been created. Type {{cmd}}cd ~{{/}} to go there; ~ in any path means your home.\n");
            return true;
        }
        catch (MudRuntimeException) { return false; /* the home is retried at the next login or promotion */ }
    }

    // ---- The workroom (docs/BUILDING.md, "Your workroom") ----

    private const string WorkroomName = "workroom";
    private const string EngineWorkroomTemplate = "/std/workroom_template.txt"; // if the world's template is missing or empty

    /// <summary>This wizard's workroom, /wiz/&lt;name&gt;/workroom (an object path; the file is that with .cs). From the body's own name only.</summary>
    private string WorkroomPath => HomePath + "/" + WorkroomName;

    /// <summary>A name the workroom can be made for: two to sixteen letters a to z, so that it is safe in a path, an identifier and a string literal.</summary>
    private static bool PlainName(string name) => name.Length is >= 2 and <= 16 && name.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z');

    /// <summary>
    /// Make this wizard's workroom from the world's template if there is no file there (at login, on promotion, and on home). A file that is
    /// there is never written over, whatever is in it: it is the wizard's. The path and every word put into the file come from this body's own
    /// name and the world's settings, never from typed text or an argument, so no command or call can make it write anywhere but this
    /// wizard's own home; and the master refuses the write to every execution with sandbox code on the stack (docs/SANDBOX.md section 3).
    /// Returns null when the workroom is there (made is true if it has just been made), else the reason it could not be made.
    /// </summary>
    private string? EnsureWorkroom(out bool made)
    {
        made = false;
        if (!ready || QueryWizLevel() < LevelFiles) return "You are not a wizard.";
        if (!PlainName(Name)) return $"A workroom is made only for a name of the plain letters a to z. Write your own room in {{cmd}}{Esc(HomePath)}{{/}} and {{cmd}}goto{{/}} it.";
        var file = WorkroomPath + ".cs";
        try { if (ReadFile(file) != null) return null; }
        catch (MudRuntimeException) { return null; } // something is there that cannot be read (too large): it is the wizard's, and is left alone
        var text = WorkroomText();
        if (text == null) return "There is no workroom template to make your workroom from. Tell an administrator.";
        try { WriteFile(file, text); }
        catch (MudRuntimeException problem) { return $"Your workroom could not be made: {Esc(problem.Message)}"; }
        made = true;
        TellObject(Self, "A workroom has been made for you, {cmd}~/workroom.cs{/}: type {cmd}home{/} to go there, and {cmd}help home{/} for more.\n");
        return null;
    }

    /// <summary>The world's workroom template (docs/GAMES.md, WorkroomTemplate), or the engine's, with this wizard's name, home and way out in it.</summary>
    private string? WorkroomText()
    {
        string? Template(string? path)
        {
            if (path == null || !path.StartsWith("/") || path.Contains("..")) return null;
            try { return ReadFile(path) is { Length: > 0 } text ? text : null; }
            catch (MudRuntimeException) { return null; }
        }
        var template = Template(WorldConfig().Call<string>("QueryWorkroomTemplate")) ?? Template(EngineWorkroomTemplate);
        if (template == null) return null;
        var start = StartRoom;
        if (!start.StartsWith("/") || start.Contains("..") || !start.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '-')) start = "/std/void";
        return template.Replace("$NAME$", Cap(Name)).Replace("$HOME$", HomePath).Replace("$OUT$", start);
    }

    /// <summary>
    /// home: a wizard goes to their own workroom, made from the template first if there is none. The move is the wizard's own command, as
    /// goto's is, so the master checkpoints them on the way into sandbox space and every rule of the workshop holds (docs/SANDBOX.md
    /// section 3). There is no "home NAME": another wizard's workshop is visited with goto, by its own rules.
    /// </summary>
    private bool CmdHome(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        if (args.Trim() != "") { NotifyFail("Usage: {cmd}home{/} (your own workroom; another wizard's rooms are reached with {cmd}goto{/})"); return false; }
        if (QueryInCombat()) { Write("You cannot go home in the middle of a fight.\n"); return true; }
        EnsureHomeDirectory();
        if (EnsureWorkroom(out var made) is { } why) { Write(why + "\n"); return true; }
        // A workroom deleted after it was loaded keeps its compiled program (and perhaps its room): the fresh file replaces them, as update would.
        if (made)
            try { if (FindObject(WorkroomPath) != null) CmdUpdate(WorkroomPath); else UpdateProgram(WorkroomPath); }
            catch (MudRuntimeException problem) { Write("*** " + Esc(problem.Message) + "\n"); } // what was loaded stays
        ObjectRef room;
        try { room = LoadObject(WorkroomPath); }
        catch (MudRuntimeException problem)
        {
            Write((problem.Message.StartsWith("Failed to compile") ? "Your workroom does not compile" : "Your workroom could not be loaded") +
                  ", so you stay where you are. Fix it with {cmd}edit ~/workroom{/}; {cmd}update ~/workroom{/} tries it again.\n*** " + Esc(problem.Message) + "\n");
            return true;
        }
        if (Environment() == room) { Write("You are already in your workroom.\n"); return true; }
        SayToSeers($"{Name} goes home in a puff of smoke.\n"); // as goto: an invisible wizard is seen to come and go only by those who can see them
        try { MoveObject(room); }
        catch (MudRuntimeException refusal) { Write(Esc(refusal.Message) + "\n"); return true; }
        SayToSeers($"{Name} arrives home in a puff of smoke.\n");
        Look();
        return true;
    }

    /// <summary>
    /// Called by another player's body (the promoter's) after this player was
    /// made a wizard: create the home from this body's own name. Harmless to
    /// call at any time: it only ever makes this player's own home.
    /// </summary>
    public void PrepareHome()
    {
        var caller = PreviousObject();
        if (caller == null || !caller.IsClone || caller.ProgramPath != "/std/player" || caller.Domain != "") return;
        EnsureHome();
    }

    /// <summary>
    /// THE rule: why this wizard may not change this path, or null if they may.
    /// Every command that creates, writes, copies to, moves, renames or removes
    /// a file or directory asks here, for each path it touches, and the editor
    /// and delete ask again when they save or confirm.
    ///
    ///   /secure, /std                      level 10
    ///   /wiz, /wiz/&lt;x&gt; (a home itself, or a file directly in /wiz)   level 10 (own home: mkdir only)
    ///   /wiz/&lt;me&gt;/...                      any wizard (level 1 up)
    ///   /wiz/&lt;other&gt;/...                   level 5
    ///   anywhere else                      level 10 (below it, work reaches the game by publishing: docs/SANDBOX.md section 4)
    ///
    /// Names are compared whole-segment and without case (on a case-insensitive
    /// file system /WIZ/Bob is /wiz/bob), so bob does not reach bobby's home.
    /// Paths come from ResolvePath, which has already removed "." and "..".
    /// </summary>
    private string? ChangeRefusal(string path, bool makeDir = false)
    {
        var level = QueryWizLevel();
        if (level < LevelFiles) return "You are not a wizard.";
        var raw = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var segs = raw.Select(x => x.Trim()).ToArray();
        if (segs.Any(x => x == "." || x == "..")) return "Illegal path.";
        bool Is(int i, string name) => segs.Length > i && string.Equals(segs[i], name, StringComparison.OrdinalIgnoreCase);

        // The channel files decide who belongs to which channel, so they are as protected as the registry itself.
        if (Is(0, "channels"))
            return level >= LevelSystemFiles ? null : $"You need wizard level {LevelSystemFiles} to change /channels.";

        if (Is(0, "secure") || Is(0, "std"))
            return level >= LevelSystemFiles ? null : $"You need wizard level {LevelSystemFiles} to change /secure and /std.";

        if (Is(0, "wiz"))
        {
            if (level >= LevelSystemFiles) return null;
            if (segs.Length <= 2)
            {
                // The one thing allowed here: creating your own home (it normally exists already). Exact name, not trimmed.
                if (makeDir && segs.Length == 2 && string.Equals(raw[1], Name, StringComparison.OrdinalIgnoreCase)) return null;
                return $"You need wizard level {LevelSystemFiles} to change /wiz itself, a home directory (/wiz/<name>) or a file directly in /wiz. Everything under your own home, {Esc(HomePath)}, is yours.";
            }
            if (Is(1, Name)) return null;
            if (level >= LevelEdit) return null;
            return $"/wiz/{Esc(segs[1])} is another wizard's home. Below wizard level {LevelEdit} you may read it ({{cmd}}list{{/}}, {{cmd}}cd{{/}}, {{cmd}}cat{{/}}) but not change it.";
        }

        return level >= LevelSystemFiles ? null : $"You need wizard level {LevelSystemFiles} to change anything outside /wiz. Your own home is {Esc(HomePath)}; {{cmd}}submit{{/}} a directory of it to have it published.";
    }

    /// <summary>
    /// Why this wizard may not update this path, or null: in the own home from level 1, in another wizard's home from level 5,
    /// and the real game's code (everything outside /wiz) only at level 10, since an update reloads it for every player.
    /// </summary>
    private string? UpdateRefusal(string path)
    {
        if (InOwnHome(path)) return null;
        var level = QueryWizLevel();
        var segs = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var inWiz = segs.Length > 0 && string.Equals(segs[0], "wiz", StringComparison.OrdinalIgnoreCase);
        var needed = inWiz && segs.Length >= 3 ? LevelUpdate : LevelSystemFiles;
        return level >= needed ? null : inWiz
            ? $"You need wizard level {needed} to update anything outside your own home directory, {Esc(HomePath)}."
            : $"You need wizard level {needed} to update the game's own code (anything outside /wiz). Your own home is {Esc(HomePath)}.";
    }

    /// <summary>True if the path is a file or directory inside this wizard's own home (not the home directory itself).</summary>
    private bool InOwnHome(string path)
    {
        var segs = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
        return segs.Length >= 3 && segs.All(x => x != "." && x != "..")
            && string.Equals(segs[0], "wiz", StringComparison.OrdinalIgnoreCase) && string.Equals(segs[1], Name, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> SplitLines(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static string Numbered(List<string> lines, int first, int last)
    {
        var text = new StringBuilder();
        for (var i = first; i <= last; i++) text.Append($"{i,4}  {Visible(lines[i - 1])}\n");
        return text.ToString();
    }

    /// <summary>
    /// A line of a file as a builder must see it: a character that is invisible, reorders the text or ends a line for the compiler
    /// but not for the eye (U+2028 ends a // comment) is shown as &lt;U+XXXX&gt; (P1 of the November 2026 review).
    /// </summary>
    private static string Visible(string line)
    {
        StringBuilder? shown = null;
        for (var i = 0; i < line.Length; i++)
        {
            int u = line[i];
            var hidden = (u < 0x20 && u != 0x09) || (u >= 0x7F && u <= 0x9F) || u == 0x2028 || u == 0x2029 || u == 0x061C || u == 0xFEFF
                         || u == 0x180E || u == 0x00AD || (u >= 0x200B && u <= 0x200F) || (u >= 0x202A && u <= 0x202E) || (u >= 0x2060 && u <= 0x2069);
            if (!hidden) { shown?.Append(line[i]); continue; }
            shown ??= new StringBuilder(line.Substring(0, i));
            shown.Append($"<U+{u:X4}>");
        }
        return shown?.ToString() ?? line;
    }

    private bool CmdCat(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        if (args == "") { NotifyFail("Usage: {cmd}cat{/} <file>"); return false; }
        var file = ResolveFile(args);
        var text = ReadFile(file);
        if (text == null) { Write($"{Esc(file)}: no such file.\n"); return true; }
        var lines = SplitLines(text);
        WriteRaw($"{file} ({lines.Count} lines):\n" + Numbered(lines, 1, lines.Count));
        return true;
    }

    private bool CmdMkdir(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        if (args == "") { NotifyFail("Usage: {cmd}mkdir{/} <dir>"); return false; }
        var target = ResolvePath(args);
        if (ChangeRefusal(target, makeDir: true) is { } refused) { Write(refused + "\n"); return true; }
        Write(MakeDir(target) ? $"Created {Esc(target)}/\n" : $"{Esc(target)} already exists.\n");
        return true;
    }

    private bool CmdCopy(string args) => TransferFile(args, false);

    private bool CmdMove(string args) => TransferFile(args, true);

    /// <summary>
    /// "copy <from> <to>" and "move <from> <to>". If the destination is an
    /// existing directory the file keeps its name inside it. The driver never
    /// overwrites a file. Copying needs the level to write the destination;
    /// moving changes both places, so it needs the level to write both.
    /// </summary>
    private bool TransferFile(string args, bool move)
    {
        if (!IsWizard(LevelFiles)) return false;
        var verb = move ? "move" : "copy";
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 2) { NotifyFail($"Usage: {{cmd}}{verb}{{/}} <from> <to>"); return false; }
        try
        {
            var from = ResolveFile(words[0]);
            var to = ResolvePath(words[1]);
            to = GetDir(to) != null ? (to == "/" ? "" : to) + from.Substring(from.LastIndexOf('/')) : ResolveFile(words[1]);
            var refused = (move ? ChangeRefusal(from) : null) ?? ChangeRefusal(to);
            if (refused != null) { Write(refused + "\n"); return true; }
            var done = move ? RenameFile(from, to) : CopyFile(from, to);
            Write(done ? $"{(move ? "Moved" : "Copied")} {Esc(from)} to {Esc(to)}.\n" : $"{Esc(from)}: no such file.\n");
        }
        catch (MudRuntimeException refusal)
        {
            Write(Esc(refusal.Message) + "\n");
        }
        return true;
    }

    /// <summary>
    /// "rename <file> <newname>": a new name in the same directory. ".cs" is
    /// assumed for a new name with no extension, as for every file name.
    /// </summary>
    private bool CmdRename(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 2) { NotifyFail("Usage: {cmd}rename{/} <file> <newname>"); return false; }
        if (words[1].Contains('/')) { Write("The new name cannot contain '/'. Use {cmd}move{/} to change directory.\n"); return true; }
        try
        {
            var from = ResolveFile(words[0]);
            // Built directly rather than with ResolvePath, so ".." cannot turn
            // into a parent directory; the driver refuses dot names itself.
            var to = from.Substring(0, from.LastIndexOf('/') + 1) + (words[1].Contains('.') ? words[1] : words[1] + ".cs");
            if ((ChangeRefusal(from) ?? ChangeRefusal(to)) is { } refused) { Write(refused + "\n"); return true; }
            Write(RenameFile(from, to) ? $"Renamed {Esc(from)} to {Esc(to)}.\n" : $"{Esc(from)}: no such file.\n");
        }
        catch (MudRuntimeException refusal)
        {
            Write(Esc(refusal.Message) + "\n");
        }
        return true;
    }

    /// <summary>
    /// "delete <file>": delete one file. It cannot be undone, so the wizard
    /// must answer y or yes first; anything else keeps the file. Directories
    /// are removed with rmdir instead.
    /// </summary>
    private bool CmdDelete(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        args = args.Trim();
        if (args == "") { NotifyFail("Usage: {cmd}delete{/} <file>"); return false; }
        try
        {
            var file = ResolveFile(args);
            if (ChangeRefusal(file) is { } refused) { Write(refused + "\n"); return true; }
            if (!IsFile(file))
            {
                // "delete sub" looks for sub.cs, but the wizard may have meant the directory sub.
                var directory = GetDir(file) != null ? file : GetDir(ResolvePath(args)) != null ? ResolvePath(args) : null;
                Write(directory != null ? $"{Esc(directory)} is a directory; use {{cmd}}rmdir{{/}} to remove an empty directory.\n" : $"{Esc(file)}: no such file.\n");
                return true;
            }
            Write($"Delete {Esc(file)}? This cannot be undone. ({{cmd}}y{{/}}/{{cmd}}n{{/}}) ");
            var asked = messagesShown;
            InputTo(answer => DeleteConfirmed(file, answer, asked));
        }
        catch (MudRuntimeException refusal)
        {
            Write(Esc(refusal.Message) + "\n");
        }
        return true;
    }

    private void DeleteConfirmed(string file, string answer, int asked)
    {
        var reply = answer.Trim().ToLowerInvariant();
        if (reply != "y" && reply != "yes") { Write("Not deleted.\n"); return; }
        // Checked again here: the level may have changed while the question was open.
        if (ChangeRefusal(file) != null) { Write("You may no longer delete that file. Not deleted.\n"); return; }
        if (messagesShown != asked) { Write($"Other messages arrived after the question, so {Esc(file)} was not deleted. Type {{cmd}}delete{{/}} again.\n"); return; }
        try
        {
            if (!RemoveFile(file)) { Write($"{Esc(file)}: no such file.\n"); return; }
            Write($"Deleted {Esc(file)}.\n");
            var objectPath = file.EndsWith(".cs") ? file.Substring(0, file.Length - 3) : null;
            if (objectPath != null && FindObject(objectPath) != null)
                Write($"{Esc(objectPath)} is still loaded and will stay until it is destructed or the driver restarts.\n");
        }
        catch (MudRuntimeException refusal)
        {
            Write(Esc(refusal.Message) + "\n");
        }
    }

    /// <summary>
    /// True if the path names a file. Looked up in the directory listing, so
    /// files too large for ReadFile are found as well.
    /// </summary>
    private bool IsFile(string path)
    {
        var slash = path.LastIndexOf('/');
        var name = path.Substring(slash + 1);
        var entries = GetDir(slash == 0 ? "/" : path.Substring(0, slash));
        return name != "" && entries != null && entries.Any(e => !e.IsDirectory && e.Name == name);
    }

    /// <summary>
    /// "rmdir <dir>": remove one empty directory. The driver refuses a
    /// directory with anything in it, hidden files included, and is never
    /// recursive.
    /// </summary>
    private bool CmdRmdir(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        args = args.Trim();
        if (args == "") { NotifyFail("Usage: {cmd}rmdir{/} <dir>"); return false; }
        var target = ResolvePath(args);
        if (ChangeRefusal(target) is { } refused) { Write(refused + "\n"); return true; }
        // The root is left to the driver, which refuses it with its own message.
        if (target == cwd && target != "/") { Write("You are in that directory.\n"); return true; }
        if (target != "/" && cwd.StartsWith(target + "/")) { Write("You are inside that directory.\n"); return true; }
        try
        {
            Write(RemoveDir(target) ? $"Removed {Esc(target)}/\n" : $"{Esc(target)}: no such directory.\n");
        }
        catch (MudRuntimeException refusal)
        {
            Write(Esc(refusal.Message) + "\n");
        }
        return true;
    }

    /// <summary>
    /// A small line editor. While it is active every line the player types
    /// goes to EdInput instead of the command parser.
    /// </summary>
    private bool CmdEdit(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        if (args == "") { NotifyFail("Usage: {cmd}edit{/} <file>"); return false; }
        var file = ResolveFile(args);
        if (ChangeRefusal(file) is { } refused) { Write(refused + "\n"); return true; }

        var text = ReadFile(file);
        var slash = file.LastIndexOf('/');
        if (text == null && GetDir(slash == 0 ? "/" : file.Substring(0, slash)) == null)
        {
            Write($"{Esc(file)}: no such directory. Create it with {{cmd}}mkdir{{/}} first.\n");
            return true;
        }

        edLines = text == null ? new List<string>() : SplitLines(text);
        edPath = file;
        edDirty = false;
        edInsertAt = -1;
        Write(text == null ? $"New file {Esc(file)}.\n" : $"Editing {Esc(file)}, {edLines.Count} lines.\n");
        Write("You are in the editor. {cmd}h{/} for help, {cmd}a{/} to add text, {cmd}x{/} to save and leave.\n");
        EdPrompt();
        return true;
    }

    private const string EdHelp =
        "Editor commands (n and m are line numbers):\n" +
        "  {cmd}p{/} [n [m]]   print the file, one line, or lines n to m\n" +
        "  {cmd}a{/} [n]       add lines after line n (default: at the end)\n" +
        "  {cmd}i{/} [n]       insert lines before line n (default: at the top)\n" +
        "  {cmd}c{/} n [m]     replace line n, or lines n to m, with new lines\n" +
        "  {cmd}d{/} n [m]     delete line n, or lines n to m\n" +
        "  {cmd}w{/}           write the file\n" +
        "  {cmd}x{/}           write the file and leave\n" +
        "  {cmd}q{/}           leave (q! to discard unsaved changes)\n" +
        "While adding lines, everything you type or paste goes into the file.\n" +
        "A line containing only a full stop ({cmd}.{/}) ends the input.\n";

    private void EdPrompt()
    {
        if (edInsertAt < 0) Write(":");
        InputTo(EdInput);
    }

    private void EdInput(string line)
    {
        if (edLines == null) return;

        if (edInsertAt >= 0)
        {
            if (line.Trim() == ".") edInsertAt = -1;
            else if (edLines.Count >= MaxEditLines) { Write($"The editor holds at most {MaxEditLines} lines.\n"); edInsertAt = -1; }
            else { edLines.Insert(edInsertAt++, line.TrimEnd()); edDirty = true; }
            EdPrompt();
            return;
        }

        var words = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var command = words.Length == 0 ? "" : words[0];
        var count = edLines.Count;
        var first = 0;
        var last = 0;
        var hasFirst = words.Length > 1 && int.TryParse(words[1], out first);
        if (!(words.Length > 2 && int.TryParse(words[2], out last))) last = first;
        var validRange = hasFirst && first >= 1 && last >= first && last <= count;
        const string BadRange = "No such line. {cmd}p{/} shows the line numbers.\n";

        switch (command)
        {
            case "":
                break;
            case "h":
                Write(EdHelp);
                break;
            case "p":
                // File text is shown as stored, with no rendering of its tags.
                if (!hasFirst) WriteRaw(count == 0 ? "(empty)\n" : Numbered(edLines, 1, count));
                else if (validRange) WriteRaw(Numbered(edLines, first, last));
                else Write(BadRange);
                break;
            case "a":
                if (!hasFirst) first = count;
                if (first < 0 || first > count) { Write(BadRange); break; }
                edInsertAt = first;
                Write("Adding lines. End with a line containing only {cmd}.{/}\n");
                break;
            case "i":
                if (!hasFirst) first = 1;
                if (first < 1 || first > count + 1) { Write(BadRange); break; }
                edInsertAt = first - 1;
                Write("Inserting lines. End with a line containing only {cmd}.{/}\n");
                break;
            case "c":
                if (!validRange) { Write(BadRange); break; }
                edLines.RemoveRange(first - 1, last - first + 1);
                edDirty = true;
                edInsertAt = first - 1;
                Write("Replacing. End with a line containing only {cmd}.{/}\n");
                break;
            case "d":
                if (!validRange) { Write(BadRange); break; }
                edLines.RemoveRange(first - 1, last - first + 1);
                edDirty = true;
                Write($"Deleted {last - first + 1} line(s).\n");
                break;
            case "w":
                EdSave();
                break;
            case "x":
                if (EdSave()) { EdQuit(); return; }
                break;
            case "q":
                if (!edDirty) { EdQuit(); return; }
                Write("There are unsaved changes: {cmd}w{/} to save, {cmd}q!{/} to discard them.\n");
                break;
            case "q!":
                EdQuit();
                return;
            default:
                Write("Unknown editor command. {cmd}h{/} for help.\n");
                break;
        }
        EdPrompt();
    }

    private bool EdSave()
    {
        if (edLines == null) return false;
        // Checked again here: the level may have changed since the editor was opened.
        if (ChangeRefusal(edPath) is { } refused) { Write("You may no longer write that file. " + refused + "\n"); return false; }
        try
        {
            WriteFile(edPath, string.Join("\n", edLines) + "\n");
        }
        catch (MudRuntimeException refusal)
        {
            Write(Esc(refusal.Message) + "\n");
            return false;
        }
        edDirty = false;
        Write($"Wrote {Esc(edPath)}, {edLines.Count} lines.\n");
        if (edPath.EndsWith(".cs")) Write($"Load it with: {{cmd}}update {Esc(edPath.Substring(0, edPath.Length - 3))}{{/}}\n");
        return true;
    }

    private void EdQuit()
    {
        edLines = null;
        edInsertAt = -1;
        Write("Left the editor.\n");
    }

    private bool CmdWizards(string args)
    {
        if (!IsWizard(1)) return false;
        var wizards = LoadObject(WizList).Call<List<string>>("QueryWizards") ?? new List<string>();
        Write("Wizards: " + (wizards.Count == 0 ? "none" : Esc(string.Join(", ", wizards))) + "\n");
        return true;
    }

    /// <summary>
    /// The LPmud "update": recompile a source file. If its blueprint object is
    /// loaded, move the living things out, destruct the old object together
    /// with its other contents, load the new one (whose Create() restocks it),
    /// and move the living things back in. The new object may name rooms made
    /// from it (QueryVirtualRooms: a maze's cells); those that are loaded are
    /// rebuilt the same way. A room with no file of its own (a maze's cell) is
    /// rebuilt from what it was made from, with nothing to recompile.
    /// </summary>
    private bool CmdUpdate(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        if (args == "") { NotifyFail("Usage: {cmd}update{/} <path>"); return false; }

        args = ResolvePath(args); // relative to the current directory
        if (UpdateRefusal(args) is { } refusal) { Write(refusal + "\n"); return true; }
        var old = FindObject(args);
        if (old is { IsClone: false } && old.ProgramPath != old.Name && ReadFile(args + ".cs") == null)
        {
            ReplaceLoaded(old, args);
            return true;
        }
        var stale = UpdateProgram(args); // throws with compiler errors; nothing has been touched yet
        Write($"Recompiled {Esc(args)}; {stale.Count} program(s) invalidated: {Esc(string.Join(", ", stale))}\n");
        if (old == null) return true;

        var fresh = ReplaceLoaded(old, args);
        foreach (var path in fresh.Call<List<string>>("QueryVirtualRooms") ?? new List<string>())
            if (FindObject(path) is { IsClone: false } room) ReplaceLoaded(room, path);
        return true;
    }

    /// <summary>Destruct a loaded blueprint and load it again: only the people go through the Void; creatures and objects are rebuilt with the room.</summary>
    private ObjectRef ReplaceLoaded(ObjectRef old, string path)
    {
        var occupants = AllInventory(old).Where(Interactive).ToList();
        var limbo = LoadObject("/std/void");
        foreach (var ob in occupants) MoveObject(ob, limbo);
        Destruct(old);

        var fresh = LoadObject(path);
        foreach (var ob in occupants)
            if (ob.IsAlive) MoveObject(ob, fresh);
        Write($"Replaced {Esc(fresh.Name)}; moved {occupants.Count} occupant(s) back in.\n");
        return fresh;
    }

    private bool CmdClone(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        if (args == "") { NotifyFail("Usage: {cmd}clone{/} <path>"); return false; }
        var path = ResolvePath(args);
        // In the workshop anything may be cloned: what is made there is a sandbox object (docs/SANDBOX.md).
        if (!IsWizard(LevelClone) && !InOwnHome(path) && !inWorkshop) { Write($"You need wizard level {LevelClone} to clone anything outside your own home directory, {Esc(HomePath)}. In your workshop you may clone anything.\n"); return true; }
        var ob = CloneObject(path);
        var room = Environment();
        try { MoveObject(ob, ob.Call<bool>("CanGet") || room == null ? Self : room); }
        catch (MudRuntimeException refusal)
        {
            // The workshop's boundary (docs/SANDBOX.md): a sandbox object made out in the real game goes at once.
            if (ob.IsAlive) Destruct(ob);
            Write(Esc(refusal.Message) + (ob.Domain != "" ? " Clone it in your workshop (goto ~/a room of yours).\n" : "\n"));
            return true;
        }
        Write($"Cloned {Esc(ob.Name)}.\n");
        return true;
    }

    private bool CmdMudstat(string args)
    {
        if (!IsWizard(LevelMudstat)) return false;
        Write(DriverStatus());
        return true;
    }

    /// <summary>`throttle` lists the login locks, `throttle clear <name>|<address>|all` lifts them. Level 10 only; below it the verb does not exist.</summary>
    private bool CmdThrottle(string args)
    {
        if (!IsWizard(LevelShutdown)) return false;
        Write(LoadObject("/secure/throttle").Call<string>("Command", args) ?? "");
        return true;
    }

    private bool CmdShutdown(string args)
    {
        if (!IsWizard(LevelShutdown)) return false;
        foreach (var user in Users())
        {
            TellObject(user, $"{Name} shuts the game down.\n");
            user.Call("SaveForShutdown");
        }
        foreach (var dropped in LoadObject("/secure/linkdead").Call<List<ObjectRef>>("All") ?? new List<ObjectRef>()) dropped.Call("SaveForShutdown"); // bodies of dropped connections too
        Shutdown();
        return true;
    }

    public override void NetDead()
    {
        if (!ready) return;
        if (QueryLingerSeconds() > 0) { StartLinger(); return; }
        try
        {
            Save();
            SayToSeers($"{Name} disconnects.\n");
            LoadObject(Roster).Call("Note");
            ReleaseInventory();
        }
        finally
        {
            Destruct();
        }
    }

    // ---- A dropped connection: the body lingers (docs/specs/play-feel.md section 14) ----
    // Without `quit`, the body stays where it stands for LingerSeconds() (a minute), link-dead: creatures fight it, it fights back with ordinary
    // attacks only, and it can be killed. The character is saved at the drop and again when the body goes or dies. /secure/linkdead lists the
    // bodies, so that the login object can give a returning connection back to the same one.

    private int lingerCall;

    /// <summary>How long a body of this player would linger if its connection ended now: 0 for a wizard, a body already lingering, a dead one or one not yet in the game. Read by the driver for the log.</summary>
    /// A body in or leaving the workshop, or standing in sandbox space at all, never lingers: its save file is the checkpoint, and it goes
    /// at once like any wizard's (docs/SANDBOX.md), whatever its wizard level reads now.
    public int QueryLingerSeconds() => ready && !linkDead && !Dead && QueryWizLevel() < 1 && !inWorkshop && !leavingWorkshop && !InSandboxSpace() ? LingerSeconds() : 0;

    private void StartLinger()
    {
        Save(); // a driver stopped in the minute loses nothing
        linkDead = true;
        LeaveRest();
        EndSneakLoud();
        AbandonActions();
        LoadObject("/secure/linkdead").Call("Register", Self);
        if (Environment() is { } room) TellRoom(room, $"{Name}'s eyes go blank.\n", Self);
        lingerCall = CallOut(EndLinger, LingerSeconds());
    }

    private void EndLinger()
    {
        if (linkDead && Self.IsAlive) RemoveDroppedBody();
    }

    protected override void LinkDeadDied() => RemoveDroppedBody();

    private void RemoveDroppedBody()
    {
        linkDead = false;
        Save();
        if (Environment() is { } room) TellRoom(room, $"{Name} fades from sight.\n", Self);
        LoadObject("/secure/linkdead").Call("Unregister", Self);
        ReleaseInventory();
        Destruct();
    }

    /// <summary>The login object gives a returning player's connection to the body they left standing. Only the login object, and only to a body that lingers.</summary>
    public void Reconnected()
    {
        var caller = PreviousObject();
        if (!linkDead || caller == null || !caller.IsClone || caller.ProgramPath != "/secure/login" || !Interactive(Self)) return;
        linkDead = false;
        RemoveCallOut(lingerCall);
        LoadObject("/secure/linkdead").Call("Unregister", Self);
        Write("\nYou shake off the daze and find yourself where you stood.\n\n");
        if (Environment() is { } room) TellRoom(room, $"{Name}'s eyes regain their focus.\n", Self);
        Look();
    }

    // ---- Taken over by a new connection (docs/specs/login-throttle.md, "Taking over") ----
    // The owner logged in again, with the right password, while this body still had a connection (a second window, or a connection that
    // died without the server noticing). Two steps, both only from the login object that holds the new connection: BeginTakeover tells the old
    // connection and says whether this body may be taken over; the login object then has the driver move the connection (TakeOver), which closes
    // the old one and drops any input handler, and calls TakenOver. The body stays where it is, with all its state: no new body, no arrival.

    private bool takeoverBegun;

    public bool BeginTakeover()
    {
        var caller = PreviousObject();
        if (!ready || linkDead || !Self.IsAlive || !Interactive(Self) || !IsLoginObject(caller) || caller!.Domain != "" || !Interactive(caller)) return false;
        takeoverBegun = true;
        Tell("\nYour character has been taken over from another connection.\n"); // to this body (Write would go to the login object that is typing)
        return true;
    }

    /// <summary>The connection is the new one now. The handler that was waiting for an answer is gone (the driver dropped it): so is what it was for.</summary>
    public void TakenOver(bool hadHandler)
    {
        var caller = PreviousObject();
        if (!takeoverBegun || !ready || !IsLoginObject(caller) || !Interactive(Self)) return;
        takeoverBegun = false;
        idleWarned = false; // the login is activity: the connection's clock started with the password
        var inEditor = edLines != null;
        if (inEditor) { edLines = null; edInsertAt = -1; edDirty = false; }
        LoadObject("/secure/gmcp").Call("Forget", Self);
        JournalNewConnection();
        Write("\nYou take over your character where it stands.\n");
        if (inEditor) Write("The editor was closed with the old connection; what was not written is lost.\n");
        else if (hadHandler) Write("A question that was waiting for your answer was cancelled.\n");
        Write("\n");
        Look();
    }

    // ---- Communication (docs/specs/communication.md) ----
    // A self-contained block. The commands are run by /secure/comm (say, tell, reply, whisper, shout) and /secure/channels
    // (channels); this body binds the verbs and keeps what the character chose: who is ignored, whether shouts are heard, which
    // channels are switched off or joined. Only those two daemons may read or change it, which they do for the player whose
    // command is running. Which channels a character belongs to is not kept here: the channel service decides it from the
    // wizard level at every message.

    private const string CommDaemon = "/secure/comm";
    private const string ChannelDaemon = "/secure/channels";

    /// <summary>Lower-case names of the characters this one ignores.</summary>
    [Saved] private List<string> ignored = new();
    [Saved] private bool shoutOn = true;
    [Saved] private List<string> channelsOff = new();
    [Saved] private List<string> channelsJoined = new();
    private string lastTeller = "";

    private static bool IsCommDaemon(ObjectRef? ob) => ob != null && !ob.IsClone && (ob.ProgramPath == CommDaemon || ob.ProgramPath == ChannelDaemon);

    private bool FromCommDaemon() => IsCommDaemon(PreviousObject());

    public bool QueryIgnores(string name) => FromCommDaemon() && ignored.Contains(name);

    public bool QueryShoutOn() => FromCommDaemon() && shoutOn;

    public bool QueryChannelOff(string id) => FromCommDaemon() && channelsOff.Contains(id);

    public bool QueryChannelJoined(string id) => FromCommDaemon() && channelsJoined.Contains(id);

    public string QueryLastTeller() => FromCommDaemon() ? lastTeller : "";

    public void SetLastTeller(string name)
    {
        if (FromCommDaemon()) lastTeller = name;
    }

    public void SetShoutOn(bool on)
    {
        if (!FromCommDaemon()) return;
        shoutOn = on;
        Save();
    }

    public void SetChannelOff(string id, bool off)
    {
        if (!FromCommDaemon()) return;
        channelsOff.Remove(id);
        if (off) channelsOff.Add(id);
        Save();
    }

    public void SetChannelJoined(string id, bool joined)
    {
        if (!FromCommDaemon()) return;
        channelsJoined.Remove(id);
        if (joined) channelsJoined.Add(id);
        Save();
    }

    private bool ToComm(string function, string args)
    {
        var text = LoadObject(CommDaemon).Call<string>(function, args);
        if (!string.IsNullOrEmpty(text)) Write(text);
        else if (function is "DoSay" or "DoShout") EndSneakLoud(); // a voice raised in the room (the daemon answers "" when it was spoken)
        return true;
    }

    private bool ToChannels(string function, string args)
    {
        var text = LoadObject(ChannelDaemon).Call<string>(function, args);
        if (!string.IsNullOrEmpty(text)) Write(text);
        return true;
    }

    /// <summary>The name of every channel is a command, for those who belong to it (the others get "What?", as for any unknown word).</summary>
    private void BindChannelVerbs()
    {
        foreach (var id in LoadObject(ChannelDaemon).Call<List<string>>("QueryVerbs") ?? new List<string>())
        {
            var verb = id;
            AddAction(verb, a => SpeakOnChannel(verb, a));
        }
    }

    private bool SpeakOnChannel(string channel, string text)
    {
        var reply = LoadObject(ChannelDaemon).Call<string>("Send", channel, text);
        if (reply == null) return false; // not a member, or no such channel
        if (reply != "") Write(reply);
        return true;
    }

    /// <summary>"shout text"; "shout channel text" if the first word is a channel the character belongs to; "shout off" and "shout on".</summary>
    private bool CmdShout(string args)
    {
        args = args.Trim();
        var space = args.IndexOf(' ');
        var first = space < 0 ? args : args.Substring(0, space);
        if (first != "" && LoadObject(ChannelDaemon).Call<bool>("IsMember", first))
            return SpeakOnChannel(first, space < 0 ? "" : args.Substring(space + 1));
        return ToComm("DoShout", args);
    }

    private bool CmdIgnore(string args)
    {
        var name = args.Trim().ToLowerInvariant();
        if (name == "")
        {
            Write(ignored.Count == 0 ? "You are not ignoring anyone.\n" : "You are ignoring: " + string.Join(", ", ignored.Select(Cap)) + "\n");
            return true;
        }
        if (name.Length < 2 || name.Length > 16 || !name.All(char.IsLetter)) { Write("Usage: {cmd}ignore{/} [PLAYER]\n"); return true; }
        if (name == Name.ToLowerInvariant()) { Write("You cannot ignore yourself.\n"); return true; }
        if (ignored.Contains(name)) { Write($"You are already ignoring {Cap(name)}.\n"); return true; }
        if (ignored.Count >= (LoadObject(CommDaemon).Call<int>("QueryMaxIgnored"))) { Write("Your ignore list is full.\n"); return true; }
        ignored.Add(name);
        Save();
        Write($"You are now ignoring {Cap(name)}: their tells and whispers are not delivered and you do not hear their shouts or channel messages.\n");
        return true;
    }

    private bool CmdUnignore(string args)
    {
        var name = args.Trim().ToLowerInvariant();
        if (name == "" || name.Contains(' ')) { Write("Usage: {cmd}unignore{/} PLAYER\n"); return true; }
        if (!ignored.Remove(name)) { Write($"You are not ignoring {Esc(Cap(name))}.\n"); return true; }
        Save();
        Write($"You no longer ignore {Esc(Cap(name))}.\n");
        return true;
    }

    // ---- Keepsakes: a domain's small data on a character (docs/BUILDING.md, "Keeping data") ----

    public const int MaxKeepsakeValue = 256;      // characters of one value
    public const int MaxKeepsakeKey = 64;         // characters of one key, the domain's name and its dot included
    public const int MaxKeepsakesPerDomain = 16;  // keys one domain keeps on one character

    /// <summary>
    /// Why the object that called (PreviousObject(), never an argument) may not use this key on this character, or null if it may. An object
    /// whose program is under /domains/&lt;name&gt;/ uses only keys "&lt;name&gt;.something"; the engine's own code (/std, /secure; not another
    /// character's body) any key. Refused outright to sandbox space, both ways: a restricted execution (a wizard's code anywhere on the call
    /// stack), a caller or a character with a sandbox domain, and a character in the workshop, whose state is thrown away on leaving.
    /// </summary>
    private string? KeepsakeRefusal(ObjectRef? caller, string key)
    {
        if (caller == null || !caller.IsAlive || RestrictedCaller() != null || caller.Domain != "" || Self.Domain != "") return "sandbox";
        if (inWorkshop || leavingWorkshop || InSandboxSpace() || FromSandboxSpace(caller)) return "workshop";
        if (key == null || key.Length == 0 || key.Length > MaxKeepsakeKey || !key.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-')) return "key";
        var dot = key.IndexOf('.');
        if (dot <= 0 || dot == key.Length - 1) return "key";
        var path = caller.ProgramPath;
        if (path.StartsWith("/std/") || path.StartsWith("/secure/")) return path == PlayerProgram && caller != Self ? "caller" : null;
        if (!path.StartsWith("/domains/") || path.Contains("..")) return "caller";
        var rest = path.Substring("/domains/".Length);
        var slash = rest.IndexOf('/');
        var domain = slash < 0 ? "" : rest.Substring(0, slash);
        return domain != "" && key.StartsWith(domain + ".", StringComparison.Ordinal) ? null : "domain";
    }

    /// <summary>
    /// True if the caller stands in sandbox space or is carried by a character in the workshop, or the command being run is such a
    /// character's: a real thing used in a workshop acts for it, and what it does there must not last (docs/SANDBOX.md).
    /// </summary>
    private bool FromSandboxSpace(ObjectRef caller)
    {
        bool Marked(ObjectRef ob) => ob == Self ? inWorkshop || leavingWorkshop
            : ob.IsClone && ob.Domain == "" && ob.ProgramPath == PlayerProgram && (ob.Call<bool>("QueryInWorkshop") || ob.Call<bool>("QueryLeavingWorkshop"));
        for (var e = caller; e != null; e = Environment(e))
            if (e.Domain != "" || Marked(e)) return true;
        return ThisPlayer() is { } actor && Marked(actor);
    }

    /// <summary>
    /// Keep a string on this character under a key of the calling domain ("parlour.score"), saved with the character; an empty value removes
    /// the key. False, with nothing changed, if the caller may not use the key (KeepsakeRefusal), the value is longer than MaxKeepsakeValue,
    /// or the key is new and its domain already keeps MaxKeepsakesPerDomain keys here.
    /// </summary>
    public bool SetKeepsake(string key, string value)
    {
        if (KeepsakeRefusal(PreviousObject(), key) != null || value == null || value.Length > MaxKeepsakeValue) return false;
        if (value == "") { keepsakes.Remove(key); return true; }
        if (!keepsakes.ContainsKey(key))
        {
            var prefix = key.Substring(0, key.IndexOf('.') + 1);
            if (keepsakes.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal)) >= MaxKeepsakesPerDomain) return false;
        }
        keepsakes[key] = value;
        return true;
    }

    /// <summary>The string kept under a key of the calling domain, or null if there is none or the caller may not read it (the same rule).</summary>
    public string? QueryKeepsake(string key)
        => KeepsakeRefusal(PreviousObject(), key) == null && keepsakes.TryGetValue(key, out var value) ? value : null;

    private const int LevelDomainData = 10;
    private const string DomainDataDaemon = "/secure/domaindata";

    /// <summary>
    /// domaindata: list the domains that keep data (/secure/domaindata) and how many keys each; domaindata DOMAIN: its keys and values;
    /// domaindata DOMAIN clear KEY|all: remove them. Level 10, as the other commands that change what the whole game keeps (throttle).
    /// </summary>
    private bool CmdDomainData(string args)
    {
        if (!IsWizard(LevelDomainData)) return false;
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var daemon = LoadObject(DomainDataDaemon);
        if (words.Length == 0)
        {
            var domains = daemon.Call<List<string>>("QueryDomains") ?? new List<string>();
            if (domains.Count == 0) { Write("No domain keeps any data.\n"); return true; }
            Write("Domains that keep data:\n" + string.Concat(domains.Select(d => $"  {Esc(d)} ({daemon.Call<Dictionary<string, string>>("QueryDomainStore", d)?.Count ?? 0} keys)\n")));
            return true;
        }
        if (words.Length == 1)
        {
            var store = daemon.Call<Dictionary<string, string>>("QueryDomainStore", words[0]);
            if (store == null || store.Count == 0) { Write($"The domain {Esc(words[0])} keeps no data.\n"); return true; }
            WriteRaw($"Data of the domain {words[0]} ({store.Count} keys):\n" +
                     string.Concat(store.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"  {kv.Key} = {Visible(kv.Value.Length > 300 ? kv.Value.Substring(0, 300) + "..." : kv.Value).Replace("\n", "\\n")}\n")));
            return true;
        }
        if (words.Length == 3 && words[1] == "clear")
        {
            var gone = daemon.Call<int>("Clear", words[0], words[2] == "all" ? "" : words[2]);
            Write(gone < 0 ? "Refused.\n" : $"Removed {gone} key(s) of the domain {Esc(words[0])}.\n");
            return true;
        }
        NotifyFail("Usage: {cmd}domaindata{/} [DOMAIN [{cmd}clear{/} KEY|{cmd}all{/}]]");
        return false;
    }

    // ---- The workshop (docs/SANDBOX.md section 3) ----
    // A wizard who steps into sandbox space is checkpointed: saved as at logout, then never saved while the mark is set. Leaving by
    // walking or goto, or dying, replaces this body with a fresh one made from the save file; quitting, a lost connection or a
    // restart leave the save file as it was. Every step acts on the body's real state, never on an argument, so a call from
    // another object cannot start or skip a checkpoint.

    private bool inWorkshop;          // checkpointed and in sandbox space (or just out of it, the restore pending)
    private bool leavingWorkshop;     // the restore is under way: nothing is saved, and the fresh body may take the connection
    private bool restoreScheduled;
    private bool restoreToCheckpoint; // after a death (or a demotion): back to the room the workshop was entered from
    private string checkpointRoom = "";
    private ObjectRef? resumingFrom;  // a fresh body: the body it takes over from
    private string resumeRoom = "";
    private bool resuming;

    /// <summary>True while this character is in the workshop: checkpointed, unsaved, and reachable by sandbox code.</summary>
    public bool QueryInWorkshop() => inWorkshop;

    /// <summary>True only while this body is handing over to the fresh body made from its checkpoint.</summary>
    public bool QueryLeavingWorkshop() => leavingWorkshop;

    /// <summary>A fresh body: the name of the body it takes over from; "" otherwise.</summary>
    public string QueryResumingFrom() => resumingFrom?.Name ?? "";

    protected override string WorkshopNote() => inWorkshop ? " [in the workshop: nothing here is saved]" : "";

    private bool InSandboxSpace()
    {
        for (var e = Environment(); e != null; e = Environment(e)) if (e.Domain != "") return true;
        return false;
    }

    private ObjectRef Outermost(ObjectRef room)
    {
        var top = room;
        while (Environment(top) is { } up) top = up;
        return top;
    }

    public override void OnMoved(ObjectRef? from)
    {
        base.OnMoved(from);
        if (!ready || leavingWorkshop) return;
        var inside = InSandboxSpace();
        // The checkpoint and the mark were set by the master in the move itself (WorkshopCheckpoint); here the wizard is only told.
        if (inside && inWorkshop && !workshopAnnounced) AnnounceWorkshop();
        else if (!inside && inWorkshop) ScheduleRestore(false);
    }

    private bool workshopAnnounced;

    private static bool FromMaster(ObjectRef? caller) => caller is { IsClone: false, ProgramPath: "/secure/master", Domain: "" };

    /// <summary>
    /// Called by the master in the move that takes this character into sandbox space, before the move happens: write the checkpoint
    /// (the save file, with the room they came from as the place to log in again) and set the mark. False, with nothing changed, if
    /// the checkpoint cannot be written for any reason; the master then refuses the move.
    /// </summary>
    public bool WorkshopCheckpoint(ObjectRef? origin)
    {
        if (!FromMaster(PreviousObject()) || !ready || inWorkshop || leavingWorkshop || QueryWizLevel() < 1) return false;
        try
        {
            PrepareSave(origin);
            SaveObject(SaveFile);
        }
        catch (Exception)
        {
            return false;
        }
        checkpointRoom = origin != null && origin.Domain == "" && !origin.IsClone ? origin.Name : "";
        inWorkshop = true;
        workshopAnnounced = false;
        return true;
    }

    /// <summary>Called by the master when this marked character arrives outside sandbox space (and by its heartbeat invariant).</summary>
    public void WorkshopLeaving()
    {
        if (FromMaster(PreviousObject()) && inWorkshop && !leavingWorkshop) ScheduleRestore(false);
    }

    /// <summary>The master's repair of an unmarked character found in sandbox space: what the workshop made goes, and they go out.</summary>
    public void WorkshopRepair()
    {
        if (!FromMaster(PreviousObject()) || inWorkshop || leavingWorkshop) return;
        SweepSandboxThings();
        try { MoveObject(LoadObject(StartRoom)); } catch (Exception) { }
    }

    /// <summary>The master's repair of an unmarked character carrying something made in a workshop.</summary>
    public void WorkshopSweep()
    {
        if (FromMaster(PreviousObject()) && !inWorkshop && !leavingWorkshop) SweepSandboxThings();
    }

    private void AnnounceWorkshop()
    {
        workshopAnnounced = true;
        Tell("You step into the workshop. Nothing that happens here will follow you out.\n");
        var space = "";
        for (var e = Environment(); e != null && space == ""; e = Environment(e)) space = e.Domain;
        if (space.StartsWith("wiz:") && space.Substring(4) != Name.ToLowerInvariant())
            Tell($"This is {Cap(space.Substring(4))}'s workshop: everything here is their code, and so is what it shows you. Text from it is marked\n" +
                 $"[{space.Substring(4)}'s workshop]; it cannot ask for your input or answer your own commands. Review a submission from outside, with\n" +
                 "{cmd}submission NUMBER cat FILE{/}: that is the register's copy, exactly what would be published.\n");
    }

    /// <summary>
    /// A character outside the workshop carries nothing made in one. Every move into the real game is refused to sandbox things, so
    /// this finds nothing; should one ever get here, it goes at the next heartbeat, without running its code, and the log says so.
    /// </summary>
    private void SweepSandboxThings()
    {
        foreach (var item in AllInventory())
            if (item.IsAlive && item.Domain != "")
            {
                Destruct(item);
                Write("Something made in a workshop crumbles away.\n");
            }
    }

    private void ScheduleRestore(bool toCheckpoint)
    {
        if (toCheckpoint) restoreToCheckpoint = true;
        if (restoreScheduled) return;
        restoreScheduled = true;
        CallOut(LeaveWorkshop, 0); // a call-out of this body: no sandbox code is on the stack when it runs
    }

    /// <summary>A death in the workshop leaves no corpse; the character is restored, in the room the workshop was entered from.</summary>
    protected override bool DiesInWorkshop(ObjectRef? killer)
    {
        if (!inWorkshop) return false;
        if (leavingWorkshop || restoreToCheckpoint) return true;
        ScheduleRestore(true); // first: nothing below (sandbox enemies forgetting the fight) can keep the restore from happening
        try
        {
            Tell("You die in the workshop. It leaves no corpse.\n");
            ClearEnemies();
            ResetCombat();
        }
        catch (MudRuntimeException) { }
        return true;
    }

    private void LeaveWorkshop()
    {
        EnableCommands(); // this call-out acts for this body, whoever was ThisPlayer() when it was scheduled
        restoreScheduled = false;
        if (!inWorkshop || leavingWorkshop) return;
        var inside = InSandboxSpace();
        if (inside && !restoreToCheckpoint && QueryWizLevel() >= 1) return; // back inside already (an update moved them through the Void)
        var room = Environment();
        var outer = room == null ? null : Outermost(room);
        var destination = restoreToCheckpoint || inside || outer == null || outer.Domain != "" || outer.IsClone ? (checkpointRoom != "" ? checkpointRoom : StartRoom) : outer.Name;
        leavingWorkshop = true;
        inWorkshop = false; // from here on, what is cloned for this character is real
        // Nothing of sandbox code runs from here on (docs/SANDBOX.md, "Leaving the workshop cannot be stopped"): what is carried is
        // destructed by this body, which for a sandbox thing runs none of its code, and whatever goes wrong, this body is destructed
        // in the end, so it can never stay in the game as a real character with what the workshop gave it.
        try
        {
            var fresh = CloneObject(PlayerProgram);
            if (fresh.Call<bool>("ResumeFromWorkshop", Name, destination) != true)
            {
                Destruct(fresh);
                throw new MudRuntimeException("the checkpoint could not be read");
            }
            // Everything carried goes; what a container held falls out into this body and goes next.
            for (var pass = 0; pass < 20 && AllInventory().Count > 0; pass++)
                foreach (var item in AllInventory())
                    if (item.IsAlive) Destruct(item);
            if (Interactive(Self))
            {
                Exec(fresh, Self);
                fresh.Call("SetupPlayer", Name);
            }
            else Destruct(fresh);
        }
        catch (Exception problem)
        {
            Tell("The workshop could not restore you (" + Esc(problem is MudRuntimeException ? problem.Message : "an internal error") + "). You are disconnected; log in again to come back as you entered.\n");
        }
        finally
        {
            foreach (var item in AllInventory())
                try { if (item.IsAlive) Destruct(item); } catch (Exception) { }
            Destruct(); // the connection, if it is still here, closes; the save file is the checkpoint
        }
    }

    private const string PlayerProgram = "/std/player";

    /// <summary>
    /// Called by a body leaving the workshop on the fresh body it has just cloned: read the save file of that name (the checkpoint)
    /// and wait for the connection. Only a real player body that is leaving the workshop, for its own name, may ask, once.
    /// </summary>
    public bool ResumeFromWorkshop(string name, string destination)
    {
        var caller = PreviousObject();
        if (ready || loginObject != null || resumingFrom != null || Self.Domain != "") return false;
        if (caller == null || caller == Self || !caller.IsClone || caller.ProgramPath != PlayerProgram || caller.Domain != "") return false;
        if (caller.Call<bool>("QueryLeavingWorkshop") != true || caller.Call<string>("QueryName") != name) return false;
        Name = name;
        if (!RestoreObject(SaveFile)) return false;
        resumingFrom = caller;
        resumeRoom = destination ?? "";
        loginObject = caller; // SetupPlayer then accepts the call from that body, as it does from the login object
        authenticated = true;
        returning = true;
        resuming = true;
        return true;
    }

    /// <summary>A fresh body made from the checkpoint goes where the wizard went (or where they entered the workshop from).</summary>
    private void ResumeWhere()
    {
        try
        {
            var room = LoadObject(resumeRoom);
            if (room.Domain != "") room = LoadObject(StartRoom);
            MoveObject(room);
        }
        catch (MudRuntimeException)
        {
            MoveObject(LoadObject(StartRoom));
        }
        resuming = false;
        resumingFrom = null;
    }

    // ---- Publishing (docs/SANDBOX.md section 4, docs/PUBLISHING.md) ----
    // The commands only parse what was typed; /secure/publish decides everything, for the player whose command this is.

    private const string PublishDaemon = "/secure/publish";

    private bool ToPublish(string function, params object?[] args)
    {
        Write(LoadObject(PublishDaemon).Call<string>(function, args) ?? "The publication register did not answer.\n");
        return true;
    }

    private void PublishingNotice()
    {
        if (QueryWizLevel() < LevelFiles) return;
        var waiting = LoadObject(PublishDaemon).Call<int>("QueryWaiting");
        if (waiting > 0) Write($"{waiting} publishing request(s) are waiting: {{cmd}}submissions{{/}}.\n");
    }

    private static int RequestNumber(string word) => int.TryParse(word.TrimStart('#'), out var n) && n > 0 ? n : 0;

    /// <summary>"submit DIRECTORY [to /domains/NAME] [: NOTE]"</summary>
    private bool CmdSubmit(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var note = "";
        var colon = args.IndexOf(':');
        if (colon >= 0) { note = args.Substring(colon + 1); args = args.Substring(0, colon); }
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!(words.Length == 1 || (words.Length == 3 && words[1] == "to"))) { NotifyFail("Usage: {cmd}submit{/} DIRECTORY [to /domains/NAME] [: NOTE]"); return false; }
        return ToPublish("Submit", ResolvePath(words[0]), words.Length == 3 ? words[2] : "", note.Replace("{", "(").Replace("}", ")"));
    }

    private bool CmdSubmissions(string args) => IsWizard(LevelFiles) && ToPublish("List", args.Trim());

    private bool CmdSubmission(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var n = words.Length > 0 ? RequestNumber(words[0]) : 0;
        if (n == 0 || !(words.Length == 1 || (words.Length == 3 && words[1] == "cat")))
        {
            NotifyFail("Usage: {cmd}submission{/} NUMBER, or {cmd}submission{/} NUMBER cat FILE");
            return false;
        }
        if (words.Length == 1) return ToPublish("Show", n);
        // The register's own copy, printed exactly as it is: no colour markup is read in it.
        WriteRaw(LoadObject(PublishDaemon).Call<string>("ShowFile", n, words[2]) ?? "The publication register did not answer.\n");
        return true;
    }

    /// <summary>"approve NUMBER [to /domains/NAME]"</summary>
    private bool CmdApprove(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var n = words.Length > 0 ? RequestNumber(words[0]) : 0;
        if (n == 0 || !(words.Length == 1 || (words.Length == 3 && words[1] == "to"))) { NotifyFail("Usage: {cmd}approve{/} NUMBER [to /domains/NAME]"); return false; }
        return ToPublish("Approve", n, words.Length == 3 ? words[2] : "");
    }

    private bool CmdReject(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var space = args.Trim().IndexOf(' ');
        var n = RequestNumber(space < 0 ? args.Trim() : args.Trim().Substring(0, space));
        if (n == 0) { NotifyFail("Usage: {cmd}reject{/} NUMBER REASON"); return false; }
        return ToPublish("Reject", n, (space < 0 ? "" : args.Trim().Substring(space + 1)).Replace("{", "(").Replace("}", ")"));
    }

    private bool CmdWithdraw(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var n = RequestNumber(args.Trim());
        if (n == 0) { NotifyFail("Usage: {cmd}withdraw{/} NUMBER"); return false; }
        return ToPublish("Withdraw", n);
    }

    /// <summary>"revoke NUMBER [: REASON]"</summary>
    private bool CmdRevoke(string args)
    {
        if (!IsWizard(LevelFiles)) return false;
        var reason = "";
        var colon = args.IndexOf(':');
        if (colon >= 0) { reason = args.Substring(colon + 1); args = args.Substring(0, colon); }
        var n = RequestNumber(args.Trim());
        if (n == 0) { NotifyFail("Usage: {cmd}revoke{/} NUMBER [: REASON]"); return false; }
        return ToPublish("Revoke", n, reason.Replace("{", "(").Replace("}", ")"));
    }
}

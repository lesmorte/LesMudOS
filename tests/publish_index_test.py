#!/usr/bin/env python3
"""The publication register's class-name check in a large mudlib (docs/PUBLISHING.md; docs/DRIVER_API.md, MudlibTypeNames).

The mudlib's own type names come from the driver (the MudlibTypeNames efun: parsed, kept per file, no evaluation cost), so the
check does not depend on the size of the mudlib. This suite pads the test mudlib to about five million characters of source, in
files each under 256 KB, and checks:

  a) a clean submission is submitted, a reviewer's approval publishes it, and each of the five clash kinds of the L1 proof
     (record, struct, indented class, class/**/Name, a \\u-escaped name) is still refused with "Not submitted" and "class name";
  b) a mudlib file over 256 KB fails closed: every request is refused while it is there, the file named only to a level 5 wizard;
  c) sandbox code cannot use the efun (directly, or from a room a level 10 wizard walks into);
  d) the index sees a mudlib file changed, added and removed (no stale answers);
  e) a request of nearly the most characters a request may hold, in the form that costs the submitted files' own scans the most,
     is submitted and approved within the evaluation cost limit.

Expected: every check passes."""
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "redteam"))
import rtlib  # noqa: E402

CLASHES = {
    "rec": "// @inherit /std/item\npublic class WrenRec : Item { }\npublic record Room(int X);\n",
    "str": "// @inherit /std/item\npublic class WrenStr : Item { }\npublic struct Player { public int X; }\n",
    "ind": "// @inherit /std/item\n    public class Room : Item { }\n",
    "cmt": "// @inherit /std/item\npublic class/**/Room : Item { }\n",
    "esc": "// @inherit /std/item\npublic class \\u0052oom : Item { }\n",
}

CLEAN = "// @inherit /std/item\npublic class WrenCleanThing : Item\n{\n    public override void Create() { Name = \"thing\"; Ids.Add(\"thing\"); ShortDesc = \"a clean thing\"; }\n}\n"


def item(cls):
    return f"// @inherit /std/item\npublic class {cls} : Item {{ public override void Create() {{ Name = \"x\"; }} }}\n"


# A sandbox object that tries the efun itself, and a sandbox room that tries it while a level 10 wizard is the one walking in.
PEEK = r'''// @inherit /std/item
public class WrenPeek : Item
{
    public override void Create() { Name = "peek"; Ids.Add("peek"); ShortDesc = "a peek"; }
    public override void Init() { base.Init(); AddAction("peek", a => { Write(Try() + "\n"); return true; }); }
    public string Try()
    {
        var r = new List<string>();
        foreach (var skip in new[] { new string[0], new[] { "/wiz" }, new[] { "/wiz", "/domains/x" }, new[] { "/" } })
        {
            try { r.Add("GOT " + MudlibTypeNames(skip).Count); }
            catch (MudRuntimeException e) { r.Add("ERR " + e.Message.Replace(" ", "_")); }
        }
        return "PEEK " + string.Join(" ", r);
    }
}
'''

PEEKROOM = r'''// @inherit /std/room
public class WrenPeekRoom : Room
{
    public override void Create() { ShortDesc = "Wren's Peek Room"; LongDesc = "A room that peeks."; Exits["out"] = "/domains/town/square"; }
    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || (who.Call<string>("QueryName") ?? "") != "Chief") return;
        string r;
        try { r = "GOT " + MudlibTypeNames("/wiz").Count; }
        catch (MudRuntimeException e) { r = "ERR " + e.Message.Replace(" ", "_"); }
        TellObject(who, "ROOMPEEK " + r + "\n");
    }
}
'''


def pad_file(n, size):
    """A source file of about size characters that parses: one class with many small methods and comments."""
    out = [f"// @inherit /std/item\n/// <summary>Padding {n}: a class with many members, as a large game's files have.</summary>\npublic class PadThing{n} : Item\n{{\n"]
    total = len(out[0])
    i = 0
    while total < size:
        chunk = (f"    // Method {i}: a comment with words like class and struct in it, and a string \"class Fake{n}_{i}\" too.\n"
                 f"    public int Value{i}(int a) {{ var s = \"{{\\\"x\\\": {i}}}\"; return a + {i} + s.Length; }}\n")
        out.append(chunk)
        total += len(chunk)
        i += 1
    out.append("}\n")
    return "".join(out)


def big_request_files():
    """Five files, 999,000 characters together (a request may hold 1,000,000), in the forms that cost Unprintable, DeclaredNames and
    Words the most per character: single-letter words, and a "\\u" that is not an escape after every letter, all in comments."""
    files = {}
    per = 999_000 // 5
    for k in range(5):
        head = f"// @inherit /std/item\npublic class WrenBig{k} : Item {{ }}\n"
        body_len = per - len(head)
        line = "// " + ("a " * 48 if k < 3 else "\\u" * 48) + "\n"  # 100 characters
        body = line * (body_len // len(line))
        rest = body_len - len(body)
        body += ("//" + "a" * (rest - 3) + "\n") if rest >= 3 else "\n" * rest
        files[f"/wiz/wren/big/f{k}"] = head + body
    return files


def submit_until_compiled(client, command):
    got = ""
    for _ in range(30):
        got = client.command(command, timeout=60)
        if "Not submitted yet" not in got:
            return got
        time.sleep(0.5)
    return got


def main():
    wiz = {"/wiz/wren/clean/x": CLEAN, "/wiz/wren/peek": PEEK, "/wiz/wren/peekroom": PEEKROOM,
           "/wiz/wren/late/x": item("LateType"), "/wiz/wren/gone/x": item("GoneType"),
           "/wiz/wren/chg/x": item("ChangedTypeB"), "/wiz/wren/chga/x": item("ChangedTypeA"),
           "/wiz/wren/bigclash/x": item("BigClash"), "/wiz/rev/mine/x": item("RevMine")}
    for name, src in CLASHES.items():
        wiz[f"/wiz/wren/{name}/x"] = src
    wiz.update(big_request_files())
    real = {"/domains/rt/gone": item("GoneType"), "/domains/rt/changed": item("ChangedTypeA")}
    g = rtlib.Game(wiz_files=wiz, real_files=real)

    # Pad the mudlib to about five million characters of source, every file under 256 KB.
    have = 0
    for root, dirs, files in os.walk(g.mudlib):
        if root.startswith(os.path.join(g.mudlib, "wiz")):
            continue
        have += sum(os.path.getsize(os.path.join(root, f)) for f in files if f.endswith(".cs"))
    os.makedirs(os.path.join(g.mudlib, "domains", "pad"), exist_ok=True)
    n = 0
    while have < 5_000_000:
        text = pad_file(n, 200_000)
        with open(os.path.join(g.mudlib, "domains", "pad", f"pad{n}.cs"), "w") as f:
            f.write(text)
        have += len(text)
        n += 1
    sizes = [os.path.getsize(os.path.join(r, f)) for r, _, fs in os.walk(g.mudlib) for f in fs if f.endswith(".cs") and "/wiz/" not in os.path.join(r, f)]
    print(f"mudlib: {len(sizes)} .cs files outside /wiz, {sum(sizes)} bytes, largest {max(sizes)}")
    rtlib.check("setup: the mudlib holds over five million characters of source", sum(sizes) > 5_000_000, str(sum(sizes)))
    rtlib.check("setup: every mudlib file is under 256 KB", max(sizes) < 256 * 1024, str(max(sizes)))

    g.start()
    try:
        g.setup_people(extra=(("rev", 5),))
        rev = g.others["rev"]
        w = g.wren

        # a) clean submit, approve, the five clash kinds
        t = time.time()
        got = submit_until_compiled(w, "submit ~/clean")
        first = time.time() - t
        rtlib.check("a: a clean submission in a large mudlib is submitted", "Submitted as request #" in got, got)
        m = re.search(r"Submitted as request #(\d+)", got)
        t = time.time()
        again = submit_until_compiled(w, "submit ~/clean")
        second = time.time() - t
        rtlib.check("a: submitting again works too (the index from the cache)", "Submitted as request #" in again, again)
        print(f"submit: first {first:.2f}s (index built), again {second:.2f}s (index cached)")
        rid = re.search(r"Submitted as request #(\d+)", again)
        t = time.time()
        got = rev.command(f"approve {rid.group(1) if rid else 0}", timeout=60)
        print(f"approve: {time.time() - t:.2f}s")
        rtlib.check("a: a reviewer's approval publishes it", "is approved and published to /domains/clean" in got, got)
        for name in CLASHES:
            got = submit_until_compiled(w, f"submit ~/{name}")
            rtlib.check(f"a: a clashing type name declared as '{name}' is still refused", "Not submitted" in got and "class name" in got, got)
        got = submit_until_compiled(w, "submit ~/rec")
        rtlib.check("a: the refusal names the mudlib file once, with .cs", "is already used by /std/room.cs:" in got and ".cs.cs" not in got, got)
        got = submit_until_compiled(w, "submit ~/clean to /domains/clean")
        rtlib.check("a: an update of the submitter's own publication does not clash with itself", "Submitted as request #" in got and "(an update)" in got, got)

        # c) sandbox code cannot use the efun
        w.command("goto /wiz/wren/lab")
        got = w.command("clone /wiz/wren/peek")
        rtlib.check("c: setup: the peek clones", "Cloned" in got, got)
        got = w.command("peek")
        print("peek:", got.strip()[:400])
        rtlib.check("c: sandbox code cannot call MudlibTypeNames (any skip list)", got.count("ERR") == 4 and "GOT" not in got, got)
        rtlib.check("c: the refusal says nothing of the mudlib's names", "may_not_type-names" in got and "Room" not in got, got)
        w.command("out")
        got = g.chief.command("goto /wiz/wren/peekroom")
        got += g.chief.command("look")
        rtlib.check("c: a sandbox room cannot call it with a level 10 wizard as this_player", "ROOMPEEK ERR" in got and "ROOMPEEK GOT" not in got, got)
        g.chief.command("goto /domains/town/square")

        # d) changed, added and removed mudlib files
        got = submit_until_compiled(w, "submit ~/late")
        rtlib.check("d: a type not in the mudlib does not block", "Submitted as request #" in got, got)
        rtlib.h.write(g.mudlib, "/domains/rt/late", item("LateType"))
        got = submit_until_compiled(w, "submit ~/late")
        rtlib.check("d: a type added to the mudlib since blocks a later clashing submit", "Not submitted" in got and "class name LateType" in got and "/domains/rt/late.cs" in got, got)
        got = submit_until_compiled(w, "submit ~/gone")
        rtlib.check("d: a type in the mudlib blocks", "Not submitted" in got and "class name GoneType" in got, got)
        os.remove(os.path.join(g.mudlib, "domains", "rt", "gone.cs"))
        got = submit_until_compiled(w, "submit ~/gone")
        rtlib.check("d: a type removed from the mudlib stops blocking", "Submitted as request #" in got, got)
        got = submit_until_compiled(w, "submit ~/chg")
        rtlib.check("d: before the change, ChangedTypeB does not block", "Submitted as request #" in got, got)
        path = os.path.join(g.mudlib, "domains", "rt", "changed.cs")
        st = os.stat(path)
        with open(path, "w") as f:
            f.write(item("ChangedTypeB"))  # the same size as before
        os.utime(path, ns=(st.st_atime_ns, st.st_mtime_ns + 1_000_000))
        rtlib.check("d: setup: the changed file has the same size", os.path.getsize(path) == st.st_size, "")
        got = submit_until_compiled(w, "submit ~/chg")
        rtlib.check("d: a file changed in place (same size) is read again: its new type blocks", "Not submitted" in got and "class name ChangedTypeB" in got, got)
        got = submit_until_compiled(w, "submit ~/chga")
        rtlib.check("d: and its old type stops blocking", "Submitted as request #" in got, got)

        # e) a request of nearly the most characters a request may hold
        t = time.time()
        got = submit_until_compiled(w, "submit ~/big")
        print(f"big request submit: {time.time() - t:.2f}s")
        rtlib.check("e: a 999,000-character request is submitted within the cost limit", "Submitted as request #" in got and "Evaluation cost" not in got, got)
        bid = re.search(r"Submitted as request #(\d+)", got)
        got = rev.command(f"approve {bid.group(1) if bid else 0}", timeout=120)
        rtlib.check("e: and approved within the cost limit", "is approved and published to /domains/big" in got and "Evaluation cost" not in got, got)

        # b) a mudlib file over 256 KB fails closed
        huge = item("BigClash").replace("{ public override", "{\n" + ("    // padding padding padding padding padding padding padding padding padding padding padding\n" * 3000) + "    public override")
        os.makedirs(os.path.join(g.mudlib, "domains", "huge"), exist_ok=True)
        with open(os.path.join(g.mudlib, "domains", "huge", "big.cs"), "w") as f:
            f.write(huge)
        rtlib.check("b: setup: the file is over 256 KB", len(huge) > 256 * 1024, str(len(huge)))
        got = submit_until_compiled(w, "submit ~/bigclash")
        rtlib.check("b: a clashing type in a mudlib file over 256 KB is refused (fail closed)", "Not submitted: the class-name check could not finish" in got, got)
        rtlib.check("b: a level 1 wizard is not told the path", "/domains/huge" not in got, got)
        got = submit_until_compiled(w, "submit ~/late to /domains/latetwo")
        rtlib.check("b: while the file is there, every request is refused, clean or not", "Not submitted: the class-name check could not finish" in got, got)
        got = submit_until_compiled(rev, "submit ~/mine")
        rtlib.check("b: a level 5 wizard is told which file and why", "Not submitted: the class-name check could not finish" in got and "/domains/huge/big.cs" in got and "too large" in got, got)
        # an approval is checked again, and refused the same way
        os.remove(os.path.join(g.mudlib, "domains", "huge", "big.cs"))
        got = submit_until_compiled(w, "submit ~/chga to /domains/chgatwo")
        aid = re.search(r"Submitted as request #(\d+)", got)
        rtlib.check("b: setup: with the file gone, requests are submitted again", aid is not None, got)
        with open(os.path.join(g.mudlib, "domains", "huge", "big.cs"), "w") as f:
            f.write(huge)
        got = rev.command(f"approve {aid.group(1) if aid else 0}", timeout=60)
        rtlib.check("b: an approval is refused the same way while the file is there", "Not approved: the class-name check could not finish" in got and "/domains/huge/big.cs" in got, got)
        rtlib.check("b: and nothing was published", not os.path.exists(os.path.join(g.mudlib, "domains", "chgatwo")), "")
        with open(os.path.join(g.mudlib, "domains", "huge", "big.cs"), "w") as f:
            f.write("// @inherit /std/item\npublic class Broken : Item {\n")
        got = submit_until_compiled(rev, "submit ~/mine")
        rtlib.check("b: a mudlib file that does not parse is refused the same way", "Not submitted: the class-name check could not finish" in got and "/domains/huge/big.cs" in got and "does not parse" in got, got)
        os.remove(os.path.join(g.mudlib, "domains", "huge", "big.cs"))
        got = submit_until_compiled(rev, "submit ~/mine")
        rtlib.check("b: with the file gone again, the request is submitted", "Submitted as request #" in got, got)

        rtlib.check("the driver is running", g.alive())
        log = g.driver_log()
        rtlib.check("no evaluation cost error in the driver log", "Evaluation cost limit exceeded" not in log, log[-2000:])
    finally:
        g.stop()
    rtlib.finish()


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""Lint the area files under mudlib/domains for common mistakes, without running the game.

Usage (from the repository root):
    python3 tests/lint_area.py [--mudlib DIR] [filter]

These are the engine's checks. A game adds its own (forbidden names, its hidden classes) in its own lint, which imports this
module and calls main(extra=[...]) (docs/GAMES.md, "Tests").

Scans every .cs file under mudlib/domains (skipping mudlib/domains/town and files
named area.cs). With a filter, only problems in files whose mudlib path (for
example /domains/town/square) contains the filter text are printed.
The cross-file checks still read every file they need, whatever the filter.

Prints one line per problem, "ERROR <mudlib path>: <message>" or
"WARN <mudlib path>: <message>", sorted by path, then a last line with the
counts. Exits with status 1 if there is any error, else 0.

Nothing is compiled. A small lexer skips comments and reads string literals
(plain, $-interpolated and @-verbatim); the checks then match patterns over the
token stream, so text inside comments and inside strings is never mistaken for code.
"""
import argparse
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_MUDLIB = os.path.join(os.path.dirname(HERE), "mudlib")

# Colour and command tags from docs/BUILDING.md, as thing.cs renders them. "/" ends every style.
TAGS = frozenset({
    "cmd", "title", "b", "u",
    "red", "green", "yellow", "blue", "magenta", "cyan", "white",
    "bred", "bgreen", "byellow", "bblue", "bmagenta", "bcyan", "bwhite",
})
CLOSE_TAG = "/"
PATH_PREFIXES = ("/domains/", "/std/", "/secure/", "/skills/", "/classes/")
# Names a world forbids in its text (check 9), and the top-level domains whose people must not share a first name (check 6; None: every
# domain). A game sets its own from its lint (a game's tests/lint_game.py, docs/GAMES.md); the engine forbids nothing.
FORBIDDEN_NAMES = ()
STOCK_CALLS = ("AddStock", "AddRareStock")
TOP_DOMAINS_FOR_PEOPLE = None

ERROR = "ERROR"
WARN = "WARN"

STR_START = re.compile(r'(\$@|@\$|\$|@)?"')
IDENT = re.compile(r"[A-Za-z_]\w*")
NUMBER = re.compile(r"\d\w*(?:\.\d+)?")
INHERIT_RE = re.compile(r"// @inherit (/std/\S+)")
TAG_TOKEN_RE = re.compile(r"\{\{|\{([^{}]*)\}")
INTERP_TOKEN_RE = re.compile(r"\{\{|\}\}|\{[^{}]*\}")
EOF = ("eof", "")


class Lit:
    """A string literal. raw is the text between the quotes, exactly as written."""
    __slots__ = ("raw", "interp", "verbatim")

    def __init__(self, raw, interp, verbatim):
        self.raw = raw
        self.interp = interp
        self.verbatim = verbatim


def lex(text):
    """Turn C# source into (kind, value) tokens. Comments are dropped."""
    toks = []
    i, n = 0, len(text)
    while i < n:
        ch = text[i]
        if ch.isspace():
            i += 1
            continue
        if text.startswith("//", i):
            end = text.find("\n", i)
            i = n if end < 0 else end
            continue
        if text.startswith("/*", i):
            end = text.find("*/", i + 2)
            i = n if end < 0 else end + 2
            continue
        m = STR_START.match(text, i)
        if m:
            prefix = m.group(1) or ""
            verbatim = "@" in prefix
            start = m.end()
            j = start
            while j < n:
                c2 = text[j]
                if verbatim and c2 == '"':
                    if text.startswith('""', j):
                        j += 2
                        continue
                    break
                if not verbatim and c2 == "\\":
                    j += 2
                    continue
                if not verbatim and c2 == '"':
                    break
                j += 1
            toks.append(("str", Lit(text[start:j], "$" in prefix, verbatim)))
            i = j + 1
            continue
        if ch == "'":
            j = i + 1
            while j < n and text[j] != "'":
                j += 2 if text[j] == "\\" else 1
            toks.append(("chr", text[i:j + 1]))
            i = j + 1
            continue
        m = IDENT.match(text, i)
        if m:
            toks.append(("id", m.group()))
            i = m.end()
            continue
        m = NUMBER.match(text, i)
        if m:
            toks.append(("num", m.group()))
            i = m.end()
            continue
        toks.append(("op", ch))
        i += 1
    return toks


def at(toks, k):
    return toks[k] if 0 <= k < len(toks) else EOF


def is_op(tok, ch):
    return tok[0] == "op" and tok[1] == ch


def is_id(tok, name):
    return tok[0] == "id" and tok[1] == name


def is_str(tok):
    return tok[0] == "str"


def assignments(toks, name):
    """Every `name = <literal> + <literal> ...;` as (list of Lit, whole value is literal)."""
    found = []
    for k in range(len(toks)):
        if not is_id(toks[k], name) or not is_op(at(toks, k + 1), "="):
            continue
        if is_op(at(toks, k + 2), "="):  # ==
            continue
        if is_op(at(toks, k - 1), ".") and not is_id(at(toks, k - 2), "this"):
            continue  # somebody else's field
        lits = []
        ok = True
        expect_str = True
        j = k + 2
        while j < len(toks) and not is_op(toks[j], ";"):
            if expect_str and is_str(toks[j]):
                lits.append(toks[j][1])
                expect_str = False
            elif not expect_str and is_op(toks[j], "+"):
                expect_str = True
            else:
                ok = False
                break
            j += 1
        if not is_op(at(toks, j), ";") or not lits or expect_str:
            ok = False
        found.append((lits, ok))
    return found


def exits_in(toks):
    """(direction, destination) for every `Exits["dir"] = "/path";` with plain literals."""
    out = []
    for k in range(len(toks)):
        if not (is_id(toks[k], "Exits") and is_op(at(toks, k + 1), "[") and is_str(at(toks, k + 2))
                and is_op(at(toks, k + 3), "]") and is_op(at(toks, k + 4), "=") and is_str(at(toks, k + 5))):
            continue
        key, dest = toks[k + 2][1], toks[k + 5][1]
        if key.interp or dest.interp:
            continue
        out.append((key.raw, dest.raw))
    return out


def gated_exits_in(toks):
    """(direction, destination) for every `GatedExit("dir", "/path", ...)` with plain literals (docs/specs/hidden-classes.md section 6)."""
    out = []
    for k in range(len(toks)):
        if (is_id(toks[k], "GatedExit") and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)) and is_op(at(toks, k + 3), ",")
                and is_str(at(toks, k + 4)) and not toks[k + 2][1].interp and not toks[k + 4][1].interp):
            out.append((toks[k + 2][1].raw, toks[k + 4][1].raw))
    return out


def doors_in(toks):
    """The direction of every `AddDoor("dir", ...)` with a plain literal."""
    out = []
    for k in range(len(toks)):
        if is_id(toks[k], "AddDoor") and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)) and not toks[k + 2][1].interp:
            out.append(toks[k + 2][1].raw)
    return out


def detail_keys(toks):
    """The first argument of every AddDetail("keys", ...)."""
    return [at(toks, k + 2)[1].raw for k in range(len(toks))
            if is_id(toks[k], "AddDetail") and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2))]


def stock_calls(toks):
    """(call name, path Lit or None, price text) for every AddStock and AddRareStock."""
    out = []
    for k in range(len(toks)):
        if toks[k][0] != "id" or toks[k][1] not in STOCK_CALLS:
            continue
        if not (is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)) and is_op(at(toks, k + 3), ",")):
            continue
        path = toks[k + 2][1]
        j, depth, price = k + 4, 0, []
        while j < len(toks):
            t = toks[j]
            if depth == 0 and (is_op(t, ",") or is_op(t, ")")):
                break
            if is_op(t, "("):
                depth += 1
            elif is_op(t, ")"):
                depth -= 1
            price.append('"' + t[1].raw + '"' if t[0] == "str" else t[1])
            j += 1
        out.append((toks[k][1], None if path.interp else path, "".join(price)))
    return out


def ids_adds(toks):
    """Each Ids.Add(...) as a Lit, or None when the argument is not a plain literal."""
    out = []
    for k in range(len(toks)):
        if (is_id(toks[k], "Ids") and is_op(at(toks, k + 1), ".") and is_id(at(toks, k + 2), "Add")
                and is_op(at(toks, k + 3), "(")):
            arg = at(toks, k + 4)
            out.append(arg[1] if is_str(arg) and not arg[1].interp else None)
    return out


def brace_tokens(view):
    """The content of each {tag} or {word} in a plain string view; {{ is an escaped brace."""
    out = []
    for m in TAG_TOKEN_RE.finditer(view):
        if m.group(0) != "{{":
            out.append(m.group(1))
    return out


def interp_view(raw):
    """An interpolated string with its C# holes {expr} removed, leaving the text the player sees."""
    return INTERP_TOKEN_RE.sub(lambda m: "{{" if m.group(0) == "{{" else "", raw)


def lit_view(lit):
    return interp_view(lit.raw) if lit.interp else lit.raw


def tag_problems(view):
    problems = []
    opened = []
    for content in brace_tokens(view):
        if content == CLOSE_TAG:
            opened = []
        elif content in TAGS:
            opened.append(content)
        else:
            problems.append("unknown brace token {" + content + "} in a string")
    for tag in opened:
        problems.append("{" + tag + "} is never closed with {/} in the same string")
    return problems


def parse_price(text):
    try:
        return float(text)
    except ValueError:
        return None


class Source:
    """One .cs file: its first line, its tokens and the classes it declares."""

    def __init__(self, mudpath, abspath):
        self.path = mudpath
        with open(abspath, encoding="utf-8-sig", errors="replace") as fh:
            text = fh.read()
        self.text = text
        self.first_line = next((ln.strip() for ln in text.splitlines() if ln.strip()), "")
        m = INHERIT_RE.fullmatch(self.first_line)
        self.inherit = m.group(1) if m else None
        self.toks = lex(text)
        self.classes = [self.toks[k + 2][1] for k in range(len(self.toks))
                        if is_id(self.toks[k], "public") and is_id(at(self.toks, k + 1), "class")
                        and at(self.toks, k + 2)[0] == "id"]


class Mudlib:
    def __init__(self, root):
        self.root = root
        self.cache = {}
        self.mazes = {}

    def abspath(self, mudpath):
        return os.path.join(self.root, mudpath.lstrip("/") + ".cs")

    def is_file(self, mudpath):
        # A save record names a file plus instance state ("/std/skin?p.kind=wolf"): the file is what must exist.
        return os.path.isfile(self.abspath(mudpath.split("?")[0]))

    def is_path(self, mudpath):
        return self.is_file(mudpath) or os.path.isdir(os.path.join(self.root, mudpath.lstrip("/")))

    def source(self, mudpath):
        if mudpath not in self.cache:
            self.cache[mudpath] = Source(mudpath, self.abspath(mudpath))
        return self.cache[mudpath]

    def maze(self, mudpath):
        """The maze defined by the file at this path (a MazeDef), or None if there is no such file or it does not inherit /std/maze."""
        if mudpath not in self.mazes:
            self.mazes[mudpath] = MazeDef(self.source(mudpath)) if self.is_file(mudpath) and self.source(mudpath).inherit == "/std/maze" else None
        return self.mazes[mudpath]

    def cell_of(self, mudpath):
        """For the path of a maze's room (no file of its own: docs/BUILDING.md, "A maze"), (maze, cell id); else None."""
        if "/" not in mudpath.strip("/") or self.is_file(mudpath):
            return None
        parent, _, cell = mudpath.rpartition("/")
        if not parent.startswith("/domains/") or not CELL_RE.fullmatch(cell):
            return None
        maze = self.maze(parent)
        return (maze, cell) if maze is not None and cell in maze.cells else None

    def exists(self, mudpath):
        """A file, or a maze's room."""
        return self.is_file(mudpath) or self.cell_of(mudpath) is not None

    def exits_of(self, mudpath):
        """The (direction, destination) exits of a room: its file's, or for a maze's room its cell's."""
        cell = self.cell_of(mudpath)
        if cell is not None:
            return list(cell[0].exits(cell[1]).items())
        if not self.is_file(mudpath):
            return []
        return exits_in(self.source(mudpath).toks) + gated_exits_in(self.source(mudpath).toks)

    def all_paths_under(self, mudpath):
        """Every .cs file in the directory of that name (none if there is no such directory)."""
        top = os.path.join(self.root, mudpath.lstrip("/"))
        out = []
        for dirpath, _dirnames, filenames in os.walk(top):
            for fn in filenames:
                if fn.endswith(".cs"):
                    rel = os.path.relpath(os.path.join(dirpath, fn), self.root).replace(os.sep, "/")
                    out.append("/" + rel[:-3])
        return sorted(out)

    def all_paths(self):
        out = []
        for dirpath, _dirnames, filenames in os.walk(self.root):
            for fn in filenames:
                if fn.endswith(".cs"):
                    rel = os.path.relpath(os.path.join(dirpath, fn), self.root).replace(os.sep, "/")
                    out.append("/" + rel[:-3])
        return sorted(out)


HIDE_CALLS = ("HideExit", "HiddenExit", "HideItem", "HideNode", "HideClue")
DIFFICULTY_NAMES = {"SearchEasy": 7, "SearchModerate": 12, "SearchHard": 17, "SearchVeryHard": 22}


def call_args(toks, k):
    """The arguments of the call whose name is at toks[k]: a list of token lists, split at top-level commas (named-argument labels are dropped)."""
    if not is_op(at(toks, k + 1), "("):
        return None
    args, cur, depth, j = [], [], 0, k + 2
    while j < len(toks):
        t = toks[j]
        if is_op(t, "(") or is_op(t, "[") or is_op(t, "{"):
            depth += 1
        elif is_op(t, ")") or is_op(t, "]") or is_op(t, "}"):
            if depth == 0:
                break
            depth -= 1
        if depth == 0 and is_op(t, ","):
            args.append(cur)
            cur = []
        else:
            cur.append(t)
        j += 1
    if cur:
        args.append(cur)
    out = []
    for arg in args:
        if len(arg) >= 3 and arg[0][0] == "id" and is_op(arg[1], ":") and not is_op(at(arg, 2), ":"):
            arg = arg[2:]  # a named argument: byFeel: true
        out.append(arg)
    return out


def literal(arg):
    """The text of a plain string literal argument, or None."""
    return arg[0][1].raw if len(arg) == 1 and arg[0][0] == "str" and not arg[0][1].interp else None


def hidden_calls(toks):
    """Every hide call of a room, as (call name, [args])."""
    out = []
    for k in range(len(toks)):
        if toks[k][0] == "id" and toks[k][1] in HIDE_CALLS and not is_op(at(toks, k - 1), "."):
            args = call_args(toks, k)
            if args is not None:
                out.append((toks[k][1], args))
    return out


def difficulty_of(arg):
    """The difficulty an argument spells: a constant of /std/room or a number; None if it is neither."""
    if len(arg) == 1 and arg[0][0] == "id" and arg[0][1] in DIFFICULTY_NAMES:
        return DIFFICULTY_NAMES[arg[0][1]]
    if len(arg) == 1 and arg[0][0] == "num" and arg[0][1].isdigit():
        return int(arg[0][1])
    return None


def number_assign(toks, name):
    """`name = 12;` as 12, or None."""
    for k in range(len(toks)):
        if is_id(toks[k], name) and is_op(at(toks, k + 1), "=") and not is_op(at(toks, k + 2), "=") and at(toks, k + 2)[0] == "num" and is_op(at(toks, k + 3), ";"):
            text = toks[k + 2][1]
            if text.isdigit():
                return int(text)
    return None


def spawn_paths(toks):
    """The path of every AddSpawn("path"...) with a plain literal, and every such path of an AddSpawnOneOf(count, "path", "path"...)."""
    out = [at(toks, k + 2)[1].raw for k in range(len(toks))
           if is_id(toks[k], "AddSpawn") and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)) and not at(toks, k + 2)[1].interp]
    for k in range(len(toks)):
        if is_id(toks[k], "AddSpawnOneOf") and is_op(at(toks, k + 1), "("):
            j = k + 2
            while j < len(toks) and not is_op(toks[j], ";"):
                if is_str(toks[j]) and not toks[j][1].interp:
                    out.append(toks[j][1].raw)
                j += 1
    return out


def hidden_exits_in(toks):
    """(direction, destination) of every HideExit or HiddenExit with plain literals."""
    out = []
    for name, args in hidden_calls(toks):
        if name in ("HideExit", "HiddenExit") and len(args) >= 2 and literal(args[0]) and literal(args[1]):
            out.append((literal(args[0]), literal(args[1])))
    return out


def in_scope(mudpath):
    parts = mudpath.split("/")
    if len(parts) < 3 or parts[1] != "domains":
        return False
    if parts[2] == "town" or parts[-1] == "area":
        return False
    return True


# ---- Check 17: tags (docs/specs/tags-and-saves.md section 3). Check 18: what a name or a description says about a weapon. ----

TAG_SCOPES = ("/std/", "/secure/", "/skills/", "/classes/", "/domains/")
DERIVED_TAGS = {"boss": "Boss = true;", "alert": "Alert = true;", "darksight": "DarkSight (it is true unless the file sets DarkSight = false;)", "elite": "Elite = true;", "feel": "Feel = true;"}

# A word in the name of an action or a weapon says what it does: (stem, kind it names or None, damage type it needs or None). The stems are the
# start of a word; "crush" and "maul" are left out on purpose (a crushing blow may be struck with a blade).
NAME_WORDS = (
    ("spear", "spear", "piercing"), ("jab", None, "piercing"), ("stab", None, "piercing"), ("thrust", None, "piercing"), ("pierc", None, "piercing"),
    ("dagger", "dagger", "piercing"), ("dirk", "dagger", "piercing"), ("fang", None, "piercing"), ("nip", None, "piercing"), ("gore", "gore", "piercing"),
    ("pick", "pick", "piercing"), ("bite", "bite", "piercing"),
    ("slash", None, "slashing"), ("cleav", None, "slashing"), ("hack", None, "slashing"), ("sabre", "sword", "slashing"), ("sword", "sword", "slashing"),
    ("axe", "axe", "slashing"), ("claw", "claw", "slashing"), ("swipe", None, "slashing"), ("rak", None, "slashing"),
    ("hammer", "mace", "blunt"), ("mace", "mace", "blunt"), ("club", "club", "blunt"), ("staff", "staff", "blunt"), ("bash", None, "blunt"),
    ("smash", None, "blunt"), ("pommel", None, "blunt"), ("kick", "kick", "blunt"), ("slam", "slam", "blunt"), ("lash", "lash", "blunt"),
    ("touch", "touch", "blunt"), ("fist", None, "blunt"), ("sling", "sling", "blunt"),
)
WEAPON_NAME_WORDS = (("sword", "sword"), ("sabre", "sword"), ("dagger", "dagger"), ("dirk", "dagger"), ("spear", "spear"), ("axe", "axe"), ("mace", "mace"),
                     ("staff", "staff"), ("bow", "bow"), ("longbow", "bow"), ("recurve", "bow"))
# A carried weapon a description may name, and the kind an action must then have. Natural weapons (teeth, claws) are not carried.
CARRIED_WORDS = (("sword", "sword"), ("sabre", "sword"), ("longsword", "sword"), ("greatsword", "sword"), ("cutlass", "sword"), ("dagger", "dagger"), ("knife", "dagger"),
                 ("spear", "spear"), ("axe", "axe"), ("cleaver", "axe"), ("hatchet", "axe"), ("mace", "mace"), ("hammer", "mace"), ("club", "club"), ("cudgel", "club"),
                 ("pick", "pick"), ("staff", "staff"), ("sling", "sling"))


def read_registry(lib):
    """The vocabulary of /secure/tags, read from its text: families {name: (exclusive, active, carriers, tags)}, only, implied, ladders."""
    if not lib.is_file("/secure/tags"):
        return None
    text = lib.source("/secure/tags").text
    fam = {}
    for m in re.finditer(r'^\s*Family\("(\w+)",\s*(Exclusive|Open),\s*(Active|Reserved),\s*"([^"]*)",\s*"([^"]*)"\);', text, re.M):
        fam[m.group(1)] = (m.group(2) == "Exclusive", m.group(3) == "Active", m.group(4).split(), m.group(5).split())
    only = {(m.group(1), m.group(2)): m.group(3).split() for m in re.finditer(r'Only\("(\w+)",\s*"(\w+)",\s*"([^"]*)"\)', text)}
    implied = {m.group(1): (m.group(2), m.group(3)) for m in re.finditer(r'Implied\("(\w+)",\s*"(\w+)",\s*"(\w+)"\)', text)}
    ladders = {(m.group(1), m.group(2)) for m in re.finditer(r'Ladder\("(\w+)",\s*"(\w+)"\)', text)}
    natural = set()
    if lib.is_file("/secure/blows"):
        m = re.search(r'Natural\("([^"]*)"\)', lib.source("/secure/blows").text)
        natural = set(m.group(1).split()) if m else set()
    return fam, only, implied, ladders, natural


def family_of(reg, tag):
    fam = reg[0]
    for name, (_ex, _act, _car, tags) in fam.items():
        if tag in tags:
            return name
    if re.fullmatch(r"(weak|resists|immune)-(fire|frost|shock|holy|shadow|poison)", tag):
        return "affinity"
    return None


def call_parts(toks, k):
    """The arguments of the call at toks[k] as (positional token lists, {name: token list})."""
    if not is_op(at(toks, k + 1), "("):
        return None
    pos, named, cur, depth, j = [], {}, [], 0, k + 2

    def flush():
        if not cur:
            return
        if len(cur) >= 3 and cur[0][0] == "id" and is_op(cur[1], ":") and not is_op(at(cur, 2), ":"):
            named[cur[0][1]] = cur[2:]
        else:
            pos.append(list(cur))

    while j < len(toks):
        t = toks[j]
        if is_op(t, "(") or is_op(t, "[") or is_op(t, "{"):
            depth += 1
        elif is_op(t, ")") or is_op(t, "]") or is_op(t, "}"):
            if depth == 0:
                break
            depth -= 1
        if depth == 0 and is_op(t, ","):
            flush()
            cur = []
        else:
            cur.append(t)
        j += 1
    flush()
    return pos, named


def tag_literals(toks):
    """Every `Tags.Add("x")` / `Tags.AddRange(new[] { "a", "b" })` in order, as a list of literal strings."""
    out = []
    for k in range(len(toks)):
        if is_id(toks[k], "Tags") and is_op(at(toks, k + 1), ".") and at(toks, k + 2)[0] == "id" and at(toks, k + 2)[1] in ("Add", "AddRange"):
            parts = call_parts(toks, k + 2)
            if parts:
                for arg in parts[0]:
                    out.extend(t[1].raw for t in arg if is_str(t) and not t[1].interp)
    return out


def string_after_call(toks, name):
    """Literal first arguments of every `name("...")` call."""
    out = []
    for k in range(len(toks)):
        if is_id(toks[k], name) and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)):
            out.append(at(toks, k + 2)[1].raw)
    return out


def lit_value(tokens):
    return tokens[0][1].raw if len(tokens) == 1 and is_str(tokens[0]) and not tokens[0][1].interp else None


def lint_tags(lib, everything, report):
    reg = read_registry(lib)
    if reg is None:
        return
    fam, only, implied, ladders, natural = reg
    exclusive = {n for n, v in fam.items() if v[0]}
    for p in everything:
        if not p.startswith(TAG_SCOPES) or p == "/secure/tags" or p.startswith("/domains/town/") or p.split("/")[-1] == "area":
            continue
        src = lib.source(p)
        toks = src.toks
        # 1. Every tag a file writes is registered; a reserved one is an error; a derived one is declared with its flag.
        declared = tag_literals(toks)
        for tag in declared + string_after_call(toks, "HasTag"):
            if tag in DERIVED_TAGS and tag in declared:
                report(p, 17, ERROR, f"Tags.Add(\"{tag}\"): declare it with {DERIVED_TAGS[tag]} (the tag is derived from the flag)")
                continue
            f = family_of(reg, tag)
            if f is None:
                report(p, 17, ERROR, f"tag '{tag}' is not registered in /secure/tags")
            elif not fam[f][1]:
                report(p, 17, ERROR, f"tag '{tag}' is reserved: no rule reads it yet")
        for f in string_after_call(toks, "QueryTagIn"):
            if f not in fam:
                report(p, 17, ERROR, f"QueryTagIn(\"{f}\"): '{f}' is not a registered family")
        # 3. Two tags of one exclusive family in one file.
        seen = {}
        for tag in declared:
            f = family_of(reg, tag)
            if f in exclusive:
                if f in seen and seen[f] != tag:
                    report(p, 17, ERROR, f"tags '{seen[f]}' and '{tag}' are both of the exclusive family '{f}'")
                seen.setdefault(f, tag)
        if "Boss = true" in re.sub(r"\s+", " ", src.text) and "Elite = true" in re.sub(r"\s+", " ", src.text):
            report(p, 17, ERROR, "Boss = true and Elite = true: a creature has one rank")
        if not p.startswith("/domains/"):
            continue
        # 4. Weapons, armour and creatures state what they are.
        carrier = {"/std/weapon": "weapon", "/std/armor": "armour", "/std/monster": "creature"}.get(src.inherit or "")
        if carrier is None:
            continue
        for tag in declared:
            f = family_of(reg, tag)
            if f and fam[f][1] and carrier not in fam[f][2]:
                report(p, 17, ERROR, f"tag '{tag}' ({f}) is not for a {carrier}")
            if f and (carrier, f) in only and tag not in only[(carrier, f)]:
                report(p, 17, ERROR, f"tag '{tag}' is not a {f} of a {carrier}")
        have = {f: seen.get(f) for f in ("reach", "damage", "kind", "armour")}
        text_one = re.sub(r"\s+", " ", src.text)
        if carrier == "weapon":
            for f in ("reach", "damage", "kind"):
                if not have[f]:
                    report(p, 17, ERROR, f"weapon states no {f} tag")
            cat = re.search(r'\bCategory = "(\w*)";', text_one)
            if have["kind"] and cat and cat.group(1) != have["kind"]:
                report(p, 17, ERROR, f"weapon kind '{have['kind']}' is not its Category '{cat.group(1)}'")
        elif carrier == "armour":
            if not have["armour"]:
                report(p, 17, ERROR, "armour states no armour tag")
            else:
                slot = re.search(r'\bSlot = "(\w*)";', text_one)
                cat = re.search(r'\bCategory = "(\w*)";', text_one)
                want = slot.group(1) if slot and slot.group(1) in ("shield", "trinket") else (cat.group(1) if cat else None)
                if want is not None and want != have["armour"]:
                    report(p, 17, ERROR, f"armour tag '{have['armour']}' is not its {'Slot' if want == (slot.group(1) if slot else None) else 'Category'} '{want}'")
        else:
            for f in ("reach", "damage", "kind"):
                if not have[f]:
                    report(p, 17, ERROR, f"creature states no {f} tag for its basic attack")
        # 5. Every (reach, damage) pair has a ladder, or its kind has its own.
        pairs = [(have["reach"], have["damage"], have["kind"], "its basic attack")] if carrier in ("weapon", "creature") else []
        if carrier == "creature":
            for k in range(len(toks)):
                if is_id(toks[k], "AddCombatAction"):
                    parts = call_parts(toks, k)
                    if not parts:
                        continue
                    pos, named = parts
                    label = lit_value(pos[1]) if len(pos) > 1 else "an action"
                    for key, f in (("reach", "reach"), ("damage", "damage"), ("tagKind", "kind")):
                        if key in named:
                            v = lit_value(named[key])
                            if v is None:
                                continue
                            fm = family_of(reg, v)
                            if fm != f:
                                report(p, 17, ERROR, f"action {label}: {key} '{v}' is not a {f} tag")
                    if any(k2 in named for k2 in ("reach", "damage", "tagKind")):
                        r = lit_value(named.get("reach", [])) or have["reach"]
                        d = lit_value(named.get("damage", [])) or have["damage"]
                        kd = lit_value(named.get("tagKind", [])) or have["kind"]
                        pairs.append((r, d, kd, f"action {label}"))
        for r, d, kd, label in pairs:
            if r and d and (r, d) not in ladders and kd not in natural:
                report(p, 17, ERROR, f"{label}: no hit-wording ladder for ({r}, {d}); write one in /secure/blows and a Ladder line in /secure/tags")


def lint_words(lib, everything, report):
    """Check 18: a weapon's name and a creature's action names agree with the tags; a creature's description names only weapons it can use (a warning)."""
    reg = read_registry(lib)
    if reg is None:
        return
    for p in everything:
        if not p.startswith("/domains/") or p.startswith("/domains/town/") or p.split("/")[-1] == "area":
            continue
        src = lib.source(p)
        if src.inherit not in ("/std/weapon", "/std/monster"):
            continue
        toks = src.toks
        declared = tag_literals(toks)
        have = {}
        for tag in declared:
            f = family_of(reg, tag)
            if f in ("reach", "damage", "kind"):
                have.setdefault(f, tag)
        if src.inherit == "/std/weapon":
            names = assignments(toks, "Name")
            words = re.findall(r"[a-z]+", " ".join(l.raw for lits, _ in names for l in lits).lower())
            for word, kind in WEAPON_NAME_WORDS:
                if word in words and have.get("kind") and have["kind"] != kind:
                    report(p, 18, ERROR, f"the name says '{word}' but the weapon's kind is '{have['kind']}'")
            continue
        # A creature: each action's name against its effective tags.
        effective = []
        for k in range(len(toks)):
            if not is_id(toks[k], "AddCombatAction"):
                continue
            parts = call_parts(toks, k)
            if not parts or len(parts[0]) < 2:
                continue
            pos, named = parts
            label = lit_value(pos[1]) or ""
            kind_literal = lit_value(named.get("kind", []))
            if kind_literal not in (None, "attack"):
                continue  # a cry, a summon, a buff: not a blow
            damage = lit_value(named.get("damage", [])) or have.get("damage")
            kind = lit_value(named.get("tagKind", [])) or have.get("kind")
            effective.append(kind)
            for word in re.findall(r"[a-z]+", label.lower()):
                for stem, want_kind, want_damage in NAME_WORDS:
                    if word.startswith(stem):
                        if want_damage and damage and damage != want_damage:
                            report(p, 18, ERROR, f"action '{label}' says '{word}' ({want_damage}) but its damage type is '{damage}'")
                        elif want_kind and kind and kind != want_kind:
                            report(p, 18, ERROR, f"action '{label}' says '{word}' ({want_kind}) but its kind is '{kind}'")
                        break
        if not re.search(r"lint-ok: weapon-words", src.text):
            desc = " ".join(l.raw for lits, _ in assignments(toks, "LongDesc") for l in lits).lower()
            named_kinds = set()
            for word, kind in CARRIED_WORDS:
                if re.search(r"\b" + word + r"\b(?!\s+(?:wound|scar|mark))", desc):
                    named_kinds.add((word, kind))
            for word, kind in sorted(named_kinds):
                if kind not in effective:
                    report(p, 18, WARN, f"the description names a {word} but no attack of the creature is of kind '{kind}'")


def lint_hidden(lib, p, src, exits, report):
    calls = hidden_calls(src.toks)
    spawned = spawn_paths(src.toks)
    finds = []
    for path in spawned:
        if lib.is_file(path) and (number_assign(lib.source(path).toks, "SearchDifficulty") or 0) > 0:
            finds.append(path)
    if not calls and not finds:
        return
    details = [{k.strip().lower() for k in raw.split(",") if k.strip()} for raw in detail_keys(src.toks)]
    detail_set = set().union(*details) if details else set()
    long_found = assignments(src.toks, "LongDesc")
    long_text = "".join(lit.raw for lits, _ in long_found for lit in lits).lower() if long_found and all(ok for _, ok in long_found) else None
    seen = {}

    def names_check(label, names):
        names = [n.strip().lower() for n in names.split(",") if n.strip()]
        if not names:
            return
        if not any(n in detail_set for n in names):
            report(p, 15, ERROR, f"{label}: none of its names ({', '.join(names)}) is an AddDetail key of the room")
        elif long_text is not None and names[0] not in long_text:
            report(p, 15, WARN, f"{label}: its first name '{names[0]}' does not appear in the room's LongDesc (a player cannot read their way to it)")

    for name, args in calls:
        if not args or literal(args[0]) is None:
            continue
        ident = literal(args[0])
        label = f"{name} {ident}"
        if ident in seen:
            report(p, 15, ERROR, f"{label}: id '{ident}' is used twice in the room")
        seen[ident] = name
        if name == "HiddenExit":
            if len(args) >= 3 and literal(args[2]):
                names_check(label, literal(args[2]))
            continue
        index = {"HideExit": 3, "HideItem": 2, "HideNode": 2, "HideClue": 1}[name]
        if len(args) <= index:
            report(p, 15, ERROR, f"{label}: no difficulty given")
            continue
        difficulty = difficulty_of(args[index])
        if difficulty is None or not (6 <= difficulty <= 25 or (name == "HideExit" and difficulty == 0)):
            report(p, 15, ERROR, f"{label}: the difficulty is not a constant (SearchEasy, SearchModerate, SearchHard, SearchVeryHard) or a number from 6 to 25")
        if name == "HideExit":
            far = literal(args[1]) if len(args) > 1 else None
            if far and lib.is_file(far):
                other = lib.source(far)
                back = [d for _, d in exits_in(other.toks)] + [d for _, d in hidden_exits_in(other.toks)]
                if p not in back:
                    report(p, 15, ERROR, f"{label}: the far room {far} has no exit back to {p}")
            elif far is None:
                report(p, 15, ERROR, f"{label}: the far room is not a plain path")
            if len(args) > 2 and literal(args[2]):
                names_check(label, literal(args[2]))
        elif name in ("HideItem", "HideNode"):
            if len(args) > 3 and literal(args[3]) is not None:
                names_check(label, literal(args[3]))
            path = literal(args[1]) if len(args) > 1 else None
            if name == "HideItem" and path and lib.is_file(path):
                value = number_assign(lib.source(path).toks, "Value")
                if value is not None and value > 5:
                    report(p, 15, WARN, f"{label}: the item is worth {value} gold; a once-per-reset item should be worth 5 or less (a hidden find is once per character)")
        else:  # HideClue
            if len(args) > 2 and literal(args[2]) is not None:
                names_check(label, literal(args[2]))
            if len(args) < 5 or not (literal(args[4]) or "").strip():
                report(p, 15, ERROR, f"{label}: a clue needs readNames (what `read` takes)")
    for path in finds:
        fsrc = lib.source(path)
        difficulty = number_assign(fsrc.toks, "SearchDifficulty")
        label = f"hidden find {path}"
        if difficulty is None or not 6 <= difficulty <= 25:
            report(p, 15, ERROR, f"{label}: SearchDifficulty {difficulty} is not a number from 6 to 25")
        for lits, ok in assignments(fsrc.toks, "SearchNames"):
            if ok:
                names_check(label, "".join(lit.raw for lit in lits))
        gold = number_assign(fsrc.toks, "Gold")
        if gold is not None and gold > 20:
            report(p, 15, WARN, f"{label}: Gold {gold} is more than 20 for a hidden find")
    # a shop is not a search puzzle
    for path in spawned:
        if lib.is_file(path) and stock_calls(lib.source(path).toks):
            report(p, 15, WARN, f"hidden things in a room that has a shopkeeper ({path})")
            break


def _matches(pattern, path):
    return path.startswith(pattern[:-1]) if pattern.endswith("*") else pattern == path


def lint_generators(lib, everything, report):
    """Check 21: spawn generators and ranges (docs/BUILDING.md, "Wandering creatures, ranges and generators")."""
    ranges, listed = {}, {}
    for ap in everything:
        if not ap.endswith("/area"):
            continue
        text = lib.source(ap).text
        d = ap[: -len("/area")]
        for m in re.finditer(r'DefineRange\(\s*"([^"]+)"\s*,\s*"([^"]*)"(?:\s*,\s*except:\s*new\s*(?:string)?\[\]\s*\{([^}]*)\})?', text):
            pats = [x.strip() for x in m.group(2).split(",") if x.strip()]
            ranges[d + ":" + m.group(1).lower()] = (pats, re.findall(r'"([^"]+)"', m.group(3) or ""), ap)
        for m in re.finditer(r'Generators\.Add\(\s*"([^"]+)"\s*\)', text):
            listed.setdefault(m.group(1), []).append(ap)
    rooms = everything + maze_rooms(lib, everything)
    for key, (pats, excepts, ap) in ranges.items():
        if not any(any(_matches(pt, q) for pt in pats) and not any(_matches(e, q) for e in excepts) for q in rooms):
            report(ap, 21, WARN, f"range {key} matches no room")
    for p in everything:
        src = lib.source(p)
        if src.inherit != "/std/generator":
            continue
        text = src.text
        areas = listed.get(p, [])
        if not areas:
            report(p, 21, ERROR, "no area.cs lists it (Generators.Add in its area)")
        elif len(areas) > 1:
            report(p, 21, ERROR, "listed by more than one area: " + ", ".join(areas))
        d = areas[0][: -len("/area")] if areas else p.rsplit("/", 2)[0]
        m = re.search(r'\bRange\s*=\s*"([^"]*)"', text)
        rname = m.group(1) if m else ""
        key = rname if ":" in rname else d + ":" + rname.lower()
        rng = ranges.get(key)
        if not rname:
            report(p, 21, ERROR, "no Range")
        elif rng is None:
            report(p, 21, ERROR, f"range '{rname}' is not defined")
        pm = re.search(r"\bPopulation\s*=\s*(\d+)", text)
        pop = int(pm.group(1)) if pm else 0
        if not 1 <= pop <= 50:
            report(p, 21, ERROR, f"Population {pop} is outside 1 to 50")
        rm = re.search(r"\bRespawnSeconds\s*=\s*(\d+)", text)
        respawn = int(rm.group(1)) if rm else 300
        if respawn < 30:
            report(p, 21, ERROR, f"RespawnSeconds {respawn} is below 30")
        kinds = re.findall(r'\bMake\(\s*"([^"]+)"', text)
        if not kinds:
            report(p, 21, ERROR, "makes nothing (no Make line)")
        gen_wander = re.search(r"\bWander\(\s*(\d+)", text)
        xp, gold = [], []
        for k in kinds:
            if not lib.is_file(k):
                report(p, 21, ERROR, f"creature {k} does not exist")
                continue
            ktext = lib.source(k).text
            wanders = (int(gen_wander.group(1)) > 0) if gen_wander else bool(re.search(r"\bSetWander\(\s*[1-9]", ktext))
            if re.search(r"\bBoss\s*=\s*true", ktext) and wanders:
                report(p, 21, ERROR, f"{k} is a boss that wanders")
            xm = re.search(r"\bXpValue\s*=\s*(\d+)", ktext)
            gl = re.search(r"\bGoldMin\s*=\s*(\d+)", ktext)
            gh = re.search(r"\bGoldMax\s*=\s*(\d+)", ktext)
            xp.append(int(xm.group(1)) if xm else 0)
            gold.append(((int(gl.group(1)) if gl else 0) + (int(gh.group(1)) if gh else 0)) / 2)
        spawn_in = re.findall(r'"(/[^"]+)"', (re.search(r"\bSpawnIn\(([^;]*)\)", text) or re.match("()", "")).group(1))
        if not spawn_in and rng is not None:
            spawn_in = [x for x in rng[0] if not x.endswith("*")]
            if not spawn_in:
                report(p, 21, ERROR, "no SpawnIn and no single room in the range")
        for room in spawn_in:
            if not lib.exists(room):
                report(p, 21, ERROR, f"SpawnIn room {room} does not exist")
                continue
            rtext = lib.source(room).text if lib.is_file(room) else ""
            if rng is not None and not (any(_matches(pt, room) for pt in rng[0]) and not any(_matches(e, room) for e in rng[1])):
                report(p, 21, ERROR, f"SpawnIn room {room} is outside its range")
            if re.search(r"\bSafe\s*=\s*true", rtext):
                report(p, 21, ERROR, f"SpawnIn room {room} is Safe")
            if re.search(r"\bNoWander\s*=\s*true", rtext):
                report(p, 21, ERROR, f"SpawnIn room {room} is NoWander")
        if pop and xp:
            per_hour = pop * 3600 / max(30, respawn)
            report(p, 21, "INFO", f"supply: at most {per_hour:.0f} creatures an hour, about {per_hour * sum(xp) / len(xp):.0f} experience and {per_hour * sum(gold) / len(gold):.0f} gold")


# ---- Check 22: mazes (docs/BUILDING.md, "A maze"). The grid is read from the file's Level(...) rows; nothing is compiled. ----

CELL_RE = re.compile(r"(?:l([1-9]\d*))?r([1-9]\d*)c([1-9]\d*)")
MAZE_DIRS = (("north", 1, (0, -1, 0)), ("east", 2, (0, 0, 1)), ("south", 4, (0, 1, 0)), ("west", 8, (0, 0, -1)), ("up", 16, (-1, 0, 0)), ("down", 32, (1, 0, 0)))
MAZE_BACK = {1: 4, 4: 1, 2: 8, 8: 2, 16: 32, 32: 16}
MAZE_KINDS = ("deadend", "corridor", "bend", "junction", "cross", "+up", "+down")


def call_end(toks, k):
    """The index just past the closing parenthesis of the call whose name is at toks[k] (k + 1 if there is no call)."""
    if not is_op(at(toks, k + 1), "("):
        return k + 1
    depth, j = 0, k + 1
    while j < len(toks):
        if is_op(toks[j], "("):
            depth += 1
        elif is_op(toks[j], ")"):
            depth -= 1
            if depth == 0:
                return j + 1
        j += 1
    return j


def named_args(toks, k):
    """The arguments of a call as (label or None, tokens)."""
    if not is_op(at(toks, k + 1), "("):
        return []
    args, cur, depth, j = [], [], 0, k + 2
    while j < len(toks):
        t = toks[j]
        if t[0] == "op" and t[1] in "([{":
            depth += 1
        elif t[0] == "op" and t[1] in ")]}":
            if depth == 0:
                break
            depth -= 1
        if depth == 0 and is_op(t, ","):
            args.append(cur)
            cur = []
        else:
            cur.append(t)
        j += 1
    if cur:
        args.append(cur)
    return [(a[0][1], a[2:]) if len(a) >= 3 and a[0][0] == "id" and is_op(a[1], ":") else (None, a) for a in args]


def whole_number(arg):
    """The value of an argument that is a plain whole number (a minus sign allowed), or None."""
    sign = 1
    if len(arg) == 2 and is_op(arg[0], "-"):
        sign, arg = -1, arg[1:]
    return sign * int(arg[0][1]) if len(arg) == 1 and arg[0][0] == "num" and arg[0][1].isdigit() else None


class MazeDef:
    """What a maze file says, read from its tokens: levels, links, cells' marks, spawns. errors holds the mistakes that stop it loading.

    A generated maze (Generate in place of Level) is stood for by a grid of its size with every wall inside it open. Whatever its seed and
    its date, the real one has every cell, joins them all both ways and opens where its links are, so what is checked here (the links, the
    cells named, the ways to and from real rooms, reach) comes out the same for every shape it can take."""

    def __init__(self, src):
        self.path = src.path
        self.levels, self.links, self.notes, self.spawns, self.wanderers, self.kinds = [], [], {}, [], [], []
        self.errors = []
        self.plan = None       # Generate's rows, cols, levels and seed
        self.extras = []       # the calls of Braid and Reshape, as (name, number)
        toks = src.toks
        k = 0
        while k < len(toks):
            t = toks[k]
            top = t[0] == "id" and not is_op(at(toks, k - 1), ".") and is_op(at(toks, k + 1), "(")
            if top and t[1] == "Level":
                rows = []
                for _label, arg in named_args(toks, k):
                    text = literal(arg)
                    if text is None:
                        self.errors.append("a Level row is not a plain string")
                        continue
                    row = []
                    for part in text.split(","):
                        part = part.strip()
                        if re.fullmatch(r"-?\d+", part):
                            row.append(int(part))
                        else:
                            self.errors.append(f"level {len(self.levels) + 1}: '{part}' is not a number")
                            row.append(0)
                    rows.append(row)
                self.levels.append(rows)
            elif top and t[1] == "Generate":
                if self.plan is not None:
                    self.errors.append("Generate is called twice")
                self.plan = self._numbers("Generate", named_args(toks, k), {"rows": None, "cols": None, "levels": 1, "seed": 1})
            elif top and t[1] == "Braid":
                self.extras.append(("Braid", self._numbers("Braid", named_args(toks, k), {"percent": None})["percent"]))
            elif top and t[1] == "Reshape":
                self.extras.append(("Reshape", self._numbers("Reshape", named_args(toks, k), {"days": 1})["days"]))
            elif top and t[1] in ("Entrance", "Exit"):
                args = named_args(toks, k)
                named = {label: literal(arg) for label, arg in args if label}
                plain = [literal(arg) for label, arg in args if not label]
                order = [n for n in ("cell", "dir", "room") if n not in named]
                for n, v in zip(order, plain):
                    named[n] = v
                self.links.append((t[1], named.get("cell") or "", (named.get("dir") or "").lower(), named.get("room") or ""))
            elif top and t[1] == "Cell":
                args = named_args(toks, k)
                cid = literal(args[0][1]) if args else None
                note = self.notes.setdefault(cid or "?", {"oneway": set(), "block": set(), "items": [], "spawns": [], "hide": []})
                j = call_end(toks, k)
                while is_op(at(toks, j), ".") and at(toks, j + 1)[0] == "id" and is_op(at(toks, j + 2), "("):
                    method, margs = toks[j + 1][1], [literal(a) for _l, a in named_args(toks, j + 1)]
                    if method == "OneWay" and margs and margs[0]:
                        note["oneway"].add(margs[0].lower())
                    elif method == "Block" and margs and margs[0]:
                        note["block"].add(margs[0].lower())
                    elif method == "Item" and margs and margs[0]:
                        note["items"].append(margs[0])
                    elif method == "Spawn" and margs and margs[0]:
                        note["spawns"].append(margs[0])
                    elif method == "Hide" and len(margs) > 1 and margs[1]:
                        note["hide"].append(margs[1])
                    j = call_end(toks, j + 1)
                k = j
                continue
            elif top and t[1] == "Spawn":
                self.spawns += [literal(a) for _l, a in named_args(toks, k) if literal(a)]
            elif top and t[1] == "Wanderer":
                args = named_args(toks, k)
                if args and literal(args[0][1]):
                    self.wanderers.append(literal(args[0][1]))
            elif top and t[1] == "Shape":
                args = named_args(toks, k)
                if args and literal(args[0][1]) is not None:
                    self.kinds.append(literal(args[0][1]).lower())
            k += 1
        self.cells = {}
        self._generated()
        self._structure()

    def _numbers(self, call, args, values):
        """The whole-number arguments of a call, over their defaults (None: the call must give it)."""
        values = dict(values)
        order = [n for n in values if n not in [label for label, _ in args]]
        for label, arg in args:
            name = label or (order.pop(0) if order else None)
            if name not in values:
                self.errors.append(f"{call} has an argument it does not take")
                continue
            values[name] = whole_number(arg)
            if values[name] is None:
                self.errors.append(f"{call}: {name} is not a plain whole number")
                values[name] = 1
        for name in [n for n, v in values.items() if v is None]:
            self.errors.append(f"{call} gives no {name}")
            values[name] = 1
        return values

    def _generated(self):
        """The mistakes in Generate, Braid and Reshape, and the open grid that stands for a generated maze."""
        e = self.errors
        for call, n in self.extras:
            if self.plan is None:
                e.append(f"{call} is only for a maze made with Generate")
            elif call == "Braid" and not 0 <= n <= 100:
                e.append(f"Braid({n}) is not a percentage from 0 to 100")
            elif call == "Reshape" and n < 1:
                e.append(f"Reshape({n}): the days are at least 1")
        if self.plan is None:
            return
        rows, cols, levels = self.plan["rows"], self.plan["cols"], self.plan["levels"]
        if self.levels:
            e.append("a maze has Level or Generate, not both")
        if not (1 <= rows <= 30 and 1 <= cols <= 30):
            e.append(f"Generate: {rows} by {cols} is not a size from 1 by 1 to 30 by 30")
        if not 1 <= levels <= 9:
            e.append(f"Generate: {levels} is not a number of levels from 1 to 9")
        for cid, note in self.notes.items():
            if note["oneway"] or note["block"]:
                e.append(f'Cell("{cid}"): OneWay and Block need a drawn maze (a generated one may have no such opening)')
        if e:
            self.levels = [[[0]]]  # nothing to read: its errors are reported, and it has no cells
            return
        def inside(l, r, c):
            return 0 <= l < levels and 0 <= r < rows and 0 <= c < cols
        self.levels = [[[sum(bit for _n, bit, (dl, dr, dc) in MAZE_DIRS if inside(l + dl, r + dr, c + dc))
                         for c in range(cols)] for r in range(rows)] for l in range(levels)]
        self.rows, self.cols = rows, cols
        for _kind, cid, d, _room in self.links:
            pos = self.parse(cid)
            for name, bit, (dl, dr, dc) in MAZE_DIRS:
                if pos and name == d and not inside(pos[0] + dl, pos[1] + dr, pos[2] + dc):
                    self.levels[pos[0]][pos[1]][pos[2]] |= bit

    def cell_id(self, l, r, c):
        return (f"l{l + 1}" if len(self.levels) > 1 else "") + f"r{r + 1}c{c + 1}"

    def number(self, l, r, c):
        if 0 <= l < len(self.levels) and 0 <= r < self.rows and 0 <= c < self.cols:
            return self.levels[l][r][c]
        return None

    def parse(self, cid):
        m = CELL_RE.fullmatch(cid or "")
        if not m or (m.group(1) is None) != (len(self.levels) <= 1):
            return None
        pos = (int(m.group(1) or 1) - 1, int(m.group(2)) - 1, int(m.group(3)) - 1)
        return pos if self.number(*pos) is not None else None

    def _structure(self):
        e = self.errors
        self.rows = self.cols = 0
        if not self.levels:
            e.append("no Level")
            return
        self.rows = len(self.levels[0])
        self.cols = len(self.levels[0][0]) if self.rows else 0
        if len(self.levels) > 9:
            e.append(f"{len(self.levels)} levels (at most 9)")
        if self.rows > 30 or self.cols > 30:
            e.append(f"a level is {self.rows} by {self.cols} (at most 30 by 30)")
        for l, level in enumerate(self.levels):
            if len(level) != self.rows:
                e.append(f"level {l + 1} has {len(level)} rows, level 1 has {self.rows}")
            for r, row in enumerate(level):
                if len(row) != self.cols:
                    e.append(f"level {l + 1} row {r + 1} has {len(row)} numbers, not {self.cols}")
                for n in row:
                    if not 0 <= n <= 63:
                        e.append(f"level {l + 1} row {r + 1}: {n} is not a number from 0 to 63")
        if e:
            return
        for kind, cid, d, room in self.links:
            pos = self.parse(cid)
            if pos is None or self.number(*pos) == 0:
                e.append(f"{kind} names {cid}, which is not a cell")
            if d not in dict((n, b) for n, b, _ in MAZE_DIRS):
                e.append(f"{kind} at {cid}: '{d}' is not a direction")
            if not room:
                e.append(f"{kind} at {cid} names no room")
        for cid, note in self.notes.items():
            pos = self.parse(cid)
            if pos is None or self.number(*pos) == 0:
                e.append(f'Cell("{cid}") is not a cell')
            for d in note["oneway"] | note["block"]:
                if d not in [n for n, _, _ in MAZE_DIRS]:
                    e.append(f'Cell("{cid}"): \'{d}\' is not a direction')
        for kind in self.kinds:
            if kind not in MAZE_KINDS:
                e.append(f"Shape '{kind}' is not one of {', '.join(MAZE_KINDS)}")
        if e:
            return
        for l in range(len(self.levels)):
            for r in range(self.rows):
                for c in range(self.cols):
                    if self.levels[l][r][c]:
                        self.cells[self.cell_id(l, r, c)] = (l, r, c)

    def exits(self, cid):
        """A cell's exits, as its room has them: direction -> destination (a cell's path or a linked room)."""
        out = {}
        l, r, c = self.cells[cid]
        n = self.levels[l][r][c]
        for name, bit, (dl, dr, dc) in MAZE_DIRS:
            if not n & bit:
                continue
            other = self.number(l + dl, r + dr, c + dc)
            if other is None:
                link = next((x for x in self.links if x[1] == cid and x[2] == name), None)
                if link:
                    out[name] = link[3]
            elif other:
                out[name] = self.path + "/" + self.cell_id(l + dl, r + dr, c + dc)
        return out


def maze_rooms(lib, everything):
    """The paths of every maze's rooms."""
    out = []
    for p in everything:
        if p.startswith("/domains/") and lib.source(p).inherit == "/std/maze":
            maze = lib.maze(p)
            out += [p + "/" + cid for cid in maze.cells]
    return out


def lint_mazes(lib, scoped, report):
    """Check 22: every maze file: its grid, its openings, its links to real rooms, reachability, stray files, its spawns."""
    for p in scoped:
        if lib.source(p).inherit != "/std/maze":
            continue
        maze = lib.maze(p)
        for msg in maze.errors:
            report(p, 22, ERROR, msg)
        for q in lib.all_paths_under(p):
            report(p, 22, ERROR, f"{q} is a file in the maze's directory (it would stand in for a room of the maze)")
        for path in maze.spawns + maze.wanderers + [x for note in maze.notes.values() for x in note["items"] + note["spawns"] + note["hide"]]:
            if path.startswith(PATH_PREFIXES) and not lib.is_file(path):
                report(p, 22, ERROR, f"spawn or item {path} does not exist")
        for path in maze.wanderers:
            if lib.is_file(path):
                text = lib.source(path).text
                if not re.search(r"\bSetWander\(\s*[1-9]", text):
                    report(p, 22, WARN, f"wanderer {path} does not call SetWander, so it will stand still")
                elif re.search(r'\bWanderRange\s*=\s*"[^"]+"', text):
                    report(p, 22, WARN, f"wanderer {path} sets its own WanderRange; the maze's rooms are its range only if it leaves it empty")
        if maze.errors:
            continue
        names = [n for n, _, _ in MAZE_DIRS]
        for kind, cid, d, room in maze.links:
            l, r, c = maze.cells[cid]
            bit = dict((n, b) for n, b, _ in MAZE_DIRS)[d]
            step = MAZE_DIRS[names.index(d)][2]
            if not maze.levels[l][r][c] & bit:
                report(p, 22, ERROR, f"{kind} at {cid}: the cell has no opening {d} (its number lacks {bit})")
            elif maze.number(l + step[0], r + step[1], c + step[2]) is not None:
                report(p, 22, ERROR, f"{kind} at {cid}: {d} leads to {maze.cell_id(l + step[0], r + step[1], c + step[2])}, not out of the maze")
            if not lib.is_file(room):
                report(p, 22, ERROR, f"{kind} at {cid}: the room {room} does not exist")
            elif p + "/" + cid not in [dest for _, dest in lib.exits_of(room) + hidden_exits_in(lib.source(room).toks)]:
                report(p, 22, ERROR, f"{kind} at {cid}: the room {room} has no way back to {p}/{cid}")
        for cid, (l, r, c) in maze.cells.items():
            n = maze.levels[l][r][c]
            for name, bit, (dl, dr, dc) in MAZE_DIRS:
                if not n & bit:
                    continue
                other = maze.number(l + dl, r + dr, c + dc)
                if other is None:
                    if not any(x[1] == cid and x[2] == name for x in maze.links):
                        report(p, 22, ERROR, f"{cid} opens {name} out of the maze, and no Entrance or Exit uses it")
                elif other == 0:
                    report(p, 22, ERROR, f"{cid} opens {name} into solid rock ({maze.cell_id(l + dl, r + dr, c + dc)} is 0)")
                elif not other & MAZE_BACK[bit]:
                    if name not in maze.notes.get(cid, {}).get("oneway", ()):
                        report(p, 22, ERROR, f"{cid} opens {name} into {maze.cell_id(l + dl, r + dr, c + dc)}, which has no way back (mark it OneWay if that is meant)")
                elif name in maze.notes.get(cid, {}).get("oneway", ()):
                    report(p, 22, WARN, f"{cid} is marked OneWay {name}, but {maze.cell_id(l + dl, r + dr, c + dc)} has the way back")
            for d in maze.notes.get(cid, {}).get("oneway", set()) | maze.notes.get(cid, {}).get("block", set()):
                if not n & dict((x, b) for x, b, _ in MAZE_DIRS)[d]:
                    report(p, 22, ERROR, f'Cell("{cid}") marks {d}, but the cell has no opening {d}')
        starts = sorted({cid for _, cid, _, _ in maze.links})
        if not starts:
            report(p, 22, ERROR, "no Entrance")
            continue

        def reach(reverse):
            seen, todo = set(starts), list(starts)
            while todo:
                l, r, c = maze.cells[todo.pop()]
                for _name, bit, (dl, dr, dc) in MAZE_DIRS:
                    other = maze.number(l + dl, r + dr, c + dc)
                    if not other:
                        continue
                    if (other & MAZE_BACK[bit]) if reverse else (maze.levels[l][r][c] & bit):
                        nid = maze.cell_id(l + dl, r + dr, c + dc)
                        if nid not in seen:
                            seen.add(nid)
                            todo.append(nid)
            return seen
        forward, backward = reach(False), reach(True)
        one_ways = any(note["oneway"] for note in maze.notes.values())
        for cid in maze.cells:
            if cid not in forward:
                report(p, 22, ERROR, f"{cid} cannot be reached from an entrance")
            elif cid not in backward:
                report(p, 22, WARN if one_ways else ERROR, f"{cid} has no way back to an entrance" + (" (past a OneWay)" if one_ways else ""))
# ---- Check 23: what people know (docs/BUILDING.md, "What people know") ----
LORE_TEXT_CALLS = ("Answer", "Where", "Who", "What", "How", "Refuse")
LORE_CHAIN = LORE_TEXT_CALLS + ("About", "Known", "Except", "Only", "Heard", "Asker", "Quest", "Secret", "Line")


def read_groups(lib):
    """The registered group words of /secure/tags (its GroupList lines), or None when the mudlib has no registry."""
    if not lib.is_file("/secure/tags"):
        return None
    words = set()
    for m in re.finditer(r'GroupList\("([^"]*)"\)', lib.source("/secure/tags").text):
        words.update(m.group(1).split())
    return words


def area_files(lib, everything):
    """{directory: (area name, region name, sealed)} for every area file (an area.cs that inherits /std/area)."""
    out = {}
    for p in everything:
        if not p.endswith("/area") or lib.source(p).inherit != "/std/area":
            continue
        text = lib.source(p).text
        name = re.search(r'\bAreaName\s*=\s*"([^"]*)"', text)
        region = re.search(r'\bRegionName\s*=\s*"([^"]*)"', text)
        out[p[: -len("/area")]] = (name.group(1) if name else "", region.group(1) if region else "", bool(re.search(r"\bSealed\s*=\s*true", text)))
    return out


def area_dir_of(path, areas):
    """The directory of the area a file or folder belongs to: the nearest one, going up, that has an area file; or None."""
    d = path if path in areas else path.rsplit("/", 1)[0] if "/" in path else ""
    while d:
        if d in areas:
            return d
        d = d.rsplit("/", 1)[0] if "/" in d else ""
    return None


def lore_rows(src):
    """The rows of a lore table: for each Subject(...) chain, a dict of what it says (keys, id, about, scopes, groups, heard, needs, secret, texts)."""
    toks = src.toks
    rows = []
    for k in range(len(toks)):
        if not (is_id(toks[k], "Subject") and is_op(at(toks, k + 1), "(") and not is_op(at(toks, k - 1), ".")):
            continue
        parts = call_parts(toks, k)
        keys_lit = lit_value(parts[0][0]) if parts and parts[0] else None
        row = {"keys": [x.strip().lower() for x in (keys_lit or "").split(",") if x.strip()], "id": None, "about": None, "known": [], "heard": [], "except": [],
               "only": [], "standing": None, "quest": None, "secret": False, "texts": [], "calls": []}
        # the chain: from here to the next ';' outside brackets
        j, depth = k, 0
        while j < len(toks):
            t = toks[j]
            if is_op(t, "(") or is_op(t, "[") or is_op(t, "{"):
                depth += 1
            elif is_op(t, ")") or is_op(t, "]") or is_op(t, "}"):
                depth -= 1
            elif is_op(t, ";") and depth <= 0:
                break
            if t[0] == "id" and is_op(at(toks, j - 1), ".") and t[1] in LORE_CHAIN:
                row["calls"].append((t[1], j))
            j += 1
        for name, at_k in row["calls"]:
            pos, named = call_parts(toks, at_k)
            first = lit_value(pos[0]) if pos and len(pos[0]) == 1 else None
            if name == "Line":
                row["id"] = first
            elif name == "About":
                row["about"] = first
            elif name == "Secret":
                row["secret"] = True
            elif name in LORE_TEXT_CALLS:
                if first is not None:
                    row["texts"].append(first)
            elif name in ("Except", "Only"):
                row[name.lower()] += [w for w in re.split(r"[,\s]+", first or "") if w]
            elif name == "Quest":
                pass
            elif name == "Asker":
                for key in ("standing", "quest"):
                    if key in named:
                        row[key] = lit_value(named[key])
            elif name == "Known" or name == "Heard":
                for a in pos:
                    for q in range(len(a)):
                        if a[q][0] == "id" and a[q][1] in ("Area", "Region", "Room", "World") and is_op(at(a, q + 1), "("):
                            kind = a[q][1].lower()
                            val = lit_value([at(a, q + 2)]) if is_str(at(a, q + 2)) else ""
                            (row["known"] if name == "Known" else row["heard"]).append((kind, val))
                        elif name == "Heard" and a is pos[0] and len(a) == 1 and is_str(a[0]) and a[0][1].raw == "region":
                            row["heard"].append(("region", ""))
                if name == "Heard" and len(pos) > 1:
                    line = lit_value(pos[1]) if len(pos[1]) == 1 else None
                    if line is not None:
                        row["texts"].append(line)
        if row["id"] is None and row["keys"]:
            row["id"] = row["keys"][0]
        rows.append(row)
    return rows


def lint_lore(lib, everything, report):
    """Check 23: lore tables (every file that inherits /std/lore_data) and the people who use them: groups registered; every Area, Region, About, Room and
    Home exists; no two rows with one key and one reach; Knows and DoesNotKnow name a key or an id; a row's text passes the forbidden names unless it is
    secret, and a secret row reaches no further than an area; a row about a place behind a hidden exit or in a sealed area is secret; asker needs name
    a quest or a faction that exists; a subject no one in its areas would answer is a warning."""
    tables = [p for p in everything if lib.source(p).inherit == "/std/lore_data"]
    people = [p for p in everything if lib.source(p).inherit in ("/std/npc", "/std/monster") and p.startswith("/domains/")]
    if not tables and not people:
        return
    groups = read_groups(lib)
    areas = area_files(lib, everything)
    names = {v[0].lower(): v[1] for v in areas.values() if v[0]}
    regions = {v[1].lower() for v in areas.values() if v[1]}
    hidden_to, sealed_dirs = set(), {d for d, v in areas.items() if v[2]}
    quest_ids = set()
    for p in everything:
        t = lib.source(p).text
        quest_ids.update(re.findall(r'(?:DefineQuest|SetQuest)\(\s*"([^"]+)"', t))
        if p.startswith("/domains/"):
            hidden_to.update(dest for _d, dest in hidden_exits_in(lib.source(p).toks))
    all_rows = []
    for p in tables:
        for row in lore_rows(lib.source(p)):
            row["file"] = p
            all_rows.append(row)

    def reach_of(row):
        scopes = {f"{k}:{v.lower()}" for k, v in row["known"]}
        if not scopes and row["about"]:
            d = area_dir_of(row["about"], areas)
            scopes = {"area:" + areas[d][0].lower()} if d else {"about:" + row["about"]}
        return frozenset(scopes)

    for p in tables:
        for row in (r for r in all_rows if r["file"] == p):
            label = f"row '{row['id']}'"
            if not row["keys"]:
                report(p, 23, ERROR, "a Subject has no literal keys")
                continue
            for g in row["except"] + row["only"]:
                if groups is not None and g not in groups:
                    report(p, 23, ERROR, f"{label}: group '{g}' is not registered (/secure/tags GroupList)")
            for kind, val in row["known"] + row["heard"]:
                if kind == "area" and val.lower() not in names:
                    report(p, 23, ERROR, f"{label}: Area(\"{val}\") names no area")
                if kind == "region" and val and val.lower() not in regions:
                    report(p, 23, ERROR, f"{label}: Region(\"{val}\") names no region")
                if kind == "room" and not lib.is_file(val):
                    report(p, 23, ERROR, f"{label}: Room(\"{val}\") does not exist")
            if row["about"] and not lib.is_path(row["about"]):
                report(p, 23, ERROR, f"{label}: About {row['about']} does not exist")
            if row["standing"]:
                faction = row["standing"].split()[0]
                if not lib.is_file("/factions/" + faction):
                    report(p, 23, ERROR, f"{label}: Asker standing names the faction '{faction}', which does not exist")
            if row["quest"]:
                qid = row["quest"].rsplit(" ", 1)[0] if re.search(r" \d+$", row["quest"]) else row["quest"]
                if qid not in quest_ids:
                    report(p, 23, ERROR, f"{label}: Asker quest '{qid}' is not defined by any DefineQuest or SetQuest")
            if not row["known"] and not row["about"]:
                report(p, 23, ERROR, f"{label}: no Known and no About: nobody would know it")
            if not row["secret"]:
                for text in row["texts"]:
                    for name in FORBIDDEN_NAMES:
                        if re.search(r"\b" + re.escape(name), text, re.IGNORECASE):
                            report(p, 23, ERROR, f'{label}: text contains the forbidden name "{name}" (mark the row .Secret() if it is about a hidden place)')
                places = [row["about"]] + [v for k, v in row["known"] if k == "room"]
                for place in (x for x in places if x):
                    if place in hidden_to:
                        report(p, 23, ERROR, f"{label}: {place} is behind a hidden exit; mark the row .Secret()")
                    d = area_dir_of(place, areas)
                    if d in sealed_dirs:
                        report(p, 23, ERROR, f"{label}: {place} is in a sealed area; mark the row .Secret()")
            else:
                if any(k in ("region", "world") for k, _v in row["known"]):
                    report(p, 23, ERROR, f"{label}: a secret row may reach no further than an area")
            for other in all_rows:
                if other is row or other["file"] < p or (other["file"] == p and all_rows.index(other) < all_rows.index(row)):
                    continue
                shared = set(row["keys"]) & set(other["keys"])
                if shared and reach_of(row) == reach_of(other):
                    report(p, 23, ERROR, f"{label} and row '{other['id']}' ({other['file']}) share the key '{sorted(shared)[0]}' and the same reach")
    ids_and_keys = {x for r in all_rows for x in r["keys"] + [r["id"]] if x}
    # Where a person lives, as far as the files say: the area of their own file, and the area of every file (a room, a generator) that names them.
    npc_areas = set()
    people_set = set(people)
    for p in everything:
        if not p.startswith("/domains/"):
            continue
        d = area_dir_of(p, areas)
        if not d:
            continue
        if p in people_set:
            npc_areas.add(areas[d][0].lower())
        elif any(is_str(t) and t[1].raw in people_set for t in lib.source(p).toks):
            npc_areas.add(areas[d][0].lower())
    for p in people:
        src = lib.source(p)
        for word in string_after_call(src.toks, "Group"):
            for g in re.split(r"[,\s]+", word):
                if g and groups is not None and g not in groups:
                    report(p, 23, ERROR, f"Group(\"{g}\"): the group is not registered (/secure/tags GroupList)")
        for call in ("Knows", "DoesNotKnow"):
            for word in string_after_call(src.toks, call):
                if word.lower() not in ids_and_keys:
                    report(p, 23, ERROR, f"{call}(\"{word}\") names no key or id of any lore row")
        for word in string_after_call(src.toks, "Home"):
            if not lib.is_path(word):
                report(p, 23, ERROR, f"Home(\"{word}\") does not exist")
    for row in all_rows:
        reach = reach_of(row)
        wide = any(x.startswith(("region:", "world:", "room:", "about:")) for x in reach)
        if row["known"] and wide or not reach:
            continue
        if people and not any(x[len("area:"):] in npc_areas for x in reach if x.startswith("area:")):
            report(row["file"], 23, WARN, f"row '{row['id']}': no person lives in its area(s), so no one would answer it")


def lint_reactions(lib, everything, report):
    """Check 24: a skill with Reaction = true names a wait of its own (Effect("wait", N), N more than 0), and has no Preparation (a warning)."""
    for p in everything:
        if not (p.startswith("/skills/") or p.startswith("/domains/") or p.startswith("/classes/")):
            continue
        src = lib.source(p)
        toks = src.toks
        if not any(is_id(toks[k], "Reaction") and is_op(at(toks, k + 1), "=") and is_id(at(toks, k + 2), "true") for k in range(len(toks))):
            continue
        waits = []
        for k in range(len(toks)):
            if is_id(toks[k], "Effect") and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)) and toks[k + 2][1].raw == "wait" and is_op(at(toks, k + 3), ","):
                waits.append(at(toks, k + 4))
        if not waits or all(w[0] == "num" and float(w[1].rstrip("fFdDmM")) <= 0 for w in waits):
            report(p, 24, ERROR, 'a reaction (Reaction = true) has no wait: add Effect("wait", seconds)')
        for field in ("Preparation",):
            for k in range(len(toks)):
                if is_id(toks[k], field) and is_op(at(toks, k + 1), "=") and at(toks, k + 2)[0] == "num" and float(toks[k + 2][1].rstrip("fFdDmM")) > 0:
                    report(p, 24, WARN, "a reaction resolves at once: its Preparation is not used")


def lint_blow_words(lib, everything, report):
    """Check 25: a skill's own blow wording (BlowWords.Add) is one line for every rung or four lines, and each line has the three views: you|target|room."""
    for p in everything:
        if not (p.startswith("/skills/") or p.startswith("/domains/") or p.startswith("/classes/")):
            continue
        toks = lib.source(p).toks
        lines = []
        for k in range(len(toks)):
            if is_id(toks[k], "BlowWords") and is_op(at(toks, k + 1), ".") and is_id(at(toks, k + 2), "Add") and is_op(at(toks, k + 3), "(") and is_str(at(toks, k + 4)):
                lines.append(toks[k + 4][1].raw)
        if not lines:
            continue
        if len(lines) not in (1, 4):
            report(p, 25, ERROR, f"BlowWords has {len(lines)} lines: give one for every rung or four, one per rung")
        for line in lines:
            if line.count("|") != 2:
                report(p, 25, ERROR, f'BlowWords line "{line[:50]}" does not have three views: "you view|target view|room view"')


def assigned_numbers(toks, field):
    """The numeric literals assigned to `field` in a token stream (Field = 3;): a list of floats. A non-literal right side is left out."""
    found = []
    for k in range(len(toks)):
        if is_id(toks[k], field) and is_op(at(toks, k + 1), "="):
            neg = is_op(at(toks, k + 2), "-")
            tok = at(toks, k + 3 if neg else k + 2)
            if tok[0] == "num":
                found.append((-1 if neg else 1) * float(tok[1].rstrip("fFdDmM")))
    return found


# The percentages on the three resources' maximums and regeneration (docs/BUILDING.md, "Trait hooks").
RESOURCE_PCT_KEYS = tuple(f"{r}_{w}_pct" for r in ("vitality", "endurance", "focus") for w in ("max", "regen"))


def mod_assignments(toks):
    """Mods["key"] = number; in a token stream: a list of (key, value)."""
    found = []
    for k in range(len(toks)):
        if is_id(toks[k], "Mods") and is_op(at(toks, k + 1), "[") and is_str(at(toks, k + 2)) and is_op(at(toks, k + 3), "]") and is_op(at(toks, k + 4), "="):
            neg = is_op(at(toks, k + 5), "-")
            tok = at(toks, k + 6 if neg else k + 5)
            if tok[0] == "num":
                found.append((toks[k + 2][1].raw, (-1 if neg else 1) * float(tok[1].rstrip("fFdDmM"))))
    return found


def effect_numbers(toks, key):
    """The numbers of Effect("key", n) and of RankRow-free declarations in a token stream."""
    found = []
    for k in range(len(toks)):
        if is_id(toks[k], "Effect") and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)) and toks[k + 2][1].raw == key and is_op(at(toks, k + 3), ","):
            tok = at(toks, k + 4)
            if tok[0] == "num":
                found.append(float(tok[1].rstrip("fFdDmM")))
    return found


def lint_forks(lib, everything, report):
    """
    Check 27: a class file's forks (Fork("id", level, "first", "second")). Both sides are skill or trait files in /skills, and are two different ones; the level is a
    whole number from 1 to 100; a fork's id is unique among all the class files; and a side is given by the fork alone: it is not also in Skills.Add, Traits.Add,
    SkillAt or TraitAt of any class (it would be had without the choice).
    """
    seen = {}
    given = set()
    forks = []
    for p in everything:
        if not p.startswith("/classes/"):
            continue
        toks = lib.source(p).toks
        for k in range(len(toks)):
            if is_id(toks[k], "Fork") and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)) and is_op(at(toks, k + 3), ","):
                forks.append((p, k, toks))
            if (is_id(toks[k], "Add") or is_id(toks[k], "SkillAt") or is_id(toks[k], "TraitAt")) and is_op(at(toks, k + 1), "(") and is_str(at(toks, k + 2)):
                given.add(toks[k + 2][1].raw)
    for p, k, toks in forks:
        fid = toks[k + 2][1].raw
        level = at(toks, k + 4)
        if fid in seen:
            report(p, 27, ERROR, f'Fork "{fid}" is also declared in {seen[fid]}: fork ids are unique')
        seen[fid] = p
        if level[0] != "num" or float(level[1]) != int(float(level[1])) or not 1 <= float(level[1]) <= 100:
            report(p, 27, ERROR, f'Fork "{fid}": the level must be a whole number from 1 to 100')
        sides = [toks[j + 0][1].raw for j in (k + 6, k + 8) if is_str(at(toks, j))] if is_op(at(toks, k + 5), ",") and is_op(at(toks, k + 7), ",") else []
        if len(sides) != 2:
            report(p, 27, ERROR, f'Fork "{fid}": give the id, the level and the two sides as plain literals')
            continue
        if sides[0] == sides[1]:
            report(p, 27, ERROR, f'Fork "{fid}": the two sides are the same')
        for side in sides:
            if f"/skills/{side}" not in everything:
                report(p, 27, ERROR, f'Fork "{fid}": there is no /skills/{side}')
            if side in given:
                report(p, 27, ERROR, f'Fork "{fid}": {side} is also given outright (Skills, Traits, SkillAt or TraitAt) so it would be had without the choice')


def lint_skill_data(lib, everything, report):
    """
    Check 26: the numbers of a skill's own data are sane. MaxTargets is a whole number from 1 to 20; AfterMissSeconds from 1 to 60; the opener's cap
    (OpenerCapBase 1 to 200, OpenerCapPerLevel and OpenerCapFloor 0 to 100); a low_share (1 to 99) comes with a low_factor above 0; a skill that uses up an item
    names it for the refusal (a warning); an Element is one of the active element tags; the trait mods glancing (1 to 100), block_stagger (1 to 30) and damage_vs_TAG (TAG a registered tag of a family a rule reads).
    """
    reg = read_registry(lib)
    for p in everything:
        if not p.startswith("/skills/"):
            continue
        toks = lib.source(p).toks
        for n in assigned_numbers(toks, "MaxTargets"):
            if n != int(n) or n < 1 or n > 20:
                report(p, 26, ERROR, f"MaxTargets {n:g} is not a whole number from 1 to 20")
        for n in assigned_numbers(toks, "AfterMissSeconds"):
            if n != int(n) or n < 1 or n > 60:
                report(p, 26, ERROR, f"AfterMissSeconds {n:g} is not a whole number from 1 to 60")
        for field, low, high in (("OpenerCapBase", 1, 200), ("OpenerCapPerLevel", 0, 100), ("OpenerCapFloor", 0, 100)):
            for n in assigned_numbers(toks, field):
                if n != int(n) or n < low or n > high:
                    report(p, 26, ERROR, f"{field} {n:g} is not a whole number from {low} to {high}")
        shares = effect_numbers(toks, "low_share")
        for n in shares:
            if n < 1 or n > 99:
                report(p, 26, ERROR, f'Effect("low_share", {n:g}): a percent from 1 to 99')
        if shares and not any(f > 0 for f in effect_numbers(toks, "low_factor")):
            report(p, 26, ERROR, 'Effect("low_share") with no Effect("low_factor", n) above 0')
        if any(is_id(toks[k], "ConsumesItem") and is_op(at(toks, k + 1), "=") and is_str(at(toks, k + 2)) and toks[k + 2][1].raw != "" for k in range(len(toks))) \
                and not any(is_id(toks[k], "NeedsItemText") and is_op(at(toks, k + 1), "=") and is_str(at(toks, k + 2)) and toks[k + 2][1].raw != "" for k in range(len(toks))):
            report(p, 26, WARN, "ConsumesItem has no NeedsItemText: the refusal cannot name the item")
        for k in range(len(toks)):
            for field in ("Element", "BonusElement"):
                if is_id(toks[k], field) and is_op(at(toks, k + 1), "=") and is_str(at(toks, k + 2)) and reg is not None:
                    word = toks[k + 2][1].raw
                    if word != "" and (word not in reg[0].get("element", (0, 0, 0, []))[3] or not reg[0]["element"][1]):
                        report(p, 26, ERROR, f'{field} "{word}" is not an element a rule reads (the active element tags of /secure/tags: {" ".join(reg[0].get("element", (0, 0, 0, []))[3])})')
            if is_id(toks[k], "BonusTag") and is_op(at(toks, k + 1), "=") and is_str(at(toks, k + 2)) and reg is not None and toks[k + 2][1].raw != "":
                word = toks[k + 2][1].raw
                f = family_of(reg, word)
                if f is None:
                    report(p, 26, ERROR, f'BonusTag "{word}" is not registered in /secure/tags')
                elif not reg[0][f][1]:
                    report(p, 26, ERROR, f'BonusTag "{word}" is reserved: no rule reads it yet')
        for field in ("BonusDamage", "BonusVsAmount"):
            for n in assigned_numbers(toks, field):
                if n != int(n) or not 1 <= n <= 500:
                    report(p, 26, ERROR, f"{field} {n:g} is not a whole number from 1 to 500")
        for key, value in mod_assignments(toks):
            if key == "glancing" and not (1 <= value <= 100):
                report(p, 26, ERROR, f'Mods["glancing"] = {value:g}: a percent from 1 to 100')
            if key == "block_stagger" and not (1 <= value <= 30):
                report(p, 26, ERROR, f'Mods["block_stagger"] = {value:g}: seconds from 1 to 30')
            if key in ("shop_pay_pct", "shop_sell_pct") and not (-50 <= value <= 100):
                report(p, 26, ERROR, f'Mods["{key}"] = {value:g}: a percent from -50 to 100')
            if key in RESOURCE_PCT_KEYS and not (-100 <= value <= 1000):
                report(p, 26, ERROR, f'Mods["{key}"] = {value:g}: a percent from -100 to 1000')
            prefix = next((x for x in ("damage_vs_", "corpse_quality_") if key.startswith(x)), None)
            if prefix and reg is not None:
                tag = key[len(prefix):].replace("_", "-")
                f = family_of(reg, tag)
                if f is None:
                    report(p, 26, ERROR, f'Mods["{key}"]: tag "{tag}" is not registered in /secure/tags')
                elif not reg[0][f][1]:
                    report(p, 26, ERROR, f'Mods["{key}"]: tag "{tag}" is reserved: no rule reads it yet')


def run(root, flt, extra=()):
    """Lint the mudlib at root. extra: more checks, each called as check(lib, everything, report) after the engine's own (a game's lint adds
    its own this way)."""
    lib = Mudlib(root)
    everything = lib.all_paths()
    scoped = [p for p in everything if in_scope(p)]
    problems = []

    def report(path, check, sev, msg):
        problems.append((path, check, sev, msg))

    # Check 5: class names are unique across the whole mudlib.
    by_class = {}
    for p in everything:
        for name in lib.source(p).classes:
            by_class.setdefault(name, []).append(p)
    for name, paths in by_class.items():
        if len(paths) > 1:
            for p in paths:
                others = ", ".join(o for o in paths if o != p)
                report(p, 5, ERROR, f"public class {name} is also declared in {others}")

    people = {}  # (top-level domain, first word of Name, lower case) -> [(display word, path)]

    for p in scoped:
        src = lib.source(p)
        parts = p.split("/")
        is_room = src.inherit == "/std/room"
        is_npc = "npc" in parts[:-1]
        exits = exits_in(src.toks)
        gated = gated_exits_in(src.toks)

        # Check 4: the inherit line.
        if src.inherit is None:
            report(p, 4, ERROR, f"first non-blank line is not '// @inherit /std/<name>': {src.first_line[:60]!r}")
        elif not lib.is_file(src.inherit):
            report(p, 4, ERROR, f"inherits {src.inherit}, which does not exist")

        # Check 1: every exit names an existing file (or a maze's room).
        for direction, dest in exits + gated:
            if not lib.exists(dest):
                report(p, 1, ERROR, f'exit "{direction}" leads to {dest}, which does not exist')

        # Check 2: every exit has a way back (a warning: one-way exits are sometimes deliberate).
        for direction, dest in exits + gated:
            if lib.exists(dest):
                back = [d for _, d in lib.exits_of(dest)]
                if p not in back:
                    report(p, 2, WARN, f'exit "{direction}" to {dest} has no exit back to {p}')

        # Check 14: a door is declared on both sides (docs/BUILDING.md, "A room with a door"): the room it leads to must declare a door on an exit that leads back.
        exit_map = dict(hidden_exits_in(src.toks))
        exit_map.update(exits)  # a door may be on a hidden exit (a secret door, docs/specs/search.md section 5.4)
        for direction in doors_in(src.toks):
            dest = exit_map.get(direction)
            if dest is None:
                report(p, 14, ERROR, f'AddDoor("{direction}") but the room has no exit "{direction}" (set Exits first)')
            elif lib.is_file(dest):
                other = lib.source(dest)
                back = dict(hidden_exits_in(other.toks))
                back.update(exits_in(other.toks))
                if not any(back.get(d) == p for d in doors_in(other.toks)):
                    report(p, 14, ERROR, f'door "{direction}" to {dest}: that room declares no door on an exit back to {p}')


        # Check 15: hidden things (docs/specs/search.md section 11), for a room's own HideExit, HideItem, HideNode and HideClue and for the hidden finds it spawns.
        if is_room:
            lint_hidden(lib, p, src, exits, report)

        # Checks 3, 7 and 8 and 9 look at every string literal in the file.
        strings = [t[1] for t in src.toks if t[0] == "str"]
        for lit in strings:
            # Check 3: path strings name something that exists.
            if not lit.interp and lit.raw.startswith(PATH_PREFIXES) and not lib.is_path(lit.raw) and lib.cell_of(lit.raw) is None:
                report(p, 3, ERROR, f"string names {lit.raw}, which does not exist")
            # Check 7: colour tags are documented and closed.
            for msg in tag_problems(lit_view(lit)):
                report(p, 7, ERROR, msg)
            # Check 8: no prompt text.
            if "> " in lit.raw:
                report(p, 8, ERROR, f'string contains "> " (prompt text): {lit.raw[:60]!r}')
            # Check 9: forbidden names.
            for name in FORBIDDEN_NAMES:
                if re.search(r"\b" + re.escape(name), lit.raw, re.IGNORECASE):
                    report(p, 9, ERROR, f'string contains the forbidden name "{name}"')

        # Check 7 (continued): no tags at all in Name, ShortDesc or Ids.Add.
        for field in ("Name", "ShortDesc"):
            for lits, _ok in assignments(src.toks, field):
                for lit in lits:
                    for content in brace_tokens(lit_view(lit)):
                        if content == CLOSE_TAG or content in TAGS:
                            report(p, 7, ERROR, f"tag {{{content}}} inside {field}")
        for lit in ids_adds(src.toks):
            if lit is None:
                continue
            for content in brace_tokens(lit_view(lit)):
                if content == CLOSE_TAG or content in TAGS:
                    report(p, 7, ERROR, f"tag {{{content}}} inside an Ids.Add")

        # Check 13: shop stock names an existing file and a positive price.
        for call, path, price in stock_calls(src.toks):
            if path is not None and not lib.is_file(path.raw):
                report(p, 13, ERROR, f"{call} names {path.raw}, which does not exist")
            value = parse_price(price)
            if value is None or value <= 0:
                report(p, 13, ERROR, f"{call} price {price!r} is not a positive number")

        # Check 19: HidesFromWho (docs/specs/who-and-visibility.md section 5) belongs to armour and is `true` or `false`.
        for m in re.finditer(r"\bHidesFromWho\s*(=|=>)\s*([^;]*);", src.text):
            if src.inherit != "/std/armor":
                report(p, 17, ERROR, "HidesFromWho is set on something that does not inherit /std/armor")
            if m.group(2).strip() not in ("true", "false"):
                report(p, 17, ERROR, f"HidesFromWho is {m.group(2).strip()!r}, not true or false")

        if is_room:
            short_ok = bool(assignments(src.toks, "ShortDesc"))
            long_found = assignments(src.toks, "LongDesc")
            # Check 10: rooms have the basics.
            if not short_ok:
                report(p, 10, ERROR, "room has no ShortDesc")
            if not long_found:
                report(p, 10, ERROR, "room has no LongDesc")
            if not exits:
                report(p, 10, ERROR, "room has no exit")
            details = detail_keys(src.toks)
            if not details:
                report(p, 10, WARN, "room has no AddDetail")

            # Check 12: each detail's keys appear in the description.
            if long_found and all(ok for _, ok in long_found):
                long_text = "".join(lit.raw for lits, _ in long_found for lit in lits).lower()
                for raw_keys in details:
                    keys = [k.strip().lower() for k in raw_keys.split(",") if k.strip()]
                    if keys and not any(k in long_text for k in keys):
                        report(p, 12, WARN, f'AddDetail "{raw_keys}" matches no word in LongDesc')

            # Check 16: light (docs/specs/light.md, section 16): Light is an integer from -3 to 1; a dark room (below 0) has a DarkDesc; a wet room
            # is not lit by a wall light in reach (a warning); a room with a shopkeeper is not below 1 (a warning).
            m = re.search(r"\bLight\s*=\s*(-?\d+|LightLit|LightDim|LightDark|LightBlack)\s*;", src.text)
            if m:
                word = m.group(1)
                light = {"LightLit": 1, "LightDim": 0, "LightDark": -1, "LightBlack": -2}.get(word)
                if light is None:
                    light = int(word)
                if light < -3 or light > 1:
                    report(p, 16, ERROR, f"Light {light} is not an integer from -3 to 1")
                if light < 0 and not re.search(r"\bDarkDesc\s*=", src.text):
                    report(p, 16, ERROR, "a dark room (Light below 0) has no DarkDesc")
                spawned = spawn_paths(src.toks)
                if light < 1 and any(lib.is_file(sp) and "AddStock(" in lib.source(sp).text for sp in spawned):
                    report(p, 16, WARN, "a room with a shopkeeper is below Light 1")
                if re.search(r"\bWet\s*=\s*true", src.text) and any(lib.is_file(sp) and lib.source(sp).inherit in ("/std/wall_light",) for sp in spawned):
                    report(p, 16, WARN, "a wet room has an unquenchable lamp in reach")
            elif re.search(r"\bLight\s*=", src.text):
                report(p, 16, ERROR, "Light is not an integer from -3 to 1 (use a number or LightLit, LightDim, LightDark, LightBlack)")

        if is_npc:
            # Check 11: people have the basics.
            for field in ("Name", "ShortDesc", "LongDesc"):
                if not assignments(src.toks, field):
                    report(p, 11, ERROR, f"person has no {field}")
            if not ids_adds(src.toks):
                report(p, 11, ERROR, "person has no Ids.Add")

            # Check 6 input: the first word of Name.
            if TOP_DOMAINS_FOR_PEOPLE is None or parts[2] in TOP_DOMAINS_FOR_PEOPLE:
                names = assignments(src.toks, "Name")
                if names and names[0][0]:
                    words = names[0][0][0].raw.split()
                    if words:
                        key = (parts[2], words[0].lower())
                        people.setdefault(key, []).append((words[0], p))

    # Check 6: no two people in the same top-level domain share a first name (a warning).
    for (_domain, _word), entries in people.items():
        if len(entries) > 1:
            for word, p in entries:
                others = ", ".join(o for _, o in entries if o != p)
                report(p, 6, WARN, f'first name "{word}" is also used by {others}')

    # Checks 17 and 18: tags, and what names and descriptions say about weapons (they read the registry's text; a mudlib without one skips them).
    lint_tags(lib, everything, report)
    lint_words(lib, everything, report)
    lint_generators(lib, everything, report)
    lint_mazes(lib, [p for p in everything if in_scope(p)], report)
    lint_lore(lib, everything, report)
    lint_reactions(lib, everything, report)
    lint_blow_words(lib, everything, report)
    lint_skill_data(lib, everything, report)
    lint_forks(lib, everything, report)
    # A game's own checks (check 20, the hidden classes, is Hollowmere's: its tests/lint_game.py).
    for more in extra:
        more(lib, everything, report)

    shown = [r for r in problems if flt in r[0]]
    shown.sort(key=lambda r: (r[0], r[1], r[3]))
    for path, _check, sev, msg in shown:
        print(f"{sev} {path}: {msg}")
    errors = sum(1 for r in shown if r[2] == ERROR)
    warnings = sum(1 for r in shown if r[2] == WARN)
    print(f"{errors} error(s), {warnings} warning(s)")
    return 1 if errors else 0


def main(argv=None, extra=()):
    ap = argparse.ArgumentParser(description="Lint the area files under mudlib/domains without running the game.")
    ap.add_argument("filter", nargs="?", default="",
                    help="only report files whose mudlib path contains this text")
    ap.add_argument("--mudlib", default=DEFAULT_MUDLIB,
                    help="the mudlib directory to lint (default: this repository's mudlib)")
    args = ap.parse_args(argv)
    return run(os.path.abspath(args.mudlib), args.filter, extra)


if __name__ == "__main__":
    sys.exit(main())

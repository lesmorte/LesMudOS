#!/usr/bin/env python3
"""The engine's shared test helpers beside smoke_test (the client): starting a driver, reading a client quietly, test rooms, a GMCP client and
the control rule's numbers. Engine suites import this; a game's own suites may too (docs/GAMES.md, "Tests").

Taken from the game's suites when the repository was split (area_test, rank_test, gmcp_test, balance_sim), so that the engine's suites need
none of the game's files.
"""
import json
import os
import re
import socket
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402

ROOT = h.ROOT
SECRET = h.SECRET



# ---- from area_test ----

def room(cls, short, exits, body="", safe=False, reset=6):
    exit_lines = "".join(f'        Exits["{d}"] = "{p}";\n' for d, p in exits.items())
    return f'''// @inherit /std/room
public class {cls} : Room
{{
    public override void Create()
    {{
        ResetSeconds = {reset};
        ShortDesc = "{short}";
        LongDesc = "A room made for the area test.";
        Safe = {str(safe).lower()};
{exit_lines}{body}    }}
}}
'''


def number(pattern, text, default=None):
    m = re.search(pattern, text)
    return int(m.group(1)) if m else default


def score_of(c):
    text = c.command("score")
    return {
        "level": number(r"Level (\d+)", text),
        "xp": number(r"Experience (\d+)", text),
        "hp": number(r"Vitality\s+(\d+)/", text),
        "max": number(r"Vitality\s+\d+/(\d+)", text),
        "gold": number(r"Gold (\d+)", text),
        "text": text,
    }


def quiet(c, seconds):
    """Read whatever arrives for `seconds`."""
    end = time.time() + seconds
    data = ""
    while time.time() < end:
        try:
            chunk = c.sock.recv(65536)
            if not chunk:
                break
            data += c.rx(chunk)
        except socket.timeout:
            pass
    return data


def drain(c, seconds=0.7):
    """Discard what is pending, until nothing has arrived for `seconds`."""
    c.pending = ""
    while True:
        if not quiet(c, seconds):
            return


def fight_until(c, marker, timeout=90, heal_with=None):
    """Read until `marker` appears. With heal_with (a wizard), keep that character at full health."""
    end = time.time() + timeout
    data = ""
    last_heal = 0
    while time.time() < end and marker not in data:
        data += quiet(c, 0.5)
        if heal_with is not None and time.time() - last_heal > 1.4:
            last_heal = time.time()
            c.send("restore")
    return data


def start_driver(work, mudlib):
    log = open(os.path.join(work, "driver.log"), "a")
    dll = os.path.join(ROOT, "src", "LesMudOS.Driver", "bin", "Debug", "net10.0", "LesMudOS.Driver.dll")
    proc = subprocess.Popen(
        ["dotnet", dll, "--mudlib", mudlib, "--save", os.path.join(work, "save"), "--port", str(h.PORT)],
        stdout=log, stderr=subprocess.STDOUT, env={**os.environ, "LESMUDOS_ADMIN_SECRET": SECRET})
    for _ in range(200):  # 40 s: the driver boots in about 14 s, more on a busy machine
        try:
            socket.create_connection(("127.0.0.1", h.PORT), timeout=0.3).close()
            break
        except OSError:
            time.sleep(0.2)
    return proc, log


# ---- from rank_test (its room is rank_room here) ----

def rank_room(cls, short, exits, body="", extra=""):
    ex = "".join(f'        Exits["{d}"] = "{p}";\n' for d, p in exits.items())
    return f"""// @inherit /std/room
public class {cls} : Room
{{
    public override void Create()
    {{
        ShortDesc = "{short}";
        LongDesc = "A room made for the rank test.";
        ResetSeconds = 3000;
{ex}{body}    }}
{extra}}}
"""


HALL_INIT = """    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who != null && Interactive(who) && Present("probe", who) == null) MoveObject(CloneObject("/domains/ranktest/probe"), who);
    }
"""


# ---- the control rule's numbers, from balance_sim ----

CONTROL = {"save_min": 5, "save_max": 90, "level_pts": 10, "elite_pts": 15, "rank_authority": 4, "window": 60, "flood": 4, "max_repeat": 2}


def creature_resistance(level):
    """The resistance of a creature of the attribute template (4 + level / 2 each): 2% a point above 5 of two attributes."""
    return 2 * 2 * max(0, 4 + level // 2 - 5)


def control_authority(insight, resolve, rank):
    """The caster's Authority: the better of Insight and Resolve, a point for each above 5, plus 4 for each rank above I."""
    return max(max(0, insight - 5), max(0, resolve - 5)) + CONTROL["rank_authority"] * max(0, rank - 1)


def control_save_chance(resistance, level_above, elite, authority):
    """The save chance in percent, 5 to 90."""
    c = resistance + CONTROL["level_pts"] * max(0, level_above) + (CONTROL["elite_pts"] if elite else 0) - authority
    return max(CONTROL["save_min"], min(CONTROL["save_max"], c))


def control_strength(boss, repeat_steps, made, made_save_steps=1):
    """0 (None), 1 (Half) or 2 (Full)."""
    return max(0, 2 - (1 if boss else 0) - max(0, min(CONTROL["max_repeat"], repeat_steps)) - (max(0, min(2, made_save_steps)) if made else 0))


def control_half_seconds(seconds):
    """Half means half the time, rounded up to a whole second, at least 1."""
    return max(1, (max(0, seconds) + 1) // 2)


def control_uptime(term, boss=False):
    """The share of the time a control effect of `term` seconds (Full) is on a target that never makes its save, when it is cast again the moment it
    ends or can be (decision 14): the repeat steps, the half time, and the window of 60 seconds from the last application that took hold."""
    t, up, count, last, cycle_start = 0.0, 0.0, 0, None, None
    horizon = 60 * 60 * 10
    while t < horizon:
        if last is not None and t - last >= CONTROL["window"]:
            count = 0
        steps = min(CONTROL["max_repeat"], count) if last is not None and t - last < CONTROL["window"] else 0
        s = control_strength(boss, steps, False)
        if s == 0:
            t += 1.0
            continue
        seconds = term if s == 2 else control_half_seconds(term)
        up += seconds
        count += 1
        last = t
        t += seconds
    return up / t


# ---- a GMCP client, from gmcp_test ----

IAC, SB, SE, WILL, WONT, DO, DONT = 255, 250, 240, 251, 252, 253, 254


GMCP = 201


def message(package, payload=None):
    """One GMCP message as a client sends it: IAC SB 201 package SP json IAC SE, every 255 doubled."""
    body = package.encode() + (b" " + payload if isinstance(payload, bytes) else (b" " + json.dumps(payload).encode() if payload is not None else b""))
    return bytes([IAC, SB, GMCP]) + body.replace(b"\xff", b"\xff\xff") + bytes([IAC, SE])


def split_gmcp(data):
    """Take a byte stream apart: (the bytes that are not GMCP, [(package, parsed json or raw)], bytes left over, offers seen).
    The server's offer (IAC WILL 201) and every IAC SB 201 ... IAC SE message are removed; all other bytes are kept as they were."""
    out = bytearray()
    frames = []
    offers = 0
    i, n = 0, len(data)
    while i < n:
        b = data[i]
        if b != IAC:
            out.append(b)
            i += 1
            continue
        if i + 1 >= n:
            return bytes(out), frames, data[i:], offers
        c = data[i + 1]
        if c == IAC:
            out += b"\xff\xff"
            i += 2
        elif c in (WILL, WONT, DO, DONT):
            if i + 2 >= n:
                return bytes(out), frames, data[i:], offers
            if c == WILL and data[i + 2] == GMCP:
                offers += 1
            else:
                out += data[i:i + 3]
            i += 3
        elif c == SB:
            j = i + 2
            body = bytearray()
            done = False
            while j < n:
                if data[j] == IAC:
                    if j + 1 >= n:
                        break
                    if data[j + 1] == IAC:
                        body.append(IAC)
                        j += 2
                        continue
                    if data[j + 1] == SE:
                        done = True
                        j += 2
                        break
                body.append(data[j])
                j += 1
            if not done:
                return bytes(out), frames, data[i:], offers
            if body and body[0] == GMCP:
                name, _, rest = bytes(body[1:]).partition(b" ")
                try:
                    value = json.loads(rest.decode("utf-8")) if rest else None
                except ValueError:
                    value = rest
                frames.append((name.decode(), value))
            else:
                out += data[i:j]
            i = j
        else:
            out += data[i:i + 2]
            i += 2
    return bytes(out), frames, b"", offers


class GClient(h.Client):
    """The shared test client, taught telnet option 201. answer: "do" (a GMCP client), "dont" (a client without GMCP, like the shared
    one) or None (never answers the offer). supports: what a GMCP client lists in Core.Supports.Set at once (None sends none)."""

    def __init__(self, name, answer="do", supports=("Char 1", "Room 1", "Comm.Channel 1"), **kw):
        self.answer = answer
        self.supports = supports
        self.frames = []          # (package, value), in the order they arrived
        self.stream = b""         # every byte received
        self.clean = b""          # the same without the offer and the GMCP messages
        self.offers = 0
        self._g = b""
        super().__init__(name, **kw)

    def rx(self, chunk):
        self.stream += chunk
        data = self._g + chunk
        text, frames, self._g, offers = split_gmcp(data)
        self.clean += text
        self.frames.extend(frames)
        for _ in range(offers):
            self.offers += 1
            try:
                if self.answer == "do":
                    self.sock.sendall(bytes([IAC, DO, GMCP]))
                    self.sock.sendall(message("Core.Hello", {"client": "gmcp_test", "version": "1"}))
                    if self.supports is not None:
                        self.sock.sendall(message("Core.Supports.Set", list(self.supports)))
                elif self.answer == "dont":
                    self.sock.sendall(bytes([IAC, DONT, GMCP]))
            except OSError:
                pass
        return super().rx(text)

    # ---- frames ----
    def mark(self):
        return len(self.frames)

    def of(self, package, since=0):
        return [v for p, v in self.frames[since:] if p == package]

    def pump(self, seconds=0.3):
        """Take in whatever arrives for a while; the text is dropped, the GMCP messages are kept."""
        end = time.time() + seconds
        while time.time() < end:
            try:
                chunk = self.sock.recv(65536)
            except socket.timeout:
                continue
            except OSError:
                return
            if not chunk:
                return
            self.rx(chunk)

    def wait(self, package, predicate=lambda v: True, since=0, timeout=5.0):
        """The first message of the package after `since` for which the predicate holds, waiting for it; None if it never comes."""
        end = time.time() + timeout
        while True:
            for p, v in self.frames[since:]:
                if p == package and predicate(v):
                    return v
            if time.time() > end:
                return None
            self.pump(0.1)

    def quiet(self, package, since=0, seconds=0.8):
        """No message of this package arrives within a while."""
        self.pump(seconds)
        return not self.of(package, since)

    def room(self, since=0, **fields):
        return self.wait("Room.Info", lambda v: all(v.get(k) == x for k, x in fields.items()), since)

    def raw_send(self, data):
        self.sock.sendall(data)

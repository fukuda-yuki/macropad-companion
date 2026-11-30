#!/usr/bin/env python3
"""Turn VIA layout files (.layout.json, keycode names) into numbers for via-pad.ps1, and back.

Commands:
  compare LAYOUT DUMP        Check that every key and knob of the pad (DUMP, from "via-pad.ps1 dump")
                             equals the layout file. Exit code 1 when something differs.
  names DUMP                 Print the pad's keys and knobs with VIA's names.
  plan LAYOUT DUMP -o PLAN   Write a plan for "via-pad.ps1 apply": every key and knob of the layout,
                             as numbers for the pad's VIA protocol (read from DUMP).

Keycode numbers depend on the VIA protocol: protocol 11 and later use the numbers of QMK 0.19 and later
(TO(n) = 0x5200+n, MACRO(n) = 0x7700+n, mouse keys from 0xCD; checked on the KB16-01, protocol 11).
Earlier protocols use the old numbers.
Macros are not handled: via-pad.ps1 only reads them, as raw bytes.
"""
from __future__ import annotations

import argparse
import json
import re
import sys

# --- Basic keycodes (HID usages), the same in every protocol -----------------------------------
BASIC: dict[str, int] = {"KC_NO": 0x00, "KC_TRNS": 0x01}
for i, ch in enumerate("ABCDEFGHIJKLMNOPQRSTUVWXYZ"):
    BASIC[f"KC_{ch}"] = 0x04 + i
for i, ch in enumerate("1234567890"):
    BASIC[f"KC_{ch}"] = 0x1E + i
for i, name in enumerate(["ENT", "ESC", "BSPC", "TAB", "SPC", "MINS", "EQL", "LBRC", "RBRC", "BSLS", "NUHS",
                          "SCLN", "QUOT", "GRV", "COMM", "DOT", "SLSH", "CAPS"]):
    BASIC[f"KC_{name}"] = 0x28 + i
for i in range(12):
    BASIC[f"KC_F{i + 1}"] = 0x3A + i
for i, name in enumerate(["PSCR", "SCRL", "PAUS", "INS", "HOME", "PGUP", "DEL", "END", "PGDN", "RGHT", "LEFT",
                          "DOWN", "UP", "NUM", "PSLS", "PAST", "PMNS", "PPLS", "PENT", "P1", "P2", "P3", "P4",
                          "P5", "P6", "P7", "P8", "P9", "P0", "PDOT", "NUBS", "APP"]):
    BASIC[f"KC_{name}"] = 0x46 + i
for i in range(12):
    BASIC[f"KC_F{i + 13}"] = 0x68 + i
for i, name in enumerate(["LCTL", "LSFT", "LALT", "LGUI", "RCTL", "RSFT", "RALT", "RGUI"]):
    BASIC[f"KC_{name}"] = 0xE0 + i
for i, name in enumerate(["PWR", "SLEP", "WAKE", "MUTE", "VOLU", "VOLD", "MNXT", "MPRV", "MSTP", "MPLY", "MSEL",
                          "EJCT", "MAIL", "CALC", "MYCM", "WSCH", "WHOM", "WBAK", "WFWD", "WSTP", "WREF", "WFAV",
                          "MFFD", "MRWD", "BRIU", "BRID"]):
    BASIC[f"KC_{name}"] = 0xA5 + i

# Mouse keys, in order. QMK 0.19 added buttons 6 to 8 before the wheel; the old numbers have only 5 buttons.
MOUSE_NAMES_OLD = ["KC_MS_UP", "KC_MS_DOWN", "KC_MS_LEFT", "KC_MS_RIGHT"] + [f"KC_MS_BTN{i}" for i in range(1, 6)] + \
    ["KC_MS_WH_UP", "KC_MS_WH_DOWN", "KC_MS_WH_LEFT", "KC_MS_WH_RIGHT", "KC_MS_ACCEL0", "KC_MS_ACCEL1", "KC_MS_ACCEL2"]
MOUSE_NAMES_NEW = ["KC_MS_UP", "KC_MS_DOWN", "KC_MS_LEFT", "KC_MS_RIGHT"] + [f"KC_MS_BTN{i}" for i in range(1, 9)] + \
    ["KC_MS_WH_UP", "KC_MS_WH_DOWN", "KC_MS_WH_LEFT", "KC_MS_WH_RIGHT", "KC_MS_ACCEL0", "KC_MS_ACCEL1", "KC_MS_ACCEL2"]
ALIASES = {"KC_TRANSPARENT": "KC_TRNS", "KC_ENTER": "KC_ENT", "KC_ESCAPE": "KC_ESC", "KC_SPACE": "KC_SPC",
           "KC_RIGHT": "KC_RGHT", "KC_WH_U": "KC_MS_WH_UP", "KC_WH_D": "KC_MS_WH_DOWN",
           "KC_WH_L": "KC_MS_WH_LEFT", "KC_WH_R": "KC_MS_WH_RIGHT", "KC_MS_U": "KC_MS_UP", "KC_MS_D": "KC_MS_DOWN",
           "KC_MS_L": "KC_MS_LEFT", "KC_MS_R": "KC_MS_RIGHT", "KC_BTN1": "KC_MS_BTN1", "KC_BTN2": "KC_MS_BTN2",
           "KC_BTN3": "KC_MS_BTN3", "KC_AUDIO_MUTE": "KC_MUTE", "KC_AUDIO_VOL_UP": "KC_VOLU",
           "KC_AUDIO_VOL_DOWN": "KC_VOLD", "XXXXXXX": "KC_NO", "_______": "KC_TRNS"}

MODS = {"C": 0x01, "S": 0x02, "A": 0x04, "G": 0x08, "LCTL": 0x01, "LSFT": 0x02, "LALT": 0x04, "LGUI": 0x08,
        "RCTL": 0x11, "RSFT": 0x12, "RALT": 0x14, "RGUI": 0x18, "C_S": 0x03, "LCA": 0x05, "LSA": 0x06, "MEH": 0x07,
        "LCG": 0x09, "SGUI": 0x0A, "LAG": 0x0C, "LCAG": 0x0D, "HYPR": 0x0F}


class Table:
    def __init__(self, protocol: int):
        self.protocol = protocol
        new = protocol >= 11
        if protocol != 11:
            print(f"Warning: only VIA protocol 11 was checked on a pad; the numbers for protocol {protocol} are not.",
                  file=sys.stderr)
        self.mouse_base = 0xCD if new else 0xF0
        self.to_base = 0x5200 if new else 0x5010
        # Protocol 11 (KB16-01): VIA's MACRO(n) is 0x7702 + n on the pad, seen on 3 keys (MACRO(11) to MACRO(13)).
        self.macro_base = 0x7702 if protocol == 11 else 0x7700 if new else 0x5F12
        self.names = dict(BASIC)
        for i, name in enumerate(MOUSE_NAMES_NEW if new else MOUSE_NAMES_OLD):
            self.names[name] = self.mouse_base + i
        self.by_code = {v: k for k, v in self.names.items()}

    def encode(self, name: str) -> int:
        name = name.strip()
        name = ALIASES.get(name, name)
        if name in self.names:
            return self.names[name]
        m = re.fullmatch(r"(\w+)\((.*)\)", name)
        if m:
            fn, arg = m.group(1), m.group(2)
            if fn in MODS:
                inner = self.encode(arg)
                mods = MODS[fn]
                # Right-hand mods carry the 0x10 flag for the whole group; QMK cannot mix left and right.
                return inner | ((mods & 0x1F) << 8) if inner < 0x2000 else _fail(name)
            if fn == "TO":
                return self.to_base + int(arg)
            if fn == "MACRO":
                return self.macro_base + int(arg)
        m = re.fullmatch(r"M(\d+)", name)
        if m:
            return self.macro_base + int(m.group(1))
        if re.fullmatch(r"0x[0-9a-fA-F]{1,4}", name):
            return int(name, 16)
        return _fail(name)

    def decode(self, code: int) -> str:
        if code in self.by_code:
            return self.by_code[code]
        if 0x0100 <= code < 0x2000:
            mods, inner = code >> 8, self.decode(code & 0xFF)
            right = mods & 0x10
            out = inner
            for bit, (left_name, right_name) in [(0x08, ("G", "RGUI")), (0x04, ("A", "RALT")),
                                                 (0x02, ("S", "RSFT")), (0x01, ("C", "RCTL"))]:
                if mods & bit:
                    out = f"{right_name if right else left_name}({out})"
            return out
        if self.to_base <= code < self.to_base + 32:
            return f"TO({code - self.to_base})"
        if self.macro_base <= code < self.macro_base + 32:
            return f"MACRO({code - self.macro_base})"
        return f"0x{code:04X}"


def _fail(name: str) -> int:
    raise SystemExit(f"Unknown keycode name: {name}")


def load(path: str) -> dict:
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def check_device(layout: dict, dump: dict) -> None:
    if layout.get("vendorProductId") != dump.get("vendorProductId"):
        raise SystemExit("The layout file is for another device.")


def compare(layout: dict, dump: dict) -> list[str]:
    check_device(layout, dump)
    t = Table(dump["protocol"])
    cols = dump["cols"]
    diffs = []
    for layer, keys in enumerate(layout["layers"]):
        for i, name in enumerate(keys):
            want, got = t.encode(name), dump["keymap"][layer][i]
            if want != got:
                diffs.append(f"key L{layer} R{i // cols + 1}C{i % cols + 1}: layout {name} (0x{want:04X}), pad {t.decode(got)} (0x{got:04X})")
    for enc, layers in enumerate(layout.get("encoders", [])):
        for layer, pair in enumerate(layers):
            for cw, name in enumerate(pair):
                want, got = t.encode(name), dump["encoders"][enc][layer][cw]
                if want != got:
                    side = "right" if cw else "left"
                    diffs.append(f"knob {enc} L{layer} {side}: layout {name} (0x{want:04X}), pad {t.decode(got)} (0x{got:04X})")
    return diffs


def names(dump: dict) -> dict:
    t = Table(dump["protocol"])
    return {"vendorProductId": dump["vendorProductId"], "protocol": dump["protocol"],
            "layers": [[t.decode(c) for c in layer] for layer in dump["keymap"]],
            "encoders": [[[t.decode(c) for c in pair] for pair in layers] for layers in dump["encoders"]]}


def plan(layout: dict, dump: dict) -> dict:
    check_device(layout, dump)
    t = Table(dump["protocol"])
    cols = dump["cols"]
    keys = [{"layer": layer, "row": i // cols, "col": i % cols, "code": t.encode(name)}
            for layer, row in enumerate(layout["layers"]) for i, name in enumerate(row)]
    encoders = [{"layer": layer, "encoder": enc, "clockwise": cw, "code": t.encode(name)}
                for enc, layers in enumerate(layout.get("encoders", []))
                for layer, pair in enumerate(layers) for cw, name in enumerate(pair)]
    return {"vendorProductId": dump["vendorProductId"], "protocol": dump["protocol"], "keys": keys, "encoders": encoders}


def main(argv: list[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    c = sub.add_parser("compare"); c.add_argument("layout"); c.add_argument("dump")
    n = sub.add_parser("names"); n.add_argument("dump")
    p = sub.add_parser("plan"); p.add_argument("layout"); p.add_argument("dump"); p.add_argument("-o", "--out", required=True)
    a = ap.parse_args(argv)
    if a.cmd == "compare":
        diffs = compare(load(a.layout), load(a.dump))
        print("\n".join(diffs) if diffs else "All keys and knobs match.")
        return 1 if diffs else 0
    if a.cmd == "names":
        print(json.dumps(names(load(a.dump)), ensure_ascii=False, indent=1))
        return 0
    result = plan(load(a.layout), load(a.dump))
    with open(a.out, "w", encoding="utf-8") as f:
        json.dump(result, f, indent=1)
    print(f"Wrote {a.out}: {len(result['keys'])} keys, {len(result['encoders'])} knob directions.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

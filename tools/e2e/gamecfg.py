"""The mod's Testing.Seed setting, which record.py stores in a recording and replay.py checks."""
import os
import re

GAME_DIR = os.environ.get("DRESSMAKER_DIR", r"C:\Program Files (x86)\Steam\steamapps\common\Dressmaker")
CFG = os.path.join(GAME_DIR, "BepInEx", "config", "dressmaker.multiplayer.cfg")


def test_seed():
    """Testing.Seed from the mod's config (0 when unset). The game reads it at launch."""
    try:
        text = open(CFG, encoding="utf-8-sig").read()
    except OSError:
        return 0
    section = re.search(r"^\[Testing\]\s*$(.*?)(?=^\[|\Z)", text, re.M | re.S)
    m = section and re.search(r"^\s*Seed\s*=\s*(-?\d+)", section.group(1), re.M)
    return int(m.group(1)) if m else 0

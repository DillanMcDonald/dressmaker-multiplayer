"""Replay a recording made by record.py on the Dressmaker window.

    python tools/e2e/replay.py tools/e2e/recordings/full-dress.jsonl [--from 12.5] [--to 300] [--max-gap 3]

Input is only sent while the game window is in front: if it isn't, replay waits (and says so)
instead of clicking whatever else is on screen. The game window's client size must match the
recording's. Idle gaps longer than --max-gap seconds are shortened to it (0 = keep real timing).
Stop early by creating <recording>.stop-replay.
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import sys
import time

from pynput import keyboard, mouse

import gamecfg

user32 = ctypes.windll.user32
user32.SetProcessDPIAware()


def game_window():
    return user32.FindWindowW(None, "Dressmaker")


def move_to(x, y):
    """Move the pointer as real mouse input. SetCursorPos (pynput's position setter) only teleports
    the cursor; Unity's Input System never sees a move, so drags such as the shop's metre slider fail."""
    vx, vy = user32.GetSystemMetrics(76), user32.GetSystemMetrics(77)  # virtual desktop origin
    vw, vh = user32.GetSystemMetrics(78), user32.GetSystemMetrics(79)  # and size
    nx = round((x - vx) * 65535 / max(1, vw - 1))
    ny = round((y - vy) * 65535 / max(1, vh - 1))
    user32.mouse_event(0x0001 | 0x8000 | 0x4000, nx, ny, 0, None)  # MOVE | ABSOLUTE | VIRTUALDESK


def bring_to_front(hwnd):
    """Put the game back in front. An Alt tap lifts Windows' foreground lock for this process."""
    user32.keybd_event(0x12, 0, 0, 0)
    user32.keybd_event(0x12, 0, 2, 0)
    user32.ShowWindow(hwnd, 9)  # SW_RESTORE, in case it was minimised
    user32.SetForegroundWindow(hwnd)


def client_rect(hwnd):
    r = wt.RECT()
    user32.GetClientRect(hwnd, ctypes.byref(r))
    pt = wt.POINT(0, 0)
    user32.ClientToScreen(hwnd, ctypes.byref(pt))
    return pt.x, pt.y, r.right - r.left, r.bottom - r.top


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("recording")
    ap.add_argument("--from", dest="start", type=float, default=0.0, help="start at this recording time (s)")
    ap.add_argument("--to", dest="end", type=float, default=float("inf"), help="stop at this recording time (s)")
    ap.add_argument("--max-gap", type=float, default=0.0, help="shorten idle gaps to this many seconds")
    ap.add_argument("--speed", type=float, default=1.0)
    args = ap.parse_args()
    stop_file = args.recording + ".stop-replay"
    if os.path.exists(stop_file):
        os.remove(stop_file)

    lines = [json.loads(l) for l in open(args.recording, encoding="utf-8") if l.strip()]
    header, events = lines[0], [e for e in lines[1:] if args.start <= e["t"] <= args.end]
    hwnd = game_window()
    if not hwnd:
        sys.exit("Dressmaker window not found.")
    _, _, w, h = client_rect(hwnd)
    if header.get("seed", 0) != gamecfg.test_seed():
        sys.exit(f"The recording was made with Testing.Seed = {header.get('seed', 0)}, but the mod's config has "
                 f"{gamecfg.test_seed()}. Set it to match and restart the game.")
    if [w, h] != header["client"]:
        sys.exit(f"Game window is {w}x{h} but the recording was made at {header['client'][0]}x{header['client'][1]}.")

    ms, kb = mouse.Controller(), keyboard.Controller()
    held_buttons, held_keys = set(), set()

    def wait_front():
        """Wait until the game is in front; returns the seconds waited, or None if stopped."""
        warned, began = False, time.perf_counter()
        while user32.GetForegroundWindow() != hwnd:
            if not warned:
                print("Paused: the game window isn't in front.", flush=True)
                warned = True
            if os.path.exists(stop_file):
                return None
            if time.perf_counter() - began > 2:
                bring_to_front(hwnd)
            time.sleep(0.5)
        if warned:
            print("Resumed.", flush=True)
        return time.perf_counter() - began

    def to_screen(x, y):
        cx, cy, _, _ = client_rect(hwnd)
        return cx + x, cy + y

    clock = 0.0          # replay time on the recording's (gap-shortened) timeline
    prev_t = events[0]["t"] if events else 0.0
    t0 = time.perf_counter()
    try:
        for i, e in enumerate(events):
            gap = e["t"] - prev_t
            prev_t = e["t"]
            if args.max_gap > 0:
                gap = min(gap, args.max_gap)
            clock += gap / args.speed
            delay = clock - (time.perf_counter() - t0)
            if delay > 0:
                time.sleep(delay)
            if os.path.exists(stop_file):
                print("Stopped by stop file.", flush=True)
                break
            waited = wait_front()
            if waited is None:
                break
            t0 += waited  # a pause shifts the rest of the run; don't rush to catch up
            kind = e["e"]
            if kind in ("down", "up", "scroll") and not (0 <= e["x"] < w and 0 <= e["y"] < h):
                continue  # outside the game (e.g. the click that left it): replaying it would steal focus
            if kind == "up" and getattr(mouse.Button, e["b"]) not in held_buttons:
                continue  # its press was skipped
            if kind in ("move", "down", "up", "scroll"):
                move_to(*to_screen(e["x"], e["y"]))
            if kind == "down":
                b = getattr(mouse.Button, e["b"]); ms.press(b); held_buttons.add(b)
            elif kind == "up":
                b = getattr(mouse.Button, e["b"]); ms.release(b); held_buttons.discard(b)
            elif kind == "scroll":
                ms.scroll(e["dx"], e["dy"])
            elif kind == "kdown":
                k = keyboard.KeyCode.from_vk(e["vk"]); kb.press(k); held_keys.add(k)
            elif kind == "kup":
                k = keyboard.KeyCode.from_vk(e["vk"]); kb.release(k); held_keys.discard(k)
            if i % 200 == 0:
                print(f"t={e['t']:.1f}s ({i}/{len(events)})", flush=True)
    finally:
        # Never leave a button or key stuck down.
        for b in held_buttons:
            ms.release(b)
        for k in held_keys:
            kb.release(k)
    print(f"Replay done in {time.perf_counter() - t0:.0f} s.", flush=True)


if __name__ == "__main__":
    main()

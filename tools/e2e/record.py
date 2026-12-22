"""Record mouse and keyboard input on the Dressmaker window, for replay in end-to-end tests.

    python tools/e2e/record.py tools/e2e/recordings/full-dress.jsonl

Only input while the game window is in front is recorded. Positions are stored in the game
window's client pixels, with the client size in the header line (replay needs the same size).
Stop by creating the file named by --stop-file (default: <output>.stop), or with Ctrl+C.
Events are flushed as they happen, so nothing is lost if the recorder is killed.
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import sys
import threading
import time

from pynput import keyboard, mouse

import gamecfg

user32 = ctypes.windll.user32
user32.SetProcessDPIAware()


def game_window():
    return user32.FindWindowW(None, "Dressmaker")


def client_rect(hwnd):
    """(screen x, screen y, width, height) of the window's client area."""
    r = wt.RECT()
    user32.GetClientRect(hwnd, ctypes.byref(r))
    pt = wt.POINT(0, 0)
    user32.ClientToScreen(hwnd, ctypes.byref(pt))
    return pt.x, pt.y, r.right - r.left, r.bottom - r.top


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("output")
    ap.add_argument("--stop-file")
    ap.add_argument("--move-hz", type=float, default=60, help="max mouse-move samples per second")
    args = ap.parse_args()
    stop_file = args.stop_file or args.output + ".stop"
    if os.path.exists(stop_file):
        os.remove(stop_file)

    hwnd = game_window()
    if not hwnd:
        sys.exit("Dressmaker window not found; start the game first.")
    ox, oy, w, h = client_rect(hwnd)
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    out = open(args.output, "w", encoding="utf-8")
    seed = gamecfg.test_seed()
    if not seed:
        print("Warning: Testing.Seed is 0, so briefs and starting patterns are random and this recording won't replay "
              "reliably. Set it in the mod's config and restart the game first.", flush=True)
    out.write(json.dumps({"header": True, "client": [w, h], "seed": seed, "started": time.strftime("%Y-%m-%d %H:%M:%S")}) + "\n")
    out.flush()

    lock = threading.Lock()
    t0 = time.perf_counter()
    last_move = [0.0]
    count = [0]

    def front():
        return user32.GetForegroundWindow() == hwnd

    def emit(ev):
        ev["t"] = round(time.perf_counter() - t0, 4)
        with lock:
            out.write(json.dumps(ev) + "\n")
            out.flush()
            count[0] += 1

    def local(x, y):
        cx, cy, _, _ = client_rect(hwnd)
        return x - cx, y - cy

    def on_move(x, y):
        now = time.perf_counter()
        if not front() or now - last_move[0] < 1.0 / args.move_hz:
            return
        last_move[0] = now
        lx, ly = local(x, y)
        emit({"e": "move", "x": lx, "y": ly})

    def over_game(x, y):
        # The click that brings the game to the front lands before it is in front: count it too.
        user32.WindowFromPoint.restype = user32.GetAncestor.restype = wt.HWND
        h = user32.WindowFromPoint(wt.POINT(x, y))
        return h and user32.GetAncestor(h, 2) == hwnd  # GA_ROOT

    held = set()

    def on_click(x, y, button, pressed):
        # Presses only on the game (the one that leaves it would steal focus on replay); a release
        # whenever its press was kept, even if a drag ended outside.
        if pressed:
            if not over_game(x, y):
                return
            held.add(button)
        elif button in held:
            held.discard(button)
        else:
            return
        lx, ly = local(x, y)
        emit({"e": "down" if pressed else "up", "x": lx, "y": ly, "b": button.name})

    def on_scroll(x, y, dx, dy):
        if not front():
            return
        lx, ly = local(x, y)
        emit({"e": "scroll", "x": lx, "y": ly, "dx": dx, "dy": dy})

    def vk_of(key):
        if isinstance(key, keyboard.KeyCode):
            return key.vk
        return key.value.vk

    def on_key(key, pressed):
        if not front():
            return
        vk = vk_of(key)
        if vk is not None:
            emit({"e": "kdown" if pressed else "kup", "vk": vk})

    ml = mouse.Listener(on_move=on_move, on_click=on_click, on_scroll=on_scroll)
    kl = keyboard.Listener(on_press=lambda k: on_key(k, True), on_release=lambda k: on_key(k, False))
    ml.start()
    kl.start()
    print(f"Recording {w}x{h} to {args.output}. Stop: create {stop_file} or Ctrl+C.", flush=True)
    try:
        while not os.path.exists(stop_file):
            time.sleep(0.25)
    except KeyboardInterrupt:
        pass
    ml.stop()
    kl.stop()
    out.close()
    print(f"Stopped after {time.perf_counter() - t0:.0f} s, {count[0]} events.", flush=True)


if __name__ == "__main__":
    main()

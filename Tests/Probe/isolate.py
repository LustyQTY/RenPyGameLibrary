# Isolate this QA game even when a GUI starts its executable directly.
_probe_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if not os.path.isfile(os.path.join(_probe_root, "phase.txt")):
    raise RuntimeError("Probe must stay inside its test directory.")
os.environ.update({
    "TEMP": os.path.join(_probe_root, "Temp"),
    "TMP": os.path.join(_probe_root, "Temp"),
    "APPDATA": os.path.join(_probe_root, "AppData", "Roaming"),
    "LOCALAPPDATA": os.path.join(_probe_root, "AppData", "Local"),
    "USERPROFILE": os.path.join(_probe_root, "Profile"),
    "HOME": os.path.join(_probe_root, "Profile"),
    "RENPY_PATH_TO_SAVES": os.path.join(_probe_root, "AppData", "Roaming", "RenPy"),
    "RENPY_RENDERER": "sw",
    "RENPY_PERFORMANCE_TEST": "0",
    "RENPY_DISABLE_SOUND": "1",
    "RENPY_SKIP_MAIN_MENU": "1",
    "SDL_AUDIODRIVER": "dummy",
    "SDL_VIDEODRIVER": "windows",
})
for _probe_key in ("RENPY_AUTO_LOAD", "RENPY_SEARCHPATH"):
    os.environ.pop(_probe_key, None)

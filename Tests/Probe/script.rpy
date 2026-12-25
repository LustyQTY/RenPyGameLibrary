default trail = "not loaded"
default lanterns = -1

init python:
    import os, json, hashlib, datetime
    probe_root = os.path.dirname(os.path.normpath(config.basedir))
    with open(os.path.join(probe_root, "phase.txt"), encoding="utf-8-sig") as probe_file:
        probe_phase = probe_file.read().strip().lower()
    probe_slots = {
        "seed": None, "initial": "1-1", "check": "2-3", "restore": "1-2",
        "refill": "1-2", "deleted": "1-1", "swapleft": "1-1", "swapright": "1-2",
        "overwrite": "1-2", "recovered": "1-2",
        "archiveseed": None, "archivequick": "2-3", "archiveroute": "2-3",
        "archiveback": "2-3", "archiveoriginal": "quick-1"
    }
    if probe_phase not in probe_slots:
        raise ValueError("Unsupported test phase")
    probe_slot = probe_slots[probe_phase]

    def probe_states():
        keys = ["1-1", "1-2", "2-3"]
        if probe_phase.startswith("archive"):
            keys.append("quick-1")
        return {key: bool(renpy.can_load(key)) for key in keys}

    def probe_finish(loaded=False, error=None):
        slots = probe_states()
        changed = probe_phase in ("check", "archivequick", "archiveroute", "archiveback")
        dirs = {
            "user": os.path.normpath(config.savedir),
            "sync": os.path.normpath(os.path.join(config.savedir, "sync")),
            "game": os.path.join(config.gamedir, "saves")
        }
        def files(path):
            result = {}
            for name in sorted(os.listdir(path)):
                if name.endswith(".save"):
                    with open(os.path.join(path, name), "rb") as f:
                        result[name] = hashlib.sha256(f.read()).hexdigest()
            return result
        copies = {key: files(path) for key, path in dirs.items()}
        thumbs = {key: renpy.slot_screenshot(key) is not None for key in slots if slots[key]}
        expected = ("twilight", 17) if probe_phase in ("restore", "seed", "swapleft", "recovered") else ("dawn", 3)
        if probe_phase in ("archiveseed", "archivequick", "archiveback", "archiveoriginal"):
            expected = ("harbor", 29)
        ok = not error and (loaded == (probe_slot is not None)) and (trail, lanterns) == expected
        if probe_phase.startswith("archive"):
            ok = ok and slots["quick-1"]
        ok = ok and slots["1-2"] == (probe_phase not in ("check","deleted")) and slots["2-3"] == changed and slots["1-1"]
        ok = ok and copies["user"] == copies["game"] == copies["sync"] and all(thumbs.values())
        if probe_phase in ("swapleft", "swapright", "overwrite", "recovered"):
            with open(os.path.join(probe_root, "result-seed.json"), encoding="utf-8") as baseline:
                originals = json.load(baseline)["files"]["user"]
            left, right = sorted(originals)
            wanted = dict(originals)
            if probe_phase in ("swapleft", "swapright"):
                wanted[left], wanted[right] = originals[right], originals[left]
            elif probe_phase == "overwrite":
                wanted[right] = originals[left]
            ok = ok and copies["user"] == wanted
        payload = dict(passed=ok, phase=probe_phase, engine=renpy.version(),
            checked_utc=datetime.datetime.utcnow().isoformat() + "Z", loaded_slot=probe_slot if loaded else None,
            variables=dict(trail=trail, lanterns=lanterns), can_load=slots, screenshots=thumbs,
            directories=dirs, files=copies, error=error)
        target = os.path.join(probe_root, "result-" + probe_phase + ".json")
        with open(target + ".new", "w", encoding="utf-8") as f:
            json.dump(payload, f, indent=2, ensure_ascii=False)
        os.replace(target + ".new", target)
        renpy.quit(status=0 if ok else 3)

    def probe_load():
        if not renpy.can_load(probe_slot):
            probe_finish(error="Missing expected slot " + probe_slot)
        renpy.load(probe_slot)
        probe_finish(error="Engine declined the load")

label start:
    if probe_phase == "archiveseed":
        if renpy.can_load("quick-1"):
            $ probe_finish(error="Existing quick save will not be overwritten")
        $ trail, lanterns = "harbor", 29
        scene expression Solid("#39466A")
        show text "{size=58}HARBOR   /   29{/size}" at truecenter
        $ renpy.pause(0.22, hard=True, checkpoint=True)
        $ renpy.take_screenshot()
        $ renpy.save("quick-1", "Harbor lights")
        $ probe_finish()
        return
    if probe_phase != "seed":
        $ probe_load()
    if any(probe_states().values()):
        $ probe_finish(error="Existing probe saves will not be overwritten")
    $ trail, lanterns = "dawn", 3
    scene expression Solid("#236C7C")
    show text "{size=58}DAWN   /   03{/size}" at truecenter
    $ renpy.pause(0.22, hard=True, checkpoint=True)
    $ renpy.take_screenshot()
    $ renpy.save("1-1", "Dawn at the inlet")
    $ trail, lanterns = "twilight", 17
    scene expression Solid("#633E70")
    show text "{size=58}TWILIGHT   /   17{/size}" at truecenter
    $ renpy.pause(0.22, hard=True, checkpoint=True)
    $ renpy.take_screenshot()
    $ renpy.save("1-2", "Lanterns at the pier")
    $ probe_finish()
    return

label after_load:
    $ probe_finish(loaded=True)
    return


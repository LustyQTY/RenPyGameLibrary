# No play automation in the reload process. Only observe the native load.
init 999 python hide:
    def install_check():
        import os, json
        import renpy as engine
        import store as state
        from renpy import exports as api
        root = engine.config.basedir
        with open(os.path.join(root, "plan.json"), encoding="utf-8-sig") as stream:
            plan = json.load(stream)
        if plan["first"]:
            with open(os.path.join(root, "events.jsonl"), encoding="utf-8") as stream:
                target = json.loads(stream.readlines()[-1])["location"]
        loaded = [False]
        observed = [0]
        def after_load():
            loaded[0] = True
        def inspect(kind):
            filename, line = api.get_filename_line()
            filename = os.path.basename(filename or "")
            if filename not in ("script.rpy", "chapter_2.rpy"):
                return
            actual = {name: getattr(state, name, None) for name in plan["stats"]}
            if plan["first"]:
                here = filename == "script.rpy" and line in (4601,4623) and target == [filename,line]
                # The native rollback point may include the scene change before the final line.
                observed[0] += 1
                if (loaded[0] and not here and observed[0] <= 32 and filename == "script.rpy"
                        and line <= target[1] and kind != "say" and not kind.startswith("menu")):
                    return
            else:
                here = filename == "chapter_2.rpy" and 7915 <= line <= 7917
            passed = loaded[0] and here and actual == plan["stats"] and state.mc_name == (plan["player"] or "Zycris")
            with open(os.path.join(root, "events.jsonl"), "a", encoding="utf-8") as writer:
                writer.write(json.dumps(dict(stage="verified" if passed else "failed", loaded=loaded[0],
                    location=[filename,line], kind=kind, values=actual)) + "\n")
            api.quit(status=0 if passed else 5)
        engine.config.after_load_callbacks.append(after_load)
        engine.config.statement_callbacks.append(inspect)
    install_check()

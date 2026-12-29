# Installed only inside a new, private copy of the matching game.
init 999 python hide:
    def install_route():
        import os, json
        import renpy as engine
        import store as state
        from renpy import exports as api
        root = engine.config.basedir
        with open(os.path.join(root, "plan.json"), encoding="utf-8-sig") as stream:
            plan = json.load(stream)
        picks = plan["choices"]
        marks = []
        final = plan["ending"]
        stats = plan["stats"]
        first = plan["first"]
        active = [False]
        def location():
            filename, line = api.get_filename_line()
            return os.path.basename(filename or ""), line
        def report(stage, **details):
            with open(os.path.join(root, "events.jsonl"), "a", encoding="utf-8") as writer:
                writer.write(json.dumps(dict(location=location(), stage=stage, **details)) + "\n")
        def fail(code):
            report("error", reason=code)
            api.quit(status=4)
        def select(items, *args, **kwargs):
            key = "%s:%d" % location()
            values = [action for caption, action in items if action is not None and getattr(action, "get_sensitive", lambda: True)()]
            rule = picks.get(key)
            if not rule or len(values) != rule[1] or key in marks:
                report("unknown", count=len(values))
                fail("menu")
            marks.append(key)
            action = values[rule[0] - 1]
            result = action() if callable(action) else action
            api.checkpoint(result)
            report("menu", pick=rule[0])
            return result
        def player(*args, **kwargs):
            if location() != ("script.rpy",265):
                fail("input")
            api.checkpoint(plan["player"])
            return plan["player"]
        def finish():
            # The first real interaction may re-enter the same say after a language change.
            engine.config.skipping = None
            values = {name: getattr(state, name, None) for name in stats}
            report("end", values=values, total=len(marks))
            if len(marks) != len(picks) or values != stats or state.mc_name != (plan["player"] or "Zycris"):
                fail("check")
            if first:
                engine.game.log.begin(force=True)
            api.pause(0.18, hard=True, checkpoint=False)
            active[0] = False
            api.take_screenshot()
            api.save(plan["slot"], plan["title"])
            report("saved")
            api.quit()
        def step(kind):
            filename, line = location()
            if filename == "script.rpy" and line == 223:
                active[0] = True
                report("start")
            if not active[0]:
                return
            engine.config.skipping = "fast"
            if filename == "script.rpy" and line == 363:
                report("chapter1")
            if first:
                # End at the last dialogue, including the optional tag when enabled.
                if filename == "script.rpy" and kind == "say" and (
                        line == 4623 or (line == 4601 and getattr(state.persistent,"clean",1) != 0)):
                    finish()
                if filename == "chapter_2.rpy" or (filename == "script.rpy" and line == 4634):
                    fail("past")
                return
            if filename != "chapter_2.rpy":
                return
            if line == 2:
                report("chapter2")
            if kind == "call screen":
                if line == 1362:
                    count = state.cndy_hrny_cntr_ch14
                    if count not in range(0,100,10) or not api.get_screen("ch14_btn_kiss_cndy"):
                        fail("challenge")
                    report("action", points=count)
                    api.jump("ch14_kiss_cndy" if count < 90 else "gave_up_ch14")
                elif line == 7238:
                    if final not in ("fight","negotiate","leave") or not api.get_screen("ch14_btn_" + final):
                        fail("branch")
                    report("branch", ending=final)
                    api.jump("ch14_" + final)
                else:
                    fail("screen")
            if line == 7917 and kind == "say":
                finish()
            if line >= 7933 and line < 7941:
                fail("past")
        state.menu = select
        api.input = player
        engine.config.statement_callbacks.append(step)
        engine.config.has_autosave = False
        engine.config.autosave_on_choice = False
        engine.config.autosave_on_input = False
        engine.config.mouse_hide_time = 0
        state._preferences.skip_unseen = True
        state._preferences.transitions = 0
        report("ready")
    install_route()

# A fresh native autoload. No menu or input overrides are present.
init 999 python hide:
    def install_auto_check():
        import os, json, io
        import renpy as engine
        from renpy import exports as api
        root = engine.config.basedir
        with io.open(os.path.join(root,"end.json"),encoding="utf-8") as f:
            target = json.load(f)["at"]
        loaded = [False,0]
        def mark():
            loaded[0] = True
        def observe(kind):
            if not loaded[0]: return
            loaded[1] += 1
            if os.environ.get("ROUTE_TEST_TRACE"):
                with open(os.path.join(root,"resume.txt"),"ab") as stream:
                    stream.write((json.dumps([kind,api.get_filename_line(),target])+"\n").encode("ascii"))
            if list(api.get_filename_line()) == target:
                with open(os.path.join(root,"verified.txt"),"wb") as stream:
                    stream.write(b"verified")
                api.quit()
            if kind=="say" or loaded[1] > 32: api.quit(status=4)
        engine.config.after_load_callbacks.append(mark)
        engine.config.statement_callbacks.append(observe)
    install_auto_check()

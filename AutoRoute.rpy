# Inspect the native, already parsed AST (including scripts stored in RPYC/RPA).
init 1500 python hide:
    def install_auto():
        import os, json, re, time, io, ast
        import renpy as engine
        import store
        from renpy import exports as api
        try:
            import builtins as native
            strings = (native.str,)
        except ImportError:
            import __builtin__ as native
            strings = (native.basestring,)
        id, type, len, getattr, isinstance = native.id, native.type, native.len, native.getattr, native.isinstance
        int, bool, float, dict, set = native.int, native.bool, native.float, native.dict, native.set
        range, enumerate, sorted, min = native.range, native.enumerate, native.sorted, native.min
        root = engine.config.basedir
        configured = engine.config.savedir
        local = not engine.config.save_directory or (bool(configured) and os.path.normcase(os.path.abspath(configured)) ==
            os.path.normcase(os.path.abspath(os.path.join(engine.config.gamedir,"saves"))))
        custom = bool(configured) and not local and configured != engine.game.args.savedir
        with io.open(os.path.join(root,"plan.json"),encoding="utf-8") as f:
            plan = json.load(f)
        guided=plan.get("guide",False)
        seq = [0]
        ctx = dict(start=False, steps=0, count=0, auto=0, previous="", last="", visits={})
        shown = set()
        # Local to this simulation. Never save the choice history in store.
        choices = {}

        def node():
            return engine.game.script.lookup(engine.game.context().current)
        def location():
            return list(api.get_filename_line())
        def output(name,obj):
            path = os.path.join(root,name)
            with open(path+".new","wb") as f:
                f.write(json.dumps(obj,ensure_ascii=True).encode("ascii"))
            os.rename(path+".new",path)
        def fail(reason):
            output("failed.json",dict(reason=reason,at=location()))
            api.quit(status=5)
        native_menu=store.menu
        native_nvl=getattr(store,"nvl_menu",native_menu)
        native_input=api.input
        old_mouse=engine.config.mouse_hide_time
        old_transitions=store._preferences.transitions
        manual=dict(active=False,serial=0,requested=False)
        last_step=[time.time()]
        def handoff(reason):
            if manual["active"]: return
            manual["serial"]+=1
            manual["active"]=True
            manual["requested"]=False
            manual["dialogue"]=False
            engine.config.skipping=None
            engine.config.mouse_hide_time=old_mouse or 30
            store._preferences.transitions=old_transitions
            store._preferences.afm_enable=False
            output("manual%d.json"%manual["serial"],dict(reason=reason,at=location()))
        def requested():
            if not manual["active"]: return False
            # A line of dialogue within the button window is not a safe
            # point to resume. Leave the decision to the player until hide.
            overlay=manual.get("overlay")
            if overlay and api.get_screen(overlay): return False
            manual.pop("overlay",None)
            if not manual["requested"]:
                manual["requested"]=os.path.isfile(os.path.join(root,"continue%d.json"%manual["serial"]))
            return manual["requested"]
        def resume():
            # A completed player interaction is progress. Shared hub labels
            # (e.g. phone conversations) can legitimately recur hundreds of
            # times over a route. Keep the automatic loop guard between turns.
            ctx["visits"].clear()
            manual["active"]=False
            engine.config.mouse_hide_time=0
            store._preferences.transitions=0
            store._preferences.skip_unseen=True
            output("resumed%d.json"%manual["serial"],dict(done=True))
        def primary():
            return (ctx["start"] and api.context_nesting_level()==0 and
                not getattr(store,"_in_replay",False) and not getattr(store,"_main_menu",False))
        def continue_dialogue():
            # Never supply a result to a native input, menu, custom screen,
            # pause, or modal. Signal only Ren'Py's regular say behaviour.
            if not manual["active"]:
                # Bespoke games can call ui.interact from Python without
                # any Menu, call screen or input statement.
                if (time.time()-last_step[0]>8 and getattr(engine.game.context(),"interacting",False)
                    and api.current_interact_type() not in ("pause","movie","transition")):
                    handoff(u"当前界面仍在等待操作，请在游戏里继续。")
                return
            if not requested() or not primary(): return
            if (getattr(engine.game.context(),"interacting",False) and
                api.current_interact_type()=="say" and api.get_mode()=="say" and
                type(node()).__name__ in ("Say","TranslateSay") and
                getattr(engine.config,"say_allow_dismiss",None) is None and
                engine.config.allow_skipping and store._skipping):
                engine.config.skipping="slow"
                manual["dialogue"]=True
                api.timeout(0)
        def ask(kind,captions,reasons,pick,question="",**extra):
            seq[0] += 1
            if seq[0] > (5500 if guided else 1200):
                fail(u"交互次数过多，可能陷入了循环。")
            def display(text):
                try:
                    return engine.translation.translate_string(text,language="schinese") or text
                except Exception:
                    return text
            if guided and kind!="chapter":
                more=extra.get("aliases",[])
                extra["aliases"]=[guide.aliases(c,more[i] if i<len(more) else []) for i,c in enumerate(captions)]
                extra["questions"]=guide.aliases(question or ctx["previous"],extra.pop("variants",[]))
            if kind in ("menu","screen"): captions=[display(c) for c in captions]
            output("request%d.json"%seq[0],dict(kind=kind,options=captions,reasons=reasons,pick=pick,
                question=display(question or ctx["previous"]), number=ctx["count"], at=location(),**extra))
            path = os.path.join(root,"answer%d.json"%seq[0])
            waiting_since=time.time()
            while not os.path.exists(path):
                time.sleep(.015 if guided else .06)
            with io.open(path,encoding="utf-8") as f:
                response=json.load(f)
            last_step[0]=time.time()
            # Waiting for a human answer is a real interaction. Resume with
            # Ren'Py's normal watchdog budget; do not change route loop caps.
            if not response.get("guided") or last_step[0]-waiting_since>=1.0:
                reset=getattr(api,"not_infinite_loop",None)
                if reset:reset(10)
            if response.get("takeover"):
                handoff(response.get("hint") or u"请直接在游戏里操作，完成后点击「继续自动跑」。")
                return None
            if response.get("guided") and kind in ("menu","screen","play","puzzle"):
                ctx["auto"]+=1
            return response["answer"]
        def decide(original,items,*args,**kwargs):
            items=native.list(items)
            if manual["active"] or not ctx["start"]:
                if not manual["active"]: handoff(u"请在游戏开场菜单中完成选择。")
                return original(items,*args,**kwargs)
            pairs = [(c,a) for c,a in items if a is not None and getattr(a,"get_sensitive",lambda:True)()]
            if not pairs:
                handoff(u"这个菜单需要你在游戏里操作。")
                return original(items,*args,**kwargs)
            heading = u"\n".join(c for c,a in items if a is None and isinstance(c,strings) and c)
            question = heading or ctx["previous"]
            captions = [c for c,a in pairs]
            confirmation = native.any(protected.search(c) for c in captions+[question] if isinstance(c,strings))
            ctx["confirmation"] = confirmation
            indices = [getattr(a,"value",a) for c,a in pairs]
            current = node()
            history = choices.setdefault(("menu",current.name),{})
            result = engine._library_plan(current,indices,history)
            i = result["pick"]
            ctx["count"] += 1
            if confirmation:
                handoff(u"请阅读游戏提示并自行确认。")
                return original(items,*args,**kwargs)
            elif guided or (len(pairs)>1 and (result["ask"] or plan["each"])):
                answer=ask("menu",captions,result["reasons"],i,question,suggested=result.get("suggested",False))
                if answer is None: return original(items,*args,**kwargs)
                i=int(answer)
            else:
                ctx["auto"] += 1
            if i < 0 or i >= len(pairs): fail(u"选项已变化。")
            if isinstance(indices[i],int):
                index = indices[i]
                history[index] = history.get(index,0)+1
            action = pairs[i][1]
            out = action() if callable(action) else action
            api.checkpoint(out)
            return out
        def read_input(*args,**kwargs):
            prompt=args[0] if args else kwargs.get("prompt","")
            default=args[1] if len(args)>1 else kwargs.get("default","")
            if manual["active"]: return native_input(*args,**kwargs)
            if guided:
                return guide.read(native_input,args,kwargs)
            # Keep the existing name prompt. Puzzle answers and other free
            # input stay in the real engine, including its input constraints.
            if (not ctx["start"] or not isinstance(prompt,strings) or protected.search(prompt)
                or not re.search(r"\b(?:re)?name\b|姓名|名字|称呼",prompt,re.I)
                or kwargs.get("mask") or kwargs.get("screen")):
                handoff(u"请在游戏窗口中完成输入，答案只交给游戏。")
                return native_input(*args,**kwargs)
            ctx["confirmation"]=False
            answer = ask("text",[default or ""],[],0,prompt)
            if answer is None: return native_input(*args,**kwargs)
            if kwargs.get("length"): answer=answer[:kwargs["length"]]
            api.checkpoint(answer)
            return answer

        # Only accept a single native action with a scalar constant. Never
        # execute Python text, chained actions or callbacks found in a screen.
        protected = re.compile(r"pass(?:word|code)|captcha|age[ _-]?(?:gate|check|verif|confirm)|verify[ _-]?age|18\s*\+|(?:18|21)\s*(?:岁|years?)|(?:over|under|older than|at least)\s*(?:18|21)\b|legal age|paywall|payment|purchase|premium|patreon|license|activation|entitlement|subscription|unlock[ _-]?code|成年|年龄验证|年满|密码|激活码|付费|购买",re.I)
        def literal_call(expr):
            if not isinstance(expr,strings) or len(expr)>512: return None
            # Ren'Py 7 can expose a Unicode PyExpr that Python 2's AST helper
            # won't accept. A quoted label needs no Python evaluation.
            simple=re.match(r"""^\s*Jump\s*\(\s*(['"])([\w.]+)\1\s*\)\s*$""",expr)
            if simple and api.has_label(simple.group(2)): return "Jump",simple.group(2)
            try:
                call=ast.parse(expr.strip(),mode="eval").body
                if not isinstance(call,ast.Call) or not isinstance(call.func,ast.Name): return None
                if call.keywords or getattr(call,"starargs",None) or getattr(call,"kwargs",None): return None
                name=call.func.id
                if name not in ("Jump","Return","_") or len(call.args)>1: return None
                value=ast.literal_eval(call.args[0]) if call.args else None
                if not (isinstance(value,strings) or type(value) in (int,bool,float,type(None))): return None
                if name=="Jump" and not (isinstance(value,strings) and api.has_label(value)): return None
                return name,value
            except (SyntaxError,TypeError,ValueError,RuntimeError,OverflowError):
                return None

        def button_caption(part):
            args=getattr(part,"positional",None)
            if getattr(part,"name",None)=="textbutton" and args and len(args[0])<=512:
                try:
                    translated=literal_call(args[0])
                    value=translated[1] if translated and translated[0]=="_" else ast.literal_eval(args[0])
                    if isinstance(value,strings): return value[:160]
                except (SyntaxError,TypeError,ValueError,RuntimeError,OverflowError):
                    pass
            return ""

        def screen_contents(screen,detect_only=False):
            found,visited={},set()
            restricted=[bool(protected.search(screen))]
            def collect(part,depth):
                if part is None or id(part) in visited or depth>40 or len(visited)>=4000: return
                visited.add(id(part))
                kind=type(part).__name__
                if kind=="SLUse":
                    collect(getattr(part,"block",None),depth+1)
                    target=getattr(part,"target",None)
                    if isinstance(target,strings) and not isinstance(target,engine.ast.PyExpr) and not protected.search(target):
                        sub=engine.display.screen.get_screen_variant(target)
                        if sub: collect(sub.function,depth+1)
                    return
                if kind=="SLDisplayable":
                    keys=dict(getattr(part,"keyword",[]) or [])
                    name=getattr(part,"name",None) or getattr(getattr(part,"displayable",None),"__name__","").lower().lstrip("_")
                    if name in ("text","textbutton","input"):
                        for expr in getattr(part,"positional",[]) or []:
                            if isinstance(expr,strings) and protected.search(expr): restricted[0]=True
                    if name in ("button","textbutton","imagebutton","hotspot"):
                        expr=keys.get("action","")
                        entry=literal_call(expr)
                        # Multiple actions must run in the native screen.
                        # Detect navigation in a list for a pause only, never
                        # offer any individual member as a simple Jump.
                        if detect_only and expr.lstrip().startswith("[") and re.search(r"\bJump\s*\(",expr):
                            restricted[0]=True
                            return
                        if entry and entry[0] in ("Jump","Return"):
                            caption=button_caption(part)
                            if protected.search(expr) or protected.search(caption):
                                return
                            found[(entry[0],strings[0] if isinstance(entry[1],strings) else type(entry[1]),entry[1])]=caption
                for child in getattr(part,"children",[]) or []: collect(child,depth+1)
                for expr,branch in getattr(part,"entries",[]) or []:
                    if not expr or not protected.search(expr): collect(branch,depth+1)
            definition=engine.display.screen.get_screen_variant(screen)
            if definition and not restricted[0]: collect(definition.function,0)
            return ({} if restricted[0] else found),restricted[0]

        def requires_player(name):
            # Persistent HUD buttons are also shown during ordinary scene
            # pauses. Do not confuse their presence with a blocking overlay.
            if not api.get_screen(name): return False
            if re.search(r"mini_?game|puzzle|warning|consent|captcha|confirm|input",name,re.I):
                return True
            actions,restricted=screen_contents(name,detect_only=True)
            return restricted or bool(actions)

        # A transient button can appear over dialogue. Offer it to the
        # player before fast skipping through the whole interaction. Only
        # consider a local forward jump to a label inside this same scene,
        # not permanent HUD navigation, phone screens or the game menu.
        check_overlays=set()
        def dialogue_button(current):
            for screen in sorted(check_overlays):
                check_overlays.discard(screen)
                if not api.get_screen(screen): continue
                actions,restricted=screen_contents(screen)
                targets=set(a[2] for a in actions if a[0]=="Jump")
                if not targets or restricted: continue
                cursor=current
                for unused in range(192):
                    if cursor is None: break
                    kind=type(cursor).__name__
                    if kind=="Label":
                        if cursor.name in targets: return screen,cursor.name
                        break
                    if kind in ("Menu","Call","Return","Jump","CallScreen"): break
                    if kind=="UserStatement" and re.match(r"^\s*hide\s+screen\s+"+re.escape(screen)+r"\b",cursor.line):
                        break
                    cursor=getattr(cursor,"next",None)
            return None

        def check_intro():
            label=engine.game.script.namemap.get("splashscreen")
            if label is None: return
            def check(part):
                source=getattr(part,"line","") or ""
                match=re.match(r"\s*(?:show|call)\s+screen\s+([\w.]+)",source) if isinstance(source,strings) else None
                message=getattr(part,"what",None)
                if (match and screen_contents(match.group(1))[1]) or (isinstance(message,strings) and protected.search(message)):
                    handoff(u"游戏启动页需要本人确认，请阅读原提示并自行操作。")
            label.get_children(check)

        # Let Ren'Py itself handle if/for/use, sensitivity, modal screens,
        # checkpoints and _return. The AST above is only an allowlist. We
        # can select a button only if the rendered screen currently exposes
        # that exact action and a hit-test lands on the enabled button.
        def visible_buttons(screen,allowed):
            view=api.get_screen(screen)
            if view is None: return []
            widgets=set()
            view.visit_all(lambda w: widgets.add(id(w)))
            result=[]
            for focus in engine.display.focus.focus_list:
                widget=focus.widget
                if id(widget) not in widgets or not isinstance(widget,engine.display.behavior.Button): continue
                action=getattr(widget,"clicked",None)
                if action is None or action is not getattr(widget,"action",None) or getattr(widget,"locked",False): continue
                hover=getattr(widget,"hovered",None) or getattr(widget,"unhovered",None)
                compound=isinstance(action,(native.list,native.tuple))
                if hover or compound:
                    # A map can mix plain exits with hotspots whose actions also
                    # play sound or set state. Never present only the exit, and
                    # never split or run chained actions outside the game.
                    actions=action if compound else (action,)
                    if native.any(type(a) in (store.Jump,store.Return) for a in actions) and focus.x is not None and focus.w and focus.h:
                        try:
                            hit=engine.display.render.focus_at_point(int(focus.x+focus.w/2),int(focus.y+focus.h/2))
                        except engine.display.layout.IgnoreLayers:
                            continue
                        if hit is not None and hit.widget is widget: return None
                    continue
                if type(action) is store.Return:
                    name,value="Return",action.value
                elif type(action) is store.Jump:
                    name,value="Jump",action.label
                else: continue
                if not (isinstance(value,strings) or type(value) in (int,bool,float,type(None))): continue
                key=(name,strings[0] if isinstance(value,strings) else type(value),value)
                if key not in allowed or focus.x is None or not focus.w or not focus.h: continue
                try:
                    hit=engine.display.render.focus_at_point(int(focus.x+focus.w/2),int(focus.y+focus.h/2))
                except engine.display.layout.IgnoreLayers:
                    continue
                if hit is not None and hit.widget is widget:
                    result.append((key,allowed[key]))
            return result

        original_screen=api.call_screen
        pending=[None]
        def call_screen(_screen_name,*args,**kwargs):
            called=_screen_name
            waiting=pending[0]
            if manual["active"]:
                pending[0]=None
                return original_screen(called,*args,**kwargs)
            if waiting is None and ctx["start"] and type(node()).__name__=="Python":
                source=getattr(node().code,"source","") or ""
                if re.search(r"\brenpy\.call_screen\s*\(",source):
                    if not isinstance(called,strings):
                        handoff(u"请在游戏中完成动态界面操作。")
                        return original_screen(called,*args,**kwargs)
                    waiting=(node().name,called)
            if waiting is None: return original_screen(called,*args,**kwargs)
            pending[0]=None
            if waiting!=(node().name,called):
                handoff(u"界面已变化，请在游戏中继续。")
                return original_screen(called,*args,**kwargs)
            ctx["confirmation"]=False
            declared,restricted=screen_contents(called)
            if guided and not restricted and primary():
                return guide.play(original_screen,called,args,kwargs)
            if restricted or not declared or re.search(r"mini_?game|puzzle|captcha|password",called,re.I):
                handoff(u"请在游戏窗口中自行确认。" if restricted else u"请完成小游戏或自定义界面操作（%s）。"%called[:80])
                return original_screen(called,*args,**kwargs)
            overlays=[(s,screen_contents(s)[0]) for s in sorted(shown) if s!=called and api.get_screen(s)]
            history=choices.setdefault(("screen",waiting),{})
            start=time.time()
            def choose():
                if manual["active"]: return
                elapsed=time.time()-start
                if elapsed<.2: return
                buttons=visible_buttons(called,declared)
                if buttons is None:
                    handoff(u"部分按钮带有额外操作，请在游戏内查看全部选项并选择。")
                    return
                if not buttons:
                    if elapsed>3: handoff(u"请在游戏窗口中操作当前界面（%s）。"%called[:80])
                    return
                for s,allowed in overlays:
                    extra=visible_buttons(s,allowed)
                    if extra is None:
                        handoff(u"部分按钮带有额外操作，请在游戏内查看全部选项并选择。")
                        return
                    buttons.extend(extra)
                options,captions,reasons=[],[],[]
                for key,caption in buttons:
                    if key in options: continue
                    name,unused,value=key
                    label=u"%s"%value if value is not None else u"继续"
                    details=(u"界面跳转 · " if name=="Jump" else u"返回值 · ")+label
                    if history:
                        count=history.get(key,0)
                        details=(u"本次已选 %d 次 · "%count if count else u"本次尚未选择 · ")+details
                    options.append(key)
                    captions.append(caption or label)
                    reasons.append(details)
                if len(options)>64:
                    handoff(u"当前界面选项较多，请在游戏里选择。")
                    return
                ctx["count"]+=1
                # A separate exit overlay is often presented above the
                # optional choices. Leave the final choice to the user.
                def rank(i):
                    action=options[i]
                    exit_action=(action in declared and re.search(r"^(quit|exit|leave|stop)(_|$)",called,re.I))
                    return (history.get(action,0),bool(exit_action))
                pick=min(range(len(options)),key=rank)
                # Repeating a previously chosen page turn is safe only when
                # it is still the sole option and still the same literal.
                page=r"^(?:next(?: page)?|continue|下一[页张条封]|继续)$"
                single=options[0]
                if (not plan["each"] and len(options)==1 and single[0]=="Return" and history.get(single)
                    and isinstance(single[2],strings) and re.match(page,single[2].strip(),re.I)
                    and re.match(page,captions[0].strip(),re.I) and not protected.search(ctx["previous"])):
                    i=0
                    ctx["auto"]+=1
                else:
                    answer=ask("screen",captions,reasons,pick)
                    if answer is None: return
                    i=int(answer)
                if not 0<=i<len(options): fail(u"无效的界面选择。")
                key=options[i]
                history[key]=history.get(key,0)+1
                name,unused,value=key
                if name=="Jump": api.jump(value)
                api.end_interaction(True if value is None else value)
            engine.config.skipping=None
            engine.config.periodic_callbacks.append(choose)
            try:
                return original_screen(called,*args,**kwargs)
            finally:
                engine.config.periodic_callbacks.remove(choose)

        # A bare pause may be dismissed by the game's own timer. Allow this
        # to happen, but never synthesize a click to answer an unknown screen.
        original_pause=api.pause
        def pause(*args,**kwargs):
            delay=args[0] if args else kwargs.get("delay")
            music=args[1] if len(args)>1 else kwargs.get("music")
            if manual["active"] or delay is not None or music is not None:
                return original_pause(*args,**kwargs)
            # Native pause returns immediately under fast skip. A scripted
            # Python wait has no "pause" statement for step() to inspect.
            if type(node()).__name__=="Python":
                handoff(u"游戏正在等待手动操作，请在窗口内继续。")
                return original_pause(*args,**kwargs)
            start=time.time()
            def timeout():
                if not manual["active"] and time.time()-start>5: handoff(u"游戏正在等待操作，请在窗口内继续。")
            engine.config.periodic_callbacks.append(timeout)
            try:
                return original_pause(*args,**kwargs)
            finally:
                engine.config.periodic_callbacks.remove(timeout)

        # Follow literal flow to a top-level return, script exhaustion, or explicit MainMenu.
        def terminal(current):
            cursor = current.next
            returns = list(engine.game.context().return_stack)
            for unused in range(512):
                if cursor is None or type(cursor).__name__ == "Return":
                    if not returns: return "return" if cursor else "end"
                    name=returns.pop()
                    cursor = engine.game.script.lookup(name) if name else None
                    continue
                kind = type(cursor).__name__
                if kind in ("Say","TranslateSay","Menu","Call","If","While","Translate","CallScreen"):
                    return None
                if kind == "Jump":
                    if cursor.expression: return None
                    if cursor.target in ("_main_menu","main_menu"): return "main"
                    if not api.has_label(cursor.target): return None
                    cursor = engine.game.script.lookup(cursor.target)
                    continue
                if kind == "Python":
                    code = getattr(cursor.code,"source","") or ""
                    if re.match(r"^\s*(?:(?:renpy\.run\s*\(\s*)?MainMenu\s*\(|renpy\.(?:full_restart|quit)\s*\()",code): return "main"
                    if re.search(r"\b(?:jump|call|call_screen|input|display_menu)\b",code): return None
                if kind == "UserStatement" and re.match(r"\s*(?:call|menu|jump)\b",cursor.line): return None
                cursor = cursor.next
            return None

        def finish(stop,chapter=None):
            engine.config.skipping=None
            engine.game.log.begin(force=True)
            api.pause(.18,hard=True,checkpoint=False)
            api.take_screenshot()
            api.save(plan["slot"],plan["title"])
            earned,count=None,0
            try:
                if hasattr(engine,"_library_earned"): earned,count=engine._library_earned()
            except Exception:
                pass
            output("end.json",dict(at=location(),earned=earned,earnedCount=count,name=ctx["last"],local=local,custom=custom,count=ctx["count"],auto=ctx["auto"],
                 saveId=engine.config.save_directory or "",version=engine.config.version or "",stop=stop,chapter=chapter))
            api.quit()

        def step(kind):
            last_step[0]=time.time()
            cur=node()
            if (plan.get("chapters") and "chapter_check" not in ctx and not manual["active"]
                and not getattr(engine.game.context(),"init_phase",False)):
                ctx["chapter"],ctx["chapter_check"]=engine._library_chapters(ask,fail,plan)
                last_step[0]=time.time()
            if kind in ("show screen","hide screen"):
                tag=re.match(r"\s*(?:show|hide)\s+screen\s+([\w.]+)",getattr(cur,"line",""))
                if tag:
                    (shown.add if kind=="show screen" else shown.discard)(tag.group(1))
                    (check_overlays.add if kind=="show screen" else check_overlays.discard)(tag.group(1))
            if not ctx["start"] and cur.name=="splashscreen": check_intro()
            after_confirmation=ctx.pop("confirmation",False) if kind=="say" and primary() else False
            if "chapter_check" in ctx and (primary() or cur.name=="start"):
                at_end=False
                if kind=="say":
                    try: at_end=terminal(cur)
                    except Exception: pass
                if ctx["chapter_check"](cur,kind,at_end):
                    if after_confirmation: fail(u"无法确认章末位置，未生成存档。")
                    if manual["active"]:
                        manual.pop("overlay",None)
                        while not requested(): original_pause(.12,hard=True,checkpoint=False)
                        resume()
                    return finish("chapter",ctx["chapter"])
            if manual["active"]:
                if not ctx["start"] and cur.name=="start": ctx["start"]=True
                if not primary(): return
                if kind=="label": ctx["last"]=cur.name
                if kind=="say": ctx["previous"]=(getattr(cur,"what","") or "")[:270]
                if kind=="return" and not engine.game.context().return_stack:
                    fail(u"手动操作时已返回主菜单，没有生成路线存档。")
                if not (manual["dialogue"] or kind=="say" or kind.startswith("menu") or kind=="label"): return
                if not requested():
                    if kind!="say": return
                    try:
                        if not terminal(cur): return
                    except Exception:
                        return
                    if manual.get("overlay"): manual.pop("overlay",None)
                    if after_confirmation:
                        fail(u"游戏在确认提示后直接结束，未生成剧情存档。")
                    # Do not run past the final save point while waiting for
                    # the player. No interaction is active at this boundary.
                    while not requested(): original_pause(.12,hard=True,checkpoint=False)
                resume()
            if kind=="pause" and re.match(r"^\s*pause\s*(?:#.*)?$",getattr(cur,"line","") or ""):
                if not ctx["start"] or protected.search(ctx["previous"]) or native.any(requires_player(s) for s in shown):
                    handoff(u"游戏正在等待确认或界面操作，请在窗口内继续。")
                    return
            if not ctx["start"]:
                if kind=="say" or kind.startswith("menu"):
                    handoff(u"游戏开场正在等待操作，请在游戏里阅读并继续。")
                    return
                if kind=="call screen":
                    name=re.match(r"\s*call\s+screen\s+([\w.]+)",getattr(cur,"line",""))
                    handoff(u"请在游戏开场界面完成操作%s。"%(u"（%s）"%name.group(1)[:80] if name else ""))
                    return
                if cur.name != "start": return
                ctx["start"]=True
            if guided and primary():guide.clear_overlay()
            if kind=="say" and check_overlays:
                interaction=dialogue_button(cur)
                if interaction:
                    screen,target=interaction
                    if not guided or not primary() or not guide.plan_overlay(screen,target,cur):
                        manual["overlay"]=screen
                        handoff(u"对白中有可操作的按钮（%s）。请在游戏里完成互动再继续。"%screen[:80])
                        return
            if guided and primary() and guide.overlay(cur):return
            engine.config.skipping="fast"
            ctx["steps"]+=1
            if ctx["steps"]>500000: fail(u"脚本运行过长，已停止。")
            if kind == "label" or kind.startswith("menu") or kind == "call screen":
                name=cur.name
                visits=ctx["visits"]
                visits[name]=visits.get(name,0)+1
                if visits[name] > 60: fail(u"同一处重复过多，已停止。")
                if kind=="label": ctx["last"]=name
            if kind=="call screen":
                match=re.match(r"\s*call\s+screen\s+([\w.]+)",getattr(cur,"line",""))
                if not match:
                    handoff(u"请在游戏中完成动态界面操作。")
                    return
                pending[0]=(cur.name,match.group(1))
            if kind == "return" and not engine.game.context().return_stack:
                if plan.get("chapters"): fail(u"路线已结束，无法确认指定章节的结束位置。")
                fail(u"已返回主菜单，但没有找到可确认的结尾对白。")
            if kind != "say": return
            ctx["previous"] = (getattr(cur,"what","") or "")[:270]
            try:
                stop=terminal(cur)
            except Exception:
                stop=None
            if not stop: return
            if after_confirmation:
                fail(u"游戏在确认提示后直接结束，未生成剧情存档。")
            if plan.get("chapters"): fail(u"未能确认所选章节，未生成存档。")
            finish(stop)

        if guided:
            guide=engine._library_guide(ask,handoff,primary,manual,ctx,protected)
        store.menu=lambda items,*a,**kw: decide(native_menu,items,*a,**kw)
        store.nvl_menu=lambda items,*a,**kw: decide(native_nvl,items,*a,**kw)
        def error(short, full, path):
            with open(os.path.join(root,"failure.txt"),"wb") as stream:
                stream.write(full.encode("utf-8","replace"))
            return False
        engine.config.exception_handler=error
        api.input=read_input
        api.pause=pause
        api.call_screen=call_screen
        engine.config.periodic_callbacks.append(continue_dialogue)
        engine.config.statement_callbacks.append(step)
        engine.config.has_autosave=False
        engine.config.autosave_on_choice=False
        engine.config.autosave_on_input=False
        engine.config.mouse_hide_time=0
        store._preferences.fullscreen=False
        store._preferences.skip_unseen=True
        store._preferences.transitions=0
    install_auto()


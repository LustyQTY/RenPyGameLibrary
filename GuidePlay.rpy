# Imported guides are data. All actions here belong to the particular live
# game screen. No key is sent to the OS or to another window.
init 1490 python hide:
    def guide_player(ask,handoff,primary,manual,ctx,protected):
        import renpy as engine
        from renpy import exports as api
        import store, time, re
        try:
            import builtins as b
            strings=(b.str,)
        except ImportError:
            import __builtin__ as b
            strings=(b.basestring,)
        try:
            import pygame_sdl2 as pg
        except ImportError:
            pg=None
        isinstance, getattr, type, len, id = b.isinstance, b.getattr, b.type, b.len, b.id
        bool, int, set, list, dict, tuple, range, enumerate = b.bool, b.int, b.set, b.list, b.dict, b.tuple, b.range, b.enumerate
        forbidden=re.compile(r"\b(?:activation|purchase|payment|checkout|account|login|sign in|captcha|register|e-?mail|serial key|license|external link|verification|age gate|terms of use|open url|delete save|quit game|main menu)\b|激活|购买|付款|支付|账号|账户|登录|注册|邮箱|手机号|验证码|授权码|年满|用户协议|主菜单|退出游戏|https?://",re.I)
        names = {"K_SPACE":"space","K_RETURN":"enter","K_UP":"up","K_DOWN":"down","K_LEFT":"left","K_RIGHT":"right"}
        def blocked(text):
            return not isinstance(text,strings) or bool(protected.search(text) or forbidden.search(text))
        def scalar(v):
            return type(v) in (int,bool,float,type(None)) or isinstance(v,strings) and len(v)<500
        def lang(s):
            if not isinstance(s,strings) or len(s)>1024:return []
            out=[s]
            for name in ("schinese","chinese","simplified_chinese","zh_CN","zh"):
                try:
                    alt=engine.translation.translate_string(s,language=name)
                    if alt and alt not in out: out.append(alt)
                except Exception: pass
            return out
        def rawtext(view):
            rows=[]
            def get(w):
                if not isinstance(w,engine.text.text.Text):return
                text=getattr(w,"text",None)
                if isinstance(text,strings): text=[text]
                if isinstance(text,(tuple,list)):
                    line=u"".join(c for c in text if isinstance(c,strings)).strip()
                    if line and len(line)<=400 and line not in rows:rows.append(line)
            view.visit_all(get)
            return rows
        def exposed(screen):
            visible=api.get_screen(screen)
            if not visible:return [],{},True
            widgets=set()
            keys={}
            def visit(w):
                widgets.add(id(w))
                if isinstance(w,engine.display.behavior.Keymap):
                    for k,action in getattr(w,"keymap",{}).items():
                        if k in names:
                            code=names[k]
                            keys[code]=action if code not in keys else None
            visible.visit_all(visit)
            buttons=[]
            partial=False
            for f in engine.display.focus.focus_list:
                w=f.widget
                if id(w) not in widgets or not isinstance(w,engine.display.behavior.Button):continue
                if getattr(w,"locked",False) or getattr(w,"clicked",None) is None:continue
                if getattr(w,"action",None) is not w.clicked or f.x is None or not f.w or not f.h:
                    partial=True
                    continue
                try:
                    hit=engine.display.render.focus_at_point(int(f.x+f.w/2),int(f.y+f.h/2))
                except engine.display.layout.IgnoreLayers:
                    hit=None
                if hit is None or hit.widget is not w:
                    partial=True
                    continue
                if w not in buttons:buttons.append(w)
            return buttons,keys,partial
        def parts(a):
            return a if isinstance(a,(list,tuple)) else [a]
        def describe(w,key=None):
            # Limit ordinary buttons to navigation, scalar changes and UI
            # feedback. Do not treat arbitrary Function calls as choices.
            actions=parts(w.action if w is not None else key)
            if not actions or len(actions)>8:return
            rows=rawtext(w) if w is not None else []
            tags=[]
            nav=False
            change=False
            for a in actions:
                kind=type(a).__name__
                if hasattr(a,"get_sensitive") and not a.get_sensitive():return
                if type(a) is store.Jump or type(a) is store.Return:
                    if nav:return
                    nav=True
                    value=a.label if type(a) is store.Jump else a.value
                    if not scalar(value):return
                    if value is not None:tags.append(u"%s"%value)
                elif kind in ("SetScreenVariable","ToggleScreenVariable","SetLocalVariable","SetVariable","SetField","SetDict"):
                    obj=getattr(a,"object",None)
                    if obj is getattr(store,"persistent",None) or (kind=="SetField" and obj is not store):return
                    if kind=="SetDict":return
                    field=getattr(a,"field",None) or getattr(a,"name",None) or ""
                    if not isinstance(field,strings) or "." in field or field.startswith("_") or blocked(field):return
                    if not scalar(getattr(a,"value",None)):return
                    change=True
                elif kind!="Play":
                    return
            if not nav and not change:return
            words=rows+tags+([] if w is not None else ["key"])
            if not words or b.any(blocked(c) for c in words):return
            return words
        def wheels(buttons):
            # A digit wheel must expose two separate, enabled native buttons
            # per digit AND a submit button on the same bound game object.
            group={}
            for w in buttons:
                a=w.action
                if type(a).__name__!="Function":continue
                method=getattr(a,"callable",None)
                owner=getattr(method,"__self__",None)
                if owner is None:continue
                args=getattr(a,"args",())
                name=getattr(method,"__name__","")
                if getattr(a,"kwargs",None):continue
                row=group.setdefault(id(owner),[owner,{},None])
                if name in ("change","rotate","change_digit","turn") and len(args)==2 and type(args[0]) is int and type(args[1]) is int and args[1] in (-1,1):
                    row[1][tuple(args)]=a
                if name in ("check","submit","confirm","verify_combination") and not args:
                    row[2]=a
            ok=[]
            for owner,moves,submit in group.values():
                digits=getattr(owner,"digits",None)
                if not submit or not isinstance(digits,(tuple,list)) or not 1<=len(digits)<=12:continue
                values=[]
                for i,d in enumerate(digits):
                    v=d[0] if isinstance(d,(tuple,list)) and d else d
                    if type(v) is not int or not 0<=v<=9 or (i,-1) not in moves or (i,1) not in moves:break
                    values.append(v)
                if len(values)==len(digits):ok.append((values,moves,submit))
            return ok[0] if len(ok)==1 else None
        def press(action,called):
            # Invoke only a rendered game action, never a name from the file.
            view=api.get_screen(called)
            stack=engine.display.screen
            if not view:return
            pushed=hasattr(stack,"push_current_screen") and hasattr(stack,"pop_current_screen")
            if pushed:stack.push_current_screen(view)
            try:result=engine.display.behavior.run(action)
            finally:
                if pushed:stack.pop_current_screen()
            if result is not None:api.end_interaction(result)
            api.restart_interaction()
        class Player(object):
            pending=None
            observer=None
            def plan_overlay(self,screen,target,cur):
                # Only short, linear, forward-jump windows discovered by
                # dialogue_button. Do not skip through an unknown scene.
                rows=[]
                translator=engine.game.script.translator
                translations=getattr(translator,"language_translates",{})
                ident=None
                for _ in range(192):
                    if cur is None:break
                    k=type(cur).__name__
                    if k=="Label":break
                    if k=="Translate":ident=getattr(cur,"identifier",None)
                    if k in ("Say","TranslateSay"):
                        line=getattr(cur,"what","")
                        if not isinstance(line,strings) or len(line)>1024 or blocked(line):return False
                        key=getattr(cur,"identifier",None) or ident
                        variants=[]
                        for langname in ("schinese","chinese","simplified_chinese","zh_CN","zh"):
                            entry=translations.get((key,langname))
                            if entry is None:continue
                            block=getattr(entry,"block",None) or [entry]
                            values=[getattr(n,"what",None) for n in block if type(n).__name__ in ("Say","TranslateSay")]
                            if len(values)==1 and isinstance(values[0],strings) and len(values[0])<=1024:
                                variants.append(values[0])
                        rows.append((cur,line,variants))
                        ident=None
                    cur=getattr(cur,"next",None)
                if not rows or len(rows)>100:return False
                idx=ask("cue",[r[1] for r in rows],[],0,surface=screen,aliases=[r[2] for r in rows])
                if idx is None:return False
                self.pending=(screen,target,rows[int(idx)])
                return True
            def clear_overlay(self):
                if self.observer:
                    engine.config.periodic_callbacks.remove(self.observer)
                    self.observer=None
            def overlay(self,cur):
                if not self.pending:return False
                screen,target,(expected,line,variants)=self.pending
                def give():
                    self.clear_overlay()
                    self.pending=None
                    manual["overlay"]=screen
                    handoff(u"没有确认对白按钮，请在游戏里完成互动。")
                if not api.get_screen(screen) or type(cur).__name__=="Label":
                    give()
                    return True
                if cur is not expected:return False
                self.pending=None
                engine.config.skipping=None
                ctx["previous"]=line[:270]
                start=time.time()
                def act():
                    if manual["active"]:self.clear_overlay();return
                    if time.time()-start>1.5:give();return
                    if not primary() or api.current_interact_type()!="say" or time.time()-start<.09:return
                    try:
                        buttons,keys,partial=exposed(screen)
                        if not buttons:return
                        if (partial or keys or len(buttons)!=1 or type(buttons[0].action) is not store.Jump
                            or buttons[0].action.label!=target or api.get_screen("confirm")):
                            give()
                            return
                        labels=describe(buttons[0])
                        if not labels or blocked(screen) or b.any(blocked(s) for s in rawtext(api.get_screen(screen))):
                            give()
                            return
                    except Exception:
                        give()
                        return
                    self.clear_overlay()
                    ctx["count"]+=1
                    answer=ask("play",[labels[0]],[],0,line,variants=variants,
                        surface=screen,aliases=[labels[1:]+[screen,u"唯一按钮"]])
                    if answer=="0":press(buttons[0].action,screen)
                    else:give()
                self.observer=act
                engine.config.periodic_callbacks.append(act)
                return True
            def aliases(self,caption,extra):
                out=lang(caption)
                for c in extra:
                    if c not in out:out.append(c)
                return out[:10]
            def read(self,original,args,kw):
                def arg(i,key,default=None):
                    return args[i] if len(args)>i else kw.get(key,default)
                prompt=arg(0,"prompt","")
                default=arg(1,"default","")
                allow,exclude,limit=arg(2,"allow"),arg(3,"exclude","{}"),arg(4,"length")
                safe=(primary() and not blocked(prompt) and not arg(8,"mask") and not arg(10,"multiline")
                    and arg(7,"screen","input")=="input" and not arg(6,"pixel_width")
                    and (limit is None or type(limit) is int and 1<=limit<=4096)
                    and b.all(v is None or isinstance(v,strings) and len(v)<=1024 for v in (allow,exclude,default)))
                if not safe or not pg:
                    handoff(u"请在游戏窗口内核对提示并完成输入。")
                    return original(*args,**kw)
                isname=bool(re.search(r"\b(?:re)?name\b|姓名|名字|称呼",prompt,re.I))
                ctx["confirmation"]=False
                if not isname:ctx["count"]+=1
                answer=ask("text" if isname else "puzzle",[default or ""],[],0,prompt,
                    allow=allow,exclude=exclude,limit=limit or 128)
                if answer is None:return original(*args,**kw)
                if (not isinstance(answer,strings) or len(answer)>b.min(128,limit or 128)
                    or b.any(c in "{}[]\r\n" or allow is not None and c not in allow or
                              exclude is not None and c in exclude for c in answer)):
                    handoff(u"输入条件不符，请在游戏中确认。")
                    return original(*args,**kw)
                # Let the game's own input screen and rollback checkpoint run.
                # No text is evaluated, pasted or sent to a Windows control.
                args=list(args)
                if len(args)>1:args[1]=answer
                else:kw["default"]=answer
                start=time.time()
                sent=[False]
                def submit():
                    if manual["active"]:return
                    if time.time()-start>2:
                        handoff(u"请检查游戏中的输入并确认。")
                        return
                    if sent[0] or not primary() or api.current_interact_type()!="input":return
                    if api.has_screen("input") and not api.get_screen("input"):return
                    if api.get_screen("confirm") or api.get_screen("choice"):return
                    sent[0]=True
                    for event in (pg.KEYDOWN,pg.KEYUP):
                        pg.event.post(pg.event.Event(event,key=pg.K_RETURN,unicode="\r",mod=0,scancode=40,repeat=False,window=0))
                engine.config.skipping=None
                engine.config.periodic_callbacks.append(submit)
                try:return original(*args,**kw)
                finally:engine.config.periodic_callbacks.remove(submit)
            def play(self,original,called,args,kw):
                engine.config.skipping=None
                state=dict(ready=time.time()+.09,steps=0,dial="",result=False,last=None)
                def give():
                    handoff(u"请在游戏中完成操作（%s），再继续自动跑。"%called[:70])
                def choose():
                    now=time.time()
                    if now<state["ready"] or manual["active"] or not primary():return
                    if state["result"]:
                        if now-state["ready"]>.6:give()
                        return
                    if state["steps"]>120 or api.get_screen("confirm") or blocked(called):
                        give()
                        return
                    try:
                        buttons,keys,partial=exposed(called)
                        if buttons or keys:
                            surface=api.get_screen(called)
                            if surface and b.any(blocked(label) for label in rawtext(surface)):
                                give()
                                return
                        wheel=wheels(buttons)
                        choices=[]
                        for w in buttons:
                            labels=describe(w)
                            if labels:choices.append((w,labels))
                            else:partial=True
                        # A bound key is eligible only when unique in this screen.
                        keys=dict((k,v) for k,v in keys.items() if v is not None and describe(None,v))
                    except Exception:
                        give()
                        return
                    if not choices and not keys and not wheel:
                        if now-state["ready"]>.8:give()
                        return
                    if len(choices)>64:give();return
                    if state["dial"]:
                        if not wheel:give();return
                        answer="dial:"+state["dial"]
                    else:
                        ctx["count"]+=1
                        answer=ask("play",[c[1][0] for c in choices],[],0,
                            aliases=[c[1][1:] for c in choices],surface=called,partial=partial,
                            bindings=list(keys.keys()),dials=len(wheel[0]) if wheel else 0)
                        if answer is None:return
                    state["steps"]+=1
                    state["ready"]=time.time()+.115
                    if answer.startswith("dial:") and wheel:
                        requested=answer[5:]
                        digits,moves,submit=wheel
                        if len(requested)!=len(digits) or not requested.isdigit():give();return
                        if state["last"]==digits:give();return
                        state["last"]=digits
                        state["dial"]=requested
                        for i,cur in enumerate(digits):
                            diff=(int(requested[i])-cur)%10
                            if diff:
                                press(moves[(i,1 if diff<=5 else -1)],called)
                                return
                        state["result"]=True
                        state["ready"]=time.time()+1.4
                        press(submit,called)
                    elif answer.startswith("key:") and answer[4:] in keys:
                        press(keys[answer[4:]],called)
                    elif answer.isdigit() and int(answer)<len(choices):
                        press(choices[int(answer)][0].action,called)
                    else:give()
                engine.config.periodic_callbacks.append(choose)
                try:return original(called,*args,**kw)
                finally:engine.config.periodic_callbacks.remove(choose)
        return Player()
    import renpy as guide_engine
    guide_engine._library_guide=guide_player

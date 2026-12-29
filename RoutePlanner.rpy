# Analyze only existing, enabled Menu.items. No evaluation of expressions, callbacks or game functions.
init 990 python hide:
    def install_planner():
        import re
        import renpy as engine
        import store
        # Ren'Py resolves globals through store. Games can bind e.g. "id" or
        # "sum" to Character objects; do not accidentally invoke those while
        # inspecting a branch.
        try:
            import builtins as native
        except ImportError:
            import __builtin__ as native
        id, type, len, vars, getattr = native.id, native.type, native.len, native.vars, native.getattr
        sum, max, min, abs, any = native.sum, native.max, native.min, native.abs, native.any
        int, bool, float, isinstance = native.int, native.bool, native.float, native.isinstance
        range, enumerate, zip, sorted = native.range, native.enumerate, native.zip, native.sorted
        dict, set = native.dict, native.set

        number = r"[-+]?(?:\d{1,9}(?:\.\d{1,6})?|\.\d{1,6})"
        key = r"[A-Za-z_][A-Za-z0-9_]{0,80}"
        assign = re.compile(r"^((?:persistent\.)?" + key + r")\s*([-+]?=)\s*(.+)$")
        value = re.compile(r"^(?:" + number + r"|True|False)$")
        add = re.compile(r"^(" + key + r")\s*([-+])\s*(" + number + r")$")
        test = re.compile(r"^((?:persistent\.)?" + key + r")\s*(==|!=|>=|<=|>|<)\s*(" + number + r"|True|False)$")
        risk = re.compile(r"danger|risk|corrupt|debt|penalty|suspicion|damage|stress|anger|guilt|fear|fatigue|hate|badness|wound|injur|mistake|failure|hostil|jealous|(?:^|_)(?:bad|fail|loss|enemy|death|dead)(?:_|$)", re.I)
        flag = re.compile(r"route|branch|ending|choice|path|flag|unlock|replay|gallery|(?:^|_)end(?:_|$)", re.I)
        bad_end = re.compile(r"bad_?end|game_?over|death|defeat|dead_?end|failure|lose_?end", re.I)
        currency = re.compile(r"(?:^|_)(?:cash|money|credits?|gold|wallet|coins?|currency|balance)(?:_|$)",re.I)
        failed = re.compile(r"(?:fail(?:ed)?|_loss|_lose)(?:_|\d|$)",re.I)
        route = re.compile(r"(?:path|route|(?:^|_)(?:romance|relationship)_active)(?:_?(?:open|active|enabled|unlocked))?\d*$",re.I)
        # Signed deltas only. A counter such as 'trialpoints' is not a love stat.
        character_points = re.compile(r"^(?!(?:game|trial|total|victory|score|action|skill|stat|hit|health|experience|bonus|reward|player|mc|money)_)[a-z]\w*_(?:points|interest|hearts)$",re.I)
        cosmetic = re.compile(r"""^renpy\.music\.set_volume\(\s*[\d.]+(?:\s*,\s*(?:delay\s*=\s*[\d.]+|channel\s*=\s*['"]\w+['"]))*\s*\)\s*$""")
        def relation(name):
            return affinity.search(name) or character_points.match(name) or name.lower() in actors

        actors=set()
        def identify_actors():
            # Some projects keep affection in a bare variable next to
            # a same-stem Boolean route flag, and a second parallel score.
            for name,v in vars(store).items():
                if type(v) not in (type(False),type(0)): continue
                stem=re.match(r"^([a-zA-Z]\w{1,35}?)(?:_?[Rr]oute|_?[Pp]ath|_?[Ee]vent_?\d+)$",name)
                if stem and type(vars(store).get(stem.group(1))) in (type(0),type(0.0)):
                    actor=stem.group(1).lower()
                    actors.update((actor,actor+"l"))
        # Only recognised relationship stats have priority over generic quantities.
        affinity = re.compile(r"(?:^|_)(?:aff|affinity|affection|love|romance|trust|trst|friendship|relationship|bond|favor|favour|respect|res|lust|lst)(?:_|\d|$)",re.I)
        bookkeeping = re.compile(r"(?:^|_)(?:dummy|temp|tmp|count|counter|cntr|timer|duration|time|times|index|idx|page|chapter|step|kinky|against)(?:_|$)",re.I)
        timed = re.compile(r"^(?:renpy\.)?pause(?:\s+[0-9]+(?:\.[0-9]+)?|\s*\(\s*(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+)(?:\s*,\s*hard\s*=\s*(?:True|False))?\s*\))\s*$")
        exit_call = re.compile(r"^(?:MainMenu\s*\(|renpy\.(?:full_restart|quit)\s*\()")
        passive = ("Say","TranslateSay","Translate","EndTranslate","With","Scene","Show","Hide",
                   "Pass","ShowLayer","Camera","Voice","NVLClear","Window","Play","Queue","Stop","Pause")

        def presentation(line):
            text=line.strip()
            return text in ("pause","pause()") or timed.match(text) or re.match(r"^pause\s+\.\d+$",text) or text.startswith(("play ","stop ","queue ","voice ","window "))

        def numeric(text):
            if text == "True": return 1
            if text == "False": return 0
            return float(text)

        def current(info, name):
            if name in info["values"]:
                return info["values"][name]
            raw = vars(engine.game.persistent).get(name[11:]) if name.startswith("persistent.") else vars(store).get(name)
            # Ren'Py 7 can expose future.builtins.int rather than the type of a literal 0.
            if type(raw) in (type(0),type(False),type(0.0)) and abs(raw) < 1e12:
                return raw + info["delta"].get(name, 0)

        def condition(info, expr, depth=0):
            # Parentheses, Boolean operators, comparisons and primitive variables only.
            # No eval, no user-defined truth conversion, no calls into game Python.
            if not expr or expr == "True": return True
            if len(expr)>384 or depth>18: return None
            expr=expr.strip()
            if expr=="False": return False
            if expr=="_in_replay" and vars(store).get("_in_replay") is None: return False
            if not re.match(r"^[\w\s.<>=!()+-]+$",expr): return None
            if "(" in expr or ")" in expr:
                level=0
                whole=expr.startswith("(") and expr.endswith(")")
                splits={}
                for i,c in enumerate(expr):
                    if c=="(": level+=1
                    if c==")": level-=1
                    if level<0: return None
                    if not level and i<len(expr)-1:
                        whole=False
                        if c==" ":
                            for token in (" or "," and "):
                                if expr.startswith(token,i): splits.setdefault(token,[]).append(i)
                if level: return None
                if whole: return condition(info,expr[1:-1].strip(),depth+1)
            else:
                splits=None
            for op in (" or "," and "):
                if splits is None:
                    if op not in expr: continue
                    parts=expr.split(op)
                else:
                    if op not in splits: continue
                    start=0
                    parts=[]
                    for index in splits[op]:
                        parts.append(expr[start:index])
                        start=index+len(op)
                    parts.append(expr[start:])
                unknown=False
                for part in parts:
                    part=part.strip()
                    if not part:return None
                    result=condition(info,part,depth+1)
                    if result is None: unknown=True
                    elif result==(op==" or "): return result
                return None if unknown else op==" and "
            if expr.startswith("not "):
                result=condition(info,expr[4:].strip(),depth+1)
                return None if result is None else not result
            if re.match(r"^(?:persistent\.)?" + key + "$", expr):
                number_now = current(info, expr)
                return None if number_now is None else bool(number_now)
            m = test.match(expr.strip())
            if m:
                name, op, right = m.groups()
                a = current(info, name)
                if a is None: return None
                b = numeric(right)
                return {"==":a==b,"!=":a!=b,">":a>b,"<":a<b,">=":a>=b,"<=":a<=b}[op]

        def reward(info, key):
            title=getattr(engine,"_library_album",{}).get(key)
            if title:
                info["gallery"].add(title)

        def statement(info, line):
            text = line.split("#",1)[0].strip()
            if not text or text == "pass" or timed.match(text) or cosmetic.match(text): return
            if text in ("renpy.pause()","pause()"):
                info["interaction"] = True
                return
            if text=="renpy.end_replay()" and vars(store).get("_in_replay") is None: return
            if exit_call.match(text):
                info["loss"]=True
                info["unknown"]=True
                return
            match = assign.match(text)
            if not match:
                info["unknown"] = True
                return
            name, op, right = match.groups()
            if op != "=" and (name.startswith("persistent.") or flag.search(name)):
                info["marks"].append(name)
            m = add.match(right)
            if op == "=" and m and m.group(1) == name:
                op, right = m.group(2) + "=", m.group(3)
            if op=="=" and right.startswith("(") and right.endswith(")"):
                right=right[1:-1].strip()
            if op=="=" and re.match(r"""^(?:'[^'\\]{0,80}'|"[^"\\]{0,80}")$""",right):
                # Record only that this name changed. Never assume its previous
                # numeric value still applies, or infer which text means success.
                info["values"][name]=None
                info["marks"].append(name)
                return
            if not value.match(right):
                info["unknown"] = True
                info["marks"].append(name)
                return
            if op == "=":
                # An absolute assignment may set a mutually exclusive route flag, even if numeric.
                if right in ("1","True"): reward(info,name)
                old=current(info,name)
                if route.search(name) and not risk.search(name) and not name.startswith("persistent.") and right in ("True","False","0","1"):
                    if not numeric(right) and old is not None and old != 0: info["closed"].add(name)
                    elif numeric(right) and old == 0: info["opened"].add(name)
                    if numeric(right): info["closed"].discard(name)
                    else: info["opened"].discard(name)
                if relation(name) and old is not None and not flag.search(name) and not name.startswith("persistent."):
                    info["delta"][name]=info["delta"].get(name,0)+numeric(right)-old
                info["values"][name] = numeric(right)
                info["marks"].append(name + "=" + right)
                return
            if bookkeeping.search(name) and not affinity.search(name): info["marks"].append(name)
            change = numeric(right) * (-1 if op == "-=" else 1)
            info["delta"][name] = info["delta"].get(name, 0) + change
            if name in info["values"] and info["values"][name] is not None:
                info["values"][name] += change

        def followup(join, info):
            # A branch may end before the script checks the points it just granted.
            changed = set(info["delta"]) | set(info["values"])
            if not changed: return None
            for step in range(192):
                kind = type(join).__name__
                if kind == "If":
                    for expr, body in join.entries:
                        if expr and changed.intersection(re.findall(key, expr[:512])):
                            return join
                    break
                if kind=="Python":
                    source=getattr(join.code,"source",None)
                    if not source or not cosmetic.match(source.strip()): break
                elif kind not in passive and not (kind=="UserStatement" and (presentation(join.line) or join.line.strip().startswith(("show screen ","hide screen ")))): break
                join = join.next

        # Index only simple, declarative relationships in the loaded script.
        # This is a read-only hint used to break an otherwise unresolved tie.
        # No callbacks, code evaluation or edits to the running story.
        links={}
        writes={}
        changes={}
        unlocks={}
        indexed=[False]
        def simple_write(node):
            if type(node).__name__!="Python" or node.hide or node.store!="store": return None
            source=getattr(node.code,"source",None)
            if not source or len(source)>240 or "\n" in source.strip():return None
            m=assign.match(source.split("#",1)[0].strip())
            if not m or not value.match(m.group(3)):return None
            return m.groups()

        def index_links():
            if indexed[0]:return
            indexed[0]=True
            for node in engine.game.script.namemap.values():
                kind=type(node).__name__
                if kind not in ("If","Python","Menu"):continue
                filename=node.filename or ""
                if "/tl/" in "/"+filename.replace("\\","/") or filename.startswith(("renpy/","common/")):continue
                if kind=="Python":
                    write=simple_write(node)
                    if write and len(writes.setdefault(write[0],[]))<48:
                        writes[write[0]].append((filename,node.linenumber))
                        changes.setdefault(write[0],[]).append((filename,node.linenumber,write[1],write[2]))
                    continue
                if kind=="Menu":
                    for _,expr,sub in node.items[:16]:
                        if not sub or not expr or expr=="True" or len(expr)>240:continue
                        for name in set(re.findall(key,expr)):
                            if name in ("and","or","True","False","not","_in_replay"):continue
                            if len(unlocks.setdefault(name,[]))<32:unlocks[name].append((node,expr,sub))
                    continue
                if len(node.entries)>12:continue
                names=set()
                for expr,body in node.entries:
                    if not expr or len(expr)>256: continue
                    names.update(re.findall(key,expr))
                for name in names:
                    if name in ("and","or","True","False","not","_in_replay"):continue
                    if len(links.setdefault(name,[]))<80:links[name].append(node)

        def chosen_body(row,gate):
            for expr,body in gate.entries:
                ok=condition(row,expr)
                if ok is None:return None
                if ok:return body
            return []

        # Control transfers and future screens are uncertain. Never add up
        # incompatible rewards, and never make decisions for the next menu.
        blank=(0,0,0,0)
        def offer(row,score,note):
            if score>row["hint"]:
                row["hint"],row["note"]=score,note

        def opportunities(body,source,level,quota,local=True,state=None):
            best=blank
            note=""
            def keep(score,caption):
                if score>result[0]:
                    result[0],result[1]=score,caption
            result=[best,note]
            for part in body[:840]:
                if quota[0]<=0:break
                quota[0]-=1
                kind=type(part).__name__
                if kind=="Python":
                    write=simple_write(part)
                    if not write:continue
                    name,op,right=write
                    n=numeric(right)
                    if op=="+=" and n>0 and not risk.search(name) and not flag.search(name) and not currency.search(name) and not bookkeeping.search(name):
                        if relation(name):
                            keep((0,n,0,0),u"后续可能获得 %s +%.6g"%(name,n))
                        elif n<=10 and right not in ("True","False") and not name[-1].isdigit():
                            keep((0,0,n,0),u"后续可能获得 %s +%.6g"%(name,n))
                    elif level>0 and op=="=" and right=="True" and name!=source:
                        # A switch can enable a second switch via an interaction.
                        # Follow only a positive, direct guard on that switch.
                        for gate in links.get(name,[])[:10]:
                            expr,sub=gate.entries[0]
                            if not expr or expr.strip()!=name:continue
                            found,caption=opportunities(sub,name,level-1,quota)
                            if found[0] or found[1]:
                                keep(found,u"后续互动 · "+caption)
                elif kind in ("Scene","Show","Label"):
                    if kind=="Label": token="Replay "+part.name
                    else:
                        spec=getattr(part,"imspec",None)
                        if not spec or type(spec[0]) not in (native.list,native.tuple):continue
                        token="Image "+" ".join(spec[0])
                    title=getattr(engine,"_library_album",{}).get(token)
                    if title:keep((1,0,0,0),u"后续可能触发画廊 "+title[:60])
                elif kind=="If" and level>0 and state is not None:
                    active=chosen_body(state,part)
                    if active: keep(*opportunities(active,source,level-1,quota,False,state))
                elif kind=="Menu":
                    keep((0,0,0,1),u"可进入后续选择")
                    if level>=0:
                        for caption,expr,sub in part.items[:8]:
                            if sub and (not expr or expr=="True"):
                                keep(*opportunities(sub,source,level-1,quota))
                elif kind=="Jump":
                    if not part.expression:
                        name=engine.config.label_overrides.get(part.target,part.target)
                        target=engine.game.script.namemap.get(name)
                        if type(target).__name__=="Label" and local and not bad_end.search(name):
                            title=getattr(engine,"_library_album",{}).get("Replay "+target.name)
                            if title:keep((1,0,0,0),u"后续可能触发画廊 "+title[:60])
                            keep(*opportunities(target.block,source,level,quota,False))
                    break
                elif kind=="Call" and not part.expression:
                    keep((0,0,0,1),u"可进入后续互动")
                    break
                elif kind in ("While","Return"):break
            return result

        def replay_path(block,origin,state,quota):
            # Preview just one additional decision. Use the real replay
            # catalogue, not the spelling of a flag or the length of dialogue.
            if not block or quota[0]<800:return set()
            quota[0]-=800
            head=inspect(block,None,origin,None,state,800)
            if head["closed"] or head["failed"] or head["loss"]:return set()
            found=set(head["gallery"])
            sub=head["next_menu"]
            if sub and sub is not origin and len(sub.items)<=8:
                for _,expr,items in sub.items:
                    if not items or condition(head,expr) is not True or quota[0]<420:continue
                    quota[0]-=420
                    child=inspect(items,None,sub,None,head)
                    if not (child["loss"] or child["closed"] or child["failed"]):found.update(child["gallery"])
            return found

        def threshold(menu,gate,name,actual,rows):
            # Only hint at an attainable, simple positive threshold. Do not
            # assume later choices, or count the reward as already earned.
            if gate.filename!=menu.filename or gate.linenumber-menu.linenumber>1800 or risk.search(name):return
            expr,body=gate.entries[0]
            m=test.match((expr or "").strip())
            if not m or m.group(1)!=name or m.group(2) not in (">",">=") or not m.group(3).isdigit():return
            needed=int(m.group(3))+(1 if m.group(2)==">" else 0)
            if not body or max(actual)>=needed or len(changes.get(name,[]))>=48:return
            targets=[]
            for _,branch in gate.entries:
                if not branch or type(branch[-1]).__name__!="Jump" or branch[-1].expression:return
                label=branch[-1].target
                targets.append(getattr(engine,"_library_album",{}).get("Replay "+engine.config.label_overrides.get(label,label)))
            if not targets[0] or any(targets[1:]):return
            remaining=0
            for f,n,op,v in changes.get(name,[]):
                if f==menu.filename and menu.linenumber<n<gate.linenumber:
                    if op!="+=" or not v.isdigit():return
                    remaining+=int(v)
            if remaining+max(actual)<needed:return
            for row,v in zip(rows,actual):
                if v==max(actual) and row["delta"].get(name,0)>0:
                    offer(row,(1,0,0,0),u"接近回放条件 %s %.6g/%d · %s"%(name,v,needed,targets[0][:44]))

        def compare_gates(menu,rows,quota):
            names=set()
            for row in rows:names.update(row["values"]); names.update(row["delta"])
            if not names or len(names)>28:return
            index_links()
            handled=set()
            for name in sorted(names):
                if (name.startswith("persistent.") or currency.search(name) or relation(name)
                    or bookkeeping.search(name) or (name not in links and name not in unlocks)):continue
                actual=[current(row,name) for row in rows]
                if None in actual or len(set(actual))<2:continue
                locations=writes.get(name,[])
                for future,expr,sub in unlocks.get(name,[]):
                    if future.filename!=menu.filename or not 0<future.linenumber-menu.linenumber<=5200:continue
                    enabled=[condition(row,expr) for row in rows]
                    if True not in enabled or False not in enabled or None in enabled:continue
                    if id(sub) in handled:continue
                    handled.add(id(sub))
                    for row,ok in zip(rows,enabled):
                        if not ok:continue
                        titles=replay_path(sub,future,row,quota)
                        if titles:offer(row,(2,0,0,0),u"后续选项可能开放回放 "+sorted(titles)[0][:55])
                for gate in links.get(name,[]):
                    if quota[0]<=0:return
                    if id(gate) in handled:continue
                    if gate.filename==menu.filename:
                        if gate.linenumber<=menu.linenumber:continue
                    else:
                        # A foreign chapter may read the state only if all
                        # known writes are confined to this decision's file.
                        if not locations or len(locations)>12:continue
                        # Permit a single earlier initialization in a bootstrap file.
                        foreign=[(f,n) for f,n in locations if f!=menu.filename]
                        # An assignment *inside* the chapter after this test
                        # cannot erase the value before the first encounter.
                        if len(foreign)>2 or any(f==gate.filename and n<=gate.linenumber for f,n in foreign):continue
                        if sum(1 for f,n in foreign if f!=gate.filename)>1:continue
                    bodies=[chosen_body(row,gate) for row in rows]
                    if any(b is None for b in bodies):continue
                    if len(set(id(b[0]) if b else 0 for b in bodies))<2:
                        threshold(menu,gate,name,actual,rows)
                        continue
                    handled.add(id(gate))
                    # A single, immediate relationship penalty can also
                    # distinguish keeping the original value from changing it.
                    warnings=[]
                    for body in bodies:
                        first=simple_write(body[0]) if body else None
                        if first and first[1]=="-=" and relation(first[0]) and not risk.search(first[0]) and numeric(first[2])>0:
                            warnings.append((first[0],numeric(first[2])))
                        else:warnings.append(None)
                    costs=set(w for w in warnings if w)
                    if len(costs)==1 and None in warnings:
                        cost,amount=sorted(costs)[0]
                        for row,w in zip(rows,warnings):
                            if not w:offer(row,(0,amount,0,0),u"可能避免后续 %s -%.6g"%(cost,amount))
                    fork=all(b and type(b[-1]).__name__=="Jump" and not b[-1].expression for b in bodies)
                    for row,body in zip(rows,bodies):
                        if not body:continue
                        # Do not award the common destination to an option
                        # that merely skips the intervening scenes.
                        if fork and menu.filename==gate.filename:
                            titles=replay_path(body,menu,row,quota)
                            if titles:offer(row,(1,0,0,0),u"后续可能触发回放 "+sorted(titles)[0][:55])
                        if not fork and type(body[-1]).__name__=="Jump" and not body[-1].expression:
                            goal=engine.game.script.namemap.get(body[-1].target)
                            if goal is not None and goal.filename==gate.filename and goal.linenumber>gate.linenumber:
                                skipped=[]
                                cursor=gate.next
                                for _ in range(420):
                                    if cursor is None or cursor is goal or cursor.filename!=gate.filename or cursor.linenumber>=goal.linenumber:break
                                    skipped.append(cursor)
                                    if type(cursor).__name__ in ("Jump","Return","Call","Menu"):break
                                    cursor=cursor.next
                                screens=[k for k in skipped if type(k).__name__=="UserStatement" and k.line.strip().startswith("call screen ")]
                                if screens:
                                    # Entering a minigame may open a replay on
                                    # success. No claim that it will be won.
                                    for part in skipped[skipped.index(screens[0])+1:][:12]:
                                        if type(part).__name__!="If":continue
                                        for _,sub in part.entries[:3]:
                                            if not sub or type(sub[-1]).__name__!="Jump":continue
                                            for other,branch in zip(rows,bodies):
                                                if branch:continue
                                                titles=replay_path(sub,gate,other,quota)
                                                if titles:offer(other,(1,0,0,0),u"完成互动后可能触发回放 "+sorted(titles)[0][:55])
                                                elif not sub[-1].expression and not (bad_end.search(sub[-1].target) or failed.search(sub[-1].target)):
                                                    dest=engine.game.script.namemap.get(sub[-1].target)
                                                    if dest and dest.filename==gate.filename and part.linenumber<dest.linenumber<goal.linenumber:
                                                        offer(other,(0,0,0,1),u"保留后续互动机会，结果取决于操作")
                                if skipped and type(skipped[-1]).__name__=="Menu":
                                    for other,branch in zip(rows,bodies):
                                        if not branch:offer(other,*opportunities(skipped,name,1,quota,False,other))
                                    continue
                                if cursor is goal or (cursor and cursor.filename==gate.filename and cursor.linenumber>=goal.linenumber):continue
                        score,caption=opportunities(body,name,1,quota,True,row)
                        offer(row,score,caption)

        def inspect(block, join, origin, bypass, parent=None, limit=420):
            info = dict(delta={},values={},gallery=set(),marks=[],unknown=False,lines=0,loss=False,loop=False,
                        closed=set(),opened=set(),failed=False,interaction=False)
            info["possible"]=set()
            info["hint"],info["note"],info["next_menu"]=blank,"",None
            info["later"]=set()
            info["topic"]=False
            if parent is not None:
                info["values"]=dict(parent["values"])
                info["delta"]=dict(parent["delta"])
            node = block[0] if block else join
            seen, stack, extended = set(), [], 0
            for step in range(800 if parent is None else limit):
                if node is origin:
                    info["loop"] = True
                    break
                if bypass is not None and node is bypass and not stack: break
                if node is join and not stack:
                    # A sibling jumping forward can skip an entire scene after the menu.
                    # Inspect the fall-through until that label, including its own rewards.
                    if not extended and bypass is not None and join is not bypass:
                        join = bypass
                        extended = 1
                    else:
                        check = None if extended >= 4 else followup(join, info)
                        if check is None: break
                        extended, node, join = extended+1, check, check.next
                if node is None or id(node) in seen:
                    info["unknown"] = True
                    break
                seen.add(id(node))
                kind = type(node).__name__
                nxt = node.next
                if kind in ("Say","TranslateSay"):
                    info["lines"] += 1
                elif kind in ("Scene","Show"):
                    spec=getattr(node,"imspec",None)
                    if spec and type(spec[0]) in (native.list,native.tuple):
                        reward(info,"Image "+" ".join(spec[0]))
                elif kind == "Python":
                    source = getattr(node.code, "source", None)
                    if not source or len(source) > 2048 or node.hide or node.store != "store":
                        info["unknown"] = True
                        break
                    for line in source.splitlines():
                        statement(info, line)
                    if info["unknown"]: break
                elif kind in ("Jump","Call"):
                    if node.expression or len(stack) >= 6:
                        info["unknown"] = True
                        break
                    label = node.target if kind == "Jump" else node.label
                    target = engine.config.label_overrides.get(label, label)
                    info["marks"].append(target)
                    info["loss"] = info["loss"] or bool(bad_end.search(target))
                    info["failed"] = info["failed"] or bool(failed.search(target))
                    nxt = engine.game.script.namemap.get(target)
                    if nxt is None or (kind == "Call" and node.arguments):
                        info["unknown"] = True
                        break
                    if kind == "Call": stack.append(node.next)
                elif kind == "Return":
                    if not stack:
                        info["marks"].append(u"结束或返回")
                        break
                    nxt = stack.pop()
                elif kind == "Label":
                    reward(info,"Replay "+node.name)
                    if flag.search(node.name): info["marks"].append(node.name)
                elif kind == "If":
                    for expr, body in node.entries:
                        result = condition(info, expr)
                        if result is None:
                            info["unknown"] = True
                            break
                        if result:
                            if body: nxt = body[0]
                            break
                    if info["unknown"]: break
                elif kind in ("Default","Init"):
                    # Ren'Py has already applied defaults on start/load. Do not run them here.
                    pass
                elif kind == "Menu":
                    info["marks"].append(u"后续选择")
                    if not extended or bypass is not None:info["next_menu"]=node
                    # Bounded, one-level preview only. A conditional reward belongs
                    # to exactly one subpath; never sum mutually exclusive options.
                    if parent is None and len(node.items)<=8 and node is not origin:
                        best = set()
                        for caption,expr,sub in node.items:
                            if not sub or condition(info,expr) is not True: continue
                            peek = inspect(sub,join,node,None,info)
                            if peek["loss"] or peek["closed"] or peek["failed"] or peek["loop"]: continue
                            if len(peek["gallery"])>len(best): best=peek["gallery"]
                        info["possible"]=best-info["gallery"]
                    break
                elif kind == "UserStatement" and presentation(node.line):
                    if node.line.strip() in ("pause","pause()"): info["interaction"]=True
                elif kind == "UserStatement" and node.line.strip().startswith(("show screen ","hide screen ")):
                    # Static preview only. Never run an action or dismiss an actual screen.
                    info["interaction"]=True
                elif kind not in passive:
                    info["unknown"] = True
                    break
                node = nxt
            else:
                info["unknown"] = True
            return info

        # Simple deferred gates. The script table contains nodes that are not
        # on the current path too. Treat these only as warnings / hints, never
        # as guaranteed rewards or a reason to bypass confirmation.
        gates = {}
        def delayed(menu, infos):
            names=set(k for row in infos for k in row["values"] if not k.startswith("persistent.") and not route.search(k))
            if not names or len(names)>32: return
            filename = menu.filename
            if filename not in gates:
                index={}
                for item in engine.game.script.namemap.values():
                    if type(item).__name__!="If" or item.filename!=filename or len(item.entries)>2: continue
                    expr=item.entries[0][0]
                    if not expr or len(expr)>96: continue
                    match=re.match(r"^(?:not\s+)?("+key+r")$",expr.strip())
                    if match: index.setdefault(match.group(1),[]).append(item)
                gates[filename]=index
            for name in sorted(names):
                if len(set(current(row,name) for row in infos))<2: continue
                gates_here=[gate for gate in gates[filename].get(name,[]) if 0<gate.linenumber-menu.linenumber<=1400]
                for gate in sorted(gates_here,key=lambda g:g.linenumber)[:12]:
                    expr,yes=gate.entries[0]
                    no=gate.entries[1][1] if len(gate.entries)>1 and gate.entries[1][0] in (None,"True") else []
                    risks=[]
                    for body in (yes,no):
                        warning=set()
                        # Direct assignments only. Conditional sub-blocks are
                        # not flattened into the parent. Follow one literal jump.
                        nodes=native.list(body[:180])
                        for part in nodes:
                            kind=type(part).__name__
                            if kind=="Jump":
                                if not part.expression:
                                    label=engine.config.label_overrides.get(part.target,part.target)
                                    target=engine.game.script.namemap.get(label)
                                    if type(target).__name__=="Label" and target.filename==filename:
                                        scan=dict(values={},delta={},gallery=set(),marks=[],unknown=False,lines=0,
                                                  loss=False,closed=set(),opened=set(),interaction=False)
                                        for child in target.block[:80]:
                                            ck=type(child).__name__
                                            if ck=="Python":
                                                source=getattr(child.code,"source",None)
                                                if not source or child.hide or child.store!="store" or len(source)>256: break
                                                statement(scan,source)
                                                if scan["unknown"]: break
                                            elif ck=="UserStatement" and (presentation(child.line) or child.line.strip().startswith(("show screen ","hide screen "))): continue
                                            elif ck not in passive: break
                                        warning.update(scan["closed"])
                                break
                            if kind in ("Return","Menu","Call","While","Label"): break
                            if kind!="Python" or part.hide or part.store!="store": continue
                            source=getattr(part.code,"source",None)
                            if not source or len(source)>256: continue
                            m=assign.match(source.strip())
                            if m and m.group(2)=="=" and m.group(3) in ("False","0") and route.search(m.group(1)) and not risk.search(m.group(1)):
                                warning.add(m.group(1))
                        risks.append(warning)
                    if not (risks[0] or risks[1]): continue
                    for row in infos:
                        branch=condition(row,expr)
                        if branch is None: continue
                        for k in risks[0 if branch else 1]:
                            if current(row,k) and k not in row["closed"]: row["later"].add(k)

        def reason(info, taken, repeated):
            parts = []
            if repeated:
                parts.append(u"本次已选 %d 次" % taken if taken else u"本次尚未选择")
            if info["loop"]: parts.append(u"会回到此问题")
            if info["loss"]: parts.append(u"可能提前结束")
            elif info["failed"]: parts.append(u"可能进入失败分支")
            if info["closed"]: parts.append(u"可能关闭路线 " + u"、".join(sorted(info["closed"])[:3]))
            if info["later"]: parts.append(u"后续条件可能关闭 " + u"、".join(sorted(info["later"])[:3]))
            if info["topic"]: parts.append(u"可先处理此项")
            if info["opened"]: parts.append(u"可能开启路线 " + u"、".join(sorted(info["opened"])[:3]))
            if info["gallery"]: parts.append(u"预计触发画廊：" + u"、".join(sorted(info["gallery"])[:4])[:100])
            if info["note"]:parts.append(info["note"])
            if info["possible"]: parts.append(u"后续选择可触发画廊：" + u"、".join(sorted(info["possible"])[:3])[:88])
            if info["unknown"]: parts.append(u"有未能判定的条件")
            elif info["interaction"]: parts.append(u"途中可能需要操作")
            for name in sorted(info["delta"],key=lambda k:(not bool(relation(k)),k)):
                if bookkeeping.search(name) and not affinity.search(name): continue
                n = info["delta"][name]
                if n:
                    parts.append(u"%s %+.6g%s" % (name,n,u"（风险）" if risk.search(name) else u""))
            for mark in info["marks"]:
                if mark not in parts: parts.append(mark)
            if info["lines"]: parts.append(u"约 %d 句剧情" % info["lines"])
            return u" · ".join(parts[:5]) or u"未发现可比较的属性变化"

        def plan(menu_node, available_indices, history=None):
            # Keep native Menu.items indices. Filtering a disabled choice must
            # never transfer its visit count to the next visible choice.
            history = history or {}
            taken = [history.get(i,0) if isinstance(i,int) else 0 for i in available_indices]
            try:
                if not available_indices or len(available_indices) > 64:
                    raise ValueError()
                if not actors: identify_actors()
                blocks = [menu_node.items[i][2] for i in available_indices]
                forward = []
                for block in blocks:
                    if not block: continue
                    tail = block[-1]
                    if type(tail).__name__ != "Jump" or tail.expression: continue
                    target = engine.game.script.namemap.get(engine.config.label_overrides.get(tail.target, tail.target))
                    if target is not None and target.filename == menu_node.filename and 0 < target.linenumber-menu_node.linenumber <= 6000:
                        forward.append(target)
                # Only consider a single forward skip with a fall-through branch.
                # A terminal sibling or competing jumps are separate paths.
                tails = [type(block[-1]).__name__ if block else "Pass" for block in blocks]
                bypass = None
                if (forward and "Return" not in tails and tails.count("Jump")==len(forward)
                        and len(forward)<len(blocks) and len(set(id(n) for n in forward))==1):
                    bypass = forward[0]
                # If every visible branch explicitly returns or jumps away,
                # .next may be the destination of just one Jump, not a shared
                # continuation. Inspect that destination before scoring it.
                terminal = all(t in ("Return","Jump") for t in tails) and (
                    "Return" in tails or getattr(menu_node,"set",None) or
                    (type(menu_node.next).__name__=="Label" and getattr(engine,"_library_album",{}).get("Replay "+menu_node.next.name)))
                join = None if terminal else menu_node.next
                infos = [inspect(block,join,menu_node,bypass) for block in blocks]
                # One branch might jump directly past two choices to a
                # common reward. Check competing submenus before treating
                # that reward as a reason to skip an earlier opportunity.
                if len(forward)==len(infos) and len(infos)<=8 and any(row["gallery"] for row in infos):
                    if not terminal and menu_node.next in forward and len(set(id(n) for n in forward))>1:
                        infos=[inspect(block,None,menu_node,None) for block in blocks]
                    budget=[12000]
                    for row in infos:
                        future=row["next_menu"]
                        if row["gallery"] or row["possible"] or not future or len(future.items)>8:continue
                        for _,expr,sub in future.items:
                            if not sub or condition(row,expr) is not True:continue
                            titles=replay_path(sub,future,row,budget)
                            if titles:
                                row["possible"].add(sorted(titles)[0])
                                break
                delayed(menu_node,infos)
                if bypass and any(row["next_menu"] is not None for row in infos):
                    # Skipping a question may jump straight into a route loss.
                    # The ordinary preview ends just before this label. Inspect
                    # the actual jump without crediting unrelated later gains.
                    for block,tail,row in zip(blocks,tails,infos):
                        if tail!="Jump" or row["next_menu"] is not None:continue
                        landing=inspect(block,join,menu_node,None)
                        row["later"].update(landing["closed"]-row["closed"])
                # In topic hubs, close out enabled one-shot items before leaving.
                # Keep ordinary, mutually exclusive menu choices unclassified.
                topics=[]
                for i,index in enumerate(available_indices):
                    expr=menu_node.items[index][1]
                    if expr and expr!="True" and condition(infos[i],expr) is False and set(re.findall(key,expr)).intersection(infos[i]["values"]):
                        topics.append(i)
                if len(topics)>=2 and len(topics)<len(infos):
                    for i in topics: infos[i]["topic"]=True
                # A benefit in one attribute must never silently override a loss in another.
                keys = sorted(set(k for info in infos for k in info["delta"] if
                    not (k.startswith("persistent.") or flag.search(k) or (bookkeeping.search(k) and not relation(k)))))
                # Spending is often the price of an interaction. Never select a
                # branch solely for the cash it keeps, or conceal that tradeoff.
                for k in keys[:]:
                    if currency.search(k):
                        keys.remove(k)
                        for row in infos:
                            if row["delta"].get(k,0): row["marks"].append(u"涉及资金变化")
                # Values 0/1/2/... across a single menu commonly encode a choice ID.
                # For an unfamiliar stat, let an actual downstream reward decide.
                numbered=False
                for k in keys[:]:
                    if relation(k) or risk.search(k) or len(menu_node.items)<3: continue
                    values=set(info["delta"].get(k,0) for info in infos)
                    # A later visit may have only e.g. indices 0, 1, 4 left.
                    offsets=set(row["delta"].get(k,0)-i for row,i in zip(infos,available_indices))
                    if (len(values)>=3 and values==set(range(len(values)))) or (len(values)>=2 and len(offsets)==1 and offsets.issubset(set((0,-1)))):
                        numbered=True
                        keys.remove(k)
                        for row in infos: row["marks"].append(u"%s 可能是选项编号" % k)
                vectors = [[info["delta"].get(k,0)*(-1 if risk.search(k) else 1) for k in keys] for info in infos]
                ideal = [max(col) for col in zip(*vectors)]
                winners = [i for i,vec in enumerate(vectors) if vec == ideal]
                ambiguous = history or any(row["marks"] or row["unknown"] or row["loop"] or row["loss"] or row["gallery"] or row["interaction"] or row["failed"] or row["closed"] or row["opened"] or row["later"] or row["topic"] for row in infos)
                automatic = len(winners) == 1 and not ambiguous
                def rank(i):
                    row = infos[i]
                    # Prefer unexplored choices on a return visit. If all
                    # were tried, favour a path without a known back edge.
                    points=sum(n for k,n in zip(keys,vectors[i]) if relation(k))
                    return (not row["loss"],-len(row["closed"]),not row["failed"],-len(row["later"]),not taken[i],not (taken[i] and row["loop"]),
                            -taken[i],len(row["opened"]),len(row["gallery"]|row["possible"]),points,
                            len(row["gallery"]),row["topic"],sum(vectors[i]))
                choice = winners[0] if automatic else max(range(len(infos)),key=lambda i:(rank(i),-i))
                # A second layer can distinguish equally ranked branches.
                # Conditional bonuses never turn a prompt into an automatic click.
                tied=[i for i in range(len(infos)) if rank(i)==rank(choice)]
                split=False
                exclusive=all(infos[i]["gallery"] for i in tied) and len(set(
                    native.tuple(sorted(infos[i]["gallery"])) for i in tied))>1
                if len(tied)>1 and not history and len(tied)<=12 and not exclusive:
                    group=[infos[i] for i in tied]
                    quota=[18000]
                    compare_gates(menu_node,group,quota)
                    for pos in tied:
                        row=infos[pos]
                        # If evaluation stops at a game-specific call, only
                        # highlight literal rewards later in that same branch.
                        # Do not follow its callbacks or assume they ran.
                        if row["unknown"] and blocks[pos]:
                            score,note=opportunities(blocks[pos],"",1,quota,False,row)
                            if score[0] or score[1]:offer(row,score,note)
                        if tails[pos] not in ("Return","Jump") and "Jump" in tails and join and not bypass:
                            # A backward jump can bypass a reward on fall-through.
                            cursor=join
                            ahead=[]
                            for _ in range(60):
                                if not cursor:break
                                kind=type(cursor).__name__
                                if kind=="Python":
                                    if not simple_write(cursor):break
                                elif kind=="UserStatement":
                                    if not presentation(cursor.line) and not cursor.line.strip().startswith(("show screen ","hide screen ")):break
                                elif kind not in passive:break
                                ahead.append(cursor)
                                cursor=cursor.next
                            offer(row,*opportunities(ahead,"",0,quota,False,row))
                        future=row["next_menu"]
                        if not future and bypass and tails[pos]=="Jump" and any(other["unknown"] for other in group):
                            # Compare the menu beyond a jump with an opaque
                            # screen on the alternative. Only use it as a hint.
                            landing=inspect(blocks[pos],join,menu_node,None)
                            if not (landing["loss"] or landing["closed"] or landing["failed"]):
                                future=landing["next_menu"]
                        if future is None or len(future.items)>8: continue
                        # A long unconditional jump can rejoin *after* a skipped
                        # interaction. Never assign that shared menu to the skip.
                        if any(other["unknown"] and other["next_menu"] is None and
                               not other["values"] and not other["delta"] for other in group if other is not row):continue
                        children=[]
                        for caption,expr,sub in future.items:
                            if not sub or condition(row,expr) is not True:continue
                            child=inspect(sub,menu_node.next,future,None,row)
                            if child["closed"] or child["loss"] or child["failed"] or child["loop"]: continue
                            children.append(child)
                            for k,n in child["delta"].items():
                                gain=n-row["delta"].get(k,0)
                                if gain>0 and relation(k) and not risk.search(k):
                                    offer(row,(0,gain,0,0),u"后续选择可获得 %s +%.6g"%(k,gain))
                        if children:
                            compare_gates(future,children,quota)
                            for child in children:
                                if child["note"]:offer(row,child["hint"],u"后续选择 · "+child["note"])
                    if quota[0]<=0:
                        for row in group:row["hint"],row["note"]=blank,""
                    choice=max(tied,key=lambda i:(infos[i]["hint"],-i))
                    split=sum(1 for i in tied if infos[i]["hint"]==infos[choice]["hint"])==1
                # A longer branch or earlier menu position is not evidence of a reward.
                suggested = split or len(tied)==1
                if numbered and history and not any(row["closed"] or row["later"] or row["loss"] or row["gallery"] or row["possible"] for row in infos):
                    suggested=False
                return dict(pick=choice,suggested=suggested,ask=len(infos)>1 and not automatic,
                            reasons=[reason(row,taken[i],bool(history)) for i,row in enumerate(infos)])
            except Exception:
                pick = taken.index(min(taken)) if taken else 0
                message = u"脚本结构特殊，请自行选择"
                return dict(pick=pick,ask=len(available_indices)>1,
                            reasons=[u"本次已选 %d 次，请自行选择" % n if n else message for n in taken])

        engine._library_plan = plan
    install_planner()

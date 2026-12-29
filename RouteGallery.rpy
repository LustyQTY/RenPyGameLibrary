# This helper runs only inside the isolated game copy, never in the user's game.
# Discovery uses Ren'Py's loaded nodes, including compiled scripts. The Python
# fragments in these nodes are inspected as syntax, not evaluated.
init 1500 python hide:
    def install_gallery_helper():
        import ast, json, os, re
        import renpy as engine
        import store as state
        from renpy import exports as api
        try:
            import builtins as native
        except ImportError:
            import __builtin__ as native
        root = engine.config.basedir
        configured = engine.config.savedir
        local = not engine.config.save_directory or (bool(configured) and os.path.normcase(os.path.abspath(configured)) ==
            os.path.normcase(os.path.abspath(os.path.join(engine.config.gamedir,"saves"))))
        custom = bool(configured) and not local and configured != engine.game.args.savedir
        try:
            strings = (basestring,)
        except NameError:
            strings = (str,)

        # Bind built-ins explicitly. A game may use id, type, or list as character names.
        id, type, list, set, dict, str, tuple = native.id, native.type, native.list, native.set, native.dict, native.str, native.tuple
        data = engine.game.persistent
        specs = {}
        items = {}
        notes = set()
        other = u"有自定义条件无法完整判断，已跳过。"
        denied = re.compile(r"paid|premium|support|donat|patreon|account|founder|pass|dlc|purchas|subscr|build|versi|license|vip|code|secret|entitle|payment|tier|reward|pledge|nsfw|agegate|access|cheat|bonus|store|demo|trial|promo|credit|debug", re.I)
        def syntax(source):
            if not isinstance(source,strings) or len(source)>524288:
                return None
            try:
                return ast.parse(source.strip())
            except (ValueError,TypeError,SyntaxError,RuntimeError):
                return None
        def expr(source):
            tree=syntax(source)
            if tree and len(tree.body)==1 and isinstance(tree.body[0],ast.Expr):
                return tree.body[0].value
        def literal(node, values):
            if isinstance(node,ast.Name):
                return {"True":True,"False":False,"None":None}.get(node.id,values.get(node.id))
            if isinstance(node,ast.Str):
                return node.s
            if isinstance(node,ast.Num):
                return node.n
            if isinstance(node,ast.Subscript):
                seq=literal(node.value,values)
                key=index(node,values)
                if isinstance(seq,(list,tuple,dict)) and isinstance(key,strings+(int,)):
                    try:
                        return seq[key]
                    except (KeyError,TypeError,IndexError):
                        pass
            return getattr(node,"value",None) if type(node).__name__ in ("NameConstant","Constant") else None
        def index(node,values):
            sub=node.slice
            return literal(sub.value if isinstance(sub,ast.Index) else sub,values)
        def field(node):
            if isinstance(node,ast.Attribute) and getattr(node.value,"id","")=="persistent":
                key=node.attr
                if not denied.search(key) and re.search(r"^(gallery|replays?|cg|scene|g_?\d|album|memories|unlock(?:ed)?_?(?:cg|replay|gallery|scene)|seen_?(?:cg|replay|gallery|scene))|_(?:gallery|scene|replay|cg)_?\d*_(?:unlock|unlocked)$",key,re.I):
                    return key
        def flag(node,values,member=None):
            sub=isinstance(node,ast.Subscript)
            key=field(node.value if sub else node)
            if not key:
                return None
            value=getattr(data,key,None)
            slot=index(node,values) if sub else member
            mode="flag"
            title="persistent."+key
            if sub or member is not None:
                if type(slot) is not int and (not isinstance(slot,strings) or not slot or denied.search(slot)):
                    return None
                title+="["+json.dumps(slot,ensure_ascii=True)+"]"
                if member is not None:
                    if not isinstance(value,(set,list)) or len(value)>20000 or not all(isinstance(v,strings+(int,)) for v in value):
                        return None
                    mode="member"
                    value=slot in value
                elif isinstance(value,dict) and slot in value:
                    mode="index"
                    value=value[slot]
                elif isinstance(value,list) and type(slot) is int and 0<=slot<len(value):
                    mode="index"
                    value=value[slot]
                else:
                    return None
            if type(value) not in (bool,int,type(None)) or value not in (None,0,1):
                return None
            specs[title]=(mode,key,slot)
            return [title]
        def seen(kind,name):
            if isinstance(name,tuple) and all(isinstance(v,strings) for v in name):
                name=" ".join(name)
            if not isinstance(name,strings) or not name or len(name)>512:
                return None
            if kind=="Replay" and not api.has_label(name):
                return None
            if kind=="Music":
                name=re.sub(r"^<.*?>","",name)
            key=kind+" "+name
            specs[key]=(kind,name,None)
            return [key]
        def positive(node,values):
            # Build complete conditions before registering an item. A partial
            # conjunction would change progress without opening the entry.
            if isinstance(node,ast.BoolOp):
                if isinstance(node.op,ast.And):
                    return combine([positive(v,values) for v in node.values])
                if isinstance(node.op,ast.Or) and len(node.values)==2:
                    # A per-entry seen test plus a gallery-wide switch. Never
                    # toggle the global switch to unlock an individual entry.
                    first,alt=node.values
                    if isinstance(first,ast.Call) and (field(alt) in ("gallery_unlocked","gallery_unlock") or
                            getattr(alt,"id","").lower() in ("galleryunlock","gallery_unlocked","gallery_unlock")):
                        if (field(alt) and getattr(data,field(alt),False)) or vars(state).get(getattr(alt,"id",""),False) is True:
                            notes.add(u"游戏已打开全局画廊开关，无法单独回锁相应条目。")
                            return None
                        return positive(first,values)
                return None
            if isinstance(node,ast.Compare) and len(node.ops)==1:
                if isinstance(node.ops[0],ast.In):
                    val=literal(node.left,values)
                    return flag(node.comparators[0],values,val) if val is not None else None
                if isinstance(node.ops[0],(ast.Eq,ast.Is)) and literal(node.comparators[0],values) in (1,True):
                    return flag(node.left,values)
            if isinstance(node,ast.Call) and node.args and getattr(getattr(node.func,"value",None),"id","")=="renpy":
                kind={"seen_label":"Replay","seen_image":"Image","seen_audio":"Music"}.get(node.func.attr)
                if kind:
                    return seen(kind,literal(node.args[0],values))
            return flag(node,values)
        def combine(parts):
            return None if any(p is None for p in parts) else [f for p in parts for f in p]
        def add(kind,name,keys):
            if keys is None:
                notes.add(other)
            elif keys:
                items.setdefault((kind,name),set()).update(keys)
        def standard():
            visited=set()
            for title,album in sorted(list(vars(state).items())):
                if id(album) in visited:
                    continue
                if type(album) is getattr(state,"MusicRoom",None):
                    visited.add(id(album))
                    for track in album.playlist:
                        if track not in album.always_unlocked:
                            add(u"音乐室",track,seen("Music",track))
                if type(album) is not getattr(state,"Gallery",None):
                    continue
                visited.add(id(album))
                titles={id(v):k for k,v in album.buttons.items()}
                for n,button in enumerate(album.button_list):
                    parts=[]
                    for item in [button]+list(button.images):
                        for cond in item.conditions:
                            if hasattr(cond,"images"):
                                parts.extend(seen("Image",key) for key in cond.images)
                            elif hasattr(cond,"condition"):
                                parts.append(positive(expr(cond.condition),{}))
                            elif "AllPrior" not in type(cond).__name__:
                                parts.append(None)
                    add(u"图片画廊",title+" · "+str(titles.get(id(button),n+1)),combine(parts))

        def sequence(source):
            if not isinstance(source,strings):
                return None
            vals=vars(state).get(source.strip())
            if not isinstance(vals,(list,tuple)):
                try:
                    vals=ast.literal_eval(source.strip())
                except (ValueError,TypeError,SyntaxError,RuntimeError):
                    return None
            if isinstance(vals,(list,tuple)) and 0<len(vals)<=20000:
                return vals

        # Page loops often use a filtered view built with display.append(row).
        # Trace only direct copies or literal column projections. Unknown columns
        # stay empty, so e.g. a dynamic replay scope can't become a condition.
        def aliases(part,out,loop=None):
            if type(part).__name__=="SLFor":
                loop=(part.variable,part.expression)
            source=getattr(getattr(part,"code",None),"source",None)
            if loop and isinstance(source,strings):
                match=re.match(r"^\s*(\w+)\.append\(\s*(\w+)\s*\)\s*$",source)
                if match and match.group(2)==loop[0]:
                    out[match.group(1)]=loop[1]
                call=expr(source)
                if (isinstance(call,ast.Call) and getattr(call.func,"attr","")=="append" and
                    isinstance(call.func.value,ast.Name) and len(call.args)==1 and isinstance(call.args[0],(ast.List,ast.Tuple))):
                    cols=call.args[0].elts
                    rows=sequence(loop[1])
                    if rows is not None and len(cols)<=64 and len(rows)*len(cols)<=250000:
                        def project(col,row):
                            if isinstance(col,ast.Subscript) and getattr(col.value,"id","")==loop[0]:
                                return literal(col,{loop[0]:row})
                        out[call.func.value.id]=[[project(col,row) for col in cols] for row in rows]
            for child in getattr(part,"children",()) or ():
                aliases(child,out,loop)
            for cond,child in getattr(part,"entries",()) or ():
                aliases(child,out,loop)
            if getattr(part,"block",None):
                aliases(part.block,out,loop)

        def bindings(nodes,loops):
            for var,source in reversed(loops):
                if isinstance(source,list):
                    return [{var:row} for row in source]
                if not isinstance(source,strings):
                    continue
                rows=sequence(source)
                if rows is not None:
                    return [{var:row} for row in rows]
                if not re.match(r"^\s*range\s*\(",source):
                    continue
                for node in nodes:
                    if node is None:
                        continue
                    for sub in ast.walk(node):
                        if isinstance(sub,ast.Subscript) and isinstance(sub.value,ast.Name):
                            subscript=sub.slice.value if isinstance(sub.slice,ast.Index) else sub.slice
                            if getattr(subscript,"id","")!=var:
                                continue
                            name=sub.value.id
                            rows=sequence(name)
                            if rows is not None and not denied.search(name):
                                return [{var:i,name:rows} for i in range(len(rows))]
            return [{}]
        def collect_replay(call,guards,loops):
            selector=call.args[0] if call.args else None
            locked=call.args[2] if len(call.args)>2 else None
            for kw in call.keywords:
                if kw.arg=="label":
                    selector=kw.value
                elif kw.arg=="locked":
                    locked=kw.value
            # Custom gallery rows with a formatted label are handled as tables.
            if isinstance(selector,ast.Call):
                if not (getattr(selector.func,"attr","")=="format" and loops):
                    notes.add(other)
                return
            for values in bindings([selector]+list(guards),loops):
                name=literal(selector,values)
                if not isinstance(name,strings) or not api.has_label(name):
                    if isinstance(selector,ast.Attribute):
                        notes.add(u"有回放由游戏内的动态对象或剧情存档控制，未改动这些数据。")
                    else:
                        notes.add(other)
                    continue
                parts=[positive(g,values) for g in guards]
                if locked is None or getattr(locked,"id","")=="None" or type(locked).__name__ in ("NameConstant","Constant") and locked.value is None:
                    parts.append(seen("Replay",name))
                elif isinstance(locked,ast.UnaryOp) and isinstance(locked.op,ast.Not):
                    parts.append(positive(locked.operand,values))
                elif literal(locked,values) not in (False,0):
                    parts.append(None)
                add(u"剧情回放",name,combine(parts))

        def inspect_source(source,guards=(),loops=()):
            if not isinstance(source,strings) or not re.search("gallery|replay",source,re.I):
                return
            tree=syntax(source)
            if not tree:
                return
            for node in ast.walk(tree):
                if isinstance(node,ast.Call) and getattr(node.func,"id","")=="Replay":
                    collect_replay(node,guards,loops)
                if not isinstance(node,ast.Assign):
                    continue
                if not any(re.search("gallery|replay",getattr(t,"id",""),re.I) for t in node.targets):
                    continue
                for row in ast.walk(node.value):
                    if not isinstance(row,(ast.List,ast.Tuple,ast.Dict)):
                        continue
                    elems=row.values if isinstance(row,ast.Dict) else row.elts
                    keys=[e for e in elems if field(e)]
                    if len(keys)!=1:
                        continue
                    targets=[e.s for e in elems if isinstance(e,ast.Str) and api.has_label(e.s)]
                    if len(targets)==1:
                        name=targets[0]
                        add(u"剧情回放",name,combine([flag(keys[0],{}),seen("Replay",name)]))

        def screen(part,album,views,guards=(),loops=()):
            if type(part).__name__=="SLFor":
                loops+=((part.variable,views.get(part.expression,part.expression)),)
            keys=dict(getattr(part,"keyword",()) or ())
            if "sensitive" in keys and keys["sensitive"]!="True":
                guards+=(expr(keys["sensitive"]),)
            for key in ("action","alternate","clicked"):
                inspect_source(keys.get(key),guards,loops)
            for child in getattr(part,"children",()) or ():
                screen(child,album,views,guards,loops)
            if getattr(part,"block",None):
                screen(part.block,album,views,guards,loops)
            for cond,block in getattr(part,"entries",()) or ():
                branch=guards
                if cond:
                    test=expr(cond)
                    branch+=(test,)
                    # Some screens open a separate detail page instead of a Replay.
                    if album and re.search(r"renpy\.seen_(?:image|label|audio)\(",cond) and not cond.lstrip().startswith("not "):
                        for row in bindings(branch,loops):
                            fields=combine([positive(g,row) for g in branch])
                            if fields:
                                kind,name,_=specs[fields[0]]
                                label={"Replay":u"剧情回放","Image":u"图片画廊","Music":u"音乐室"}.get(kind,u"自定义画廊")
                                add(label,name,fields)
                            else:
                                notes.add(other)
                screen(block,album,views,branch,loops)
            inspect_source(getattr(getattr(part,"code",None),"source",None),guards,loops)

        def discover():
            standard()
            for node in engine.game.script.namemap.values():
                path=(node.filename or "").replace("\\","/").lower()
                if path.startswith(("renpy/","common/","game/tl/","tl/")) or "/renpy/common/" in path or "zz_route_gallery." in path:
                    continue
                if isinstance(node,engine.ast.Screen):
                    name=node.screen.name
                    if denied.search(name):
                        continue
                    album=re.search(r"gallery|replays?|album|memories|^cg_",name,re.I)
                    views={}
                    aliases(node.screen,views)
                    screen(node.screen,album,views)
                elif isinstance(node,engine.ast.Python):
                    inspect_source(node.code.source)
                elif type(node).__name__ in ("Default","Define") and re.search(r"gallery|replay",node.varname,re.I):
                    if isinstance(node.code.source,strings):
                        inspect_source(node.varname+" = "+node.code.source)
            if any(re.search(r"gallery_entries$|^is_collectible_unlocked$",key,re.I) for key in vars(state)):
                notes.add(u"存在自定义收藏或进度系统，未修改游戏任务、奖励与小游戏状态。")
            # Merge overlapping requirements into single selectable units.
            # Otherwise relocking one checkbox could also disable another.
            owner={}
            groups={}
            for key,fields in sorted(items.items()):
                if not fields:
                    continue
                linked=set(owner[f] for f in fields if f in owner)
                group=[key]
                united=set(fields)
                for old in linked:
                    names,prior=groups.pop(old)
                    group.extend(names)
                    united.update(prior)
                groups[key]=(group,united)
                for f in united:
                    owner[f]=key
            entries=[]
            for group,fields in groups.values():
                names=sorted(set(name for kind,name in group))
                kinds=set(kind for kind,name in group)
                kind=group[0][0] if len(kinds)==1 else u"关联项目"
                title=" / ".join(names[:3])+(u" 等 %d 项"%len(names) if len(names)>3 else "")
                entries.append(dict(kind=kind,name=title,fields=sorted(fields)))
            return sorted(entries,key=lambda row:(row["kind"],row["name"])),sorted(owner)

        def active(profile,key):
            kind,name,slot=specs[key]
            if kind=="Replay":
                return name in profile._seen_ever
            if kind=="Image":
                return tuple(name.split()) in profile._seen_images
            if kind=="Music":
                return name in profile._seen_audio
            value=getattr(profile,name,None)
            if kind=="member":
                return slot in value
            if kind=="index":
                value=value[slot]
            return value==1
        def apply(key,enable):
            kind,name,slot=specs[key]
            if kind=="Replay":
                (api.mark_label_seen if enable else api.mark_label_unseen)(name)
            elif kind=="Image":
                (api.mark_image_seen if enable else api.mark_image_unseen)(name)
            elif kind=="Music":
                (api.mark_audio_seen if enable else api.mark_audio_unseen)(name)
            else:
                value=getattr(data,name,None)
                if kind=="member":
                    if enable:
                        (value.add if isinstance(value,set) else value.append)(slot)
                    else:
                        value.remove(slot)
                elif kind=="index":
                    value[slot]=int(enable) if type(value[slot]) is int else enable
                else:
                    setattr(data,name,int(enable) if type(value) is int else enable)
        def run():
            result=dict(version=engine.config.version or "",saveId=engine.config.save_directory or "",local=local,custom=custom,count=0,fields=[],enabled=[],entries=[],verified=False,reason="")
            status=0
            try:
                with open(os.path.join(root,"plan.json"),"rb") as reader:
                    plan=json.loads(reader.read().decode("utf-8").lstrip(u"\ufeff"))
                mode=plan["mode"]
                if mode not in ("scan","gallery","gallery_check"):
                    raise ValueError("mode")
                # Pull in every mirror before marking anything unseen. The first
                # native update unions seen sets from the loaded profiles.
                engine.persistent.update()
                entries,keys=discover()
                if not keys:
                    result["reason"]=u"未识别到可以单独管理的画廊条件。"
                elif len(keys)>20000:
                    result["reason"]=u"画廊条件过多，已停止处理。"
                else:
                    if plan.get("existing") or mode=="gallery_check":
                        profile=engine.persistent.load(os.path.join(engine.config.savedir,"persistent"))
                        if profile is None:
                            raise IOError("persistent")
                    if mode!="scan":
                        selected=set(plan["selection"]["fields"])
                        enable=not plan["selection"]["relock"]
                        if not selected or not selected.issubset(keys):
                            raise ValueError("selection")
                        if mode=="gallery":
                            for key in sorted(selected):
                                if active(data,key)!=enable:
                                    apply(key,enable)
                            api.save_persistent()
                        if any(active(data,key)!=enable for key in selected):
                            raise ValueError("change %s %s"%(mode, [k for k in selected if active(data,k)!=enable][:3]))
                    enabled=[key for key in keys if active(data,key)]
                    if mode=="gallery_check" and enabled!=[key for key in keys if active(profile,key)]:
                        raise IOError("profile verification")
                    result.update(count=len(keys),fields=keys,entries=entries,enabled=enabled,verified=True)
                result["reason"]+=u" ".join(sorted(notes))
            except IOError:
                status=5
                result["reason"]=u"引擎未能读取或核对画廊记录，未写入。"
            except Exception as error:
                status=5
                result["reason"]=u"画廊分析失败（%s）。"%type(error).__name__
                import traceback
                with open(os.path.join(root,"failure.txt"),"wb") as stream:
                    stream.write(traceback.format_exc().encode("utf-8","replace"))
            with open(os.path.join(root,"gallery.json"),"wb") as output:
                output.write(json.dumps(result,ensure_ascii=True).encode("ascii"))
            api.quit(status=status)
        # In a generated route the engine has a fresh, private profile. Observe
        # complete gallery requirements without running the editing path.
        def observe():
            try:
                entries,keys=discover()
                if not keys or len(keys)>20000: return
                def complete(entry):
                    return native.all(active(data,f) for f in entry["fields"])
                pending=[e for e in entries if not complete(e)]
                engine._library_album=dict((f,e["name"]) for e in entries for f in e["fields"])
                def reached():
                    earned=[e for e in pending if complete(e)]
                    fields=sorted(f for e in earned for f in e["fields"])
                    if native.sum(len(f) for f in fields)>240000: return None,0
                    return fields,len(earned)
                engine._library_earned=reached
            except Exception:
                # Custom gallery formats must not prevent ordinary play.
                pass
        with open(os.path.join(root,"plan.json"),"rb") as reader:
            mode=json.loads(reader.read().decode("utf-8").lstrip(u"\ufeff")).get("mode")
        engine.config.start_callbacks.insert(0,observe if mode=="observe" else run)
    install_gallery_helper()

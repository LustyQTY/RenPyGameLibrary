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
        test = re.compile(r"^(" + key + r")\s*(==|!=|>=|<=|>|<)\s*(" + number + r"|True|False)$")
        risk = re.compile(r"danger|risk|corrupt|debt|penalty|suspicion|damage|stress|anger|guilt|fear|fatigue|hate|badness|wound|injur|mistake|failure|hostil|jealous|(?:^|_)(?:bad|fail|loss|enemy|death|dead)(?:_|$)", re.I)
        flag = re.compile(r"route|branch|ending|choice|path|flag|unlock|replay|gallery|(?:^|_)end(?:_|$)", re.I)
        bad_end = re.compile(r"bad_?end|game_?over|death|defeat|dead_?end|failure|lose_?end", re.I)
        passive = ("Say","TranslateSay","Translate","EndTranslate","With","Scene","Show","Hide",
                   "Pass","ShowLayer","Camera","Voice","NVLClear","Window","Play","Queue","Stop","Pause")

        def numeric(text):
            if text == "True": return 1
            if text == "False": return 0
            return float(text)

        def current(info, name):
            if name in info["values"]:
                return info["values"][name]
            raw = vars(store).get(name)
            if type(raw) in (int, bool, float) and abs(raw) < 1e12:
                return raw + info["delta"].get(name, 0)

        def condition(info, expr):
            # Only a deliberately small, non-executing subset. Unknown is distinct from False.
            if not expr or expr == "True": return True
            if expr == "False": return False
            if len(expr) > 256: return None
            for op in (" or "," and "):
                if op in expr:
                    for part in expr.split(op):
                        result = condition(info, part.strip())
                        if result is None or result == (op == " or "): return result
                    return op == " and "
            if expr.startswith("not "):
                result = condition(info, expr[4:].strip())
                return None if result is None else not result
            if re.match("^" + key + "$", expr):
                number_now = current(info, expr)
                return None if number_now is None else bool(number_now)
            m = test.match(expr.strip())
            if m:
                name, op, right = m.groups()
                a = current(info, name)
                if a is None: return None
                b = numeric(right)
                return {"==":a==b,"!=":a!=b,">":a>b,"<":a<b,">=":a>=b,"<=":a<=b}[op]

        def statement(info, line):
            text = line.split("#",1)[0].strip()
            if not text or text == "pass": return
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
            if not value.match(right):
                info["unknown"] = True
                info["marks"].append(name)
                return
            if op == "=":
                # An absolute assignment may set a mutually exclusive route flag, even if numeric.
                info["values"][name] = numeric(right)
                info["marks"].append(name + "=" + right)
                return
            change = numeric(right) * (-1 if op == "-=" else 1)
            info["delta"][name] = info["delta"].get(name, 0) + change
            if name in info["values"]:
                info["values"][name] += change

        def followup(join, info):
            # A branch may end before the script checks the points it just granted.
            changed = set(info["delta"]) | set(info["values"])
            if not changed: return None
            for step in range(16):
                kind = type(join).__name__
                if kind == "If":
                    for expr, body in join.entries:
                        if expr and changed.intersection(re.findall(key, expr[:512])):
                            return join
                    break
                if kind not in passive: break
                join = join.next

        def inspect(block, join, origin):
            info = dict(delta={},values={},marks=[],unknown=False,lines=0,loss=False,loop=False)
            node = block[0] if block else join
            seen, stack, extended = set(), [], False
            for step in range(480):
                if node is origin:
                    info["loop"] = True
                    break
                if node is join and not stack:
                    check = None if extended else followup(join, info)
                    if check is None: break
                    extended, node, join = True, check, check.next
                if node is None or id(node) in seen:
                    info["unknown"] = True
                    break
                seen.add(id(node))
                kind = type(node).__name__
                nxt = node.next
                if kind in ("Say","TranslateSay"):
                    info["lines"] += 1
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
                elif kind == "Menu":
                    info["marks"].append(u"后续选择")
                    break
                elif kind == "UserStatement" and node.line.strip().startswith(("play ","stop ","queue ","pause ","voice ","window ")):
                    pass
                elif kind not in passive:
                    info["unknown"] = True
                    break
                node = nxt
            else:
                info["unknown"] = True
            return info

        def reason(info, taken, repeated):
            parts = []
            if repeated:
                parts.append(u"本次已选 %d 次" % taken if taken else u"本次尚未选择")
            if info["loop"]: parts.append(u"会回到此问题")
            if info["loss"]: parts.append(u"可能提前结束")
            if info["unknown"]: parts.append(u"有未能判定的条件")
            for name in sorted(info["delta"]):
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
                infos = [inspect(menu_node.items[i][2],menu_node.next,menu_node) for i in available_indices]
                # A benefit in one attribute must never silently override a loss in another.
                keys = set(k for info in infos for k in info["delta"])
                vectors = [[info["delta"].get(k,0)*(-1 if risk.search(k) else 1) for k in keys] for info in infos]
                ideal = [max(col) for col in zip(*vectors)]
                winners = [i for i,vec in enumerate(vectors) if vec == ideal]
                ambiguous = history or any(row["marks"] or row["unknown"] or row["loop"] for row in infos)
                automatic = len(winners) == 1 and not ambiguous
                def rank(i):
                    row = infos[i]
                    # Prefer unexplored choices on a return visit. If all
                    # were tried, favour a path without a known back edge.
                    return (not row["loss"],not taken[i],not (taken[i] and row["loop"]),
                            -taken[i],sum(vectors[i]),row["lines"],-i)
                choice = winners[0] if automatic else max(range(len(infos)),key=rank)
                return dict(pick=choice,ask=len(infos)>1 and not automatic,
                            reasons=[reason(row,taken[i],bool(history)) for i,row in enumerate(infos)])
            except Exception:
                pick = taken.index(min(taken)) if taken else 0
                message = u"脚本结构特殊，请自行选择"
                return dict(pick=pick,ask=len(available_indices)>1,
                            reasons=[u"本次已选 %d 次，请自行选择" % n if n else message for n in taken])

        engine._library_plan = plan
    install_planner()

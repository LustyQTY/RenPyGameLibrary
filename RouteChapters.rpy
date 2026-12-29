# This helper exists only while a chapter-limited run is in progress.
# Read Ren'Py's parsed labels and source paths, including RPYC and RPA scripts.
init 1490 python hide:
    def install_chapters():
        import renpy as engine
        import re
        try:
            import builtins as native
            strings=(native.str,)
        except ImportError:
            import __builtin__ as native
            strings=(native.basestring,)
        def chapters(ask,fail,plan):
            script=engine.game.script
            take=re.compile(r"^(?:(?:season|s)[ _.-]*[0-9]+[ _.-]+)?(?:chapter|chap|ch|episode|ep)[ _.-]*([0-9]{1,3})(?:[a-z]|[ _.-]*(?:sc|scene)[ _.-]*0*1|[ _.-]+(?:start|begin|intro|part[ _.-]*[0-9]+))?$",re.I)
            chinese=re.compile(u"^第[ _-]*([0-9]{1,3}|[零〇一二三四五六七八九十]{1,3})[ _-]*[章节集]$")
            def number(text):
                match=take.match(text)
                if match: return native.int(match.group(1))
                match=chinese.match(text)
                if not match: return 0
                text=match.group(1)
                if text.isdigit(): return native.int(text)
                parts=text.replace(u"〇",u"零").split(u"十")
                digit=u"零一二三四五六七八九".find
                if native.len(parts)==1: return native.max(0,digit(text))
                if native.len(parts)==2 and native.len(parts[0])<=1 and native.len(parts[1])<=1:
                    return (digit(parts[0]) if parts[0] else 1)*10+digit(parts[1])
                return 0

            labels={}
            files={}
            paths={}
            marked=native.set()
            def key(item):
                path=native.getattr(item,"filename",None) or ""
                if path not in paths:
                    value=path.replace("\\","/").lower()
                    if ("/tl/" in "/"+value or value.startswith(("renpy/","common/"))
                        or "/renpy/common/" in value): value=""
                    paths[path]=value
                return paths[path]

            # Use local season numbering in this release, whose opening label
            # counts the twelve chapters of the previous installment.
            season_two=(engine.config.save_directory=="StrayIncubus-1661280563" and
                        "season2_chapter_2" in script.namemap and "chapter_13" in script.namemap)
            for item in script.namemap.values():
                if native.type(item).__name__!="Label": continue
                loc=key(item)
                if not loc: continue
                name=item.name
                if not native.isinstance(name,strings): continue
                if loc not in files:
                    filepart=loc.rsplit(".",1)[0].split("/")
                    files[loc]=number(filepart[-1]) or (number(filepart[-2]) if native.len(filepart)>1 else 0)
                num=1 if season_two and name=="chapter_13" else number(name)
                if num:
                    labels[name]=num
                    marked.add(loc)
            # If a source has several numbered labels the labels determine the
            # chapter. Never reset to the file's number on every line.
            for loc in marked: files[loc]=0
            ids=native.set(labels.values()) | native.set(files.values())
            ids.discard(0)
            if not ids: fail(u"没有识别到明确的章节标签或脚本文件。请改选「游戏结束」。")
            # A common layout has a plain start in script.rpy, then chapter_2.
            opening=1 if native.min(ids)==2 else 0
            if opening: ids.add(1)
            ids=native.sorted(ids)
            if native.len(ids)>250: fail(u"章节标记过多，无法可靠区分章节。")
            titles=[u"第 %d 章"%n for n in ids]
            choice=native.int(ask("chapter",titles,[""]*native.len(ids),0,u"选择要保存的章节"))
            target=ids[choice]
            title=titles[choice]
            plan["title"]=title+u"末 · "+plan["title"]
            info=native.dict(current=opening,dialogue=False)
            def marker(item):
                return labels.get(item.name,0) or files.get(key(item),0)
            def check(item,kind,terminal):
                # Follow actual execution. Never evaluate a branch, click a
                # choice, or run next-chapter setup to guess a stopping point.
                current=marker(item)
                if current:
                    if info["current"]==target and current!=target:
                        if not info["dialogue"]: fail(u"所选章节没有可确认的剧情对白，未生成存档。")
                        return True
                    info["current"]=current
                if info["current"]==target and kind=="say": info["dialogue"]=True
                if kind=="say" and terminal:
                    if info["current"]!=target: fail(u"当前路线已结束，未经过所选章节。请更换路线或章节。")
                    if target!=ids[-1]: fail(u"路线提前结束，无法确认所选章节的结束位置。")
                    return True
                if not info["dialogue"] or info["current"]!=target: return False
                # Stop on the last line when a direct hand-off is already
                # visible. If there are updates after it, wait for the actual
                # transfer so the saved state includes those updates.
                cursor=item.next if kind=="say" else item
                if kind=="say":
                    for unused in native.range(8):
                        if native.type(cursor).__name__ not in ("EndTranslate","Pass","With","Scene","Show","Hide"): break
                        cursor=cursor.next
                if cursor is None: return False
                if native.type(cursor).__name__ in ("Jump","Call") and not cursor.expression:
                    dest=native.getattr(cursor,"target",None) or native.getattr(cursor,"label",None)
                    cursor=script.namemap.get(dest)
                elif kind!="say" or native.type(cursor).__name__!="Label": return False
                following=marker(cursor) if cursor is not None else 0
                return following and following!=target
            return title,check
        engine._library_chapters=chapters
    install_chapters()

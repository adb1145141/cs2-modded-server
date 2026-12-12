#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
对照真实 CounterStrikeSharp.API.dll 校验插件 DLL 里的每个 MemberRef 签名。
Purpose: 桩程序集是手写的，签名一旦和真实元数据不一致，运行时会抛
JIT 期 MissingMethodException（try/catch 抓不住，整方法直接判死）。
所以在部署前用这个脚本做静态校验。

用法： python tools/verify_api.py <plugin.dll> <real_api.dll>
"""
import sys
import dnfile

ELEM = {
    0x01: "void", 0x02: "bool", 0x03: "char", 0x04: "int8", 0x05: "uint8",
    0x06: "int16", 0x07: "uint16", 0x08: "int32", 0x09: "uint32",
    0x0A: "int64", 0x0B: "uint64", 0x0C: "float32", 0x0D: "float64",
    0x0E: "string", 0x0F: "ptr", 0x10: "byref", 0x11: "valuetype",
    0x12: "class", 0x13: "var", 0x14: "array", 0x15: "genericinst",
    0x16: "typedbyref", 0x18: "nativeint", 0x19: "nativeuint",
    0x1B: "fnptr", 0x1C: "object", 0x1D: "szarray", 0x1E: "mvar",
}


class Asm:
    def __init__(self, path):
        self.pe = dnfile.dnPE(path)
        md = self.pe.net.mdtables
        self.td = list(md.TypeDef)
        self.tr = list(md.TypeRef)
        self.ts = list(md.TypeSpec) if md.TypeSpec else []
        self.memberrefs = list(md.MemberRef) if md.MemberRef else []
        self.path = path
        self._cache = {}
        # (typeNestedName, mname) -> set(sig)
        self.methods = {}
        self.typedef_methods = {}
        for i, t in enumerate(self.td, start=1):
            full = self.typedef_name(i)
            for m in t.MethodList:
                nm = str(m.row.Name)
                sig = self.decode(getattr(m.row.Signature, "value", m.row.Signature))
                self.methods.setdefault((full, nm), set()).add(sig)
                self.typedef_methods.setdefault(full, set()).add(nm)
        # 父类链
        self.base = {}
        for i, t in enumerate(self.td, start=1):
            full = self.typedef_name(i)
            base = None
            try:
                ext = t.Extends
                if ext is not None and ext.row is not None:
                    base = self.typedef_name_of_row(ext.row)
            except Exception:
                base = None
            self.base[full] = base

    def typedef_name(self, rid):
        r = self.td[rid - 1]
        ns = str(r.TypeNamespace) if r.TypeNamespace else ""
        nm = str(r.TypeName)
        return (ns + "." + nm) if ns else nm

    def typedef_name_of_row(self, row):
        ns = str(getattr(row, "TypeNamespace", "") or "")
        nm = str(getattr(row, "TypeName", "") or "")
        return (ns + "." + nm) if ns else nm

    def typeref_name(self, rid):
        r = self.tr[rid - 1]
        ns = str(r.TypeNamespace) if r.TypeNamespace else ""
        nm = str(r.TypeName)
        return (ns + "." + nm) if ns else nm

    # ---- 压缩整数 ----
    @staticmethod
    def _cint(b, i):
        x = b[i]
        if x & 0x80 == 0:
            return x, i + 1
        if x & 0x40 == 0:
            return ((x & 0x3F) << 8) | b[i + 1], i + 2
        return ((x & 0x1F) << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3], i + 4

    def _coded(self, b, i):
        v, i = self._cint(b, i)
        tag = v & 3
        rid = v >> 2
        if tag == 0:
            return self.typedef_name(rid), i
        if tag == 1:
            return self.typeref_name(rid), i
        # TypeSpec
        if rid - 1 < len(self.ts):
            blob = getattr(self.ts[rid - 1].Signature, "value", self.ts[rid - 1].Signature)
            s, _ = self._decode(bytes(blob), 0)
            return s, i
        return "typespec?" + str(rid), i

    def _type(self, b, i):
        et = b[i]
        i += 1
        name = ELEM.get(et, "0x%02x" % et)
        if et in (0x11, 0x12):
            n, i = self._coded(b, i)
            return n, i
        if et == 0x1D:
            inner, i = self._type(b, i)
            return inner + "[]", i
        if et == 0x14:  # ARRAY
            inner, i = self._type(b, i)
            _, i = self._cint(b, i)   # rank
            num, i = self._cint(b, i)  # numsizes
            for _ in range(num):
                _, i = self._cint(b, i)
            num, i = self._cint(b, i)  # numlower
            for _ in range(num):
                _, i = self._cint(b, i)
            return inner + "[,]", i
        if et in (0x15,):  # GENERICINST
            kind = b[i]
            i += 1
            base, i = self._coded(b, i)
            cnt, i = self._cint(b, i)
            args = []
            for _ in range(cnt):
                a, i = self._type(b, i)
                args.append(a)
            return base + "<" + ",".join(args) + ">", i
        if et in (0x13, 0x1E):
            idx, i = self._cint(b, i)
            return ("!%d" if et == 0x13 else "!!%d") % idx, i
        if et == 0x1F:
            _, i = self._cint(b, i)
            return "cmod", i
        if et == 0x20:
            return self._type(b, i)
        return name, i

    def decode(self, blob):
        """外部入口：返回可读签名字符串。"""
        text, _ = self._decode(bytes(blob), 0)
        return text

    def _decode(self, b, i=0):
        """返回 (text, nextIndex)。"""
        flags = b[i]
        i += 1
        gen = 0
        if flags & 0x10:
            gen, i = self._cint(b, i)
        pcount, i = self._cint(b, i)
        ret, i = self._type(b, i)
        params = []
        for _ in range(pcount):
            if b[i] == 0x41:  # SENTINEL
                i += 1
            p, i = self._type(b, i)
            params.append(p)
        hasthis = "instance " if flags & 0x20 else "static "
        text = hasthis + ret + " (" + ", ".join(params) + ")"
        return text, i


def resolve_method(asm, typename, mname):
    """在该类型及基类链上找方法名，返回所有签名集合。"""
    cur = typename
    seen = set()
    while cur and cur not in seen:
        seen.add(cur)
        key = (cur, mname)
        if key in asm.methods:
            return asm.methods[key]
        cur = asm.base.get(cur)
    return None


def main():
    plugin_path, real_path = sys.argv[1], sys.argv[2]
    real = Asm(real_path)
    plugin = Asm(plugin_path)
    ok = bad = skip = 0
    problems = []
    for mr in plugin.memberrefs:
        name = str(mr.Name)
        cls = mr.Class
        try:
            row = cls.row
        except Exception:
            row = None
        tname = plugin.typedef_name_of_row(row) if row is not None else "?"
        if not tname.startswith("CounterStrikeSharp"):
            skip += 1
            continue
        sig = plugin.decode(getattr(mr.Signature, "value", mr.Signature))
        found = resolve_method(real, tname, name)
        if found is None:
            problems.append((tname, name, sig, "类型/方法不存在"))
            bad += 1
            continue
        if sig in found:
            ok += 1
        else:
            problems.append((tname, name, sig, "签名不符，真实为: " + " | ".join(sorted(found))))
            bad += 1

    print("== 校验 %s" % plugin_path)
    print("   匹配 %d，问题 %d，跳过(非 CSSharp 类型) %d" % (ok, bad, skip))
    for p in problems:
        print("   [FAIL] %s :: %s\n          ours  = %s\n          %s" % (p[0], p[1], p[2], p[3]))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())

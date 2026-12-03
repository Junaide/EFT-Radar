using eft_dma_radar.Common.Misc;

namespace eft_dma_radar.Common.Unity
{
    /// <summary>
    /// GOM fallback resolver and linked-list walking.
    /// Memory.GOM is normally populated by IL2CPP.GameObjectManager; Resolve() is the fallback.
    /// </summary>
    internal static class GOM
    {
        private const int MaxWalkNodes = 100_000;
        private const int BroadSigMaxMatches = 256;
        private const uint FirstNodeOffset = 0x20;
        private const uint LastNodeOffset = 0x18;

        private static ulong _cachedGomAddr;

        private static readonly (string Sig, int RelOff, int InstrLen, string Desc)[] DirectSigs =
        [
            ("48 89 05 ? ? ? ? 48 83 C4 ? C3 33 C9", 3, 7, "mov [rip+rel32],rax"),
            ("48 89 2D ? ? ? ? 48 8B 6C 24 ? 48 83 C4 ? 5E C3 33 ED", 3, 7, "mov [rip+rel32],rbp"),
            ("48 8B 35 ? ? ? ? 48 85 F6 0F 84 ? ? ? ? 8B 46", 3, 7, "mov rsi,[rip+rel32]"),
            ("48 8B 15 ? ? ? ? 48 83 C2 ? 48 3B DA", 3, 7, "mov rdx,[rip+rel32]"),
            ("48 8B 0D ? ? ? ? 4C 8D 4C 24 ? 4C 8D 44 24 ? 89 44 24", 3, 7, "mov rcx,[rip+rel32]"),
        ];

        private static readonly (string Sig, int RelOff, int InstrLen, string Desc)[] CallSiteSigs =
        [
            ("E8 ? ? ? ? 4C 8D 45 ? 89 5D ? 48 8D 55", 1, 5, "call GomGetter 1"),
            ("E8 ? ? ? ? 8B 48 ? ? ? ? ? ? ? ? 48 8D 77", 1, 5, "call GomGetter 2"),
            ("E8 ? ? ? ? 48 8B 58 ? 48 8D 78 ? 48 3B DF 74 ? ? ? ? 48 8B 53", 1, 5, "call GomGetter 3"),
            ("E8 ? ? ? ? 8B 48 ? ? ? ? ? ? ? ? 48 8D 6F", 1, 5, "call GomGetter 4"),
            ("E8 ? ? ? ? 48 8B 58 ? 48 8D 78 ? 48 3B DF 74 ? 66 66 66 0F 1F 84 00", 1, 5, "call GomGetter 5"),
            ("E8 ? ? ? ? 4C 8D 44 24 ? C7 44 24 ? ? ? ? ? 48 8D 54 24 ? 48 8B C8", 1, 5, "call GomGetter 6"),
            ("E8 ? ? ? ? 4C 8D 44 24 ? 89 5C 24 ? 48 8D 54 24", 1, 5, "call GomGetter 7"),
        ];

        private static readonly (string Sig, int RelOff, int InstrLen, string Desc)[] BroadSigs =
        [
            ("48 89 05 ? ? ? ? 48 83 C4", 3, 7, "mov [rip+rel32],rax; add rsp"),
        ];

        public static ulong Resolve(ulong unityBase)
        {
            if (Memory.IsValid(_cachedGomAddr)) return _cachedGomAddr;

            foreach (var (sig, relOff, instrLen, desc) in DirectSigs)
            {
                try
                {
                    ulong addr = Memory.FindSignature(sig, "UnityPlayer.dll");
                    if (!Memory.IsValid(addr)) continue;
                    int rva = Memory.ReadValue<int>(addr + (ulong)relOff);
                    ulong ptr = Memory.ReadPtr(addr + (ulong)instrLen + (ulong)rva);
                    if (Memory.IsValid(ptr)) { Log.WriteLine($"[GOM] direct sig: {desc}"); return _cachedGomAddr = ptr; }
                }
                catch { }
            }

            foreach (var (sig, relOff, instrLen, desc) in CallSiteSigs)
            {
                try
                {
                    ulong callAddr = Memory.FindSignature(sig, "UnityPlayer.dll");
                    if (!Memory.IsValid(callAddr)) continue;
                    int rel = Memory.ReadValue<int>(callAddr + (ulong)relOff);
                    ulong target = callAddr + (ulong)instrLen + (ulong)rel;
                    if (!Memory.IsValid(target)) continue;
                    if (TryResolveGetterGlobal(target, out var g)) { Log.WriteLine($"[GOM] call-site sig: {desc}"); return _cachedGomAddr = g; }
                }
                catch { }
            }

            foreach (var (sig, relOff, instrLen, desc) in BroadSigs)
            {
                try
                {
                    var matches = Memory.FindSignatures(sig, "UnityPlayer.dll", BroadSigMaxMatches);
                    foreach (var addr in matches)
                    {
                        if (!Memory.IsValid(addr)) continue;
                        int rva = Memory.ReadValue<int>(addr + (ulong)relOff);
                        if (!Memory.TryReadValue(addr + (ulong)instrLen + (ulong)rva, out ulong g)) continue;
                        if (IsValidGomPtr(g)) { Log.WriteLine($"[GOM] broad sig: {desc}"); return _cachedGomAddr = g; }
                    }
                }
                catch { }
            }

            try
            {
                ulong fb = Memory.ReadPtr(unityBase + UnityOffsets.ModuleBase.GameObjectManager);
                if (Memory.IsValid(fb)) { Log.WriteLine("[GOM] hardcoded fallback"); return _cachedGomAddr = fb; }
            }
            catch { }

            throw new InvalidOperationException("Failed to locate GameObjectManager");
        }

        private static bool TryResolveGetterGlobal(ulong funcAddr, out ulong result)
        {
            result = 0;
            var h = Memory.ReadArray<byte>(funcAddr, 7);
            if (h.Length < 7) return false;
            if (h[0] != 0x48 || h[1] != 0x8B || h[2] != 0x05) return false;
            ulong g = funcAddr + 7 + (ulong)BitConverter.ToInt32(h, 3);
            return Memory.TryReadValue(g, out result) && Memory.IsValid(result);
        }

        private static bool IsValidGomPtr(ulong ptr)
        {
            if (!Memory.IsValid(ptr)) return false;
            if (!Memory.TryReadValue(ptr + FirstNodeOffset, out ulong first)) return false;
            if (!Memory.IsValid(first)) return false;
            if (!Memory.TryReadValue(first, out GomNode llo)) return false;
            return Memory.IsValid(llo.ThisObject);
        }

        public static void ResetCache() => _cachedGomAddr = 0;

        public static (ulong First, ulong Last) Get(ulong gomAddress)
        {
            if (!Memory.IsValid(gomAddress)) return (0, 0);
            if (!Memory.TryReadValue(gomAddress + FirstNodeOffset, out ulong f) || !Memory.IsValid(f)) return (0, 0);
            if (!Memory.TryReadValue(gomAddress + LastNodeOffset, out ulong l) || !Memory.IsValid(l)) return (0, 0);
            return (f, l);
        }

        private static ulong WalkList(GomNode start, GomNode end, bool forward, Func<GomNode, ulong> visit)
        {
            var cur = start;
            for (int i = 0; i < MaxWalkNodes; i++)
            {
                if (!Memory.IsValid(cur.ThisObject)) break;
                var hit = visit(cur);
                if (Memory.IsValid(hit)) return hit;
                if (cur.ThisObject == end.ThisObject) break;
                ulong next = forward ? cur.NextObjectLink : cur.PreviousObjectLink;
                if (!Memory.TryReadValue(next, out cur)) break;
            }
            return 0;
        }

        public static ulong GetGameObjectByName(ulong gomAddress, string name)
        {
            var (f, l) = Get(gomAddress);
            if (f == 0) return 0;
            if (!Memory.TryReadValue<GomNode>(f, out var s) || !Memory.TryReadValue<GomNode>(l, out var e)) return 0;
            ulong r = WalkList(s, e, true, n => MatchName(n.ThisObject, name) ? n.ThisObject : 0);
            if (r == 0) r = WalkList(e, s, false, n => MatchName(n.ThisObject, name) ? n.ThisObject : 0);
            return r;
        }

        public static ulong FindBehaviourByClassName(ulong gomAddress, string className)
        {
            var (f, l) = Get(gomAddress);
            if (f == 0) return 0;
            if (!Memory.TryReadValue<GomNode>(f, out var s) || !Memory.TryReadValue<GomNode>(l, out var e)) return 0;
            ulong r = WalkList(s, e, true, n => GetComponentByClassName(n.ThisObject, className));
            if (r == 0) r = WalkList(e, s, false, n => GetComponentByClassName(n.ThisObject, className));
            return r;
        }

        private static ulong GetComponentByClassName(ulong gameObject, string className)
        {
            if (!Memory.TryReadValue(gameObject, out GameObject go)) return 0;
            ref readonly var arr = ref go.Components;
            if (!Memory.IsValid(arr.ArrayBase) || arr.Size == 0) return 0;

            int count = (int)Math.Min(arr.Size, 0x400);
            var entries = Memory.ReadArray<ComponentArray.Entry>(arr.ArrayBase, count);
            if (entries.Length < count) return 0;

            for (int i = 0; i < count; i++)
            {
                if (!Memory.IsValid(entries[i].Component)) continue;
                if (!ManagedObject.TryResolve(entries[i].Component, out var m)) continue;
                if (UnityClass.ReadName(m) is { } n && n.Equals(className, StringComparison.Ordinal)) return m;
            }
            return 0;
        }

        private static bool MatchName(ulong gameObject, string name)
        {
            if (!Memory.TryReadValue(gameObject + UnityOffsets.GameObject.NameOffset, out ulong np)) return false;
            if (!Memory.IsValid(np)) return false;
            var s = Memory.ReadString(np, 64);
            return !string.IsNullOrEmpty(s) && s.Contains(name, StringComparison.OrdinalIgnoreCase);
        }
    }
}
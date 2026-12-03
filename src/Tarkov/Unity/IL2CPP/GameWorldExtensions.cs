#nullable enable
using System;
using System.Threading;

using eft_dma_radar.Common.Misc;
using eft_dma_radar.Common.Misc.Data;
using eft_dma_radar.Common.Unity;
using SDK;

namespace eft_dma_radar.Tarkov.Unity.IL2CPP
{
    public static class GameWorldExtensions
    {
        private static bool _layoutDumped;

        private static void Dbg(string msg) => Log.WriteLine($"[GW] {msg}");

        public static ulong GetGameWorld(
            ulong gomAddress,
            CancellationToken ct,
            out string? map)
        {
            map = null;

            Log.WriteLine("[IL2CPP] Resolving GameWorld");

            for (int i = 0; i < 3; i++)
            {
                ct.ThrowIfCancellationRequested();

                if (TryShallowScan(gomAddress, ct, out var result))
                {
                    map = result!.Map;
                    Log.WriteLine("[IL2CPP] GameWorld found");
                    return result.GameWorld;
                }

                Thread.Sleep(50);
            }

            return FullScan(gomAddress, ct, out map);
        }

        /// <summary>
        /// Walks the GOM ring: start at the sentinel's NextObjectLink, step node by node,
        /// stop at the tail node, and test each GameObject for a GameWorld component.
        /// </summary>
        private static bool TryShallowScan(
            ulong gomAddress,
            CancellationToken ct,
            out GameWorldResult? result)
        {
            result = null;

            try
            {
                var gom = GameObjectManager.Get(gomAddress);

                Dbg($"gom=0x{gomAddress:X} activeNodes=0x{gom.ActiveNodes:X} lastNode=0x{gom.LastActiveNode:X}");

                ulong sentinel = gom.ActiveNodes;
                ulong first = Memory.ReadValue<ulong>(sentinel + UnityOffsets.LinkedListNode.Next);
                ulong lastNode = Memory.ReadValue<ulong>(gom.LastActiveNode);
                ulong tailObject = Memory.ReadValue<ulong>(lastNode + UnityOffsets.LinkedListNode.ThisObject);

                Dbg($"first=0x{first:X} tailNode=0x{lastNode:X} tailObject=0x{tailObject:X}");

                ulong node = first;
                int depth = 0;

                while (node.IsValidVirtualAddress() && node != tailObject && depth++ < 5000)
                {
                    ct.ThrowIfCancellationRequested();

                    ulong go = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.ThisObject);

                    if (depth <= 5)
                        Dbg($"node[{depth}]=0x{node:X} go=0x{go:X}");

                    if (go.IsValidVirtualAddress())
                    {
                        MaybeDumpLayout(go);

                        if (TryGetGameWorldComponent(go, out var gw, out var map))
                        {
                            result = new GameWorldResult { GameWorld = gw, Map = map };
                            return true;
                        }
                    }

                    node = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.Next);
                }

                Dbg($"walk ended at depth={depth} node=0x{node:X}");
            }
            catch (Exception ex)
            {
                Dbg($"shallow scan threw: {ex.GetType().Name} {ex.Message}");
            }

            return false;
        }

        private static void MaybeDumpLayout(ulong go)
        {
            if (_layoutDumped)
                return;

            ulong namePtr = Memory.ReadValue<ulong>(go + UnityOffsets.GameObject.NameOffset);
            if (!namePtr.IsValidVirtualAddress())
                return;

            var name = Memory.ReadString(namePtr, 64, false);
            if (!name.Equals("GameWorld", StringComparison.OrdinalIgnoreCase))
                return;

            _layoutDumped = true;

            ulong arrBase = Memory.ReadValue<ulong>(go + UnityOffsets.GameObject.ComponentsOffset);
            ulong count = Memory.ReadValue<ulong>(go + UnityOffsets.GameObject.ComponentCountOffset);

            Log.WriteLine($"[LAYOUT] go=0x{go:X} arrBase=0x{arrBase:X} count={count}");

            if (!arrBase.IsValidVirtualAddress() || count > 128)
                return;

            for (int i = 0; i < (int)count && i < 8; i++)
            {
                ulong e = arrBase + (ulong)i * UnityOffsets.ComponentArray.EntryStride;

                ulong q0 = Memory.ReadValue<ulong>(e);
                ulong q1 = Memory.ReadValue<ulong>(e + UnityOffsets.ComponentArray.Items);
                ulong q2 = Memory.ReadValue<ulong>(e + UnityOffsets.ComponentArray.Items + 0x08);

                Log.WriteLine($"[LAYOUT] i={i} +0x00=0x{q0:X} +0x08=0x{q1:X} +0x10=0x{q2:X}");

                if (!q1.IsValidVirtualAddress())
                    continue;

                ulong oc = Memory.ReadValue<ulong>(q1 + UnityOffsets.ComponentArray.ObjectClass);
                if (!oc.IsValidVirtualAddress())
                    continue;

                var cn = UnityClass.ReadName(oc);
                if (cn is not null)
                    Log.WriteLine($"[LAYOUT] i={i} component class={cn}");
            }
        }

        private static bool TryGetGameWorldComponent(
            ulong gameObject,
            out ulong gameWorld,
            out string? map)
        {
            gameWorld = 0;
            map = null;

            try
            {
                // Fast path: GameWorld is component[1] of the GO named "GameWorld"
                // (component[0] is always the Transform).
                ulong direct = Memory.ReadPtrChain(gameObject, UnityOffsets.GameWorldChain);
                if (direct.IsValidVirtualAddress() && TryResolveMap(direct, out map))
                {
                    gameWorld = direct;
                    return true;
                }

                map = null;

                ulong arrBase = Memory.ReadValue<ulong>(
                    gameObject + UnityOffsets.GameObject.ComponentsOffset);

                if (!arrBase.IsValidVirtualAddress())
                    return false;

                ulong count = Memory.ReadValue<ulong>(
                    gameObject + UnityOffsets.GameObject.ComponentCountOffset);

                if (count == 0 || count > 128)
                    return false;

                for (int i = 0; i < (int)count; i++)
                {
                    ulong entry = arrBase
                        + (ulong)i * UnityOffsets.ComponentArray.EntryStride
                        + UnityOffsets.ComponentArray.Items;

                    ulong component = Memory.ReadValue<ulong>(entry);
                    if (!component.IsValidVirtualAddress())
                        continue;

                    ulong objectClass = Memory.ReadValue<ulong>(
                        component + UnityOffsets.ComponentArray.ObjectClass);

                    if (!objectClass.IsValidVirtualAddress())
                        continue;

                    var className = UnityClass.ReadName(objectClass);
                    if (className is null ||
                        !className.Contains("GameWorld", StringComparison.OrdinalIgnoreCase))
                        continue;

                    ulong instance = Memory.ReadValue<ulong>(
                        component + UnityOffsets.ManagedObject.NativePointer);

                    if (!instance.IsValidVirtualAddress())
                        continue;

                    if (!TryResolveMap(instance, out map))
                        continue;

                    gameWorld = instance;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Dbg($"component test threw: {ex.GetType().Name} {ex.Message}");
            }

            return false;
        }

        private static ulong FullScan(
            ulong gomAddress,
            CancellationToken ct,
            out string? map)
        {
            map = null;

            var gom = GameObjectManager.Get(gomAddress);

            ulong sentinel = gom.ActiveNodes;
            ulong node = Memory.ReadValue<ulong>(sentinel + UnityOffsets.LinkedListNode.Next);

            int depth = 0;
            while (node.IsValidVirtualAddress() && depth++ < 100_000)
            {
                ct.ThrowIfCancellationRequested();

                ulong go = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.ThisObject);
                if (go.IsValidVirtualAddress() &&
                    TryGetGameWorldComponent(go, out var gw, out var found))
                {
                    map = found;
                    return gw;
                }

                node = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.Next);
            }

            Dbg($"full scan ended at depth={depth} node=0x{node:X}");
            throw new InvalidOperationException("GameWorld not found");
        }

        private static bool TryResolveMap(ulong gameWorld, out string? map)
        {
            map = null;

            ulong mapPtr = Memory.ReadValue<ulong>(
                gameWorld + Offsets.ClientLocalGameWorld.LocationId);

            if (!mapPtr.IsValidVirtualAddress())
            {
                var lp = Memory.ReadValue<ulong>(
                    gameWorld + Offsets.ClientLocalGameWorld.MainPlayer);

                if (!lp.IsValidVirtualAddress())
                {
                    Dbg($"mapPtr and MainPlayer both invalid on 0x{gameWorld:X}");
                    return false;
                }

                mapPtr = Memory.ReadValue<ulong>(lp + Offsets.Player.Location);
            }

            var mapName = Memory.ReadUnityString(mapPtr, 128);

            if (string.IsNullOrEmpty(mapName))
            {
                Dbg($"mapPtr=0x{mapPtr:X} read empty");
                return false;
            }

            bool known = GameData.MapNames.ContainsKey(mapName);
            Dbg($"map raw='{mapName}' known={known}");

            if (!known)
                return false;

            map = mapName;
            return true;
        }

        private sealed class GameWorldResult
        {
            public ulong GameWorld { get; init; }
            public string? Map { get; init; }
        }
    }
}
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
        private const int LayoutNodeLimit = 3;
        private const int WalkLimit = 250_000;
        private const uint ClassStaticFields = 0xA0;
        private const uint GameWorldSingletonBss = 0x5D71168;

        private static int _layoutNodes;

        private static void Dbg(string msg) => Log.WriteLine($"[GW] {msg}");

        public static ulong GetGameWorld(
            ulong gomAddress,
            CancellationToken ct,
            out string? map)
        {
            map = null;

            Log.WriteLine("[IL2CPP] Resolving GameWorld");

            // 1. Static-field paths. No GOM, no component array, no name strings.
            if (TryResolveStatic(ct, out var staticGw, out map))
            {
                Log.WriteLine("[IL2CPP] GameWorld found (static)");
                return staticGw;
            }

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

                if (TryResolveStatic(ct, out staticGw, out map))
                {
                    Log.WriteLine("[IL2CPP] GameWorld found (static retry)");
                    return staticGw;
                }
            }

            return FullScan(gomAddress, ct, out map);
        }

        /// <summary>
        /// Resolves the local GameWorld through il2cpp static fields.
        /// GamePlayerOwner.MyPlayer -> Player.GameWorld, with a GameWorld static singleton fallback.
        /// </summary>
        private static bool TryResolveStatic(
            CancellationToken ct,
            out ulong gameWorld,
            out string? map)
        {
            gameWorld = 0;
            map = null;

            try
            {
                ct.ThrowIfCancellationRequested();

                ulong ga = Memory.GameAssemblyBase;
                if (!ga.IsValidVirtualAddress())
                    return false;

                // ---- GamePlayerOwner.MyPlayer -> Player.GameWorld
                try
                {
                    ulong table = Memory.ReadValue<ulong>(
                        ga + Offsets.Special.TypeInfoTableRva);

                    if (table.IsValidVirtualAddress())
                    {
                        ulong ownerClass = Memory.ReadValue<ulong>(
                            table + (ulong)Offsets.GamePlayerOwner.TypeIndex * 8);

                        if (ownerClass.IsValidVirtualAddress())
                        {
                            ulong statics = Memory.ReadValue<ulong>(
                                ownerClass + ClassStaticFields);

                            if (statics.IsValidVirtualAddress())
                            {
                                ulong player = Memory.ReadValue<ulong>(
                                    statics + Offsets.GamePlayerOwner.MyPlayer);

                                if (player.IsValidVirtualAddress())
                                {
                                    ulong gw = Memory.ReadValue<ulong>(
                                        player + Offsets.Player.GameWorld);

                                    if (gw.IsValidVirtualAddress() &&
                                        TryResolveMap(gw, out map))
                                    {
                                        gameWorld = gw;
                                        Dbg("typeinfo path hit");
                                        return true;
                                    }

                                    map = null;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Dbg($"typeinfo path threw: {ex.GetType().Name} {ex.Message}");
                }

                // ---- GameWorld static singleton
                try
                {
                    ulong gwClass = Memory.ReadValue<ulong>(
                        ga + GameWorldSingletonBss);

                    if (gwClass.IsValidVirtualAddress())
                    {
                        ulong statics = Memory.ReadValue<ulong>(
                            gwClass + ClassStaticFields);

                        if (statics.IsValidVirtualAddress())
                        {
                            ulong gw = Memory.ReadValue<ulong>(statics + 0x10);

                            if (gw.IsValidVirtualAddress() &&
                                TryResolveMap(gw, out map))
                            {
                                gameWorld = gw;
                                Dbg("bss path hit");
                                return true;
                            }

                            map = null;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Dbg($"bss path threw: {ex.GetType().Name} {ex.Message}");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Dbg($"static resolve threw: {ex.GetType().Name} {ex.Message}");
            }

            return false;
        }

        /// <summary>
        /// Walks the GOM ring from the sentinel's next node to the sampled tail node,
        /// testing every component of every GameObject.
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
                if (!sentinel.IsValidVirtualAddress())
                    return false;

                ulong node = Memory.ReadValue<ulong>(sentinel + UnityOffsets.LinkedListNode.Next);
                ulong tailNode = Memory.ReadValue<ulong>(gom.LastActiveNode);

                Dbg($"first=0x{node:X} tailNode=0x{tailNode:X}");

                int depth = 0;

                while (node.IsValidVirtualAddress() && depth++ < WalkLimit)
                {
                    ct.ThrowIfCancellationRequested();

                    ulong go = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.ThisObject);

                    if (go.IsValidVirtualAddress())
                    {
                        TryDumpLayout(go);

                        if (TryGetGameWorldComponent(go, out var gw, out var map))
                        {
                            result = new GameWorldResult { GameWorld = gw, Map = map };
                            return true;
                        }
                    }

                    if (node == tailNode)
                        break;

                    node = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.Next);
                }

                Dbg($"walk ended at depth={depth} node=0x{node:X}");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Dbg($"shallow scan threw: {ex.GetType().Name} {ex.Message}");
            }

            return false;
        }

        /// <summary>Diagnostic only. Guarded so a bad node cannot abort the walk.</summary>
        private static void TryDumpLayout(ulong go)
        {
            if (_layoutNodes >= LayoutNodeLimit)
                return;

            _layoutNodes++;

            try
            {
                ulong namePtr = Memory.ReadValue<ulong>(go + UnityOffsets.GameObject.NameOffset);
                if (!namePtr.IsValidVirtualAddress())
                    return;

                var name = Memory.ReadString(namePtr, 64, false);

                ulong arrBase = Memory.ReadValue<ulong>(go + UnityOffsets.GameObject.ComponentsOffset);
                ulong count = Memory.ReadValue<ulong>(go + UnityOffsets.GameObject.ComponentCountOffset);

                Log.WriteLine($"[LAYOUT] go=0x{go:X} name='{name}' arrBase=0x{arrBase:X} count={count}");

                if (!arrBase.IsValidVirtualAddress() || count == 0 || count > 64)
                    return;

                for (int i = 0; i < (int)count; i++)
                {
                    try
                    {
                        ulong e = arrBase + (ulong)i * UnityOffsets.ComponentArray.EntryStride;
                        ulong fileId = Memory.ReadValue<uint>(e);
                        ulong comp = Memory.ReadValue<ulong>(e + UnityOffsets.ComponentArray.Items);
                        ulong native = comp.IsValidVirtualAddress()
                            ? Memory.ReadValue<ulong>(comp + UnityOffsets.ManagedObject.NativePointer)
                            : 0;

                        Log.WriteLine($"[LAYOUT] i={i} fileId={fileId} comp=0x{comp:X} native=0x{native:X}");
                    }
                    catch (Exception ex)
                    {
                        Log.WriteLine($"[LAYOUT] i={i} threw {ex.GetType().Name}");
                    }
                }
            }
            catch (Exception ex)
            {
                Dbg($"layout dump threw: {ex.GetType().Name} {ex.Message}");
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
                ulong arrBase = Memory.ReadValue<ulong>(
                    gameObject + UnityOffsets.GameObject.ComponentsOffset);

                if (!arrBase.IsValidVirtualAddress())
                    return false;

                ulong count = Memory.ReadValue<ulong>(
                    gameObject + UnityOffsets.GameObject.ComponentCountOffset);

                if (count == 0 || count > 256)
                    return false;

                // Fast path: GameWorld is component[1]. Only valid when element[1] exists,
                // and read manually so a null element cannot throw out of the loop.
                if (count >= 2)
                {
                    try
                    {
                        ulong comp1 = Memory.ReadValue<ulong>(
                            arrBase + UnityOffsets.GameObject.ComponentStep);

                        if (comp1.IsValidVirtualAddress())
                        {
                            ulong native1 = Memory.ReadValue<ulong>(
                                comp1 + UnityOffsets.ManagedObject.NativePointer);

                            if (native1.IsValidVirtualAddress() &&
                                TryResolveMap(native1, out map))
                            {
                                gameWorld = native1;
                                return true;
                            }

                            map = null;
                        }
                    }
                    catch (Exception ex)
                    {
                        Dbg($"fast path threw: {ex.GetType().Name} {ex.Message}");
                    }
                }

                // Every component, matched by resolved native pointer. No class names.
                for (int i = 0; i < (int)count; i++)
                {
                    try
                    {
                        ulong entry = arrBase
                            + (ulong)i * UnityOffsets.ComponentArray.EntryStride
                            + UnityOffsets.ComponentArray.Items;

                        ulong component = Memory.ReadValue<ulong>(entry);
                        if (!component.IsValidVirtualAddress())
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
                    catch
                    {
                        // one bad entry must not abort the scan
                    }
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
            if (!sentinel.IsValidVirtualAddress())
                throw new InvalidOperationException("GameWorld not found (no GOM sentinel)");

            ulong node = Memory.ReadValue<ulong>(sentinel + UnityOffsets.LinkedListNode.Next);
            ulong tailNode = Memory.ReadValue<ulong>(gom.LastActiveNode);

            int depth = 0;

            while (node.IsValidVirtualAddress() && depth++ < WalkLimit)
            {
                ct.ThrowIfCancellationRequested();

                ulong go = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.ThisObject);

                if (go.IsValidVirtualAddress() &&
                    TryGetGameWorldComponent(go, out var gw, out var found))
                {
                    map = found;
                    return gw;
                }

                if (node == tailNode)
                    break;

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

            ulong localPlayer = Memory.ReadValue<ulong>(
                gameWorld + Offsets.ClientLocalGameWorld.MainPlayer);

            if (!mapPtr.IsValidVirtualAddress())
            {
                if (!localPlayer.IsValidVirtualAddress())
                    return false;

                mapPtr = Memory.ReadValue<ulong>(localPlayer + Offsets.Player.Location);
            }

            if (!mapPtr.IsValidVirtualAddress())
                return false;

            var mapName = Memory.ReadUnityString(mapPtr, 128);

            if (string.IsNullOrEmpty(mapName))
                return false;

            if (mapName.Equals("hideout", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!GameData.MapNames.ContainsKey(mapName))
            {
                Dbg($"map raw='{mapName}' not in table");
                return false;
            }

            if (localPlayer.IsValidVirtualAddress())
            {
                ulong reg = Memory.ReadValue<ulong>(
                    gameWorld + Offsets.ClientLocalGameWorld.RegisteredPlayers);

                if (reg.IsValidVirtualAddress())
                {
                    ulong list = Memory.ReadValue<ulong>(reg + 0x10);

                    if (list.IsValidVirtualAddress())
                    {
                        int count = Memory.ReadValue<int>(reg + 0x18);

                        if (count > 0 && count <= 512)
                            Dbg($"map='{mapName}' registered={count}");
                    }
                }
            }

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
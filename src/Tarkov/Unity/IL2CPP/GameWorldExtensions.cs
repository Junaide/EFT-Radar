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

                ulong sentinel = gom.ActiveNodes;
                ulong first = Memory.ReadValue<ulong>(sentinel + UnityOffsets.LinkedListNode.Next);
                ulong lastNode = Memory.ReadValue<ulong>(gom.LastActiveNode);
                ulong tailObject = Memory.ReadValue<ulong>(lastNode + UnityOffsets.LinkedListNode.ThisObject);

                ulong node = first;
                int depth = 0;

                while (node.IsValidVirtualAddress() && node != tailObject && depth++ < 5000)
                {
                    ct.ThrowIfCancellationRequested();

                    ulong go = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.ThisObject);
                    if (go.IsValidVirtualAddress() &&
                        TryGetGameWorldComponent(go, out var gw, out var map))
                    {
                        result = new GameWorldResult { GameWorld = gw, Map = map };
                        return true;
                    }

                    node = Memory.ReadValue<ulong>(node + UnityOffsets.LinkedListNode.Next);
                }
            }
            catch { }

            return false;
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
                // Fast path: fixed chain, GameWorld is the second component of the GO named "GameWorld".
                ulong direct = Memory.ReadPtrChain(gameObject, UnityOffsets.GameWorldChain);
                if (direct.IsValidVirtualAddress() && TryResolveMap(direct, out map))
                {
                    gameWorld = direct;
                    return true;
                }

                map = null;

                // Fallback: walk every component and match on class name.
                ulong arrBase = Memory.ReadValue<ulong>(
                    gameObject + UnityOffsets.GameObject.ComponentsOffset);

                if (!arrBase.IsValidVirtualAddress())
                    return false;

                ulong count = Memory.ReadValue<ulong>(
                    gameObject + UnityOffsets.GameObject.ComponentCountOffset);

                if (count == 0 || count > 0x100)
                    return false;

                for (int i = 0; i < (int)count; i++)
                {
                    ulong entry = arrBase
                        + (ulong)i * UnityOffsets.GameObject.ComponentStep
                        + UnityOffsets.ComponentArray.Items;

                    ulong managed = Memory.ReadValue<ulong>(entry);
                    if (!managed.IsValidVirtualAddress())
                        continue;

                    ulong native = Memory.ReadValue<ulong>(
                        managed + UnityOffsets.ManagedObject.NativePointer);

                    if (!native.IsValidVirtualAddress())
                        continue;

                    var className = UnityClass.ReadName(managed);
                    if (className is null ||
                        !className.Contains("GameWorld", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!TryResolveMap(native, out map))
                        continue;

                    gameWorld = native;
                    return true;
                }
            }
            catch { }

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
                    return false;

                mapPtr = Memory.ReadValue<ulong>(lp + Offsets.Player.Location);
            }

            var mapName = Memory.ReadUnityString(mapPtr, 128);
            if (string.IsNullOrEmpty(mapName) ||
                !GameData.MapNames.ContainsKey(mapName))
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
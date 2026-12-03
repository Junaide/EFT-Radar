using System.Numerics;
using System.Runtime.InteropServices;

namespace eft_dma_radar.Common.Unity
{
    /// <summary>TRS element in a TransformHierarchy vertices array. 0x30 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct TrsX
    {
        public readonly Vector3 T;
        private readonly float _pad0;
        public readonly Quaternion Q;
        public readonly Vector3 S;
        private readonly float _pad1;

        internal static Vector3 ComputeWorldPosition(
            ReadOnlySpan<TrsX> vertices, ReadOnlySpan<int> parentIndices, int index, int maxIterations = 4096)
        {
            var pos = vertices[index].T;
            int parent = parentIndices[index];
            int iter = 0;
            while (parent >= 0 && parent < vertices.Length && iter++ < maxIterations)
            {
                ref readonly var p = ref vertices[parent];
                pos = Vector3.Transform(pos, p.Q);
                pos *= p.S;
                pos += p.T;
                parent = parentIndices[parent];
            }
            return pos;
        }

        internal static Quaternion ComputeWorldRotation(
            ReadOnlySpan<TrsX> vertices, ReadOnlySpan<int> parentIndices, int index, int maxIterations = 4096)
        {
            var rot = vertices[index].Q;
            int parent = parentIndices[index];
            int iter = 0;
            while (parent >= 0 && parent < vertices.Length && iter++ < maxIterations)
            {
                rot = Quaternion.Multiply(vertices[parent].Q, rot);
                parent = parentIndices[parent];
            }
            return rot;
        }

        internal static float ComputeWorldYawDeg(
            ReadOnlySpan<TrsX> vertices, ReadOnlySpan<int> parentIndices, int index)
        {
            var q = ComputeWorldRotation(vertices, parentIndices, index);
            float yaw = MathF.Atan2(2f * (q.W * q.Y + q.X * q.Z), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
            return yaw * (180f / MathF.PI);
        }
    }

    /// <summary>
    /// ComponentArray embedded in a GameObject at ComponentsOffset.
    /// Header: {ArrayBase, MemLabelId, Size, Capacity}. ArrayBase must be dereferenced.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal readonly struct UnityComponentArray
    {
        public readonly ulong ArrayBase;
        public readonly ulong MemLabelId;
        public readonly ulong Size;
        public readonly ulong Capacity;

        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        internal readonly struct UnityEntry
        {
            [FieldOffset(0x8)]
            public readonly ulong Component;

            [FieldOffset(0x10)]
            private readonly ulong _pad;
        }
    }

    [StructLayout(LayoutKind.Explicit)]
    internal readonly struct UnityGameObject
    {
        [FieldOffset(0x08)]
        public readonly int InstanceID;

        [FieldOffset((int)UnityOffsets.GameObject.ComponentsOffset)]
        public readonly UnityComponentArray Components;

        [FieldOffset((int)UnityOffsets.GameObject.NameOffset)]
        public readonly ulong NamePtr;
    }

    /// <summary>PreviousObjectLink / NextObjectLink / ThisObject.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal readonly struct GomNode
    {
        public readonly ulong PreviousObjectLink;
        public readonly ulong NextObjectLink;
        public readonly ulong ThisObject;
    }

    /// <summary>
    /// Resolves a native component to its managed scripting wrapper.
    /// Component+ObjectClassOffset is a GCHandle slot, not a pointer - two derefs required.
    /// </summary>
    internal static class ManagedObject
    {
        public static bool TryResolve(ulong compPtr, out ulong managedObj)
        {
            managedObj = 0;
            if (!Memory.IsValid(compPtr)) return false;

            if (!Memory.TryReadValue(compPtr + UnityOffsets.Component.ObjectClassOffset, out ulong handleSlot))
                return false;
            if (!Memory.IsValid(handleSlot)) return false;

            if (!Memory.TryReadValue(handleSlot, out managedObj)) return false;

            return Memory.IsValid(managedObj);
        }
    }

    /// <summary>ObjectClass -> [0x0, 0x10] -> name C-string.</summary>
    internal static class UnityClass
    {
        public static string ReadName(ulong objectClass, int maxLength = 64)
        {
            if (!Memory.IsValid(objectClass)) return null;

            ulong namePtr = Memory.ReadPtrChain(objectClass, UnityOffsets.ObjectClass.ToNamePtr);
            if (!Memory.IsValid(namePtr)) return null;

            var name = Memory.ReadString(namePtr, maxLength);
            return string.IsNullOrEmpty(name) ? null : name;
        }
    }
}
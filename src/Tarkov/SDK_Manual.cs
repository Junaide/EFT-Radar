using eft_dma_radar.Common.Unity;
using eft_dma_radar.Common.Unity.Collections;

namespace SDK
{
    public readonly partial struct Offsets
    {
        public readonly partial struct Player
        {
            /// <summary>
            /// Returns a Transform Address Chain for specified Bone Index.
            /// </summary>
            /// <param name="index">Bone index to return.</param>
            /// <returns>Pointer chain.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static uint[] GetTransformChain(Bones index)
            {
                return new uint[] { _playerBody, Offsets.PlayerBody.SkeletonRootJoint, Offsets.DizSkinningSkeleton._values, MemList<byte>.ArrOffset, MemList<byte>.ArrStartOffset + (uint)index * 0x8, 0x10 };
            }

            /// <summary>
            /// Bone chain with the BifacialTransform hop. Use when the bone field is a
            /// BifacialTransform rather than a plain Transform - most limb bones are.
            /// </summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static uint[] GetTransformChain(Bones index, bool bifacial)
            {
                if (!bifacial)
                    return GetTransformChain(index);

                return new uint[] { _playerBody, Offsets.PlayerBody.SkeletonRootJoint, Offsets.DizSkinningSkeleton._values, MemList<byte>.ArrOffset, MemList<byte>.ArrStartOffset + (uint)index * 0x8, Offsets.BifacialTransform.Original, 0x10 };
            }
        }

        public readonly struct BodyAnimator // \uE670 : IAnimator, IAnimatorNotificator
        {
            public const uint UnityAnimator = 0x10; // Type: UnityEngine.Animator
        }

        /// <summary>
        /// EFT.BifacialTransform - proxies a real Transform at +0x10.
        /// </summary>
        public readonly partial struct BifacialTransform
        {
            public const uint Original = 0x10;
        }

        public readonly partial struct FirearmController
        {
            public static readonly uint[] To_FirePortTransformInternal = new uint[] { Fireport, 0x10, 0x10 };
            public static readonly uint[] To_FirePortVertices = To_FirePortTransformInternal.Concat(new uint[] { UnityOffsets.TransformInternal.TransformAccess, UnityOffsets.TransformAccess.Vertices }).ToArray();
        }

        public readonly partial struct ObservedPlayerView
        {
            /// <summary>
            /// Returns a Transform Address Chain for specified Bone Index.
            /// </summary>
            /// <param name="index">Bone index to return.</param>
            /// <returns>Pointer chain.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static uint[] GetTransformChain(Bones index)
            {
                return new uint[] { PlayerBody, Offsets.PlayerBody.SkeletonRootJoint, Offsets.DizSkinningSkeleton._values, MemList<byte>.ArrOffset, MemList<byte>.ArrStartOffset + (uint)index * 0x8, 0x10 };
            }

            /// <summary>
            /// Bone chain with the BifacialTransform hop, for observed players.
            /// </summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static uint[] GetTransformChain(Bones index, bool bifacial)
            {
                if (!bifacial)
                    return GetTransformChain(index);

                return new uint[] { PlayerBody, Offsets.PlayerBody.SkeletonRootJoint, Offsets.DizSkinningSkeleton._values, MemList<byte>.ArrOffset, MemList<byte>.ArrStartOffset + (uint)index * 0x8, Offsets.BifacialTransform.Original, 0x10 };
            }
        }

        public readonly partial struct HealthSystem
        {
            public const uint Energy = 0x38; // EFT.HealthSystem.HealthValue
            public const uint Hydration = 0x40; // EFT.HealthSystem.HealthValue
        }

        public readonly partial struct HealthValue
        {
            public const uint Value = 0x10; // Value : EFT.HealthSystem.ValueStruct
        }

        public readonly partial struct TaskConditionCounter
        {
            public const uint Value = 0x40; // Int32 — _value field (DEC 1)
        }
    }

    public readonly partial struct Enums
    {
        public enum EPlayerSide : int
        {
            [Description("USEC")]
            Usec = 0x1,
            [Description("BEAR")]
            Bear = 0x2,
            [Description("SCAV")]
            Savage = 0x4
        }

        [Flags]
        public enum ETagStatus : int
        {
            [Description("Unaware")]
            Unaware = 1,
            [Description("Aware")]
            Aware = 2,
            [Description("Combat")]
            Combat = 4,
            [Description("Solo")]
            Solo = 8,
            [Description("Coop")]
            Coop = 16,
            [Description("Bear")]
            Bear = 32,
            [Description("Usec")]
            Usec = 64,
            [Description("Scav")]
            Scav = 128,
            [Description("TargetSolo")]
            TargetSolo = 256,
            [Description("TargetMultiple")]
            TargetMultiple = 512,
            [Description("Healthy")]
            Healthy = 1024,
            [Description("Injured")]
            Injured = 2048,
            [Description("Badly Injured")]
            BadlyInjured = 4096,
            [Description("Dying")]
            Dying = 8192,
            [Description("Birdeye")]
            Birdeye = 16384,
            [Description("Knight")]
            Knight = 32768,
            [Description("BigPipe")]
            BigPipe = 65536
        }

        public enum InventoryBlurDimensions
        {
            _128 = 128,
            _256 = 256,
            _512 = 512,
            _1024 = 1024,
            _2048 = 2048,
        }
    }

    public readonly struct Types
    {
        /// <summary>
        /// EFT.MongoID Struct
        /// </summary>
        [StructLayout(LayoutKind.Explicit, Pack = 8)]
        public readonly struct MongoID
        {
            [FieldOffset(0x0)]
            private readonly uint _timeStamp;
            [FieldOffset(0x8)]
            private readonly ulong _counter;
            [FieldOffset(0x10)]
            private readonly ulong _stringID;

            public readonly ulong StringID => _stringID;
        }

        /// <summary>
        /// EFT.HealthSystem.Value Struct
        /// </summary>
        [StructLayout(LayoutKind.Explicit, Pack = 8)]
        public readonly struct HealthSystem
        {
            [FieldOffset(0x0)]
            private readonly float _current;
            [FieldOffset(0x04)]
            private readonly float _maximum;
            [FieldOffset(0x08)]
            private readonly float _minimum;
            [FieldOffset(0x0C)]
            private readonly float _overDamageReceivedMultiplier;
            [FieldOffset(0x10)]
            private readonly float _environmentDamageMultiplier;

            public readonly float Current => _current;
        }

        /// <summary>
        /// Check _bodyRenderers type to see if struct changed.
        /// </summary>
        [StructLayout(LayoutKind.Explicit)]
        public readonly struct BodyRendererContainer
        {
            [FieldOffset(0x0)]
            private readonly int DecalType;
            [FieldOffset(0x8)]
            public readonly ulong Renderers;
        }
    }
}
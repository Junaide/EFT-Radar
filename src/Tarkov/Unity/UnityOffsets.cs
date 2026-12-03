namespace eft_dma_radar.Common.Unity
{
    /// <summary>
    /// Unity engine structural offsets. EFT 1.3.5.48982 / Unity 6000.5.7f1.
    /// Update on Unity version change. EFT class offsets belong in SDK.cs.
    /// </summary>
    public readonly struct UnityOffsets
    {
        /// <summary>Cheap range check. Prefer Memory.IsValid for anything load-bearing.</summary>
        public static bool IsValidPtr(ulong p) => p > 0x10000 && p < 0x7FFFFFFFFFFF;

        #region ObjectClass (Base for all Unity objects)
        public readonly struct ObjectClass
        {
            public const uint MonoBehaviourOffset = 0x10;

            /// <summary>Chain to read class name from ObjectClass: [0x0, 0x10] -> string pointer.</summary>
            public static readonly uint[] ToNamePtr = [0x0, 0x10];
        }
        #endregion

        #region Native bridge
        /// <summary>il2cpp wrapper -> native UnityEngine.Object.</summary>
        public readonly struct NativeObject
        {
            public const uint CachedPtr = 0x10;
        }
        #endregion

        #region Component (MonoBehaviour base)
        public readonly struct Component
        {
            public const uint Size = 0x58;
            public static readonly uint[] To_NativeClassName = [0x0, 0x10];

            /// <summary>GCHandle slot, not a pointer - two derefs required.</summary>
            public const uint ObjectClassOffset = 0x28;
            public const uint GameObject = 0x30;
        }
        #endregion

        #region GameObject
        public readonly struct GameObject
        {
            /// <summary>Legacy: removed in Unity 6. Use Component.ObjectClassOffset.</summary>
            public const uint ObjectClassOffset = 0x80;
            public const uint ComponentsOffset = 0x48;
            public const uint NameOffset = 0x78;
        }
        #endregion

        #region ComponentArray
        /// <summary>
        /// Header is inline: {ArrayBase, MemLabelId, Size, Capacity}. ArrayBase must be dereferenced.
        /// </summary>
        public readonly struct ComponentArray
        {
            public const uint ArrayBase = 0x00;
            public const uint MemLabelId = 0x08;
            public const uint Size = 0x10;
            public const uint Capacity = 0x18;

            /// <summary>Entry[0] component pointer, relative to ArrayBase.</summary>
            public const uint Items = 0x08;

            /// <summary>Entry stride. Verify live - 0x10 prior build, 0x18 reported current.</summary>
            public const uint EntryStride = 0x18;
        }
        #endregion

        #region GameObjectManager
        /// <summary>Sentinel node embedded inline. Lists are circular rings anchored at the GOM.</summary>
        public readonly struct GameObjectManager
        {
            public const uint LastNode = 0x18;
            public const uint FirstNode = 0x20;
        }

        public readonly struct LinkedListNode
        {
            public const uint Previous = 0x0;
            public const uint Next = 0x8;
            public const uint ThisObject = 0x10;
        }
        #endregion

        #region Transform
        public readonly struct Transform
        {
            public const uint ObjectClassOffset = 0x20;
            public const uint InternalOffset = 0x10;
        }
        #endregion

        #region ModuleBase (UnityPlayer.dll offsets)
        public readonly struct ModuleBase
        {
            /// <summary>GOM slot. Holds a POINTER to the GOM struct - deref once.</summary>
            public const uint GameObjectManager = 0x2053CB0;
            public const uint AllCameras = 0x1F7DB00;
            public const uint InputManager = 0x1C91748;
            public const uint GfxDevice = 0x1CF9F48;
        }
        #endregion

        public readonly struct UnityInputManager
        {
            public const uint CurrentKeyState = 0x60;
        }

        public readonly struct TransformInternal
        {
            public const uint TransformAccess = 0x90;
        }

        public readonly struct TransformAccess
        {
            public const uint IndexOffset = 0x48;
            public const uint HierarchyOffset = 0x40;

            // Legacy aliases, now living on TransformHierarchy
            public const uint Vertices = TransformHierarchy.VerticesOffset;
            public const uint Indices = TransformHierarchy.IndicesOffset;
        }

        public readonly struct TransformHierarchy
        {
            public const uint IndicesOffset = 0x70;
            public const uint VerticesOffset = 0x88;
            public const uint ParentIndices = 0x70;
            public const int TransformStride = 0x30;
            public const int ParentTerminator = -1;
        }

        public readonly struct SkinnedMeshRenderer
        {
            public const uint Renderer = 0x10;
        }

        public readonly struct Renderer
        {
            public const uint GameObject = 0x58;
            public const uint Materials = 0x170;
            public const uint Count = 0x180;
            const int IL2CPP_ARRAY_LENGTH = 0x18;
            const int IL2CPP_ARRAY_DATA = 0x20;
        }

        public static class Il2CppArray
        {
            public const uint Length = 0x18;
            public const uint Data = 0x20;
        }

        public readonly struct Behaviour
        {
            public const uint IsEnabled = 0x38;
            public const uint IsAdded = 0x39;
        }

        public readonly struct Camera
        {
            // Sig-scanned at runtime, hardcoded as fallback
            public static uint ViewMatrix = 0x334;
            public static uint Projection = 0x374;
            public static uint ViewMatrixAlt = 0xA8;
            public static uint ProjectionAlt = 0xE8;
            public static uint FOV = 0x188;
            public static uint AspectRatio = 0x4F8;
            public const uint LastPosition = 0x454;
            public const uint ZoomLevel = 0xE8;
            public const uint DerefIsAddedOffset = 0x35;
            public const uint OcclusionCulling = 0x524;
            public const uint NearClip = 0x464;
        }

        public readonly struct CameraManager
        {
            public const uint Camera = 0x38;
            public const uint OpticCameraManager = 0x120;
        }

        public readonly struct OpticCameraManager
        {
            public const uint Camera = 0x68;
            public const uint CurrentOpticSight = 0x70;
        }

        public readonly struct AllCameras
        {
            public const uint Items = 0x0;
            public const uint Count = 0x8;
        }

        public readonly struct LevelSettings
        {
            public static readonly uint[] LevelSettingsChain =
            [
                GameObject.ComponentsOffset,
                0x18,
                Component.ObjectClassOffset
            ];
        }

        public readonly struct GfxDeviceClient
        {
            public const uint Viewport = 0x25A0;
        }

        public readonly struct UnityAnimator
        {
            public const uint Speed = 0x4B0;
            public const uint GetSpeed_RVA = 0x3736A50;
            public const uint SetSpeed_RVA = 0x2B44670;
        }

        public readonly struct SSAA
        {
            public const uint OpticMaskMaterial = 0x98;
        }

        public readonly struct UnityString
        {
            public const uint Length = 0x10;
            public const uint Value = 0x14;
        }

        public readonly struct UnityList
        {
            public const uint Base = 0x10;
            public const uint Count = 0x18;
        }

        public readonly struct UnityListBase
        {
            public const uint Start = 0x20;
        }

        #region IL2CPP Pointer Chains
        /// <summary>
        /// Wrapper -> TransformInternal (native path).
        /// 0x10 cached ptr | 0x30 GameObject | 0x48 array | 0x08 entry[0] | 0x10 TransformInternal.
        /// Walk entries by ComponentArray.EntryStride; component at entry + 0x08.
        /// </summary>
        public static readonly uint[] TransformChain =
        [
            NativeObject.CachedPtr,
            Component.GameObject,
            GameObject.ComponentsOffset,
            ComponentArray.Items,
            Transform.InternalOffset
        ];

        /// <summary>GameWorld GameObject -> instance.</summary>
        public static readonly uint[] GameWorldChain =
        [
            GameObject.ComponentsOffset,
            0x18,
            Component.ObjectClassOffset
        ];
        #endregion

        #region .NET Runtime Structures
        public readonly struct ManagedList
        {
            public const uint ItemsPtr = 0x10;
            public const uint Count = 0x18;
        }

        public readonly struct ManagedArray
        {
            public const uint FirstElement = 0x20;
            public const int ElementSize = 0x8;
        }

        public readonly struct MongoID
        {
            public const uint TimeStamp = 0x00;
            public const uint Counter = 0x08;
            public const uint StringID = 0x10;
        }

        public readonly struct IL2CPPHashSet
        {
            public const uint Entries = 0x18;
            public const uint Count = 0x1C;
            public const int EntrySize = 0x20;
            public const uint EntryValueOffset = 0x08;
            public const uint BucketCount = Count;
            public const uint EntriesStart = 0x20;

            public readonly struct Entry
            {
                public const uint HashCode = 0x00;
                public const uint Next = 0x04;
                public const uint MongoIDValue = 0x08;
                public const uint MongoIDBytes = 0x08;
                public const uint StringPtr = 0x18;
            }
        }

        public readonly struct IL2CPPHashSet2
        {
            public const uint Entries = 0x18;
            public const uint Count = 0x1C;
            public const int EntrySize = 0x20;
            public const uint EntryValueOffset = 0x08;
            public const uint BucketCount = Count;
            public const uint EntriesStart = 0x20;

            public readonly struct Entry
            {
                public const uint HashCode = 0x00;
                public const uint Next = 0x04;
                public const uint MongoIDValue = 0x08;
            }
        }

        public readonly struct IL2CPPDictionary
        {
            public const uint Entries = 0x18;
            public const uint Count = 0x20;
            public const uint EntriesStart = 0x20;
            public const int EntrySize = 0x18;
            public const int EntryValueOffset = 0x10;
        }
        #endregion

        #region Renderer AABB
        public readonly struct BaseRenderer
        {
            public const uint RendererData = 0x8;
        }

        public readonly struct SharedRendererData
        {
            public const uint TransformInfo = 0x0;
        }

        public readonly struct TransformInfo
        {
            public const uint LocalAABB = 0x98;
        }
        #endregion
    }
}
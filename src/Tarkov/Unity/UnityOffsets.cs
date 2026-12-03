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
        /// <summary>Managed wrapper -> native UnityEngine.Object.</summary>
        public readonly struct ManagedObject
        {
            public const uint NativePointer = 0x10;
        }

        /// <summary>Legacy alias.</summary>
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

            /// <summary>Component -> owning GameObject.</summary>
            public const uint GameObject = 0x48;
        }
        #endregion

        #region GameObject
        public readonly struct GameObject
        {
            /// <summary>Legacy: removed in Unity 6. Use Component.ObjectClassOffset.</summary>
            public const uint ObjectClassOffset = 0x80;

            /// <summary>Inline ComponentArray header base (ArrayBase).</summary>
            public const uint ComponentsOffset = 0x48;

            /// <summary>Component count. Equals ComponentsOffset + ComponentArray.Size.</summary>
            public const uint ComponentCountOffset = 0x58;

            /// <summary>Offset to component[1]'s slot (0x10 stride + 0x08 element offset). Not a stride.</summary>
            public const uint ComponentStep = 0x18;

            public const uint NameOffset = 0x78;
        }
        #endregion

        #region ComponentArray
        /// <summary>
        /// Header is inline: {ArrayBase, MemLabelId, Size, Capacity}. ArrayBase must be dereferenced.
        /// Elements are PPtr&lt;Component&gt;: {int fileID, pad, SInt64 pathID} - 16 bytes, pointer at +0x8.
        /// </summary>
        public readonly struct ComponentArray
        {
            public const uint ArrayBase = 0x00;
            public const uint MemLabelId = 0x08;
            public const uint Size = 0x10;
            public const uint Capacity = 0x18;

            /// <summary>Offset to the component pointer inside one element.</summary>
            public const uint Items = 0x08;

            /// <summary>Element stride. PPtr&lt;Component&gt; = {int fileID, pad, SInt64 pathID}.</summary>
            public const uint EntryStride = 0x10;

            /// <summary>Component -> ObjectClass pointer.</summary>
            public const uint ObjectClass = 0x20;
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
            public const uint AllCameras = 0x1F7CB00;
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
            public const uint IndexOffset = 0x68;
            public const uint HierarchyOffset = 0x60;

            // Legacy aliases, now living on TransformHierarchy
            public const uint Vertices = TransformHierarchy.VerticesOffset;
            public const uint Indices = TransformHierarchy.IndicesOffset;
        }

        public readonly struct TransformHierarchy
        {
            public const uint IndicesOffset = 0x50;
            public const uint VerticesOffset = 0x60;
            public const uint ParentIndices = 0x50;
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
            public static uint ViewMatrix = 0x118;
            public static uint Projection = 0x374;
            public static uint ViewMatrixAlt = 0xA8;
            public static uint ProjectionAlt = 0xE8;
            public static uint FOV = 0x198;
            public static uint AspectRatio = 0x510;
            public const uint CullingMatrix = 0x128;
            public const uint NonJitteredProjectionSet = 0x57C;
            public const uint NonJitteredProjectionMatrix = 0x780;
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
                GameObject.ComponentStep,
                ManagedObject.NativePointer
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
        /// 0x10 cached ptr | 0x48 GameObject | 0x48 array | 0x08 entry[0] | 0x10 native.
        /// </summary>
        public static readonly uint[] TransformChain =
        [
            ManagedObject.NativePointer,
            Component.GameObject,
            GameObject.ComponentsOffset,
            ComponentArray.Items,
            Transform.InternalOffset
        ];

        /// <summary>GameWorld GameObject -> native GameWorld instance. GameWorld is component[1].</summary>
        public static readonly uint[] GameWorldChain =
        [
            GameObject.ComponentsOffset,
            GameObject.ComponentStep,
            ManagedObject.NativePointer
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
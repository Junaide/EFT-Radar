/*
 * XM EFT DMA Radar
 * Brought to you by XM (XM DMA)
 * 
 * MIT License
 */
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using eft_dma_radar.Common.DMA;
using eft_dma_radar.Common.DMA.ScatterAPI;
using eft_dma_radar.Common.Misc;
using eft_dma_radar.Common.Unity;
using eft_dma_radar.Common.Unity.Collections;
using eft_dma_radar.Tarkov.EFTPlayer;
using eft_dma_radar.Tarkov.Unity.IL2CPP;
using static eft_dma_radar.Common.Unity.UnityOffsets;
using ObjectClass = eft_dma_radar.Common.Unity.ObjectClass;
using SDK;

namespace eft_dma_radar.Tarkov.GameWorld
{
    /// <summary>
    /// IL2CPP Camera manager:
    ///  - Primary: Unity AllCameras + GameObject name search
    ///  - Backup:  EFT.CameraControl.CameraManager.Instance (TypeInfo statics, field scan)
    /// </summary>
    public sealed class CameraManager : CameraManagerBase
    {
        private const uint CameraGameObjectOffset = 0x48;
        private const uint ManagedToNativeOffset = 0x10;
        private const uint ManagerScanLimit = 0x200;
        private const uint StaticScanLimit = 0x100;

        private static ulong _eftCameraManagerInstance;
        private static ulong _eftCameraManagerClassPtr;
        private static ulong _allCamerasAddr;
        private static bool _staticInitDone;
        private static bool _debugDumpDone;
        private static bool _offsetProbed;
        private Action<ScatterReadIndex>? _viewMatrixCallback;
        private Action<ScatterReadIndex>? _fovAspectCallback;

        /// <summary>
        /// FPS Camera (unscoped), native pointer.
        /// </summary>
        public override ulong FPSCamera { get; }

        /// <summary>
        /// Optic Camera (ads/scoped), native pointer.
        /// </summary>
        public override ulong OpticCamera { get; }

        // Optional debug fields
        public static ulong ThermalVision;
        public static ulong NightVision;
        public static ulong FPSCamera_;

        public CameraManager() : base()
        {
            if (!TryResolveCameras(out var fpsCam, out var opticCam))
                throw new InvalidOperationException("[CameraManager] Failed to resolve FPS/Optic cameras via any path.");

            FPSCamera = fpsCam;
            OpticCamera = opticCam;

            FPSCamera_ = FPSCamera;

            Log.Write(AppLogLevel.Info, $"FPSCamera:   0x{FPSCamera:X}", "CameraManager");
            Log.Write(AppLogLevel.Info, $"OpticCamera: 0x{OpticCamera:X}", "CameraManager");
        }

        static CameraManager()
        {
            MemDMABase.GameStopped += MemDMA_GameStopped;
        }

        /// <summary>
        /// Pre-warms static camera data on game startup (once per game session).
        /// </summary>
        public static void Initialize()
        {
            if (_staticInitDone)
                return;
            try
            {
                _allCamerasAddr = ResolveAllCamerasAddr();
                ResolveCameraOffsets();
                _staticInitDone = true;
                DebugDumpStateOnce();
            }
            catch (Exception ex)
            {
                Log.Write(AppLogLevel.Error, $"Static pre-warm failed: {ex.Message}", "CameraManager");
            }
        }

        /// <summary>
        /// Multi-path resolver. AllCameras first (self-contained), CameraManager.Instance second.
        /// </summary>
        private static bool TryResolveCameras(out ulong fpsCamera, out ulong opticCamera)
        {
            // 1) Unity AllCameras + GameObject name search
            if (TryResolveViaAllCamerasByName(out fpsCamera, out opticCamera))
            {
                Log.Write(AppLogLevel.Info, "Using Unity AllCameras + name search path.", "CameraManager");
                return true;
            }

            // 2) IL2CPP CameraManager singleton
            _eftCameraManagerInstance = FindCameraManagerInstance();
            if (_eftCameraManagerInstance.IsValidVirtualAddress())
            {
                Log.Write(AppLogLevel.Info, $"OK Initialized CameraManager.Instance @ 0x{_eftCameraManagerInstance:X}", "CameraManager");
                if (TryResolveViaCameraManagerInstance(out fpsCamera, out opticCamera))
                {
                    Log.Write(AppLogLevel.Info, "Using CameraManager.Instance cameras.", "CameraManager");
                    return true;
                }
                Log.Write(AppLogLevel.Warning, "Instance found but camera fields unreadable.", "CameraManager");
            }

            fpsCamera = 0;
            opticCamera = 0;
            Log.Write(AppLogLevel.Error, "Could not resolve cameras via any path.", "CameraManager");
            return false;
        }

        /// <summary>
        /// Backup path: managed CameraManager singleton, camera fields located by class name
        /// rather than by hardcoded field offset (CameraManagerMono / CameraManagerRs differ).
        /// </summary>
        private static bool TryResolveViaCameraManagerInstance(out ulong fpsCamera, out ulong opticCamera)
        {
            fpsCamera = 0;
            opticCamera = 0;

            try
            {
                if (!_eftCameraManagerInstance.IsValidVirtualAddress())
                    return false;

                // Optic manager first, so the plain "Camera" scan cannot claim it.
                if (TryFindComponentByClassName(_eftCameraManagerInstance, "OpticCameraManager", out var opticManager))
                {
                    if (TryFindCameraField(opticManager, out var optic))
                        opticCamera = optic;
                }

                if (!TryFindCameraField(_eftCameraManagerInstance, out var fps))
                    return false;

                if (opticCamera == fps)
                    opticCamera = 0;

                fpsCamera = fps;

                if (!opticCamera.IsValidVirtualAddress())
                {
                    // Optic is optional for a usable ESP; synthesize a second reference is not needed.
                    Log.Write(AppLogLevel.Warning, "Optic camera not found; FPS only.", "CameraManager");
                    opticCamera = fpsCamera;
                }

                return true;
            }
            catch (Exception ex)
            {
                Log.Write(AppLogLevel.Error, $"TryResolveViaCameraManagerInstance failed: {ex.Message}", "CameraManager");
                fpsCamera = 0;
                opticCamera = 0;
                return false;
            }
        }

        /// <summary>
        /// Scans a managed object's fields for a reference whose class name matches,
        /// then resolves its native pointer.
        /// </summary>
        private static bool TryFindCameraField(ulong owner, out ulong nativeCamera)
        {
            nativeCamera = 0;

            for (uint off = 0; off < ManagerScanLimit; off += 8)
            {
                try
                {
                    if (!Memory.TryReadValue(owner + off, out ulong reference))
                        continue;
                    if (!reference.IsValidVirtualAddress())
                        continue;

                    if (!string.Equals(TryClassName(reference), "Camera", StringComparison.Ordinal))
                        continue;

                    if (!Memory.TryReadValue(reference + ManagedToNativeOffset, out ulong native))
                        continue;
                    if (!native.IsValidVirtualAddress())
                        continue;

                    if (!ResolveViewMatrixOffset(native))
                        continue;

                    nativeCamera = native;
                    return true;
                }
                catch
                {
                    // next field
                }
            }

            return false;
        }

        /// <summary>
        /// Scans a managed object's fields for a reference whose class name contains <paramref name="className"/>.
        /// </summary>
        private static bool TryFindComponentByClassName(ulong owner, string className, out ulong found)
        {
            found = 0;

            for (uint off = 0; off < ManagerScanLimit; off += 8)
            {
                try
                {
                    if (!Memory.TryReadValue(owner + off, out ulong reference))
                        continue;
                    if (!reference.IsValidVirtualAddress())
                        continue;

                    var name = TryClassName(reference);
                    if (name is null || !name.Contains(className, StringComparison.Ordinal))
                        continue;

                    found = reference;
                    return true;
                }
                catch
                {
                    // next field
                }
            }

            return false;
        }

        private static string? TryClassName(ulong managedObject)
        {
            try
            {
                return ObjectClass.ReadName(managedObject, 48, false);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Primary path: Unity AllCameras list.
        /// Entry (managed Camera) -> GameObject(+0x48) -> UTF-8 name -> native camera(+0x10).
        /// </summary>
        private static bool TryResolveViaAllCamerasByName(out ulong fpsCamera, out ulong opticCamera)
        {
            fpsCamera = 0;
            opticCamera = 0;

            try
            {
                if (!_allCamerasAddr.IsValidVirtualAddress())
                {
                    Log.Write(AppLogLevel.Warning, "AllCameras address not resolved.", "CameraManager");
                    return false;
                }

                var allCamerasPtr = Memory.ReadPtr(_allCamerasAddr, false);
                if (!allCamerasPtr.IsValidVirtualAddress())
                {
                    Log.Write(AppLogLevel.Warning, "AllCameras pointer invalid.", "CameraManager");
                    return false;
                }

                ulong itemsPtr;
                int count;

                try
                {
                    itemsPtr = Memory.ReadPtr(allCamerasPtr + 0x0, false);
                    count = Memory.ReadValue<int>(allCamerasPtr + 0x8, false);
                }
                catch (Exception ex)
                {
                    Log.Write(AppLogLevel.Error, $"Failed reading AllCameras header: {ex.Message}", "CameraManager");
                    return false;
                }

                if (!itemsPtr.IsValidVirtualAddress() || count <= 0 || count > 1024)
                {
                    Log.Write(AppLogLevel.Warning, $"AllCameras list invalid: items=0x{itemsPtr:X}, count={count}", "CameraManager");
                    return false;
                }

                FindCamerasByName(itemsPtr, count, out fpsCamera, out opticCamera);

                if (!fpsCamera.IsValidVirtualAddress())
                {
                    Log.Write(AppLogLevel.Warning, "AllCameras fallback: FPS camera not found.", "CameraManager");
                    return false;
                }

                if (!opticCamera.IsValidVirtualAddress())
                    opticCamera = fpsCamera;

                return true;
            }
            catch (Exception ex)
            {
                Log.Write(AppLogLevel.Error, $"TryResolveViaAllCamerasByName failed: {ex.Message}", "CameraManager");
                fpsCamera = 0;
                opticCamera = 0;
                return false;
            }
        }

        /// <summary>
        /// Scan the AllCameras list for FPS / Optic camera names and resolve each to its native pointer.
        /// </summary>
        private static void FindCamerasByName(ulong itemsPtr, int count, out ulong fpsCamera, out ulong opticCamera)
        {
            fpsCamera = 0;
            opticCamera = 0;

            int max = Math.Min(count, 100);

            for (int i = 0; i < max; i++)
            {
                try
                {
                    ulong entryAddr = itemsPtr + (uint)(i * 0x8);
                    var wrapper = Memory.ReadPtr(entryAddr, false);
                    if (!wrapper.IsValidVirtualAddress())
                        continue;

                    var gameObject = Memory.ReadPtr(wrapper + CameraGameObjectOffset, false);
                    if (!gameObject.IsValidVirtualAddress())
                        continue;

                    var namePtr = Memory.ReadPtr(gameObject + UnityOffsets.GameObject.NameOffset, false);
                    if (!namePtr.IsValidVirtualAddress())
                        continue;

                    // GameObject::m_Name is a raw UTF-8 char*.
                    var name = Memory.ReadString(namePtr, 64, false);
                    if (string.IsNullOrEmpty(name))
                        continue;

                    bool isFps =
                        name.IndexOf("FPS", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        name.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0;

                    bool isOptic =
                        (name.IndexOf("Optic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         name.IndexOf("BaseOptic", StringComparison.OrdinalIgnoreCase) >= 0) &&
                        name.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (!isFps && !isOptic)
                        continue;

                    var native = Memory.ReadPtr(wrapper + ManagedToNativeOffset, false);
                    if (!native.IsValidVirtualAddress())
                        continue;

                    if (!ResolveViewMatrixOffset(native))
                        continue;

                    if (isFps && fpsCamera == 0)
                        fpsCamera = native;

                    if (isOptic && opticCamera == 0)
                        opticCamera = native;

                    if (fpsCamera != 0 && opticCamera != 0)
                        break;
                }
                catch
                {
                    // Ignore individual failures
                }
            }
        }

        /// <summary>
        /// Candidate view-matrix offsets, current value first.
        /// </summary>
        private static readonly uint[] ViewMatrixCandidates = [0x118, 0x128, 0xA8, 0x374, 0xE8];

        /// <summary>
        /// Validates candidate matrix offsets against the live camera and pins the first that reads
        /// as a real matrix. Runs once per session.
        /// </summary>
        private static bool ResolveViewMatrixOffset(ulong nativeCamera)
        {
            if (_offsetProbed && TryReadMatrix(nativeCamera, UnityOffsets.Camera.ViewMatrix, out _))
                return true;

            var seen = new HashSet<uint>();
            var candidates = new List<uint>(ViewMatrixCandidates.Length + 1) { UnityOffsets.Camera.ViewMatrix };
            candidates.AddRange(ViewMatrixCandidates);

            foreach (var candidate in candidates)
            {
                if (!seen.Add(candidate))
                    continue;

                if (!TryReadMatrix(nativeCamera, candidate, out _))
                    continue;

                if (UnityOffsets.Camera.ViewMatrix != candidate)
                {
                    Log.Write(AppLogLevel.Info, $"Camera.ViewMatrix probed: 0x{UnityOffsets.Camera.ViewMatrix:X} → 0x{candidate:X}", "CameraManager");
                    UnityOffsets.Camera.ViewMatrix = candidate;
                }

                _offsetProbed = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Reads and sanity-checks a view matrix at the given offset.
        /// </summary>
        private static bool TryReadMatrix(ulong cameraPtr, uint offset, out Matrix4x4 matrix)
        {
            matrix = default;

            try
            {
                if (!Memory.TryReadValue(cameraPtr + offset, out matrix))
                    return false;
            }
            catch
            {
                return false;
            }

            if (!float.IsFinite(matrix.M11) || !float.IsFinite(matrix.M22) ||
                !float.IsFinite(matrix.M33) || !float.IsFinite(matrix.M44))
                return false;

            if (!float.IsFinite(matrix.M14) || !float.IsFinite(matrix.M24) || !float.IsFinite(matrix.M34))
                return false;

            int nonZero = 0;
            if (matrix.M11 != 0f) nonZero++;
            if (matrix.M12 != 0f) nonZero++;
            if (matrix.M13 != 0f) nonZero++;
            if (matrix.M21 != 0f) nonZero++;
            if (matrix.M22 != 0f) nonZero++;
            if (matrix.M23 != 0f) nonZero++;
            if (matrix.M31 != 0f) nonZero++;
            if (matrix.M32 != 0f) nonZero++;
            if (matrix.M33 != 0f) nonZero++;

            if (nonZero < 6)
                return false;

            if (Math.Abs(matrix.M14) > 20000f || Math.Abs(matrix.M24) > 20000f || Math.Abs(matrix.M34) > 20000f)
                return false;

            return true;
        }

        private static bool ValidateCameraMatrix(ulong cameraPtr) =>
            TryReadMatrix(cameraPtr, UnityOffsets.Camera.ViewMatrix, out _);

        /// <summary>
        /// Candidate signatures for locating the AllCameras global in UnityPlayer.dll.
        /// </summary>
        private static readonly (string Sig, int RelOffset, int InstrLen, string Desc)[] AllCamerasSigs =
        [
            ("48 8B 05 ? ? ? ? 49 C7 C6 ? ? ? ? 8B 48 ? 85 C9 0F 84 ? ? ? ? 48 89 9C 24", 3, 7, "AllCameras@6DE0A9: mov rax,[rip]; mov r14,imm; test ecx; jz; mov [rsp],rbx"),
            ("4C 8B 05 ? ? ? ? 33 D2 49 8B 48", 3, 7, "AllCameras@790214: mov r8,[rip]; xor edx; mov rcx,[r8]"),
            ("48 8B 05 ? ? ? ? 49 C7 C6 ? ? ? ? 8B 48 ? 85 C9 0F 84 ? ? ? ? 48 89 B4 24", 3, 7, "AllCameras@C30645: mov rax,[rip]; mov r14,imm; test ecx; jz; mov [rsp],rsi"),
            ("48 8B 1D ? ? ? ? 48 8B 73 ? 48 8B 43 ? 48 FF C6", 3, 7, "AllCameras@D3A139: mov rbx,[rip]; mov rsi,[rbx]; mov rax,[rbx]; inc rsi"),
        ];

        private static ulong ResolveAllCamerasAddr()
        {
            var unityBase = Memory.UnityBase;
            if (!unityBase.IsValidVirtualAddress())
            {
                Log.Write(AppLogLevel.Warning, "Unity base not loaded; AllCameras unavailable.", "CameraManager");
                return 0;
            }

            DebugTestAllSignatures();

            foreach (var (sig, relOff, instrLen, desc) in AllCamerasSigs)
            {
                try
                {
                    var sigAddr = Memory.FindSignature(sig, "UnityPlayer.dll");
                    if (sigAddr == 0)
                        continue;

                    int disp32 = Memory.ReadValue<int>(sigAddr + (ulong)relOff, false);
                    ulong resolved = sigAddr + (ulong)instrLen + (ulong)(long)disp32;

                    if (!resolved.IsValidVirtualAddress())
                        continue;

                    var listPtr = Memory.ReadPtr(resolved, false);
                    if (listPtr.IsValidVirtualAddress())
                    {
                        var items = Memory.ReadPtr(listPtr, false);
                        int count = Memory.ReadValue<int>(listPtr + 0x8, false);
                        if (items.IsValidVirtualAddress() && count >= 0 && count < 1024)
                            return resolved;
                    }
                }
                catch
                {
                    // Try next signature
                }
            }

            var fallbackAddr = unityBase + ModuleBase.AllCameras;
            if (fallbackAddr.IsValidVirtualAddress())
            {
                Log.Write(AppLogLevel.Warning, "AllCameras sig scan missed — using hardcoded fallback.", "CameraManager");
                return fallbackAddr;
            }

            Log.Write(AppLogLevel.Error, "AllCameras resolution FAILED.", "CameraManager");
            return 0;
        }

        [Conditional("DEBUG")]
        private static void DebugTestAllSignatures()
        {
            var unityBase = Memory.UnityBase;
            if (!unityBase.IsValidVirtualAddress())
            {
                Log.WriteLine("[CameraManager] DEBUG: Unity base not loaded — skipping sig audit.");
                return;
            }

            const string tag = "[CameraManager]";
            var bodyLines = new List<string>
            {
                "AllCameras Signatures",
            };

            for (int idx = 0; idx < AllCamerasSigs.Length; idx++)
            {
                var (sig, relOff, instrLen, desc) = AllCamerasSigs[idx];
                try
                {
                    var sigAddr = Memory.FindSignature(sig, "UnityPlayer.dll");
                    if (sigAddr == 0)
                    {
                        bodyLines.Add($"[{idx}] MISS — {desc}");
                        continue;
                    }

                    int disp32 = Memory.ReadValue<int>(sigAddr + (ulong)relOff, false);
                    ulong resolved = sigAddr + (ulong)instrLen + (ulong)(long)disp32;
                    string status;

                    if (!resolved.IsValidVirtualAddress())
                    {
                        status = $"BAD ADDR 0x{resolved:X}";
                    }
                    else
                    {
                        var listPtr = Memory.ReadPtr(resolved, false);
                        if (!listPtr.IsValidVirtualAddress())
                        {
                            status = $"BAD LIST PTR 0x{listPtr:X}";
                        }
                        else
                        {
                            var items = Memory.ReadPtr(listPtr, false);
                            int count = Memory.ReadValue<int>(listPtr + 0x8, false);
                            bool valid = items.IsValidVirtualAddress() && count >= 0 && count < 1024;
                            status = valid
                                ? $"OK 0x{resolved:X} RVA=0x{resolved - unityBase:X} count={count}"
                                : $"INVALID items=0x{items:X} count={count}";
                        }
                    }

                    bodyLines.Add($"[{idx}] {status} — {desc} (UP+0x{sigAddr - unityBase:X})");
                }
                catch (Exception ex)
                {
                    bodyLines.Add($"[{idx}] ERROR {ex.Message} — {desc}");
                }
            }

            DebugTestCameraOffsetSigs(bodyLines, "ViewMatrix", ViewMatrixSigs, UnityOffsets.Camera.ViewMatrix, unityBase);
            DebugTestCameraOffsetSigs(bodyLines, "FOV", FovSigs, UnityOffsets.Camera.FOV, unityBase);
            DebugTestCameraOffsetSigs(bodyLines, "AspectRatio", AspectRatioSigs, UnityOffsets.Camera.AspectRatio, unityBase);

            const string title = "Signature Health Audit";
            int W = title.Length + 4;
            foreach (var line in bodyLines)
                if (line.Length + 2 > W)
                    W = line.Length + 2;

            var lines = new List<string>(bodyLines.Count + 2);
            {
                int dashTotal = W - title.Length - 2;
                int dashLeft = dashTotal / 2;
                int dashRight = dashTotal - dashLeft;
                lines.Add($"{tag} ┌{new string('─', dashLeft)} {title} {new string('─', dashRight)}┐");
            }
            foreach (var body in bodyLines)
            {
                if (body.StartsWith('['))
                {
                    lines.Add($"{tag} │ {body.PadRight(W - 1)}│");
                }
                else
                {
                    int pad = W - body.Length;
                    int left = pad / 2;
                    int right = pad - left;
                    lines.Add($"{tag} │{new string(' ', left)}{body}{new string(' ', right)}│");
                }
            }
            lines.Add($"{tag} └{new string('─', W)}┘");

#if DEBUG
            _sigAuditLines = lines;
            _cachedAllCamerasValidSigs = CountValidFromAudit(bodyLines, AllCamerasSigs.Length);
            _cachedViewMatrixValidSigs = CountValidFromAudit(bodyLines, ViewMatrixSigs.Length, "ViewMatrix");
            _cachedFovValidSigs = CountValidFromAudit(bodyLines, FovSigs.Length, "FOV");
            _cachedAspectRatioValidSigs = CountValidFromAudit(bodyLines, AspectRatioSigs.Length, "AspectRatio");
#endif
        }

        private static int CountValidFromAudit(List<string> bodyLines, int sigCount, string? sectionHeader = null)
        {
            int count = 0;
            bool inSection = false;
            foreach (var line in bodyLines)
            {
                if (!inSection)
                {
                    if (sectionHeader is null
                        ? line.StartsWith("AllCameras", StringComparison.Ordinal)
                        : line.StartsWith(sectionHeader, StringComparison.Ordinal))
                    {
                        inSection = true;
                    }
                    continue;
                }
                if (line.StartsWith('[') && line.Contains("] OK "))
                    count++;
                else if (!line.StartsWith('['))
                    break;
            }
            return count;
        }

        private static void DebugTestCameraOffsetSigs(List<string> bodyLines, string fieldName, CameraOffsetSig[] sigs, uint currentValue, ulong unityBase)
        {
            bodyLines.Add($"{fieldName} Signatures (current=0x{currentValue:X})");
            for (int idx = 0; idx < sigs.Length; idx++)
            {
                var entry = sigs[idx];
                try
                {
                    var sigAddr = Memory.FindSignature(entry.Sig, "UnityPlayer.dll");
                    if (sigAddr == 0)
                    {
                        bodyLines.Add($"[{idx}] MISS — {entry.Desc}");
                        continue;
                    }

                    string matchInfo = $"UP+0x{sigAddr - unityBase:X}";
                    uint offset;

                    if (entry.IsCallSite)
                    {
                        int callRel32 = Memory.ReadValue<int>(sigAddr + (ulong)entry.OffsetPos + 1, false);
                        ulong callTarget = sigAddr + 5 + (ulong)(long)callRel32;
                        matchInfo += $" → UP+0x{callTarget - unityBase:X}";

                        if (!callTarget.IsValidVirtualAddress())
                        {
                            bodyLines.Add($"[{idx}] BAD CALL TARGET — {entry.Desc} ({matchInfo})");
                            continue;
                        }

                        offset = entry.TargetBodyDispSize switch
                        {
                            1 => Memory.ReadValue<byte>(callTarget + (ulong)entry.TargetBodyDispOffset, false),
                            4 => Memory.ReadValue<uint>(callTarget + (ulong)entry.TargetBodyDispOffset, false),
                            _ => 0,
                        };
                    }
                    else
                    {
                        offset = entry.DispSize switch
                        {
                            1 => Memory.ReadValue<byte>(sigAddr + (ulong)entry.OffsetPos, false),
                            4 => Memory.ReadValue<uint>(sigAddr + (ulong)entry.OffsetPos, false),
                            _ => 0,
                        };
                    }

                    bool sane = offset > 0 && offset < 0x1000;
                    bool matches = offset == currentValue;
                    string status = (sane, matches) switch
                    {
                        (true, true) => $"OK 0x{offset:X} (matches current)",
                        (true, false) => $"CHANGED 0x{offset:X} (current=0x{currentValue:X})",
                        _ => $"BAD offset=0x{offset:X}",
                    };

                    bodyLines.Add($"[{idx}] {status} — {entry.Desc} ({matchInfo})");
                }
                catch (Exception ex)
                {
                    bodyLines.Add($"[{idx}] ERROR {ex.Message} — {entry.Desc}");
                }
            }
        }

#if DEBUG
        private static List<string>? _sigAuditLines;
        private static int _cachedAllCamerasValidSigs;
        private static int _cachedViewMatrixValidSigs;
        private static int _cachedFovValidSigs;
        private static int _cachedAspectRatioValidSigs;
#endif

        [Conditional("DEBUG")]
        private static void DebugDumpStateOnce()
        {
            if (_debugDumpDone)
                return;
            _debugDumpDone = true;
            DebugDumpState();
        }

        [Conditional("DEBUG")]
        private static void DebugDumpState()
        {
            const int W = 54;
            const string tag = "[CameraManager]";
            var gaBase = Memory.GameAssemblyBase;
            var unityBase = Memory.UnityBase;

            string Row(string text) => $"║  {text.PadRight(W - 2)}║";
            string Header(string text)
            {
                int pad = W - text.Length;
                int left = pad / 2;
                int right = pad - left;
                return $"║{new string(' ', left)}{text}{new string(' ', right)}║";
            }
            string Sep(string label) => $"╠── {label} {"".PadRight(W - 4 - label.Length, '─')}╣";

            var lines = new List<string>();

#if DEBUG
            if (_sigAuditLines is not null)
            {
                lines.AddRange(_sigAuditLines);
                _sigAuditLines = null;
            }
#endif

            lines.Add($"{tag} ╔{new string('═', W)}╗");
            lines.Add($"{tag} {Header("Camera Manager — Debug State")}");
            lines.Add($"{tag} ╠{new string('═', W)}╣");
            lines.Add($"{tag} {Row($"GameAssembly Base:  {FormatPtr(gaBase)}")}");
            lines.Add($"{tag} {Row($"UnityPlayer Base:   {FormatPtr(unityBase)}")}");
            lines.Add($"{tag} {Sep("Resolved Pointers")}");
            lines.Add($"{tag} {Row($"ClassPtr:           {FormatPtr(_eftCameraManagerClassPtr)}")}");
            lines.Add($"{tag} {Row($"Instance:           {FormatPtr(_eftCameraManagerInstance)}")}");
            lines.Add($"{tag} {Row($"AllCameras Addr:    {FormatPtr(_allCamerasAddr)}")}");
            lines.Add($"{tag} {Sep("Camera Struct Offsets")}");
            lines.Add($"{tag} {Row($"ViewMatrix:         0x{UnityOffsets.Camera.ViewMatrix:X}")}");
            lines.Add($"{tag} {Row($"FOV:                0x{UnityOffsets.Camera.FOV:X}")}");
            lines.Add($"{tag} {Row($"AspectRatio:        0x{UnityOffsets.Camera.AspectRatio:X}")}");
            lines.Add($"{tag} ╚{new string('═', W)}╝");

            Log.WriteBlock(lines);
        }

        private static string FormatPtr(ulong ptr) =>
            ptr.IsValidVirtualAddress() ? $"0x{ptr:X}" : "(not resolved)";

        #region Camera Struct Offset Resolution

        private readonly record struct CameraOffsetSig(
            string Sig,
            int OffsetPos,
            int DispSize,
            bool IsCallSite,
            int TargetBodyDispOffset,
            int TargetBodyDispSize,
            string Desc);

        private static readonly CameraOffsetSig[] ViewMatrixSigs =
        [
            new("E8 ? ? ? ? 48 3B 58 ? 0F 83 ? ? ? ? ? ? ? 48 8D 0C 5D ? ? ? ? 48 03 CB ? ? ? ? E8 ? ? ? ? 4C 8B C7 49 FF C0 ? ? ? ? ? 75",
                0, 4, IsCallSite: true, TargetBodyDispOffset: 3, TargetBodyDispSize: 4,
                "ViewMatrix call-site@C37468: call GetWorldToCameraMatrix; cmp rbx,[rax+10h]"),
        ];

        private static readonly CameraOffsetSig[] FovSigs =
        [
            new("83 B9 ? ? ? ? 02 75 ? F3 0F 10 81 ? ? ? ? C3 F3 0F 10 81 ? ? ? ? C3", 22, 4, IsCallSite: false, 0, 0,
                "GetFieldOfView@7D3670: cmp [rcx+?],2; jnz; movss ret; movss xmm0,[rcx+FOV]; ret"),
        ];

        private static readonly CameraOffsetSig[] AspectRatioSigs =
        [
            new("E8 ? ? ? ? F3 44 0F 59 05 ? ? ? ? F3 0F 59 C6",
                0, 4, IsCallSite: true, TargetBodyDispOffset: 4, TargetBodyDispSize: 4,
                "AspectRatio call-site@2EBF21: call get_aspect; mulss xmm8; mulss xmm0,xmm6"),
        ];

        private static void ResolveCameraOffsets()
        {
            var unityBase = Memory.UnityBase;
            if (!unityBase.IsValidVirtualAddress())
                return;

            ApplyCameraOffset(ViewMatrixSigs, "ViewMatrix", unityBase,
                ref UnityOffsets.Camera.ViewMatrix);
            ApplyCameraOffset(FovSigs, "FOV", unityBase,
                ref UnityOffsets.Camera.FOV);
            ApplyCameraOffset(AspectRatioSigs, "AspectRatio", unityBase,
                ref UnityOffsets.Camera.AspectRatio);
        }

        private static void ApplyCameraOffset(CameraOffsetSig[] sigs, string fieldName, ulong unityBase, ref uint target)
        {
            var resolved = TryResolveCameraOffset(sigs, fieldName, unityBase);
            if (resolved.HasValue && resolved.Value != target)
            {
                Log.Write(AppLogLevel.Info, $"Camera.{fieldName} UPDATED: 0x{target:X} → 0x{resolved.Value:X}", "CameraManager");
                target = resolved.Value;
            }
            else if (!resolved.HasValue)
            {
                Log.Write(AppLogLevel.Warning, $"Camera.{fieldName} sig scan FAILED — probing at runtime (0x{target:X})", "CameraManager");
            }
        }

        private static uint? TryResolveCameraOffset(CameraOffsetSig[] sigs, string fieldName, ulong unityBase)
        {
            foreach (var entry in sigs)
            {
                try
                {
                    var sigAddr = Memory.FindSignature(entry.Sig, "UnityPlayer.dll");
                    if (sigAddr == 0)
                        continue;

                    uint offset;

                    if (entry.IsCallSite)
                    {
                        int callRel32 = Memory.ReadValue<int>(sigAddr + (ulong)entry.OffsetPos + 1, false);
                        ulong callTarget = sigAddr + 5 + (ulong)(long)callRel32;

                        if (!callTarget.IsValidVirtualAddress())
                            continue;

                        offset = entry.TargetBodyDispSize switch
                        {
                            1 => Memory.ReadValue<byte>(callTarget + (ulong)entry.TargetBodyDispOffset, false),
                            4 => Memory.ReadValue<uint>(callTarget + (ulong)entry.TargetBodyDispOffset, false),
                            _ => 0,
                        };
                    }
                    else
                    {
                        offset = entry.DispSize switch
                        {
                            1 => Memory.ReadValue<byte>(sigAddr + (ulong)entry.OffsetPos, false),
                            4 => Memory.ReadValue<uint>(sigAddr + (ulong)entry.OffsetPos, false),
                            _ => 0,
                        };
                    }

                    if (offset > 0 && offset < 0x1000)
                        return offset;
                }
                catch
                {
                    // Sig failed, try next
                }
            }

            return null;
        }

        #endregion

        /// <summary>
        /// Locates CameraManager._instance through the TypeInfo static block, scanning the
        /// statics for the manager reference rather than relying on a fixed field offset.
        /// </summary>
        private static ulong FindCameraManagerInstance()
        {
            try
            {
                var gameAssemblyBase = MemoryInterface.Memory.GameAssemblyBase;
                if (!gameAssemblyBase.IsValidVirtualAddress())
                {
                    Log.Write(AppLogLevel.Warning, "GameAssembly.dll not loaded.", "CameraManager");
                    return 0;
                }

                ulong typeInfoTable = Memory.ReadValue<ulong>(
                    gameAssemblyBase + Offsets.Special.TypeInfoTableRva, false);
                if (!typeInfoTable.IsValidVirtualAddress())
                    return 0;

                ulong classPtr = Memory.ReadValue<ulong>(
                    typeInfoTable + (ulong)Offsets.CameraManager.TypeIndex * 8, false);
                if (!classPtr.IsValidVirtualAddress())
                    return 0;

                ulong staticFields = Memory.ReadValue<ulong>(
                    classPtr + Offsets.Il2CppClass.StaticFields, false);
                if (!staticFields.IsValidVirtualAddress())
                    return 0;

                _eftCameraManagerClassPtr = classPtr;

                for (uint off = 0; off < StaticScanLimit; off += 8)
                {
                    if (!Memory.TryReadValue(staticFields + off, out ulong instance))
                        continue;
                    if (!instance.IsValidVirtualAddress())
                        continue;

                    var className = TryClassName(instance);
                    if (className is null)
                        continue;
                    if (!className.StartsWith("CameraManager", StringComparison.Ordinal))
                        continue;

                    return instance;
                }

                return 0;
            }
            catch (Exception ex)
            {
                Log.Write(AppLogLevel.Error, $"FindCameraManagerInstance error: {ex.Message}", "CameraManager");
                return 0;
            }
        }

        private static void MemDMA_GameStopped(object? sender, EventArgs e)
        {
            _eftCameraManagerInstance = default;
            _eftCameraManagerClassPtr = default;
            _allCamerasAddr = default;
            _staticInitDone = false;
            _debugDumpDone = false;
            _offsetProbed = false;
        }

        /// <summary>
        /// Checks if we are actually scoped using the optic's SightComponent zoom level.
        /// </summary>
        private bool CheckIfScoped(LocalPlayer localPlayer)
        {
            try
            {
                if (localPlayer is null)
                    return false;

                if (!OpticCamera.IsValidVirtualAddress())
                    return false;

                var opticsPtr = Memory.ReadPtr(localPlayer.PWA + Offsets.ProceduralWeaponAnimation._optics);
                if (!opticsPtr.IsValidVirtualAddress())
                    return false;

                using var optics = MemList<MemPointer>.Get(opticsPtr);
                if (optics.Count <= 0)
                    return false;

                var pSightComponent = Memory.ReadPtr(optics[0] + Offsets.SightNBone.Mod);
                if (!pSightComponent.IsValidVirtualAddress())
                    return false;

                var sightComponent = Memory.ReadValue<SightComponent>(pSightComponent);

                if (sightComponent.ScopeZoomValue != 0f)
                    return sightComponent.ScopeZoomValue > 1f;

                var zoom = sightComponent.GetZoomLevel();
                return zoom > 1f;
            }
            catch (Exception ex)
            {
                Log.Write(AppLogLevel.Error, $"CheckIfScoped error: {ex.Message}", "CameraManager");
                return false;
            }
        }

        public void OnRealtimeLoop(ScatterReadIndex index, /* Can Be Null */ LocalPlayer localPlayer)
        {
            IsADS = localPlayer?.CheckIfADS() ?? false;
            IsScoped = IsADS && CheckIfScoped(localPlayer!);

            ulong camera = (IsADS && IsScoped && OpticCamera.IsValidVirtualAddress())
                ? OpticCamera
                : FPSCamera;

            if (!camera.IsValidVirtualAddress())
                return;

            ulong vmAddr = camera + UnityOffsets.Camera.ViewMatrix;

            index.AddEntry<Matrix4x4>(0, vmAddr);

            _viewMatrixCallback ??= ViewMatrixCallback;
            index.Callbacks += _viewMatrixCallback;

            if (FPSCamera.IsValidVirtualAddress())
            {
                var fovAddr = FPSCamera + UnityOffsets.Camera.FOV;
                var aspectAddr = FPSCamera + UnityOffsets.Camera.AspectRatio;

                index.AddEntry<float>(1, fovAddr);
                index.AddEntry<float>(2, aspectAddr);

                _fovAspectCallback ??= FovAspectCallback;
                index.Callbacks += _fovAspectCallback;
            }
        }

        private void ViewMatrixCallback(ScatterReadIndex x1)
        {
            ref Matrix4x4 vm = ref x1.GetRef<Matrix4x4>(0);
            if (!Unsafe.IsNullRef(ref vm))
            {
                _viewMatrix.Update(ref vm);
            }
        }

        private static void FovAspectCallback(ScatterReadIndex x2)
        {
            if (x2.TryGetResult<float>(1, out var fov))
            {
                if (fov > 1f && fov < 180f)
                    _fov = fov;
            }

            if (x2.TryGetResult<float>(2, out var aspect))
            {
                if (aspect > 0.1f && aspect < 5f)
                    _aspect = aspect;
            }
        }

        #region SightComponent structures

        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        private readonly ref struct SightComponent
        {
            [FieldOffset((int)Offsets.SightComponent._template)]
            private readonly ulong pSightInterface;

            [FieldOffset((int)Offsets.SightComponent.ScopesSelectedModes)]
            private readonly ulong pScopeSelectedModes;

            [FieldOffset((int)Offsets.SightComponent.SelectedScope)]
            private readonly int SelectedScope;

            [FieldOffset((int)Offsets.SightComponent.ScopeZoomValue)]
            public readonly float ScopeZoomValue;

            public readonly float GetZoomLevel()
            {
                using var zoomArray = SightInterface.Zooms;

                if (SelectedScope >= zoomArray.Count || SelectedScope is < 0 or > 10)
                    return -1.0f;

                using var selectedScopeModes = MemArray<int>.Get(pScopeSelectedModes, false);
                int selectedScopeMode = SelectedScope >= selectedScopeModes.Count ? 0 : selectedScopeModes[SelectedScope];
                ulong zoomAddr = zoomArray[SelectedScope] + MemArray<float>.ArrBaseOffset + (uint)selectedScopeMode * 0x4;

                float zoomLevel = Memory.ReadValue<float>(zoomAddr, false);

                if (zoomLevel.IsNormalOrZero() && zoomLevel is >= 0f and < 100f)
                    return zoomLevel;

                return -1.0f;
            }

            public readonly SightInterface SightInterface =>
                Memory.ReadValue<SightInterface>(pSightInterface);
        }

        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        private readonly ref struct SightInterface
        {
            [FieldOffset((int)Offsets.SightInterface.Zooms)]
            private readonly ulong pZooms;

            public readonly MemArray<ulong> Zooms =>
                MemArray<ulong>.Get(pZooms);
        }

        #endregion
    }
}
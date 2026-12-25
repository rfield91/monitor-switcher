using System;
using System.Runtime.InteropServices;

namespace MonitorSwitcher
{
    /// <summary>Raw declarations for the Windows "Connecting and Configuring Displays" (CCD) API.</summary>
    internal static class DisplayApi
    {
        public const uint QDC_ALL_PATHS = 1;
        public const uint QDC_ONLY_ACTIVE_PATHS = 2;

        public const uint SDC_TOPOLOGY_SUPPLIED = 0x10;
        public const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20;
        public const uint SDC_VALIDATE = 0x40;
        public const uint SDC_APPLY = 0x80;
        public const uint SDC_SAVE_TO_DATABASE = 0x200;
        public const uint SDC_ALLOW_CHANGES = 0x400;
        public const uint SDC_ALLOW_PATH_ORDER_CHANGES = 0x2000;

        public const uint PATH_ACTIVE = 1;
        public const uint MODE_IDX_INVALID = 0xFFFFFFFF;
        public const uint MODE_TYPE_SOURCE = 1;
        public const uint DEVICE_INFO_GET_TARGET_NAME = 2;
        public const uint OUTPUT_TECHNOLOGY_INTERNAL = 0x80000000;

        public const int ERROR_SUCCESS = 0;
        public const int ERROR_ACCESS_DENIED = 5;
        public const int ERROR_INSUFFICIENT_BUFFER = 122;

        [StructLayout(LayoutKind.Sequential)]
        public struct LUID : IEquatable<LUID>
        {
            public uint LowPart;
            public int HighPart;

            public bool Equals(LUID other) { return LowPart == other.LowPart && HighPart == other.HighPart; }
            public override bool Equals(object obj) { return obj is LUID && Equals((LUID)obj); }
            public override int GetHashCode() { return (int)LowPart ^ HighPart; }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PathSource
        {
            public LUID AdapterId;
            public uint Id;
            public uint ModeInfoIdx;
            public uint StatusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PathTarget
        {
            public LUID AdapterId;
            public uint Id;
            public uint ModeInfoIdx;
            public uint OutputTechnology;
            public uint Rotation;
            public uint Scaling;
            public uint RefreshNumerator;
            public uint RefreshDenominator;
            public uint ScanLineOrdering;
            public int TargetAvailable;
            public uint StatusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PathInfo
        {
            public PathSource Source;
            public PathTarget Target;
            public uint Flags;
        }

        /// <summary>
        /// The native struct holds a 48-byte union. The Raw fields cover all of it, so copying a
        /// target mode keeps its data; the Source fields are only meaningful for source modes.
        /// </summary>
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        public struct ModeInfo
        {
            [FieldOffset(0)] public uint InfoType;
            [FieldOffset(4)] public uint Id;
            [FieldOffset(8)] public LUID AdapterId;

            [FieldOffset(16)] public ulong Raw0;
            [FieldOffset(24)] public ulong Raw1;
            [FieldOffset(32)] public ulong Raw2;
            [FieldOffset(40)] public ulong Raw3;
            [FieldOffset(48)] public ulong Raw4;
            [FieldOffset(56)] public ulong Raw5;

            [FieldOffset(16)] public uint SourceWidth;
            [FieldOffset(20)] public uint SourceHeight;
            [FieldOffset(28)] public int SourceX;
            [FieldOffset(32)] public int SourceY;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct TargetDeviceName
        {
            public uint Type;
            public uint Size;
            public LUID AdapterId;
            public uint Id;
            public uint Flags;
            public uint OutputTechnology;
            public ushort EdidManufactureId;
            public ushort EdidProductCodeId;
            public uint ConnectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
        }

        [DllImport("user32.dll")]
        public static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

        [DllImport("user32.dll")]
        public static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
            ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topologyId);

        [DllImport("user32.dll")]
        public static extern int SetDisplayConfig(uint pathCount, [In] PathInfo[] paths,
            uint modeCount, [In] ModeInfo[] modes, uint flags);

        [DllImport("user32.dll")]
        public static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName request);
    }
}

using System.Management;
using System.Runtime.Versioning;

namespace FastMove;

internal static class DriveDetection {
    private const ushort BusTypeUsb = 7;
    private const ushort MediaTypeUnspecified = 0;
    private const ushort MediaTypeHdd = 3;
    private const ushort MediaTypeSsd = 4;

    /// <summary>
    /// Returns true if the given path resides on a USB/removable drive.
    /// Checks DriveInfo.DriveType first (catches USB flash drives), then
    /// falls back to WMI MSFT_PhysicalDisk BusType to detect USB hard drives
    /// and SSDs that report as Fixed.
    /// </summary>
    public static bool IsRemovableDrive(string path) {
        try {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root))
                return false;

            var drive = new DriveInfo(root);
            if (drive.DriveType == DriveType.Removable)
                return true;

            // USB HDDs/SSDs report Fixed — check WMI bus type
            if (drive.DriveType == DriveType.Fixed) {
                var info = GetPhysicalDiskInfo(root);
                return info.HasValue && info.Value.BusType == BusTypeUsb;
            }

            return false;
        } catch {
            return false;
        }
    }

    /// <summary>
    /// Returns true if the path resides on a USB-attached spinning hard drive.
    /// Used to select serial large-file copy strategy (avoids head thrashing).
    /// </summary>
    public static bool IsUsbHdd(string path) {
        try {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root))
                return false;

            var info = GetPhysicalDiskInfo(root);
            if (!info.HasValue || info.Value.BusType != BusTypeUsb)
                return false;

            // MediaType 3 = HDD explicitly.
            // MediaType 0 = Unspecified — many USB enclosures don't report media type;
            // treat as HDD conservatively (USB SSDs typically report MediaType 4).
            return info.Value.MediaType == MediaTypeHdd
                || info.Value.MediaType == MediaTypeUnspecified;
        } catch {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static (ushort BusType, ushort MediaType)? GetPhysicalDiskInfo(string driveRoot) {
        try {
            var letter = driveRoot.TrimEnd('\\');
            int? diskNumber = GetDiskNumberForDrive(letter);
            if (diskNumber == null)
                return null;

            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            var query = new ObjectQuery("SELECT DeviceId, BusType, MediaType FROM MSFT_PhysicalDisk");
            using var searcher = new ManagementObjectSearcher(scope, query);

            foreach (ManagementObject disk in searcher.Get()) {
                var devId = disk["DeviceId"]?.ToString();
                if (devId != null && int.TryParse(devId, out int id) && id == diskNumber) {
                    var busType = disk["BusType"];
                    var mediaType = disk["MediaType"];
                    return (
                        busType != null ? Convert.ToUInt16(busType) : (ushort)0,
                        mediaType != null ? Convert.ToUInt16(mediaType) : (ushort)0
                    );
                }
            }
            return null;
        } catch (Exception ex) {
            Console.Error.WriteLine($"[WARN] WMI MSFT_PhysicalDisk query failed: {ex.Message}");
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static int? GetDiskNumberForDrive(string driveLetter) {
        try {
            using var searcher = new ManagementObjectSearcher(
                $"ASSOCIATORS OF {{Win32_LogicalDisk.DeviceID='{driveLetter}'}} WHERE AssocClass=Win32_LogicalDiskToPartition");
            foreach (ManagementObject partition in searcher.Get()) {
                var diskIndex = partition["DiskIndex"];
                if (diskIndex != null)
                    return Convert.ToInt32(diskIndex);
            }
            return null;
        } catch (Exception ex) {
            Console.Error.WriteLine($"[WARN] WMI disk number query failed for {driveLetter}: {ex.Message}");
            return null;
        }
    }
}

using System.Management;
using System.Runtime.Versioning;

namespace FastMove;

internal static class DriveDetection {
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
            if (drive.DriveType == DriveType.Fixed)
                return IsUsbBusType(root);

            return false;
        } catch {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsUsbBusType(string driveRoot) {
        try {
            var letter = driveRoot.TrimEnd('\\');
            int? diskNumber = GetDiskNumberForDrive(letter);
            if (diskNumber == null)
                return false;

            // Query MSFT_PhysicalDisk in the Storage namespace for BusType
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            var query = new ObjectQuery("SELECT DeviceId, BusType FROM MSFT_PhysicalDisk");
            using var searcher = new ManagementObjectSearcher(scope, query);

            foreach (ManagementObject disk in searcher.Get()) {
                var devId = disk["DeviceId"]?.ToString();
                if (devId != null && int.TryParse(devId, out int id) && id == diskNumber) {
                    // BusType 7 = USB
                    var busType = disk["BusType"];
                    if (busType != null && Convert.ToUInt16(busType) == 7)
                        return true;
                }
            }
            return false;
        } catch {
            return false;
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
        } catch {
            return null;
        }
    }
}

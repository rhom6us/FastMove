using System.Diagnostics;
using System.Text.Json;

namespace FastMove;

internal static class DriveDetection {
    private const ushort BusTypeUsb = 7;
    private const ushort MediaTypeUnspecified = 0;
    private const ushort MediaTypeHdd = 3;

    // PowerShell Get-PhysicalDisk returns BusType/MediaType as string names.
    // Map the known names to their MSFT_PhysicalDisk numeric equivalents.
    private static readonly Dictionary<string, ushort> BusTypeNames = new(StringComparer.OrdinalIgnoreCase) {
        ["Unknown"] = 0, ["SCSI"] = 1, ["ATAPI"] = 2, ["ATA"] = 3,
        ["1394"] = 4, ["SSA"] = 5, ["Fibre Channel"] = 6, ["USB"] = 7,
        ["RAID"] = 8, ["iSCSI"] = 9, ["SAS"] = 10, ["SATA"] = 11,
        ["SD"] = 12, ["MMC"] = 13, ["Virtual"] = 14, ["File Backed Virtual"] = 15,
        ["Storage Spaces"] = 16, ["NVMe"] = 17, ["Microsoft Reserved"] = 18
    };

    private static readonly Dictionary<string, ushort> MediaTypeNames = new(StringComparer.OrdinalIgnoreCase) {
        ["Unspecified"] = 0, ["HDD"] = 3, ["SSD"] = 4, ["SCM"] = 5
    };

    /// <summary>
    /// Returns true if the given path resides on a USB/removable drive.
    /// Checks DriveInfo.DriveType first (catches USB flash drives), then
    /// falls back to WMI via PowerShell to detect USB hard drives and SSDs
    /// that report as Fixed.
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

    /// <summary>
    /// Queries WMI via PowerShell subprocess to get BusType and MediaType
    /// for the physical disk backing the given drive letter. Uses a subprocess
    /// instead of System.Management because the managed WMI library is
    /// incompatible with IL trimming (delegate COM stubs get stripped).
    /// </summary>
    private static (ushort BusType, ushort MediaType)? GetPhysicalDiskInfo(string driveRoot) {
        try {
            var letter = driveRoot.TrimEnd('\\').TrimEnd(':');

            // Single PowerShell command that:
            // 1. Gets the disk number for the drive letter via Get-Partition
            // 2. Gets BusType and MediaType from Get-PhysicalDisk
            // 3. Outputs as JSON for easy parsing
            // BusType/MediaType are serialized as string names ("USB", "HDD", etc.)
            // Uses -EncodedCommand (Base64 UTF-16LE) to avoid quoting/escaping issues.
            var script = $"Get-Partition -DriveLetter '{letter}' -ErrorAction Stop | " +
                         "ForEach-Object { Get-PhysicalDisk -DeviceNumber $_.DiskNumber -ErrorAction Stop } | " +
                         "Select-Object -Property BusType,MediaType | ConvertTo-Json -Compress";
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));

            var psi = new ProcessStartInfo {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encoded}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(5000);

            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
                return null;

            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            var busType = ParseEnumValue(root.GetProperty("BusType"), BusTypeNames);
            var mediaType = ParseEnumValue(root.GetProperty("MediaType"), MediaTypeNames);
            return (busType, mediaType);
        } catch (Exception ex) {
            Console.Error.WriteLine($"[WARN] WMI query failed for {driveRoot}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Parses a JSON value that may be either a numeric ushort or a string enum name.
    /// </summary>
    private static ushort ParseEnumValue(JsonElement element, Dictionary<string, ushort> nameMap) {
        if (element.ValueKind == JsonValueKind.Number)
            return element.GetUInt16();

        var name = element.GetString() ?? "";
        return nameMap.TryGetValue(name, out var value) ? value : (ushort)0;
    }
}

namespace FastMove;

internal static class DriveDetection {
    /// <summary>
    /// Returns true if the given path resides on a USB/removable drive.
    /// Falls back to false on any error (invalid path, network share, etc.).
    /// </summary>
    public static bool IsRemovableDrive(string path) {
        try {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root))
                return false;

            var drive = new DriveInfo(root);
            return drive.DriveType == DriveType.Removable;
        } catch {
            return false;
        }
    }
}

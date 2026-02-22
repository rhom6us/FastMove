namespace FastMove.Tests;

public class DriveDetectionTests {
    [Fact]
    public void LocalDrive_IsNotRemovable() {
        // C:\ is virtually always a fixed drive
        Assert.False(DriveDetection.IsRemovableDrive(@"C:\Windows"));
    }

    [Fact]
    public void InvalidPath_ReturnsFalse() {
        Assert.False(DriveDetection.IsRemovableDrive(@"ZZ:\nonexistent\path"));
    }

    [Fact]
    public void EmptyString_ReturnsFalse() {
        Assert.False(DriveDetection.IsRemovableDrive(string.Empty));
    }

    [Fact]
    public void UncPath_ReturnsFalse() {
        Assert.False(DriveDetection.IsRemovableDrive(@"\\server\share\folder"));
    }

    [Fact]
    public void UsbBusType_DetectedAsRemovable() {
        // E:\ is a USB-attached external HDD that reports DriveType.Fixed
        // but has BusType=USB — should still be detected as removable
        if (!Directory.Exists(@"E:\"))
            return; // skip if E: not present on this machine

        Assert.True(DriveDetection.IsRemovableDrive(@"E:\"));
    }
}

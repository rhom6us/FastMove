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

    [Fact]
    public void UsbHdd_DetectedCorrectly() {
        // E:\ is a USB-attached external HDD (WD 10SPZX, BusType=USB, MediaType=HDD)
        if (!Directory.Exists(@"E:\"))
            return; // skip if E: not present on this machine

        Assert.True(DriveDetection.IsUsbHdd(@"E:\"));
    }

    [Fact]
    public void LocalDrive_IsNotUsbHdd() {
        Assert.False(DriveDetection.IsUsbHdd(@"C:\Windows"));
    }

    [Fact]
    public void InvalidPath_IsNotUsbHdd() {
        Assert.False(DriveDetection.IsUsbHdd(@"ZZ:\nonexistent"));
    }

    [Fact]
    public void EmptyString_IsNotUsbHdd() {
        Assert.False(DriveDetection.IsUsbHdd(string.Empty));
    }
}

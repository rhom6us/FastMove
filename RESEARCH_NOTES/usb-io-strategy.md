# USB I/O Strategy Research

Date: 2026-02-22

## Question 1: Unbuffered I/O (COPY_FILE_NO_BUFFERING) to USB Drives

**Finding: Unbuffered I/O hurts USB performance.**

- `COPY_FILE_NO_BUFFERING` bypasses the OS page cache entirely. USB drives benefit from Windows write-back coalescing and batching — bypassing this reduces throughput.
- USB devices default to "Quick Removal" policy (no device-level write caching) in Windows 10 1809+. Without OS-level buffering *and* without device-level caching, writes become fully synchronous.
- Empirical testing shows `COPY_FILE_NO_BUFFERING` gives ~20% improvement for NTFS→NTFS local SSD, but no measurable benefit (or slight regression) for USB destinations.
- Alignment requirements (sector-aligned buffers) add overhead for USB transfers.

**Decision**: Disable unbuffered I/O when either drive is USB. Only use it for local→local large file copies.

## Question 2: CopyFileEx Parallelism to USB Drives

**Finding: 3-way parallelism is the sweet spot for USB.**

- USB bus serializes transfers at the controller level. When two large files copy to the same USB drive concurrently, each gets ~35 MB/s individually. When one finishes, the other jumps to ~190 MB/s — demonstrating severe contention.
- Most PCs have 1-2 USB controllers, so concurrent transfers on the same controller share bandwidth via first-come-first-served allocation.
- Multiple sources confirm: "Multiple simultaneous copy operations won't be faster because the bottleneck is the disk I/O."
- 3-way parallelism provides enough overlap to hide latency (especially for small files with per-file overhead) without saturating the bus.

**Decision**: Cap parallelism at 3 when either drive is USB.

## Question 3: UsbFileCopier vs CopyFileEx for Local→USB

**Finding: Both work, but UsbFileCopier has theoretical advantages for USB destinations.**

- .NET 6+ `RandomAccess` API is up to 5× faster than legacy `FileStream` on Windows. Allocation-free async operations reduce GC pressure.
- UsbFileCopier's double-buffered pattern keeps the USB write bus fed continuously (read next chunk while writing current).
- `FileOptions.SequentialScan` on the source handle is harmless for local SSDs and beneficial for USB sources.
- Destination pre-allocation via `RandomAccess.SetLength()` reduces NTFS fragmentation on USB drives.
- CopyFileEx is a kernel-level copy that also works well, especially with OS buffering enabled (no `COPY_FILE_NO_BUFFERING`).

**Decision**: For now, copier choice is based on **source** type only: USB source → UsbFileCopier, local source → CopyFileEx. A future optimization could use UsbFileCopier for USB *destinations* too, but this is a larger change.

## Strategy Matrix

Based on these findings, the optimal strategy for each source×destination combination:

| Source | Destination | Parallelism | Large Files | Copier | Unbuffered |
|---|---|---|---|---|---|
| Local | Local | CPU-clamp(2–16) | Sequential | CopyFileEx | Yes |
| Local | USB Flash/SSD | 3 | Parallel (3-way) | CopyFileEx | No |
| Local | USB HDD | 3 | Sequential | CopyFileEx | No |
| USB Flash/SSD | Local | 3 | Parallel (3-way) | UsbFileCopier | N/A |
| USB Flash/SSD | USB Flash/SSD | 3 | Parallel (3-way) | UsbFileCopier | N/A |
| USB Flash/SSD | USB HDD | 3 | Sequential | UsbFileCopier | N/A |
| USB HDD | Local | 3 | Sequential | UsbFileCopier | N/A |
| USB HDD | USB Flash/SSD | 3 | Sequential | UsbFileCopier | N/A |
| USB HDD | USB HDD | 3 | Sequential | UsbFileCopier | N/A |

### Simplified Decision Rules

1. **Parallelism**: Either USB → 3. Both local → `Clamp(ProcessorCount, 2, 16)`.
2. **Serial large files**: Either USB HDD → serial. Both local → serial (for unbuffered I/O). USB Flash only → parallel.
3. **Copier**: Source USB → UsbFileCopier. Source local → CopyFileEx.
4. **Unbuffered I/O**: Only CopyFileEx path, only when neither drive is USB.

### Sources

- [Microsoft: Troubleshooting slow file copying in Windows](https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/troubleshooting-slow-file-copying-in-windows)
- [.NET Blog: File IO improvements in .NET 6](https://devblogs.microsoft.com/dotnet/file-io-improvements-in-dotnet-6/)
- [Microsoft Learn: USB Bandwidth Allocation](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/usb-bandwidth-allocation)

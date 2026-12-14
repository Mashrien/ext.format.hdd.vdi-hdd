using MnxDisk;
using MnxDisk.Fat;

namespace DiskPlugin;

internal static class DiskFormat {
    internal static readonly PluginFormat Description = new PluginFormat(
        "hdd.vdi-hdd", "VDI / Parallels FAT filesystems", MnxPluginRelease.Version, "3.1.0", "3.1.999.65535",
        [".vdi", ".hdd"],
        [new PluginFormatVersion("1.1", "7F10DABE", NativeExports.AllActions, MagicFlags.ExplicitRange, 64, 4),
         new PluginFormatVersion("2.0", "576974686F7574467265655370616365", NativeExports.AllActions),
         new PluginFormatVersion("2.1", "576974686F7546726553706163457874", NativeExports.AllActions)], "1.1");
    internal static string VersionFor(Stream disk) => disk is VdiDisk ? "1.1" : "2.0";
    internal static Stream Open(Stream container, bool writable, Action check) {
        if (container is not FileStream file) { throw new NotSupportedException("The disk container requires a regular file stream."); }
        check();
        Span<byte> magic = stackalloc byte[4];
        file.Position = 64; file.ReadExactly(magic); file.Position = 0;
        return magic.SequenceEqual(new byte[] { 0x7f, 0x10, 0xda, 0xbe }) ? new VdiDisk(file.Name, writable, check, file) : new ParallelsDisk(file.Name, writable, check, file);
        }
    internal static void Create(Stream container, string path, Action check) {
        const long capacity = 128L * 1024 * 1024;
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".vdi") { VdiDisk.Create(container, capacity); }
        else if (extension == ".hdd") { ParallelsDisk.Create(container, capacity); }
        else { throw new NotSupportedException("Create requires .vdi or .hdd."); }
        using Stream disk = Open(container, true, check);
        FatVolume.Format(disk, 0, disk.Length, check, "MNX DISK", 16);
        }
    }

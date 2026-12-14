using System.Text;

namespace MnxDisk;

/// <summary>VirtualBox VDI 1.1 fixed and dynamically allocated disks.</summary>
internal sealed class VdiDisk : DiskStream {
    private readonly long _tableOffset;
    private readonly long _dataOffset;
    private readonly uint _blockSize;
    private readonly uint _extra;
    private readonly uint[] _map;
    private uint _allocated;
    private bool _changed;
    internal VdiDisk(string path, bool writable, Action check, FileStream? image = null) : base(path, writable, check, image) {
        try {
            byte[] header = ReadPhysical(0, 512);
            if (U32(header, 64) != 0xbeda107f || U32(header, 68) != 0x00010001 || U32(header, 72) < 384) {
                throw new NotSupportedException("Expected a VDI 1.1 header.");
                }
            if (U32(header, 72) > 440 || U32(header, 80) != 0 || U32(header, 360) != 512 ||
                new Guid(header.AsSpan(424, 16)) != Guid.Empty || new Guid(header.AsSpan(440, 16)) != Guid.Empty) {
                throw new NotSupportedException("VDI requires standard sectors/flags and no parent/snapshot linkage.");
                }
            uint type = U32(header, 76);
            if (type != 1 && type != 2) { throw new NotSupportedException("VDI undo/differencing snapshots require their parent chain and are not supported."); }
            _tableOffset = U32(header, 340); _dataOffset = U32(header, 344);
            Capacity = checked((long)U64(header, 368)); _blockSize = U32(header, 376); _extra = U32(header, 380);
            uint blocks = U32(header, 384); _allocated = U32(header, 388); DiskId = new Guid(header.AsSpan(392, 16));
            if (!PowerOfTwo(_blockSize) || _blockSize < 512 || _blockSize > 256 * 1024 * 1024 || _extra > 65536 ||
                Capacity < 512 || Capacity > 64L * 1024 * 1024 * 1024 * 1024 || Capacity % 512 != 0 || blocks != (Capacity + _blockSize - 1) / _blockSize ||
                blocks > 16 * 1024 * 1024 || _allocated > blocks || _tableOffset < 512 || _dataOffset < _tableOffset + blocks * 4L) {
                throw new InvalidDataException("Invalid VDI block geometry.");
                }
            byte[] table = ReadPhysical(_tableOffset, checked((int)blocks * 4)); _map = new uint[blocks];
            HashSet<uint> used = new HashSet<uint>();
            for (int index = 0; index < _map.Length; index++) {
                check();
                uint block = U32(table, index * 4); _map[index] = block;
                if (block < 0xfffffffe && (block >= _allocated || !used.Add(block) ||
                    _dataOffset + ((long)block + 1) * (_blockSize + _extra) > Image.Length)) {
                    throw new InvalidDataException("Invalid or overlapping VDI allocation.");
                    }
                }
            if (used.Count != _allocated || type == 2 && _allocated != blocks ||
                Image.Length != _dataOffset + _allocated * ((long)_blockSize + _extra)) {
                throw new InvalidDataException("VDI allocation count/physical length is inconsistent or has unsupported trailing data.");
                }
            }
        catch { base.Dispose(true); throw; }
        }
    protected override void ReadVirtual(long offset, Span<byte> destination) {
        while (!destination.IsEmpty) {
            Check(); int block = (int)(offset / _blockSize); int within = (int)(offset % _blockSize);
            int count = Math.Min(destination.Length, (int)_blockSize - within); uint physical = _map[block];
            if (physical < 0xfffffffe) { ReadPhysical(_dataOffset + physical * ((long)_blockSize + _extra) + _extra + within, destination.Slice(0, count)); }
            else { destination.Slice(0, count).Clear(); }
            offset += count; destination = destination.Slice(count);
            }
        }
    protected override void WriteVirtual(long offset, ReadOnlySpan<byte> source) {
        if (!_changed) {
            byte[] modified = Guid.NewGuid().ToByteArray(); WritePhysical(408, modified); _changed = true;
            }
        while (!source.IsEmpty) {
            Check(); int block = (int)(offset / _blockSize); int within = (int)(offset % _blockSize);
            int count = Math.Min(source.Length, (int)_blockSize - within);
            if (_map[block] >= 0xfffffffe) {
                uint physical = _allocated++;
                long end = checked(_dataOffset + _allocated * ((long)_blockSize + _extra));
                Image.SetLength(end);
                byte[] zeros = new byte[65536];
                long start = _dataOffset + physical * ((long)_blockSize + _extra);
                for (long cursor = start; cursor < end; cursor += zeros.Length) {
                    WritePhysical(cursor, zeros.AsSpan(0, (int)Math.Min(zeros.Length, end - cursor)));
                    }
                byte[] entry = new byte[4]; Put32(entry, 0, physical); WritePhysical(_tableOffset + block * 4L, entry);
                Put32(entry, 0, _allocated); WritePhysical(388, entry); _map[block] = physical;
                }
            WritePhysical(_dataOffset + _map[block] * ((long)_blockSize + _extra) + _extra + within, source.Slice(0, count));
            offset += count; source = source.Slice(count);
            }
        }
    internal static void Create(Stream output, long capacity) {
        const uint blockSize = 1024 * 1024;
        if (capacity < blockSize || capacity % 512 != 0) { throw new ArgumentOutOfRangeException(nameof(capacity)); }
        uint blocks = checked((uint)((capacity + blockSize - 1) / blockSize));
        if (blocks > 16 * 1024 * 1024) { throw new NotSupportedException("VDI allocation map exceeds its limit."); }
        uint dataOffset = checked((uint)Align(512 + blocks * 4L, blockSize));
        byte[] header = new byte[512]; Encoding.ASCII.GetBytes("<<< MNX Virtual Disk Image >>>\n").CopyTo(header, 0);
        Put32(header, 64, 0xbeda107f); Put32(header, 68, 0x00010001); Put32(header, 72, 400); Put32(header, 76, 1);
        Put32(header, 340, 512); Put32(header, 344, dataOffset); Put32(header, 360, 512);
        Put64(header, 368, (ulong)capacity); Put32(header, 376, blockSize); Put32(header, 384, blocks);
        Guid.NewGuid().TryWriteBytes(header.AsSpan(392, 16)); Guid.NewGuid().TryWriteBytes(header.AsSpan(408, 16));
        output.SetLength(dataOffset); output.Write(header);
        byte[] table = new byte[checked((int)blocks * 4)]; table.AsSpan().Fill(255); output.Write(table);
        }
    }

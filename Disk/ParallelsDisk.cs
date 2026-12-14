namespace MnxDisk;

/// <summary>Standalone Parallels expanding HDD images, classic and extended BAT units.</summary>
internal sealed class ParallelsDisk : DiskStream {
    private readonly uint _blockSize;
    private readonly long _unit;
    private readonly uint[] _map;
    internal ParallelsDisk(string path, bool writable, Action check, FileStream? image = null) : base(path, writable, check, image) {
        try {
            byte[] header = ReadPhysical(0, 64);
            bool classic = header.AsSpan(0, 16).SequenceEqual("WithoutFreeSpace"u8);
            bool extended = header.AsSpan(0, 16).SequenceEqual("WithouFreSpacExt"u8);
            if ((!classic && !extended) || U32(header, 16) != 2) { throw new NotSupportedException("Unsupported Parallels HDD header."); }
            uint sectorsPerBlock = U32(header, 28); uint blocks = U32(header, 32);
            _blockSize = checked(sectorsPerBlock * 512); _unit = classic ? 512 : _blockSize;
            Capacity = checked((long)U64(header, 36) * 512);
            if (U32(header, 44) != 0 || U64(header, 56) != 0 || U32(header, 52) != 0) {
                throw new NotSupportedException("An active, extended-metadata or snapshot Parallels HDD is not supported.");
                }
            if (!PowerOfTwo(_blockSize) || _blockSize < 512 || _blockSize > 256 * 1024 * 1024 ||
                Capacity < 512 || Capacity > 64L * 1024 * 1024 * 1024 * 1024 || blocks != (Capacity + _blockSize - 1) / _blockSize || blocks > 16 * 1024 * 1024) {
                throw new InvalidDataException("Invalid Parallels block geometry.");
                }
            byte[] table = ReadPhysical(64, checked((int)blocks * 4)); _map = new uint[blocks];
            long dataStart = U32(header, 48) * 512L;
            if (dataStart == 0 && classic) { dataStart = Align(64 + table.Length, 512); }
            if (dataStart < 64 + table.Length || dataStart > Image.Length) { throw new InvalidDataException("Invalid Parallels data start."); }
            List<(long Start, long End)> used = new List<(long, long)>();
            for (int index = 0; index < _map.Length; index++) {
                check();
                uint value = U32(table, index * 4); _map[index] = value;
                if (value != 0 && (value * _unit < dataStart || value * _unit > Image.Length - _blockSize)) {
                    throw new InvalidDataException("Invalid or overlapping Parallels allocation.");
                    }
                if (value != 0) { used.Add((value * _unit, value * _unit + _blockSize)); }
                }
            used.Sort((left, right) => left.Start.CompareTo(right.Start));
            for (int index = 1; index < used.Count; index++) {
                if (used[index].Start < used[index - 1].End) { throw new InvalidDataException("Overlapping Parallels payload blocks."); }
                }
            }
        catch { base.Dispose(true); throw; }
        }
    protected override void ReadVirtual(long offset, Span<byte> destination) {
        while (!destination.IsEmpty) {
            Check(); int block = (int)(offset / _blockSize); int within = (int)(offset % _blockSize);
            int count = Math.Min(destination.Length, (int)_blockSize - within);
            if (_map[block] != 0) { ReadPhysical(_map[block] * _unit + within, destination.Slice(0, count)); }
            else { destination.Slice(0, count).Clear(); }
            offset += count; destination = destination.Slice(count);
            }
        }
    protected override void WriteVirtual(long offset, ReadOnlySpan<byte> source) {
        while (!source.IsEmpty) {
            Check(); int block = (int)(offset / _blockSize); int within = (int)(offset % _blockSize);
            int count = Math.Min(source.Length, (int)_blockSize - within);
            if (_map[block] == 0) {
                long physical = Align(Image.Length, _blockSize); Image.SetLength(checked(physical + _blockSize));
                _map[block] = checked((uint)(physical / _unit));
                byte[] entry = new byte[4]; Put32(entry, 0, _map[block]); WritePhysical(64 + block * 4L, entry);
                }
            WritePhysical(_map[block] * _unit + within, source.Slice(0, count));
            offset += count; source = source.Slice(count);
            }
        }
    internal static void Create(Stream output, long capacity) {
        const uint blockSize = 1024 * 1024;
        if (capacity < blockSize || capacity % 512 != 0) { throw new ArgumentOutOfRangeException(nameof(capacity)); }
        uint blocks = checked((uint)((capacity + blockSize - 1) / blockSize));
        if (blocks > 16 * 1024 * 1024) { throw new NotSupportedException("Parallels allocation table exceeds its limit."); }
        long start = Align(64 + blocks * 4L, blockSize);
        byte[] header = new byte[64]; "WithouFreSpacExt"u8.CopyTo(header);
        Put32(header, 16, 2); Put32(header, 20, 16); Put32(header, 24, checked((uint)Math.Min(uint.MaxValue, capacity / (512 * 16 * 32))));
        Put32(header, 28, blockSize / 512); Put32(header, 32, blocks); Put64(header, 36, (ulong)(capacity / 512));
        Put32(header, 48, checked((uint)(start / 512)));
        output.SetLength(start); output.Write(header);
        }
    }

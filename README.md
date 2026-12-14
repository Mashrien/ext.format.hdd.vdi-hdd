# VDI / Parallels FAT filesystem provider

Independent native MNX archive provider `ext.format.hdd.vdi-hdd`, release
**1.1.0.build**, hosts **3.1.0–3.1.999.65535**, ABI 1. `PluginBuild.targets`
reserves a monotonically increasing build number and `MnxPluginRelease.cs`
reports that same four-part assembly version in the descriptor.

The provider exposes actual FAT12/16/32 files and directories inside VirtualBox
VDI and standalone Parallels HDD images. Operations are open/browse, bounded
in-memory read, seekable entry streams, extract, create, add, replace, and
recursive delete. The runtime uses internal C# container/FAT code and the BCL;
there are no external processes, mounts, temporary preview extractions, or
opaque partition placeholder entries.

## Editable container profiles

- **VDI 1.1 fixed and dynamic**, standard 512-byte sectors, no image flags,
  and no parent/snapshot UUID links. Block sizes are powers of two between
  512 bytes and 256 MiB; per-block extra data up to 64 KiB is preserved.
  Unallocated/zero map entries read as zero. Existing data blocks are updated
  in the staged container; new blocks are zero initialized and assigned map
  entries with the allocated count and modification UUID updated.
- **Parallels standalone classic and extended expanding HDD**, format version
  2. Classic BAT entries use 512-byte units, extended entries use block units.
  Geometry, BAT/data start and nonoverlapping block ranges are validated.
  New blocks are appended and their BAT entries updated.

Both formats are bounded to 64 TiB virtual capacity and 16,777,216 map entries;
filesystem limits can be smaller. Invalid/overlapping allocations, truncated
blocks, unsupported flags and active/snapshot/extension metadata are rejected.
VDI requires every declared allocated block to have one map reference and the
physical file to end after the declared allocated blocks; trailing or orphaned
allocation profiles are rejected instead of overwritten. Undo/differencing VDI
snapshots, Parallels snapshot chains/XML bundles, bitmap extensions, encryption,
resizing and compaction are not implemented. `.hdd` here means a standalone
image file, not a macOS bundle directory. Existing container versions and
unaffected metadata are preserved by edits.

## Filesystems and safe writes

The [FAT core](Fat/README.md) implements FAT12/16/32, VFAT long names,
case-insensitive lookup, bounded seekable file reads, allocation and directory
editing. Unpartitioned volumes list files directly. FAT volumes inside MBR,
extended-MBR and GPT disks appear under `partitionN`. Other partitions remain
intact but are not browsed; a disk without a supported FAT filesystem is
rejected. NTFS, exFAT, FATX and filesystem repair are not implemented.

Edits copy the existing physical container into a private stage beside it,
modify the chosen FAT volume and container allocations, validate the resulting
catalogue, then atomically replace the original. Cancellation, source errors,
unsupported metadata and lack of free space leave the original in place.
Geometry, partition tables, boot sectors, unmodified file contents and unrelated
metadata are preserved. The stage needs room for the container plus added
blocks; full FAT volumes are not automatically resized.

New `.vdi` images are dynamic VDI 1.1. New `.hdd` images are extended Parallels
version 2. Both contain an unpartitioned **128 MiB FAT16** data volume with
1 MiB allocation blocks and no bootloader. ABI 1 has no disk-capacity selector.

FAT limits are 4,194,304 clusters, 32 MiB FAT table, 16 MiB per directory,
250,000 entries, 128 levels, 4,096 path characters, 255 characters per name,
and 32-bit file sizes. Invalid geometry, mirror disagreements, cross-links,
cyclic chains and unsafe/colliding names are rejected. Legacy names use CP437;
new names have VFAT Unicode records and unique ASCII aliases. GPT discovery
uses 512-byte sectors, checks primary header/table CRC, and preserves backup
metadata. FAT32 free-space hints become unknown after edits. See the core
README for the exact API, limits and timestamp behavior.

## Build and verification

```sh
./build.sh
python3 tests/smoke.py
```

Linux output:
`../MNX_Builds/ext.format.hdd.vdi-hdd/linux-x64/ext.format.hdd.vdi-hdd.mnxp`.
An optional first argument overrides the build output directory. Only the
`.mnxp` is distributed; normal system runtime libraries are required but no
separate .NET runtime or filesystem/container codec is deployed.

Windows x64 builds use `./build.ps1` in a Windows .NET 10 NativeAOT environment.
The native target follows the explicit x86-64-v3/AVX2 baseline and `.mnxp`
naming of sibling providers. Windows compilation/runtime are unverified.

One consolidated native smoke passed file create/open/add/replace/read,
range reads, extraction, recursive removal and failed-edit original preservation.
Both authored formats were converted by qemu-img, and mtools read exact edited
payload bytes. Checks use only temporary regular files. Existing fixed VDI and
classic Parallels profiles were reviewed in code but not exhaustively tested.
The final rebuild also reports the appropriate per-container archive version.

The native request/read/entry-stream exports reuse the MNX ABI infrastructure.
The host and plugin release ranges are validated in both directions before
operations; current-call cancellation is checked during I/O/allocation. Entry
handles keep their disk session alive until closed. Checked-in C headers
specify the same contract.

Primary implementation references:
[QEMU VDI format structures](https://github.com/qemu/qemu/blob/master/block/vdi.c),
[QEMU Parallels format structures](https://github.com/qemu/qemu/blob/master/block/parallels.c).
License: GPL-3.0-only, matching reused MNX archive/staging infrastructure.

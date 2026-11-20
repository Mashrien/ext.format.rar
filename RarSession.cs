using System.Buffers;
using SharpCompress.Archives;
using SharpCompress.Archives.Rar;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace Mash.GUI.MNXArchiver.Plugins.Rar;

internal sealed class RarSession : IDisposable {
    private const int BufferSize = 256 * 1024;
    private readonly FileInfo[] _volumes;
    private readonly RarArchive _archive;
    private readonly RarCancellation _cancellation;
    private readonly Dictionary<string, IArchiveEntry> _files = new Dictionary<string, IArchiveEntry>(StringComparer.Ordinal);

    internal RarSession(PluginRequest request, RarCancellation cancellation) {
        _cancellation = cancellation;
        string path = RarPaths.AbsoluteFile(request.ArchivePath);
        RarPaths.CheckFile(path);
        _volumes = RarVolumes.Discover(path, cancellation);
        CheckMagic(_volumes[0].FullName);
        _archive = RarArchive.Open(_volumes, new ReaderOptions { Password = request.Password });
        try {
            foreach (IArchiveEntry entry in _archive.Entries) {
                cancellation.Check();
                if (!IsFile(entry)) {
                    continue;
                    }
                string key = RarPaths.Entry(entry.Key);
                if (entry.Size < 0 || _files.Count >= PluginProtocol.MaxEntries) {
                    throw new InvalidDataException("The RAR entry count or size is invalid.");
                    }
                if (!_files.TryAdd(key, entry)) {
                    throw new InvalidDataException("The RAR archive contains duplicate entry paths: " + key);
                    }
                }
            }
        catch {
            _archive.Dispose();
            throw;
            }
        }

    private static void CheckMagic(string path) {
        using FileStream archive = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[8];
        int bytes = archive.ReadAtLeast(magic, 8, false);
        if (bytes >= 7 && magic[..7].SequenceEqual("Rar!\x1a\x07\x00"u8)) {
            return;
            }
        if (bytes == 8 && magic.SequenceEqual("Rar!\x1a\x07\x01\x00"u8)) {
            return;
            }
        throw new InvalidDataException("The first volume has an unsupported RAR signature.");
        }

    private static bool IsFile(IEntry entry) {
        return !entry.IsDirectory && entry.LinkTarget is null;
        }

    internal PluginEntry[] List() {
        PluginEntry[] entries = new PluginEntry[_files.Count];
        int index = 0;
        foreach ((string path, IArchiveEntry entry) in _files) {
            _cancellation.Check();
            entries[index++] = new PluginEntry(path, entry.Size);
            }
        return entries;
        }

    internal void Extract(PluginRequest request) {
        PluginOutput[] outputs = request.Outputs ?? [];
        Dictionary<string, string> pending = new Dictionary<string, string>(StringComparer.Ordinal);
        HashSet<string> destinations = new HashSet<string>(RarPaths.DiskComparer);
        foreach (PluginOutput output in outputs) {
            _cancellation.Check();
            string entry = RarPaths.Entry(output.EntryPath);
            string destination = RarPaths.AbsoluteFile(output.Destination);
            if (!_files.ContainsKey(entry) || !pending.TryAdd(entry, destination) || !destinations.Add(destination)) {
                throw new InvalidDataException("A RAR extraction entry or destination is missing or duplicated.");
                }
            if (_volumes.Any(volume => RarPaths.DiskComparer.Equals(volume.FullName, destination))) {
                throw new IOException("Extraction cannot overwrite a RAR volume.");
                }
            RarPaths.CheckOutput(destination, request.Overwrite);
            }
        if (_archive.IsSolid && pending.Count > 0) {
            ExtractSolid(pending, request.Overwrite);
            return;
            }
        foreach ((string entry, string destination) in pending) {
            _cancellation.Check();
            IArchiveEntry file = _files[entry];
            using Stream input = file.OpenEntryStream();
            WriteEntry(input, file.Size, destination, request.Overwrite);
            }
        }

    private void ExtractSolid(Dictionary<string, string> pending, bool overwrite) {
        // Solid compression shares a dictionary, so earlier entries must be decoded too.
        using IReader reader = _archive.ExtractAllEntries();
        while (pending.Count != 0 && reader.MoveToNextEntry()) {
            _cancellation.Check();
            IEntry entry = reader.Entry;
            if (entry.IsDirectory) {
                continue;
                }
            using Stream input = reader.OpenEntryStream();
            if (IsFile(entry) && pending.Remove(RarPaths.Entry(entry.Key), out string? destination)) {
                WriteEntry(input, entry.Size, destination, overwrite);
                }
            else {
                Copy(input, Stream.Null, entry.Size, complete: true);
                }
            }
        if (pending.Count != 0) {
            throw new EndOfStreamException("A selected entry was missing from the solid RAR archive.");
            }
        }

    internal void Read(PluginRequest request, Stream output, int length) {
        string key = RarPaths.Entry(request.EntryPath);
        if (!_files.TryGetValue(key, out IArchiveEntry? file) || file.Size != request.EntrySize || length > file.Size) {
            throw new IOException("The RAR entry or its size changed. Reopen the archive.");
            }
        if (length == 0) {
            return;
            }
        if (!_archive.IsSolid) {
            using Stream input = file.OpenEntryStream();
            Copy(input, output, length, complete: length == file.Size);
            return;
            }
        using IReader reader = _archive.ExtractAllEntries();
        while (reader.MoveToNextEntry()) {
            _cancellation.Check();
            IEntry entry = reader.Entry;
            if (entry.IsDirectory) {
                continue;
                }
            using Stream input = reader.OpenEntryStream();
            if (IsFile(entry) && RarPaths.Entry(entry.Key) == key) {
                Copy(input, output, length, complete: length == file.Size);
                return;
                }
            Copy(input, Stream.Null, entry.Size, complete: true);
            }
        throw new EndOfStreamException("The requested RAR preview entry is missing.");
        }

    private void WriteEntry(Stream input, long size, string destination, bool overwrite) {
        string parent = Path.GetDirectoryName(destination)!;
        RarPaths.CheckOutput(destination, overwrite);
        Directory.CreateDirectory(parent);
        RarPaths.CheckOutput(destination, overwrite);
        string stage = Path.Combine(parent, $".mnx-rar-{Guid.NewGuid():N}.tmp");
        // Publish only a complete entry; cancellation and decode failures remove the stage.
        bool created = false;
        try {
            using (FileStream output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                created = true;
                Copy(input, output, size, complete: true);
                }
            _cancellation.Check();
            RarPaths.CheckOutput(destination, overwrite);
            File.Move(stage, destination, overwrite);
            created = false;
            }
        finally {
            if (created) {
                File.Delete(stage);
                }
            }
        }

    private void Copy(Stream input, Stream output, long length, bool complete) {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try {
            long remaining = length;
            while (remaining > 0) {
                _cancellation.Check();
                int count = input.Read(buffer.AsSpan(0, (int)Math.Min(remaining, BufferSize)));
                if (count == 0) {
                    throw new EndOfStreamException("The RAR entry ended before its indexed size.");
                    }
                output.Write(buffer.AsSpan(0, count));
                remaining -= count;
                }
            if (complete && input.ReadByte() != -1) {
                throw new InvalidDataException("The RAR entry exceeds its indexed size.");
                }
            _cancellation.Check();
            }
        finally {
            ArrayPool<byte>.Shared.Return(buffer);
            }
        }

    public void Dispose() {
        _archive.Dispose();
        }
    }

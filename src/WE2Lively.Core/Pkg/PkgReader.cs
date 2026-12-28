using System.Text;

namespace WE2Lively.Core.Pkg;

public sealed record PkgEntry(string Path, int Offset, int Length, byte[] Data);

/// <summary>
/// Reads Wallpaper Engine <c>PKGVxxxx</c> scene archive files.
/// </summary>
public static class PkgReader
{
    public static IReadOnlyList<PkgEntry> Read(Stream stream)
    {
        using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        string magic = ReadLengthPrefixedString(br);
        if (!magic.StartsWith("PKGV", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unsupported PKG header '{magic}'. Expected PKGVxxxx.");
        }

        int count = br.ReadInt32();
        if (count < 0 || count > 200_000)
        {
            throw new InvalidDataException($"Invalid PKG entry count: {count}.");
        }

        var toc = new List<(string Name, int Offset, int Length)>(count);
        for (int i = 0; i < count; i++)
        {
            string name = ReadLengthPrefixedString(br).Replace('\\', '/').TrimStart('/');
            int offset = br.ReadInt32();
            int length = br.ReadInt32();
            if (offset < 0 || length < 0)
                throw new InvalidDataException($"Corrupt PKG entry '{name}' (offset={offset}, length={length}).");
            toc.Add((name, offset, length));
        }

        long dataStart = stream.Position;
        var entries = new List<PkgEntry>(count);
        foreach (var (name, offset, length) in toc)
        {
            stream.Position = dataStart + offset;
            byte[] data = br.ReadBytes(length);
            if (data.Length != length)
                throw new EndOfStreamException($"Unexpected EOF reading PKG entry '{name}'.");
            entries.Add(new PkgEntry(name, offset, length, data));
        }

        return entries;
    }

    public static IReadOnlyList<PkgEntry> ReadFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Read(fs);
    }

    private static string ReadLengthPrefixedString(BinaryReader br)
    {
        int len = br.ReadInt32();
        if (len < 0 || len > 4096)
            throw new InvalidDataException($"Invalid PKG string length: {len}.");
        byte[] bytes = br.ReadBytes(len);
        return Encoding.UTF8.GetString(bytes);
    }
}

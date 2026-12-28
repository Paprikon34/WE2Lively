using System.Text;
using WE2Lively.Core.Pkg;
using Xunit;

namespace WE2Lively.Tests;

public class PkgAndTexTests
{
    [Fact]
    public void PkgReader_ParsesValidPkgArchive()
    {
        byte[] payloadA = Encoding.UTF8.GetBytes("{\"hello\":1}");
        byte[] payloadB = [1, 2, 3, 4, 5];

        byte[] pkgBytes = BuildPkg(("scene.json", payloadA), ("data/bin.dat", payloadB));
        using var ms = new MemoryStream(pkgBytes);
        var entries = PkgReader.Read(ms);

        Assert.Equal(2, entries.Count);
        Assert.Equal("scene.json", entries[0].Path);
        Assert.Equal(payloadA, entries[0].Data);
        Assert.Equal("data/bin.dat", entries[1].Path);
        Assert.Equal(payloadB, entries[1].Data);
    }

    [Fact]
    public void TexDecoder_DecodesRawRgba8888AndR8ToValidPng()
    {
        byte[] rgba =
        [
            255, 0, 0, 255,
            0, 255, 0, 255,
            0, 0, 255, 255,
            255, 255, 255, 255
        ];
        byte[] texRgba = BuildTex(format: 0, width: 2, height: 2, imageFormat: -1, isMp4: 0, isLz4: 0, uncompSize: rgba.Length, payload: rgba);
        var decoded = TexDecoder.Decode(texRgba);
        Assert.Equal(DecodedTextureKind.Png, decoded.Kind);
        Assert.Equal(2, decoded.Width);
        Assert.Equal(2, decoded.Height);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], decoded.Bytes[..4]);

        byte[] r8 = [10, 20, 30, 40];
        byte[] texR8 = BuildTex(format: 9, width: 2, height: 2, imageFormat: -1, isMp4: 0, isLz4: 0, uncompSize: r8.Length, payload: r8);
        var decodedR8 = TexDecoder.Decode(texR8);
        Assert.Equal(DecodedTextureKind.Png, decodedR8.Kind);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], decodedR8.Bytes[..4]);
    }

    [Fact]
    public void TexDecoder_DecodesDxt1AndDxt5AndMp4()
    {
        // Single 4x4 DXT1 block (8 bytes): c0=0xF800 (red), c1=0x001F (blue), indices=0
        byte[] dxt1 = [0x00, 0xF8, 0x1F, 0x00, 0, 0, 0, 0];
        byte[] texDxt1 = BuildTex(format: 7, width: 4, height: 4, imageFormat: -1, isMp4: 0, isLz4: 0, uncompSize: dxt1.Length, payload: dxt1);
        var res1 = TexDecoder.Decode(texDxt1);
        Assert.Equal(DecodedTextureKind.Png, res1.Kind);
        Assert.Equal(4, res1.Width);

        // Single 4x4 DXT5 block (16 bytes)
        byte[] dxt5 = new byte[16];
        dxt5[0] = 255; dxt5[1] = 128;
        dxt5[8] = 0xE0; dxt5[9] = 0x07; // green
        byte[] texDxt5 = BuildTex(format: 4, width: 4, height: 4, imageFormat: -1, isMp4: 0, isLz4: 0, uncompSize: dxt5.Length, payload: dxt5);
        var res5 = TexDecoder.Decode(texDxt5);
        Assert.Equal(DecodedTextureKind.Png, res5.Kind);

        // Embedded MP4 video texture
        byte[] fakeMp4 = [0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2'];
        byte[] texMp4 = BuildTex(format: 0, width: 64, height: 64, imageFormat: -1, isMp4: 1, isLz4: 0, uncompSize: 0, payload: fakeMp4);
        var resMp4 = TexDecoder.Decode(texMp4);
        Assert.Equal(DecodedTextureKind.Mp4, resMp4.Kind);
        Assert.Equal(".mp4", resMp4.SuggestedExtension);
    }

    internal static byte[] BuildPkg(params (string Name, byte[] Data)[] items)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        void WriteStr(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            bw.Write(b.Length);
            bw.Write(b);
        }

        WriteStr("PKGV0023");
        bw.Write(items.Length);
        int offset = 0;
        foreach (var (name, data) in items)
        {
            WriteStr(name);
            bw.Write(offset);
            bw.Write(data.Length);
            offset += data.Length;
        }
        foreach (var (_, data) in items)
        {
            bw.Write(data);
        }
        bw.Flush();
        return ms.ToArray();
    }

    internal static byte[] BuildTex(int format, int width, int height, int imageFormat, int isMp4, int isLz4, int uncompSize, byte[] payload)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        void WriteZ(string s)
        {
            bw.Write(Encoding.ASCII.GetBytes(s));
            bw.Write((byte)0);
        }

        WriteZ("TEXV0005");
        WriteZ("TEXI0001");
        bw.Write(format);
        bw.Write(0); // flags
        bw.Write(width);
        bw.Write(height);
        bw.Write(width);
        bw.Write(height);
        bw.Write(0); // unk
        WriteZ("TEXB0004");
        bw.Write(1); // imageCount
        bw.Write(imageFormat);
        bw.Write(isMp4);
        bw.Write(1); // mipmapCount
        bw.Write(width);
        bw.Write(height);
        bw.Write(isLz4);
        bw.Write(uncompSize);
        bw.Write(payload.Length);
        bw.Write(payload);
        bw.Flush();
        return ms.ToArray();
    }
}

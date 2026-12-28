using System.Text;

namespace WE2Lively.Core.Pkg;

public enum DecodedTextureKind
{
    Png,
    Jpeg,
    Gif,
    Mp4,
    OtherImage
}

public sealed record DecodedTexture(
    DecodedTextureKind Kind,
    string SuggestedExtension,
    int Width,
    int Height,
    byte[] Bytes);

/// <summary>
/// Decodes Wallpaper Engine <c>.tex</c> containers (<c>TEXV0001..0005</c>, <c>TEXB0001..0004</c>),
/// including raw RGBA8888, RG88, R8, LZ4-compressed blocks, BC1/DXT1, BC2/DXT3, BC3/DXT5,
/// embedded PNG/JPEG/GIF payloads, and embedded MP4 video textures.
/// </summary>
public static class TexDecoder
{
    public static DecodedTexture Decode(byte[] data)
    {
        using var ms = new MemoryStream(data, writable: false);
        using var br = new BinaryReader(ms, Encoding.ASCII, leaveOpen: true);

        string vMagic = ReadNullTerminatedAscii(br);
        if (!vMagic.StartsWith("TEXV", StringComparison.Ordinal))
            throw new InvalidDataException($"Invalid TEX header '{vMagic}'.");

        string iMagic = ReadNullTerminatedAscii(br);
        if (!iMagic.StartsWith("TEXI", StringComparison.Ordinal))
            throw new InvalidDataException($"Invalid TEXI header '{iMagic}'.");

        int format = br.ReadInt32();
        _ = br.ReadInt32(); // flags
        _ = br.ReadInt32(); // texWidth
        _ = br.ReadInt32(); // texHeight
        int imgW = br.ReadInt32();
        int imgH = br.ReadInt32();
        _ = br.ReadInt32(); // unk

        string bMagic = ReadNullTerminatedAscii(br);
        int bVer = int.TryParse(bMagic.AsSpan(4), out int bv) ? bv : 1;

        _ = br.ReadInt32(); // imageCount
        int imageFormat = bVer >= 3 ? br.ReadInt32() : -1;
        int isVideoMp4 = bVer >= 4 ? br.ReadInt32() : 0;

        int mipmapCount = br.ReadInt32();
        if (mipmapCount <= 0)
            throw new InvalidDataException($"TEX contains no mipmaps (count={mipmapCount}).");

        int mipW = br.ReadInt32();
        int mipH = br.ReadInt32();
        int isLz4 = bVer >= 2 ? br.ReadInt32() : 0;
        int uncompressedSize = bVer >= 2 ? br.ReadInt32() : 0;
        int byteSize = br.ReadInt32();
        byte[] payload = br.ReadBytes(byteSize);

        if (isVideoMp4 == 1 || LooksLikeMp4(payload))
        {
            return new DecodedTexture(DecodedTextureKind.Mp4, ".mp4", imgW, imgH, payload);
        }

        if (imageFormat >= 0)
        {
            if (LooksLikePng(payload))
                return new DecodedTexture(DecodedTextureKind.Png, ".png", imgW, imgH, payload);
            if (LooksLikeJpeg(payload))
                return new DecodedTexture(DecodedTextureKind.Jpeg, ".jpg", imgW, imgH, payload);
            if (LooksLikeGif(payload))
                return new DecodedTexture(DecodedTextureKind.Gif, ".gif", imgW, imgH, payload);
        }

        byte[] raw = isLz4 == 1
            ? DecompressLz4Block(payload, uncompressedSize)
            : payload;

        int w = imgW > 0 ? imgW : mipW;
        int h = imgH > 0 ? imgH : mipH;
        byte[] rgba = ConvertToRgba(raw, format, mipW, mipH, w, h);
        byte[] png = PngWriter.EncodeRgba(rgba, w, h);
        return new DecodedTexture(DecodedTextureKind.Png, ".png", w, h, png);
    }

    public static byte[] DecompressLz4Block(byte[] src, int uncompressedLength)
    {
        byte[] dst = new byte[uncompressedLength];
        int ip = 0;
        int ipEnd = src.Length;
        int op = 0;

        while (ip < ipEnd)
        {
            int token = src[ip++];
            int litLen = token >> 4;
            if (litLen == 15)
            {
                int b;
                do
                {
                    b = src[ip++];
                    litLen += b;
                } while (b == 255);
            }

            if (litLen > 0)
            {
                Buffer.BlockCopy(src, ip, dst, op, litLen);
                ip += litLen;
                op += litLen;
            }

            if (ip >= ipEnd) break;

            int offset = src[ip] | (src[ip + 1] << 8);
            ip += 2;
            if (offset <= 0 || offset > op)
                throw new InvalidDataException($"Corrupt LZ4 back-reference offset {offset} at output {op}.");

            int matchLen = (token & 0x0F) + 4;
            if ((token & 0x0F) == 15)
            {
                int b;
                do
                {
                    b = src[ip++];
                    matchLen += b;
                } while (b == 255);
            }

            for (int i = 0; i < matchLen; i++)
            {
                dst[op] = dst[op - offset];
                op++;
            }
        }

        return dst;
    }

    private static byte[] ConvertToRgba(byte[] raw, int format, int mipW, int mipH, int outW, int outH)
    {
        return format switch
        {
            0 => CropRgba(raw, mipW, outW, outH),
            4 => CropRgba(DecodeDxt5(raw, mipW, mipH), mipW, outW, outH),
            6 => CropRgba(DecodeDxt3(raw, mipW, mipH), mipW, outW, outH),
            7 => CropRgba(DecodeDxt1(raw, mipW, mipH), mipW, outW, outH),
            8 => ExpandRg88(raw, mipW, outW, outH),
            9 => ExpandR8(raw, mipW, outW, outH),
            _ => throw new NotSupportedException($"Unsupported TEX pixel format code: {format}.")
        };
    }

    private static byte[] CropRgba(byte[] src, int srcW, int dstW, int dstH)
    {
        if (srcW == dstW && src.Length >= dstW * dstH * 4)
        {
            byte[] copy = new byte[dstW * dstH * 4];
            Buffer.BlockCopy(src, 0, copy, 0, copy.Length);
            return copy;
        }

        byte[] dst = new byte[dstW * dstH * 4];
        int srcStride = srcW * 4;
        int dstStride = dstW * 4;
        for (int y = 0; y < dstH; y++)
        {
            int srcOff = y * srcStride;
            int dstOff = y * dstStride;
            if (srcOff + dstStride <= src.Length)
                Buffer.BlockCopy(src, srcOff, dst, dstOff, dstStride);
        }
        return dst;
    }

    private static byte[] ExpandRg88(byte[] raw, int srcW, int dstW, int dstH)
    {
        byte[] dst = new byte[dstW * dstH * 4];
        for (int y = 0; y < dstH; y++)
        {
            for (int x = 0; x < dstW; x++)
            {
                int si = (y * srcW + x) * 2;
                int di = (y * dstW + x) * 4;
                dst[di] = raw[si];
                dst[di + 1] = raw[si + 1];
                dst[di + 2] = 0;
                dst[di + 3] = 255;
            }
        }
        return dst;
    }

    private static byte[] ExpandR8(byte[] raw, int srcW, int dstW, int dstH)
    {
        byte[] dst = new byte[dstW * dstH * 4];
        for (int y = 0; y < dstH; y++)
        {
            for (int x = 0; x < dstW; x++)
            {
                byte v = raw[y * srcW + x];
                int di = (y * dstW + x) * 4;
                dst[di] = v;
                dst[di + 1] = v;
                dst[di + 2] = v;
                dst[di + 3] = 255;
            }
        }
        return dst;
    }

    private static byte[] DecodeDxt1(byte[] src, int width, int height)
    {
        byte[] dst = new byte[width * height * 4];
        int blocksX = Math.Max(1, (width + 3) / 4);
        int blocksY = Math.Max(1, (height + 3) / 4);
        int pos = 0;

        Span<byte> palette = stackalloc byte[16];
        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                ushort c0 = (ushort)(src[pos] | (src[pos + 1] << 8));
                ushort c1 = (ushort)(src[pos + 2] | (src[pos + 3] << 8));
                uint indices = (uint)(src[pos + 4] | (src[pos + 5] << 8) | (src[pos + 6] << 16) | (src[pos + 7] << 24));
                pos += 8;

                UnpackColor565(c0, palette[0..4]);
                UnpackColor565(c1, palette[4..8]);
                if (c0 > c1)
                {
                    LerpColor(palette[0..4], palette[4..8], 2, 1, 3, palette[8..12]);
                    LerpColor(palette[0..4], palette[4..8], 1, 2, 3, palette[12..16]);
                }
                else
                {
                    LerpColor(palette[0..4], palette[4..8], 1, 1, 2, palette[8..12]);
                    palette[12] = 0; palette[13] = 0; palette[14] = 0; palette[15] = 0;
                }

                WriteDxtColorBlock(dst, width, height, bx, by, indices, palette, overwriteAlpha: true);
            }
        }
        return dst;
    }

    private static byte[] DecodeDxt3(byte[] src, int width, int height)
    {
        byte[] dst = new byte[width * height * 4];
        int blocksX = Math.Max(1, (width + 3) / 4);
        int blocksY = Math.Max(1, (height + 3) / 4);
        int pos = 0;

        Span<byte> palette = stackalloc byte[16];
        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                ulong alphaBlock = BitConverter.ToUInt64(src, pos);
                pos += 8;

                ushort c0 = (ushort)(src[pos] | (src[pos + 1] << 8));
                ushort c1 = (ushort)(src[pos + 2] | (src[pos + 3] << 8));
                uint indices = (uint)(src[pos + 4] | (src[pos + 5] << 8) | (src[pos + 6] << 16) | (src[pos + 7] << 24));
                pos += 8;

                UnpackColor565(c0, palette[0..4]);
                UnpackColor565(c1, palette[4..8]);
                LerpColor(palette[0..4], palette[4..8], 2, 1, 3, palette[8..12]);
                LerpColor(palette[0..4], palette[4..8], 1, 2, 3, palette[12..16]);

                WriteDxtColorBlock(dst, width, height, bx, by, indices, palette, overwriteAlpha: false);

                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py;
                    if (y >= height) continue;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px;
                        if (x >= width) continue;
                        int shift = (py * 4 + px) * 4;
                        byte a4 = (byte)((alphaBlock >> shift) & 0xF);
                        dst[(y * width + x) * 4 + 3] = (byte)((a4 << 4) | a4);
                    }
                }
            }
        }
        return dst;
    }

    private static byte[] DecodeDxt5(byte[] src, int width, int height)
    {
        byte[] dst = new byte[width * height * 4];
        int blocksX = Math.Max(1, (width + 3) / 4);
        int blocksY = Math.Max(1, (height + 3) / 4);
        int pos = 0;

        Span<byte> alphaPalette = stackalloc byte[8];
        Span<byte> palette = stackalloc byte[16];
        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                byte a0 = src[pos];
                byte a1 = src[pos + 1];
                ulong aBits = 0;
                for (int k = 0; k < 6; k++) aBits |= (ulong)src[pos + 2 + k] << (k * 8);
                pos += 8;

                alphaPalette[0] = a0;
                alphaPalette[1] = a1;
                if (a0 > a1)
                {
                    for (int i = 1; i <= 6; i++)
                        alphaPalette[1 + i] = (byte)(((7 - i) * a0 + i * a1) / 7);
                }
                else
                {
                    for (int i = 1; i <= 4; i++)
                        alphaPalette[1 + i] = (byte)(((5 - i) * a0 + i * a1) / 5);
                    alphaPalette[6] = 0;
                    alphaPalette[7] = 255;
                }

                ushort c0 = (ushort)(src[pos] | (src[pos + 1] << 8));
                ushort c1 = (ushort)(src[pos + 2] | (src[pos + 3] << 8));
                uint indices = (uint)(src[pos + 4] | (src[pos + 5] << 8) | (src[pos + 6] << 16) | (src[pos + 7] << 24));
                pos += 8;

                UnpackColor565(c0, palette[0..4]);
                UnpackColor565(c1, palette[4..8]);
                LerpColor(palette[0..4], palette[4..8], 2, 1, 3, palette[8..12]);
                LerpColor(palette[0..4], palette[4..8], 1, 2, 3, palette[12..16]);

                WriteDxtColorBlock(dst, width, height, bx, by, indices, palette, overwriteAlpha: false);

                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py;
                    if (y >= height) continue;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px;
                        if (x >= width) continue;
                        int aIdx = (int)((aBits >> ((py * 4 + px) * 3)) & 0x7);
                        dst[(y * width + x) * 4 + 3] = alphaPalette[aIdx];
                    }
                }
            }
        }
        return dst;
    }

    private static void WriteDxtColorBlock(
        byte[] dst, int width, int height, int bx, int by,
        uint indices, Span<byte> palette, bool overwriteAlpha)
    {
        for (int py = 0; py < 4; py++)
        {
            int y = by * 4 + py;
            if (y >= height) continue;
            for (int px = 0; px < 4; px++)
            {
                int x = bx * 4 + px;
                if (x >= width) continue;
                int pIdx = (int)((indices >> ((py * 4 + px) * 2)) & 0x3) * 4;
                int di = (y * width + x) * 4;
                dst[di] = palette[pIdx];
                dst[di + 1] = palette[pIdx + 1];
                dst[di + 2] = palette[pIdx + 2];
                if (overwriteAlpha) dst[di + 3] = palette[pIdx + 3];
            }
        }
    }

    private static void UnpackColor565(ushort c, Span<byte> rgba)
    {
        int r = (c >> 11) & 0x1F;
        int g = (c >> 5) & 0x3F;
        int b = c & 0x1F;
        rgba[0] = (byte)((r << 3) | (r >> 2));
        rgba[1] = (byte)((g << 2) | (g >> 4));
        rgba[2] = (byte)((b << 3) | (b >> 2));
        rgba[3] = 255;
    }

    private static void LerpColor(Span<byte> a, Span<byte> b, int wa, int wb, int div, Span<byte> dst)
    {
        dst[0] = (byte)((a[0] * wa + b[0] * wb) / div);
        dst[1] = (byte)((a[1] * wa + b[1] * wb) / div);
        dst[2] = (byte)((a[2] * wa + b[2] * wb) / div);
        dst[3] = 255;
    }

    private static string ReadNullTerminatedAscii(BinaryReader br)
    {
        var bytes = new List<byte>(16);
        byte b;
        while ((b = br.ReadByte()) != 0)
        {
            bytes.Add(b);
            if (bytes.Count > 64)
                throw new InvalidDataException("TEX header magic exceeded expected length.");
        }
        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static bool LooksLikePng(byte[] b) =>
        b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;

    private static bool LooksLikeJpeg(byte[] b) =>
        b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    private static bool LooksLikeGif(byte[] b) =>
        b.Length >= 4 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F';

    private static bool LooksLikeMp4(byte[] b) =>
        b.Length >= 12 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p';
}

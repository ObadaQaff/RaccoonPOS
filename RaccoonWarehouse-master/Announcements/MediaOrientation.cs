using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace RaccoonWarehouse.Announcements;

/// <summary>Reads the direction a phone noted beside a picture or a video. Windows ignores these notes,
/// so the file is read here directly. Every method answers "as stored" when the file cannot be read.</summary>
public static class MediaOrientation
{
    /// <summary>The degrees (0, 90, 180, 270) an mp4 / mov video must be turned clockwise to show as it was filmed.</summary>
    public static int VideoRotation(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var moov = Find(file, 0, file.Length, "moov");
            if (moov == null) return 0;
            var (from, to) = moov.Value;
            while (Find(file, from, to, "trak") is { } trak)
            {
                from = trak.End;
                if (Find(file, trak.Start, trak.End, "tkhd") is not { } header) continue;
                var data = new byte[(int)Math.Min(104, header.End - header.Start)];
                file.Position = header.Start;
                file.ReadExactly(data);
                // Version 1 keeps its dates and duration in 8 bytes each, so the matrix starts later.
                var matrix = data[0] == 1 ? 52 : 40;
                if (data.Length < matrix + 44) continue;
                // Sound and data tracks have no width; only the picture track has a direction.
                if (BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(matrix + 36)) == 0) continue;
                var a = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(matrix));
                var b = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(matrix + 4));
                var angle = (int)Math.Round(Math.Atan2(b, a) * 180 / Math.PI / 90) * 90;
                return ((angle % 360) + 360) % 360;
            }
        }
        catch (Exception)
        {
            // Not an mp4 / mov the way this reader expects: show it as stored.
        }

        return 0;
    }

    // The content of the first box with this name between two positions of the file.
    private static (long Start, long End)? Find(FileStream file, long from, long to, string name)
    {
        var head = new byte[16];
        var position = from;
        while (position + 8 <= to)
        {
            file.Position = position;
            file.ReadExactly(head, 0, 8);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var headLength = 8;
            if (size == 1)
            {
                file.ReadExactly(head, 8, 8);
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
                headLength = 16;
            }
            else if (size == 0)
            {
                size = to - position;
            }

            if (size < headLength || position + size > to) return null;
            if (Encoding.ASCII.GetString(head, 4, 4) == name) return (position + headLength, position + size);
            position += size;
        }

        return null;
    }

    /// <summary>The direction note (1 to 8, 1 = upright) kept inside a PNG picture; 1 when there is none.</summary>
    public static int PngOrientation(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var head = new byte[8];
            if (file.Read(head, 0, 8) != 8 || head[0] != 0x89 || head[1] != (byte)'P') return 1;
            var exif = 1;
            int? xmp = null;
            while (file.Read(head, 0, 8) == 8)
            {
                var length = BinaryPrimitives.ReadUInt32BigEndian(head);
                var type = Encoding.ASCII.GetString(head, 4, 4);
                if (type is "IDAT" or "IEND" || length > 1_000_000) break;
                if (type is not ("eXIf" or "iTXt"))
                {
                    file.Seek(length + 4L, SeekOrigin.Current);
                    continue;
                }

                var data = new byte[length];
                file.ReadExactly(data);
                file.Seek(4, SeekOrigin.Current);
                if (type == "eXIf")
                    exif = ExifOrientation(data);
                else if (Regex.Match(Encoding.ASCII.GetString(data), @"tiff:Orientation(?:>|="")\s*([1-8])") is { Success: true } match)
                    xmp = match.Groups[1].Value[0] - '0';
            }

            // A program that turned the picture and saved it again writes the newer note (XMP) and may leave the
            // old one behind, so the newer note wins.
            return xmp ?? exif;
        }
        catch (Exception)
        {
            // A damaged picture: show it as stored.
        }

        return 1;
    }

    private static int ExifOrientation(byte[] data)
    {
        if (data.Length < 8) return 1;
        var little = data[0] == (byte)'I';
        ushort Short(int at) => little ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));
        var list = (int)(little ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4)));
        var count = Short(list);
        for (var i = 0; i < count; i++)
        {
            var entry = list + 2 + i * 12;
            if (Short(entry) == 274) return Short(entry + 8);
        }

        return 1;
    }
}

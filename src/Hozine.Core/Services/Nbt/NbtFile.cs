using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Hozine.Core.Services.Nbt;

public abstract class NbtTag
{
    public abstract byte TypeId { get; }
    public string Name { get; set; } = "";
}

public sealed class NbtEnd : NbtTag
{
    public override byte TypeId => 0;
}

public sealed class NbtByte : NbtTag
{
    public override byte TypeId => 1;
    public sbyte Value { get; set; }
    public NbtByte(sbyte value = 0) => Value = value;
}

public sealed class NbtShort : NbtTag
{
    public override byte TypeId => 2;
    public short Value { get; set; }
}

public sealed class NbtInt : NbtTag
{
    public override byte TypeId => 3;
    public int Value { get; set; }
    public NbtInt(int value = 0) => Value = value;
}

public sealed class NbtLong : NbtTag
{
    public override byte TypeId => 4;
    public long Value { get; set; }
}

public sealed class NbtFloat : NbtTag
{
    public override byte TypeId => 5;
    public float Value { get; set; }
}

public sealed class NbtDouble : NbtTag
{
    public override byte TypeId => 6;
    public double Value { get; set; }
}

public sealed class NbtByteArray : NbtTag
{
    public override byte TypeId => 7;
    public byte[] Value { get; set; } = Array.Empty<byte>();
}

public sealed class NbtString : NbtTag
{
    public override byte TypeId => 8;
    public string Value { get; set; } = "";
    public NbtString(string value = "") => Value = value;
}

public sealed class NbtList : NbtTag
{
    public override byte TypeId => 9;
    public byte ElementType { get; set; }
    public List<NbtTag> Items { get; } = new();
}

public sealed class NbtCompound : NbtTag
{
    public override byte TypeId => 10;
    public Dictionary<string, NbtTag> Children { get; } = new(StringComparer.Ordinal);

    public NbtTag? this[string key] => Children.TryGetValue(key, out var tag) ? tag : null;

    public string GetString(string key, string fallback = "") =>
        this[key] is NbtString s ? s.Value : fallback;

    public NbtList? GetList(string key) => this[key] as NbtList;
}

public sealed class NbtIntArray : NbtTag
{
    public override byte TypeId => 11;
    public int[] Value { get; set; } = Array.Empty<int>();
}

public sealed class NbtLongArray : NbtTag
{
    public override byte TypeId => 12;
    public long[] Value { get; set; } = Array.Empty<long>();
}

/// <summary>极简 NBT 读写（大端），足够处理 servers.dat / level.dat。</summary>
public static class NbtFile
{
    public static NbtCompound ReadFile(string path)
    {
        using var raw = File.OpenRead(path);
        using var stream = IsGzip(raw) ? new GZipStream(raw, CompressionMode.Decompress) : (Stream)raw;
        return Read(stream);
    }

    public static NbtCompound Read(Stream stream)
    {
        var type = (byte)stream.ReadByte();
        if (type != 10) throw new InvalidDataException("NBT 根标签不是 Compound");
        var name = ReadString(stream);
        var compound = (NbtCompound)ReadPayload(stream, type)!;
        compound.Name = name;
        return compound;
    }

    public static void WriteFile(string path, NbtCompound root, bool gzip = true)
    {
        using var file = File.Create(path);
        if (gzip)
        {
            using var gz = new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true);
            Write(gz, root, gzip: false);
        }
        else
        {
            Write(file, root, gzip: false);
        }
    }

    public static void Write(Stream stream, NbtCompound root, bool gzip = true)
    {
        if (gzip)
        {
            using var gz = new GZipStream(stream, CompressionLevel.Optimal, leaveOpen: true);
            WriteCore(gz, root);
        }
        else WriteCore(stream, root);
    }

    private static void WriteCore(Stream s, NbtCompound root)
    {
        s.WriteByte(root.TypeId);
        WriteString(s, root.Name);
        WritePayload(s, root);
    }

    private static bool IsGzip(Stream stream)
    {
        var pos = stream.Position;
        var b1 = stream.ReadByte();
        var b2 = stream.ReadByte();
        stream.Position = pos;
        return b1 == 0x1F && b2 == 0x8B;
    }

    private static NbtTag? ReadPayload(Stream s, byte type)
    {
        switch (type)
        {
            case 0: return new NbtEnd();
            case 1: return new NbtByte((sbyte)s.ReadByteOrThrow());
            case 2: return new NbtShort { Value = ReadShort(s) };
            case 3: return new NbtInt { Value = ReadInt(s) };
            case 4: return new NbtLong { Value = ReadLong(s) };
            case 5: return new NbtFloat { Value = ReadFloat(s) };
            case 6: return new NbtDouble { Value = ReadDouble(s) };
            case 7:
            {
                var len = ReadInt(s);
                var data = new byte[Math.Max(0, len)];
                s.ReadExactly(data);
                return new NbtByteArray { Value = data };
            }
            case 8: return new NbtString(ReadString(s));
            case 9:
            {
                var elementType = (byte)s.ReadByteOrThrow();
                var count = ReadInt(s);
                var list = new NbtList { ElementType = elementType };
                for (var i = 0; i < count; i++)
                {
                    var child = ReadPayload(s, elementType);
                    if (child != null) list.Items.Add(child);
                }
                return list;
            }
            case 10:
            {
                var compound = new NbtCompound();
                while (true)
                {
                    var childType = (byte)s.ReadByteOrThrow();
                    if (childType == 0) break;
                    var childName = ReadString(s);
                    var child = ReadPayload(s, childType);
                    if (child == null) continue;
                    child.Name = childName;
                    compound.Children[childName] = child;
                }
                return compound;
            }
            case 11:
            {
                var len = ReadInt(s);
                var arr = new int[Math.Max(0, len)];
                for (var i = 0; i < arr.Length; i++) arr[i] = ReadInt(s);
                return new NbtIntArray { Value = arr };
            }
            case 12:
            {
                var len = ReadInt(s);
                var arr = new long[Math.Max(0, len)];
                for (var i = 0; i < arr.Length; i++) arr[i] = ReadLong(s);
                return new NbtLongArray { Value = arr };
            }
            default:
                throw new InvalidDataException($"未知 NBT 类型 {type}");
        }
    }

    private static void WritePayload(Stream s, NbtTag tag)
    {
        switch (tag)
        {
            case NbtByte b: s.WriteByte((byte)b.Value); break;
            case NbtShort sh: WriteShort(s, sh.Value); break;
            case NbtInt i: WriteInt(s, i.Value); break;
            case NbtLong l: WriteLong(s, l.Value); break;
            case NbtFloat f: WriteFloat(s, f.Value); break;
            case NbtDouble d: WriteDouble(s, d.Value); break;
            case NbtByteArray ba:
                WriteInt(s, ba.Value.Length);
                s.Write(ba.Value);
                break;
            case NbtString str: WriteString(s, str.Value); break;
            case NbtList list:
                s.WriteByte(list.ElementType);
                WriteInt(s, list.Items.Count);
                foreach (var item in list.Items) WritePayload(s, item);
                break;
            case NbtCompound compound:
                foreach (var (name, child) in compound.Children)
                {
                    s.WriteByte(child.TypeId);
                    WriteString(s, name);
                    WritePayload(s, child);
                }
                s.WriteByte(0);
                break;
            case NbtIntArray ia:
                WriteInt(s, ia.Value.Length);
                foreach (var v in ia.Value) WriteInt(s, v);
                break;
            case NbtLongArray la:
                WriteInt(s, la.Value.Length);
                foreach (var v in la.Value) WriteLong(s, v);
                break;
        }
    }

    private static string ReadString(Stream s)
    {
        var len = ReadShort(s);
        if (len <= 0) return "";
        var bytes = new byte[len];
        s.ReadExactly(bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void WriteString(Stream s, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value ?? "");
        WriteShort(s, (short)bytes.Length);
        s.Write(bytes);
    }

    private static short ReadShort(Stream s)
    {
        Span<byte> b = stackalloc byte[2];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadInt16BigEndian(b);
    }

    private static void WriteShort(Stream s, short v)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(b, v);
        s.Write(b);
    }

    private static int ReadInt(Stream s)
    {
        Span<byte> b = stackalloc byte[4];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadInt32BigEndian(b);
    }

    private static void WriteInt(Stream s, int v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, v);
        s.Write(b);
    }

    private static long ReadLong(Stream s)
    {
        Span<byte> b = stackalloc byte[8];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadInt64BigEndian(b);
    }

    private static void WriteLong(Stream s, long v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(b, v);
        s.Write(b);
    }

    private static float ReadFloat(Stream s) => BitConverter.Int32BitsToSingle(ReadInt(s));
    private static void WriteFloat(Stream s, float v) => WriteInt(s, BitConverter.SingleToInt32Bits(v));
    private static double ReadDouble(Stream s) => BitConverter.Int64BitsToDouble(ReadLong(s));
    private static void WriteDouble(Stream s, double v) => WriteLong(s, BitConverter.DoubleToInt64Bits(v));

    private static int ReadByteOrThrow(this Stream s)
    {
        var b = s.ReadByte();
        if (b < 0) throw new EndOfStreamException();
        return b;
    }
}

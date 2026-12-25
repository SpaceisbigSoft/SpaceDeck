using System.Collections;
using System.Reflection;
using MessagePack;
using SpaceDeck.Core.Protocol;

namespace SpaceDeck.Core.Tests;

/// <summary>Every field of every message, by reflection, so one added later can't get lost on the way between service and app.</summary>
public sealed class ProtocolFieldsTests
{
    public static TheoryData<Type> Messages => [.. typeof(IProtocolMessage).GetCustomAttributes<UnionAttribute>().Select(u => u.SubType)];

    [Theory]
    [MemberData(nameof(Messages))]
    public void EveryField_Arrives(Type type)
    {
        var next = 1;
        var sent = Fill(type, ref next);
        var read = FrameCodec.Deserialize(FrameCodec.Serialize((IProtocolMessage)sent));
        AssertSame(sent, read, type.Name);
    }

    /// <summary>The protocol only grows: a newer service or app sends longer messages of the same kind.</summary>
    [Theory]
    [MemberData(nameof(Messages))]
    public void AMessageWithAFieldMore_IsStillRead(Type type)
    {
        var next = 1;
        var sent = Fill(type, ref next);
        var bytes = FrameCodec.Serialize((IProtocolMessage)sent);
        Assert.Equal(0x92, bytes[0]); // [union key, fields]
        var isLong = bytes[2] == 0xDC; // from 16 fields on their number has two bytes of its own
        var fields = isLong ? (bytes[3] << 8) + bytes[4] : bytes[2] - 0x90;
        Assert.InRange(fields, 0, 200);
        byte[] header = fields < 15 ? [(byte)(0x91 + fields)] : [0xDC, 0, (byte)(fields + 1)];
        AssertSame(sent, FrameCodec.Deserialize((byte[])[.. bytes[..2], .. header, .. bytes[(isLong ? 5 : 3)..], 42]), type.Name);
    }

    /// <summary>The service of 0.2.3 sends seven fields: samples, and nothing on what a row is.</summary>
    [Fact]
    public void AHistoryAnswerOfAnOlderService_IsRead()
    {
        var bytes = FrameCodec.Serialize(new HistoryResponse(7, [1], ["a"], [[2.5f]], NextFromUnixMs: 9));
        Assert.Equal((0x99, 0xC0, 0xC0), (bytes[2], bytes[^2], bytes[^1])); // nine fields, the last two empty
        var read = Assert.IsType<HistoryResponse>(FrameCodec.Deserialize((byte[])[.. bytes[..2], 0x97, .. bytes[3..^2]]));
        Assert.Equal((7, 9L, null, null), (read.RequestId, read.NextFromUnixMs, read.RowMs, read.RowMinutes));
        Assert.Equal(2.5f, read.Values[0][0]);
    }

    /// <summary>A value of this type in which no field has what it would have by itself, and no two numbers are the same.</summary>
    private static object Fill(Type type, ref int next)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string))
        {
            return "text " + next++;
        }

        if (type == typeof(bool))
        {
            return true;
        }

        if (type.IsEnum)
        {
            return Enum.GetValues(type).Cast<object>().Last();
        }

        if (type.IsPrimitive)
        {
            return Convert.ChangeType(next++, type, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (type.IsArray || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)))
        {
            var item = type.GetElementType() ?? type.GetGenericArguments()[0];
            var list = Array.CreateInstance(item, 2);
            list.SetValue(Fill(item, ref next), 0);
            list.SetValue(Fill(item, ref next), 1);
            return list;
        }

        var constructor = type.GetConstructors().MaxBy(c => c.GetParameters().Length)!;
        var arguments = new List<object>();
        foreach (var parameter in constructor.GetParameters())
        {
            arguments.Add(Fill(parameter.ParameterType, ref next));
        }

        return constructor.Invoke([.. arguments]);
    }

    private static void AssertSame(object? sent, object? read, string where)
    {
        Assert.True(sent is null == read is null, $"{where} got lost");
        if (sent is null || read is null)
        {
            return;
        }

        if (sent is IList list)
        {
            var other = Assert.IsAssignableFrom<IList>(read);
            Assert.True(list.Count == other.Count, $"{where}: {list.Count} sent, {other.Count} read");
            for (var i = 0; i < list.Count; i++)
            {
                AssertSame(list[i], other[i], $"{where}[{i}]");
            }

            return;
        }

        var type = sent.GetType();
        if (type == typeof(string) || type.IsValueType)
        {
            Assert.True(sent.Equals(read), $"{where}: {sent} sent, {read} read");
            return;
        }

        Assert.IsType(type, read);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            AssertSame(property.GetValue(sent), property.GetValue(read), $"{where}.{property.Name}");
        }
    }
}

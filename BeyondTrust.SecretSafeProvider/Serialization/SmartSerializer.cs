using BeyondTrust.SecretSafeProvider.Proto;
using Google.Protobuf;
using MessagePack;
using System.Text.Json;

namespace BeyondTrust.SecretSafeProvider.Serialization;

public static class SmartSerializer
{
    public static T? Deserialize<T>(DynamicValue dynamicValue)
    {
        var data = dynamicValue switch
        {
            { Msgpack.IsEmpty: false } => MessagePackSerializer.Deserialize<T>(dynamicValue.Msgpack.Span, MessagePackOptions.Default),
            { Json.IsEmpty: false } => JsonSerializer.Deserialize<T>(dynamicValue.Json.Span, Json.Default.Options)!,
            _ => default
        };

        return data;
    }

    public static DynamicValue Serialize<T>(T @object)
        => new()
        {
            Msgpack = ByteString.CopyFrom(MessagePackSerializer.Serialize(@object, MessagePackOptions.Default)),
            Json = ByteString.CopyFrom(JsonSerializer.SerializeToUtf8Bytes(@object, Json.Default.Options))
        };
}

using BeyondTrust.SecretSafeProvider.Models;
using MessagePack;

namespace BeyondTrust.SecretSafeProvider.Serialization;

// The strings here are the wire form Terraform expects, not members to route through the string formatter
#pragma warning disable MsgPack104

/// <summary>
/// Writes owners as the list(object) declared in the schema: each owner is a map with "owner_id",
/// which the formatter of the record would not produce.
/// </summary>
public sealed partial class OwnerInfoListFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, IList<OwnerInfo>?>
{
    private const string OWNER_ID = "owner_id";

    public void Initialize(MessagePackFormatterResolver resolver)
    {
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, IList<OwnerInfo>? value)
    {
        if (value is null)
        {
            buffer.WriteNil();
            return;
        }

        buffer.WriteArrayHeader(value.Count);

        foreach (var owner in value)
        {
            buffer.WriteMapHeader(1);
            buffer.WriteString(OWNER_ID);
            buffer.WriteInt64(owner.OwnerId);
        }
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref IList<OwnerInfo>? value)
    {
        if (buffer.TryReadNil())
        {
            value = null;
            return;
        }

        var count = buffer.ReadArrayHeader(ref state);
        var owners = new List<OwnerInfo>(count);

        for (var i = 0; i < count; i++)
        {
            long ownerId = default;
            var attributes = buffer.ReadMapHeader(ref state);

            for (var j = 0; j < attributes; j++)
            {
                if (buffer.ReadString() == OWNER_ID)
                    ownerId = buffer.ReadInt64();
                else
                    buffer.Skip();
            }

            owners.Add(new OwnerInfo(ownerId));
        }

        value = owners;
    }
}

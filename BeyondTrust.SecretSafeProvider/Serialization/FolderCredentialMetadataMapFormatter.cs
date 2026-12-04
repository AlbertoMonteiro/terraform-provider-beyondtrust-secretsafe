using BeyondTrust.SecretSafeProvider.Models;
using MessagePack;

namespace BeyondTrust.SecretSafeProvider.Serialization;

// The strings here are the wire form Terraform expects, not members to route through the string formatter
#pragma warning disable MsgPack104

/// <summary>
/// Writes the credential metadata as the map(object) declared in the schema, with the attribute names
/// of the schema, which the formatter of the record would not produce.
/// </summary>
public sealed partial class FolderCredentialMetadataMapFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Dictionary<string, FolderCredentialMetadataEntry>?>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    {
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Dictionary<string, FolderCredentialMetadataEntry>? value)
    {
        if (value is null)
        {
            buffer.WriteNil();
            return;
        }

        buffer.WriteMapHeader(value.Count);

        foreach (var (title, entry) in value)
        {
            buffer.WriteString(title);
            buffer.WriteMapHeader(FolderCredentialMetadataEntry.AttributeNames.Length);
            buffer.WriteString(FolderCredentialMetadataEntry.SECRET_ID);
            buffer.WriteString(entry.SecretId);
            buffer.WriteString(FolderCredentialMetadataEntry.CREATED_ON);
            buffer.WriteString(entry.CreatedOn);
            buffer.WriteString(FolderCredentialMetadataEntry.CREATED_BY);
            buffer.WriteString(entry.CreatedBy);
            buffer.WriteString(FolderCredentialMetadataEntry.MODIFIED_ON);
            buffer.WriteString(entry.ModifiedOn);
            buffer.WriteString(FolderCredentialMetadataEntry.MODIFIED_BY);
            buffer.WriteString(entry.ModifiedBy);
        }
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Dictionary<string, FolderCredentialMetadataEntry>? value)
    {
        if (buffer.TryReadNil())
        {
            value = null;
            return;
        }

        var count = buffer.ReadMapHeader(ref state);
        var entries = new Dictionary<string, FolderCredentialMetadataEntry>(count, StringComparer.Ordinal);

        for (var i = 0; i < count; i++)
        {
            var title = buffer.ReadString()!;
            var secretId = string.Empty;
            string? createdOn = null, createdBy = null, modifiedOn = null, modifiedBy = null;
            var attributes = buffer.ReadMapHeader(ref state);

            for (var j = 0; j < attributes; j++)
            {
                switch (buffer.ReadString())
                {
                    case FolderCredentialMetadataEntry.SECRET_ID:   secretId = buffer.ReadString() ?? string.Empty; break;
                    case FolderCredentialMetadataEntry.CREATED_ON:  createdOn = buffer.ReadString(); break;
                    case FolderCredentialMetadataEntry.CREATED_BY:  createdBy = buffer.ReadString(); break;
                    case FolderCredentialMetadataEntry.MODIFIED_ON: modifiedOn = buffer.ReadString(); break;
                    case FolderCredentialMetadataEntry.MODIFIED_BY: modifiedBy = buffer.ReadString(); break;
                    default: buffer.Skip(); break;
                }
            }

            entries[title] = new FolderCredentialMetadataEntry(secretId, createdOn, createdBy, modifiedOn, modifiedBy);
        }

        value = entries;
    }
}

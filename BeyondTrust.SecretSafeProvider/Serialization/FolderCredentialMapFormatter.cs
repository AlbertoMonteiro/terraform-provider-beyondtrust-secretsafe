using BeyondTrust.SecretSafeProvider.Models;
using MessagePack;

namespace BeyondTrust.SecretSafeProvider.Serialization;

// The strings here are the wire form Terraform expects, not members to route through the string formatter
#pragma warning disable MsgPack104

/// <summary>
/// Writes credentials as the map(object) declared in the schema, with the attribute names of the
/// schema, which the formatter of the record would not produce.
/// </summary>
public sealed partial class FolderCredentialMapFormatter<TWriteBuffer, TReadBuffer> : IMessagePackFormatter<TWriteBuffer, TReadBuffer, IDictionary<string, FolderCredentialEntry>?>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    {
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, IDictionary<string, FolderCredentialEntry>? value)
    {
        if (value is null)
        {
            buffer.WriteNil();
            return;
        }

        buffer.WriteMapHeader(value.Count);

        foreach (var (title, credential) in value)
        {
            buffer.WriteString(title);
            buffer.WriteMapHeader(FolderCredentialEntry.AttributeNames.Length);
            buffer.WriteString(FolderCredentialEntry.SECRET_ID);
            buffer.WriteString(credential.SecretId);
            buffer.WriteString(FolderCredentialEntry.USERNAME);
            buffer.WriteString(credential.Username);
            buffer.WriteString(FolderCredentialEntry.PASSWORD);
            buffer.WriteString(credential.Password);
            buffer.WriteString(FolderCredentialEntry.CREATED_ON);
            buffer.WriteString(credential.CreatedOn);
            buffer.WriteString(FolderCredentialEntry.CREATED_BY);
            buffer.WriteString(credential.CreatedBy);
            buffer.WriteString(FolderCredentialEntry.MODIFIED_ON);
            buffer.WriteString(credential.ModifiedOn);
            buffer.WriteString(FolderCredentialEntry.MODIFIED_BY);
            buffer.WriteString(credential.ModifiedBy);
        }
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref IDictionary<string, FolderCredentialEntry>? value)
    {
        if (buffer.TryReadNil())
        {
            value = null;
            return;
        }

        var count = buffer.ReadMapHeader(ref state);
        var credentials = new Dictionary<string, FolderCredentialEntry>(count, StringComparer.Ordinal);

        for (var i = 0; i < count; i++)
        {
            var title = buffer.ReadString()!;
            string secretId = string.Empty, username = string.Empty, password = string.Empty;
            string? createdOn = null, createdBy = null, modifiedOn = null, modifiedBy = null;
            var attributes = buffer.ReadMapHeader(ref state);

            for (var j = 0; j < attributes; j++)
            {
                switch (buffer.ReadString())
                {
                    case FolderCredentialEntry.SECRET_ID:   secretId = buffer.ReadString() ?? string.Empty; break;
                    case FolderCredentialEntry.USERNAME:    username = buffer.ReadString() ?? string.Empty; break;
                    case FolderCredentialEntry.PASSWORD:    password = buffer.ReadString() ?? string.Empty; break;
                    case FolderCredentialEntry.CREATED_ON:  createdOn = buffer.ReadString(); break;
                    case FolderCredentialEntry.CREATED_BY:  createdBy = buffer.ReadString(); break;
                    case FolderCredentialEntry.MODIFIED_ON: modifiedOn = buffer.ReadString(); break;
                    case FolderCredentialEntry.MODIFIED_BY: modifiedBy = buffer.ReadString(); break;
                    default: buffer.Skip(); break;
                }
            }

            credentials[title] = new FolderCredentialEntry(secretId, username, password, createdOn, createdBy, modifiedOn, modifiedBy);
        }

        value = credentials;
    }
}

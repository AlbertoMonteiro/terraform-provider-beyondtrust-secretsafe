using MessagePack;

namespace BeyondTrust.SecretSafeProvider.Serialization;

/// <summary>
/// The MessagePack options of the provider. The resolver caches the formatters, so it is built once.
/// </summary>
public static class MessagePackOptions
{
    /// <summary>
    /// Uses the AOT chain, which has no runtime code generation. Terraform sends nil for any attribute
    /// (unknown values, imported state, partial config), so nullable annotations and required members
    /// are not enforced on read: the handlers validate what they need.
    /// </summary>
    public static MessagePackSerializerOptions Default { get; } = new(new MessagePackFormatterResolver(MessagePackFormatterFactory.DefaultAot)
    {
        ValidateNullableAnnotations = false,
        ValidateRequiredMembers = false,
    });
}

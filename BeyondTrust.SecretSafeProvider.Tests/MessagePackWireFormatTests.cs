using BeyondTrust.SecretSafeProvider.Models;
using BeyondTrust.SecretSafeProvider.Proto;
using BeyondTrust.SecretSafeProvider.Serialization;
using Google.Protobuf;
using MessagePack;

namespace BeyondTrust.SecretSafeProvider.Tests;

/// <summary>
/// Pins the bytes sent to Terraform. The expected values were written by MessagePack 3.1.4, so a
/// change of serializer version that alters the wire format fails here.
/// </summary>
public class MessagePackWireFormatTests
{
    private static string Hex<T>(T value) => Convert.ToHexString(SmartSerializer.Serialize(value).Msgpack.ToByteArray());

    [Test]
    public async Task Serialize_FolderCredentialWithOwners_MatchesV3Bytes()
    {
        // Arrange
        var sut = new FolderCredentialData
        {
            Id = "c1", FolderId = "f1", Title = "t", Username = "u", Password = "p", OwnerId = 1048,
            Owners = [new OwnerInfo(1048), new OwnerInfo(7)], ModifiedOn = "2026-10-14T18:57:27Z",
        };

        // Act
        var result = Hex(sut);

        // Assert
        await Assert.That(result).IsEqualTo("DE0011A26964A26331A9666F6C6465725F6964A26631A57469746C65A174AB6465736372697074696F6EC0A8757365726E616D65A175A870617373776F7264A170A86F776E65725F6964CD0418A66F776E6572739281A86F776E65725F6964CD041881A86F776E65725F696407AA637265617465645F6F6EC0AA637265617465645F6279C0AB6D6F6469666965645F6F6EB4323032362D31302D31345431383A35373A32375AAB6D6F6469666965645F6279C0A56F776E6572C0A6666F6C646572C0AB666F6C6465725F70617468C0AA6F776E65725F74797065C0A56E6F746573C0");
    }

    [Test]
    public async Task Serialize_FolderCredentialWithoutOwners_MatchesV3Bytes()
    {
        // Arrange
        var sut = new FolderCredentialData { FolderId = "f1", Title = "t", Username = "u", Password = "p" };

        // Act
        var result = Hex(sut);

        // Assert
        await Assert.That(result).IsEqualTo("DE0011A26964C0A9666F6C6465725F6964A26631A57469746C65A174AB6465736372697074696F6EC0A8757365726E616D65A175A870617373776F7264A170A86F776E65725F6964C0A66F776E657273C0AA637265617465645F6F6EC0AA637265617465645F6279C0AB6D6F6469666965645F6F6EC0AB6D6F6469666965645F6279C0A56F776E6572C0A6666F6C646572C0AB666F6C6465725F70617468C0AA6F776E65725F74797065C0A56E6F746573C0");
    }

    [Test]
    public async Task Serialize_FolderCredentials_MatchesV3Bytes()
    {
        // Arrange
        var sut = new FolderCredentialsData
        {
            FolderId = "f1",
            Credentials = new Dictionary<string, FolderCredentialEntry> { ["db"] = new("s1", "u", "p", "2026-10-01T00:00:00Z", "c") },
        };

        // Act
        var result = Hex(sut);

        // Assert
        await Assert.That(result).IsEqualTo("83A9666F6C6465725F6964A26631AB666F6C6465725F6E616D65C0AB63726564656E7469616C7381A2646287A97365637265745F6964A27331A8757365726E616D65A175A870617373776F7264A170AA637265617465645F6F6EB4323032362D31302D30315430303A30303A30305AAA637265617465645F6279A163AB6D6F6469666965645F6F6EC0AB6D6F6469666965645F6279C0");
    }

    [Test]
    public async Task Serialize_FolderCredentialsMetadata_MatchesV3Bytes()
    {
        // Arrange
        var sut = new FolderCredentialsMetadataData
        {
            FolderName = "app",
            Credentials = new Dictionary<string, FolderCredentialMetadataEntry> { ["db"] = new("s1", "2026-10-01T00:00:00Z") },
        };

        // Act
        var result = Hex(sut);

        // Assert
        await Assert.That(result).IsEqualTo("83A9666F6C6465725F6964C0AB666F6C6465725F6E616D65A3617070AB63726564656E7469616C7381A2646285A97365637265745F6964A27331AA637265617465645F6F6EB4323032362D31302D30315430303A30303A30305AAA637265617465645F6279C0AB6D6F6469666965645F6F6EC0AB6D6F6469666965645F6279C0");
    }

    [Test]
    public async Task Serialize_FolderResource_MatchesV3Bytes()
    {
        // Arrange
        var sut = new FolderResourceData { Name = "n", UserGroupId = 70000, OwnerId = 1 };

        // Act
        var result = Hex(sut);

        // Assert
        await Assert.That(result).IsEqualTo("86A26964C0A46E616D65A16EAB6465736372697074696F6EC0A86F776E65725F696401A9706172656E745F6964C0AD757365725F67726F75705F6964CE00011170");
    }

    [Test]
    public async Task Serialize_ProviderConfiguration_MatchesV3Bytes()
    {
        // Arrange
        var sut = new ProviderConfiguration { BaseUrl = "https://x", Insecure = true };

        // Act
        var result = Hex(sut);

        // Assert
        await Assert.That(result).IsEqualTo("87A572756E6173C0A36B6579C0A76261736555726CA968747470733A2F2F78A3707764C0A9636C69656E745F6964C0AD636C69656E745F736563726574C0A8696E736563757265C3");
    }

    [Test]
    public async Task Deserialize_RequiredAttributesSentAsNil_ReadsNullLikeV3()
    {
        // Arrange: what ClearUnknown or an imported state hands to the handlers
        var sut = new Dictionary<string, byte[]>
        {
            ["folder_id"] = [MessagePackCode.Nil],
            ["title"] = [MessagePackCode.Nil],
            ["username"] = [MessagePackCode.Nil],
            ["password"] = [MessagePackCode.Nil],
        };

        // Act
        var result = SmartSerializer.Deserialize<FolderCredentialData>(TerraformObject.Write(sut));

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.FolderId).IsNull();
        await Assert.That(result.Title).IsNull();
        await Assert.That(result.Password).IsNull();
        await Assert.That(result.Id).IsNull();
    }

    [Test]
    public async Task TerraformObject_ReadThenWrite_KeepsBytesOfUnknownAndNilValues()
    {
        // Arrange: { "a": unknown (fixext1), "b": nil, "c": "x" }
        byte[] bytes = [0x83, 0xA1, 0x61, 0xD4, 0x00, 0x00, 0xA1, 0x62, 0xC0, 0xA1, 0x63, 0xA1, 0x78];
        var sut = new DynamicValue { Msgpack = ByteString.CopyFrom(bytes) };

        // Act
        var result = TerraformObject.Write(TerraformObject.Read(sut)!);

        // Assert
        await Assert.That(Convert.ToHexString(result.Msgpack.ToByteArray())).IsEqualTo(Convert.ToHexString(bytes));
    }

    [Test]
    public async Task TerraformObject_ClearUnknown_TurnsExtensionIntoNil()
    {
        // Arrange: { "a": unknown (fixext1), "c": "x" }
        var sut = new DynamicValue { Msgpack = ByteString.CopyFrom([0x82, 0xA1, 0x61, 0xD4, 0x00, 0x00, 0xA1, 0x63, 0xA1, 0x78]) };

        // Act
        var result = TerraformObject.ClearUnknown(sut);

        // Assert
        await Assert.That(Convert.ToHexString(result.Msgpack.ToByteArray())).IsEqualTo("82A161C0A163A178");
    }
}

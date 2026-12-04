# Design Decisions & Lessons Learned

This document captures key architectural decisions and lessons learned during the development of the BeyondTrust Secret Safe Terraform provider.

## Terraform Plugin Protocol v5.10 Handshake

### The Handshake Line

When Terraform spawns the provider binary, it expects a single line on stdout before doing anything else. This line follows the format:

```
1|5|tcp|{host}:{port}|grpc|{tls_cert_base64}
```

Fields (pipe-delimited):
- `core_protocol_version` = `1`
- `plugin_protocol_version` = `5` (TPPv5.10)
- `network` = `tcp`
- `address` = `{host}:{port}` where the gRPC server is listening
- `protocol` = `grpc`
- `tls_cert` = Base64-encoded DER certificate (see below)

**Critical:** Nothing else may be written to stdout before this line, or Terraform will fail to parse the handshake.

### Base64 Encoding Without Padding

The certificate in the handshake must be base64-encoded **without padding**. This is because:

1. **go-plugin uses `base64.RawStdEncoding`** - The official HashiCorp go-plugin library (which Terraform uses) encodes certificates using raw standard encoding, which omits trailing `=` padding characters
2. **Provider must match this** - Our provider must remove trailing `=` characters to match Terraform's expectations

**Implementation:**

```csharp
var cert = Convert.ToBase64String(certificate.RawData)
    .Replace("\r", "")       // Remove any CR chars
    .Replace("\n", "")       // Remove any LF chars
    .TrimEnd('=');           // Remove trailing padding
var line = $"1|5|tcp|{address}|grpc|{cert}\n";
var bytes = System.Text.Encoding.ASCII.GetBytes(line);

using var stdout = Console.OpenStandardOutput();
stdout.Write(bytes);
stdout.Flush();
```

**Why this matters:** If padding characters are included, Terraform will fail to decode the certificate and refuse to connect. The error is cryptic ("certificate parse error") and difficult to debug without understanding this requirement.

## Native AOT Constraints

### Reflection-Free Code

Native AOT compilation with `PublishAot=true` and `TrimMode=full` means:

- **No reflection** - Cannot use `Type.GetType()`, `MethodInfo.Invoke()`, or similar runtime type inspection
- **No dynamic dispatch** - All method calls must be resolvable at compile-time
- **Serialization generators** - Must use source generators for JSON/MessagePack serialization

**Impact on our design:**
- Use `System.Text.Json` with `JsonSourceGenerationContext` for JSON serialization
- Use `MessagePack` 4 with its source generator and the AOT chain (`MessagePackFormatterFactory.DefaultAot`) for binary serialization
- Explicitly register all service types in dependency injection at startup
- Avoid generic reflection patterns in gRPC service implementation

### Binary Size & Startup Performance

With `OptimizationPreference=Size`:

- Final binary is ~22 MB (self-contained .NET runtime + statically-linked OpenSSL, no SDK or shared libraries needed at runtime)
- Startup is sub-second (no JIT, no assembly loading)
- The binary is fully static — no external runtime dependencies (see next section)

**Trade-off:** Slightly longer build time (compilation to native code) for dramatically faster runtime performance.

## Linux Distribution Targeting: Fully Static musl + Static OpenSSL

### The problem

The Terraform Registry exposes exactly **one** binary slot per `os_arch` (e.g. `linux_amd64`). That single binary must run on every Linux image where users invoke `terraform init`/`validate`/`plan`/`apply`. In our case the consumer images include:

- `gcr.io/.../tf-gsdk-docker:0.0.4` — Ubuntu 24.04 (glibc)
- `gcr.io/.../terraform:0.0.13` — Alpine 3.x (musl libc)
- HashiCorp's official `hashicorp/terraform` (Alpine, musl)
- Internal Debian/Ubuntu/RHEL build agents (glibc)
- Distroless / `FROM scratch` images used by some downstream pipelines

### Decision

Build a **fully-static musl binary with OpenSSL statically linked**. This is achieved with three .NET project properties:

```xml
<PublishAot>true</PublishAot>
<StaticExecutable>true</StaticExecutable>
<StaticOpenSslLinking>true</StaticOpenSslLinking>
<InvariantGlobalization>true</InvariantGlobalization>
```

Built against `linux-musl-x64` inside `mcr.microsoft.com/dotnet/sdk:10.0-alpine` with the native toolchain (`clang`, `gcc`, `build-base`, `zlib-dev`, `zlib-static`, `musl-dev`, `cmake`, `openssl-dev`, `openssl-libs-static`).

The resulting binary:

| Aspect | Value |
|---|---|
| `ldd` output | `statically linked` |
| Runtime dependencies | None (kernel only) |
| Works on Alpine (`apk` empty) | ✅ |
| Works on Debian/Ubuntu/RHEL | ✅ |
| Works on `FROM scratch` / distroless | ✅ (needs a CA bundle, see below) |

### Why this works now

Two relatively recent additions to the .NET Native AOT toolchain made this possible (see [dotnet/runtime nativeaot/docs/compiling.md](https://github.com/dotnet/runtime/blob/main/src/coreclr/nativeaot/docs/compiling.md)):

1. **`StaticOpenSslLinking=true`** — Statically links `libssl.a` + `libcrypto.a` into `System.Security.Cryptography.Native.OpenSsl.a`, which is then linked into the final binary. Removes the runtime `dlopen("libssl.so.3")` performed by the cryptography native shim — the historic blocker for distro-agnostic .NET binaries on Linux. This is required for `RSA.Create()`, `CertificateRequest`, and Kestrel's `SslStream` (mTLS to Terraform).
2. **`InvariantGlobalization=true`** — Disables ICU entirely. The provider does not perform culture-aware string operations (gRPC is binary, JSON dates are ISO-8601, all string comparisons are ordinal), so dropping ICU saves ~7–10 MB and removes another `dlopen` target. If this is ever changed to `false`, `StaticICULinking=true` + `EmbedIcuDataPath` must be added to keep the binary self-contained.

`StaticExecutable=true` produces a fully statically-linked PIE musl binary. Because musl supports true static linking (unlike glibc, which `dlopen`s NSS, locale, and timezone modules at runtime), and because we no longer have a runtime OpenSSL dependency, the result is truly portable across Linux distros.

### Trade-offs

**Pros:**

- Single binary, zero runtime dependencies beyond the kernel.
- Works on Alpine, Debian, Ubuntu, RHEL, distroless, `FROM scratch` — anywhere the Linux x64 ABI is honored.
- No more `gcompat` / `openssl` install instructions for Alpine users.
- Eliminates an entire class of "OpenSSL not found" / "GLIBC_2.X not found" / "fork/exec: no such file or directory" support issues.

**Cons (and how we accept them):**

- **Binary size grows from ~17 MB (dynamic glibc) to ~22 MB.** Acceptable — Terraform providers are downloaded once per registry cache, not per invocation.
- **OpenSSL CVE response now requires a provider rebuild + release** instead of `apk upgrade openssl` on the host. Documented as part of the release process; we rebuild on every .NET / OpenSSL package update.
- **Licensing:** OpenSSL v3 is Apache 2.0; static linking is treated as binary redistribution, so the license text must accompany the binary. The release workflow bundles `THIRD_PARTY_LICENSES/OPENSSL-LICENSE.txt` as `OPENSSL-LICENSE` inside the `linux_amd64` zip; `THIRD_PARTY_NOTICES.md` at the repo root documents this. Windows (Schannel) and macOS (SecureTransport) builds do not link OpenSSL and do not bundle the file.
- **Build host must be Alpine (musl).** `StaticExecutable=true` does not work against glibc — glibc itself is hostile to full static linking ([dotnet/runtime#100230](https://github.com/dotnet/runtime/issues/100230)).
- **`gcompat` is required inside the build image** so the glibc-only `protoc` shipped by `Grpc.Tools` can run during the build. It is **not** included in the final binary.
- **The CA bundle still comes from the host.** The provider validates the Secret Safe server certificate unless `insecure = true`, and the statically linked OpenSSL reads the trusted roots from `/etc/ssl/certs`. Images built `FROM scratch` must copy that directory in; distroless and regular distro images already ship it.

### Historical note: why we avoided this before

Earlier versions of this provider (≤ v0.0.17) shipped a glibc-targeted dynamic binary because at the time `StaticOpenSslLinking` was either unavailable or too immature to use in production. The provider also at one point shipped a partial-static musl build that crashed at startup with:

```
Unable to load shared library 'libSystem.Security.Cryptography.Native.OpenSsl' or one of its dependencies.
OpenSSL is required for algorithm 'RSAOpenSsl' but could not be found or loaded.
```

because the cryptography shim still `dlopen`'d a host `libssl.so.3` that didn't exist on minimal/distroless images. Long-running discussions in [dotnet/runtime#80654](https://github.com/dotnet/runtime/issues/80654) and [dotnet/runtime#83791](https://github.com/dotnet/runtime/issues/83791) tracked this exact pain point. `StaticOpenSslLinking` is the resolution.

### Deprecated escape hatch: BouncyCastle TLS

A previous version of this document discussed replacing `SslStream`/Kestrel's TLS layer with **BouncyCastle's `Org.BouncyCastle.Tls.TlsServerProtocol`** as the only path to a distro-agnostic, OpenSSL-free .NET provider. With `StaticOpenSslLinking=true` that motivation no longer applies, so the BouncyCastle path is no longer pursued. It remains a valid (if heavy) alternative if `StaticOpenSslLinking` ever regresses, but is not part of the current architecture.

## mTLS with Self-Signed Certificates

### Why Self-Signed?

The provider generates its own self-signed certificate at startup because:

1. **Trust is implicit** - Terraform spawns the provider; both are on the same machine
2. **No CA overhead** - No need for certificate authority or key management infrastructure
3. **Provider controls its own identity** - Each provider instance can have a unique certificate

### Certificate Lifecycle

1. Provider generates a new self-signed certificate on each startup (no persistence)
2. Certificate is embedded in the handshake and sent to Terraform
3. Terraform uses that specific certificate for all subsequent gRPC calls
4. Certificate is discarded when provider shuts down

### AllowAnyClientCertificate()

The server is configured with `AllowAnyClientCertificate()` because:

- Terraform presents a client certificate as part of mTLS
- We don't need to validate this certificate (Terraform is the only client)
- This simplifies certificate management at the cost of trusting that Terraform is running locally

## Slim Builder vs Full WebApplication Builder

### Debug Mode

In `DEBUG` configuration, we use the full `WebApplication.CreateBuilder()` because:

- Better logging and diagnostics during development
- Easier to attach debuggers
- Allows for extension and middleware addition if needed

### Release / AOT Mode

In `RELEASE` configuration, we use `WebApplication.CreateSlimBuilder()` because:

- Slim builder is compatible with Native AOT compilation
- Removes unnecessary middleware and features not used by gRPC services
- Results in smaller binary and faster startup

**Code pattern:**

```csharp
#if DEBUG
var builder = WebApplication.CreateBuilder(args);
#else
var builder = WebApplication.CreateSlimBuilder(args);
#endif
```

## Service Discovery & Configuration

### Singleton ProviderConfiguration

The `ProviderConfiguration` is registered as a singleton in DI because:

1. **Terraform calls `Configure` once** at initialization
2. **Configuration is shared** across all subsequent RPC calls
3. **Thread-safe mutations** via `ReplaceValues()` method

The singleton pattern ensures that when `Terraform5ProviderService.Configure()` is called, it updates the shared configuration object that all handlers see.

### API Client per Request

The `IBeyondTrustSecretSafe` API client is **NOT** singleton; it's created on-demand via `IBeyondTrustApiFactory` because:

1. **Session isolation** - Each operation gets a fresh authentication session
2. **No connection pooling needed** - gRPC/HTTP/2 handles multiplexing
3. **Clean separation** - Each operation is independent and self-contained

## Testing Strategy

### Aspire for Integration Tests

We use **Aspire** (`DistributedApplicationFactory`) for orchestrating integration tests because:

1. **Realistic environment** - Spins up actual provider server and mock API
2. **WireMock mocking** - No need to modify code for testing
3. **Clean isolation** - Each test run has fresh containers
4. **Readable test code** - Test infrastructure is declarative and clear

### WireMock for API Mocking

WireMock is used instead of in-memory mocking because:

1. **HTTP fidelity** - Tests exercise the real Refit HTTP client
2. **Exact API behavior** - Can mock status codes, headers, delays, etc.
3. **Easy to inspect** - WireMock admin API lets us verify requests
4. **Persisted mappings** - Mappings are JSON files, not C# code (DRY)

### Mapping Format and Pitfalls

WireMock mapping files have specific JSON structure requirements:

- `Request.Headers` must be an object, NOT an array
- `Response.Headers` must be an object
- `Request.Path` can be a string OR an object with matchers
- `Response.Body` is for plain text; `Response.BodyAsJson` for JSON

**Learning:** A typo in the header format caused WireMock to silently skip the entire mapping, resulting in 404 errors that were extremely hard to debug. Always validate mapping JSON against WireMock's schema.

## Refit HTTP Client

### Authorize Attribute Considerations

The `[Authorize("PS-Auth")]` attribute in Refit is designed for bearer token patterns. For custom authorization schemes:

- The attribute name becomes the scheme name
- Custom `AuthenticationHandler` middleware would be needed for non-standard schemes
- For simple cases, consider using headers directly instead of the attribute

### Multipart File Uploads

File uploads to BeyondTrust Secret Safe use multipart form data. With Refit:

```csharp
[Multipart]
[Post("{endpoint}")]
public Task<SecretResponse> CreateFileSecret(
    string folderId,
    [AliasAs("SecretMetadata")] CreateSecretFileRequest metadata,
    [AliasAs("File")] StreamPart file);
```

The `[AliasAs]` attribute maps C# parameter names to form field names, allowing structured request bodies alongside file uploads.

## Authentication Modes

The provider accepts either an API key (`key` + `runas`, optionally `pwd`) or OAuth client credentials (`client_id` + `client_secret`). The two modes behave differently against the API:

| | API key | OAuth |
| --- | --- | --- |
| Authentication | `SignAppin` opens a cookie session, `Signout` closes it | `Authorization: Bearer` on every request |
| Default owner | `UserId` returned by `SignAppin` | `_clientUserId` claim of the access token |

### Bearer Token in a DelegatingHandler

`OAuthBearerHandler` is added to the `HttpClient` only in OAuth mode. Adding an `[Authorize("Bearer")]` parameter to each Refit method would touch every endpoint and break API key mode. With the handler, `IBeyondTrustSecretSafe` stays the same and the API key path is unchanged.

The token is requested on first use and kept for the lifetime of the handler. `CreateApi()` runs once per operation, so there is no expiry logic to maintain.

The token request does not go through Refit. Refit's URL-encoded body formatter reflects over object properties, which is risky with `TrimMode=full`. `FormUrlEncodedContent` plus `Json.Default` has no such dependency.

### Owner from the Token Claims

Without `SignAppin` there is no `UserId` response, but the token carries the same ID in the `_clientUserId` claim. The claim is only read when a write has no `owner_id`, and `IBeyondTrustApiFactory.GetOAuthUserId` caches it for the provider process, since the user behind a `client_id` does not change. This costs one extra token request per process.

The factory requests its own token because the one in use lives inside the `HttpClient` pipeline of each operation. The signature is not validated: the token comes straight from the token endpoint and only decides a default that the API authorizes anyway.

### Validation in Configure

Authentication arguments are validated in `Configure`, not in `PrepareProviderConfig`. During validation Terraform can send unknown values, which fail to deserialize into `string`. Combining both modes is an error instead of a silent precedence, so the provider never authenticates with an identity the user did not expect.

## Resource Lifecycle

Plan and apply work on raw msgpack values because they must carry what the typed models cannot represent.

### Unknown Values

`ResourcePlanner` marks computed attributes as unknown when planning. Without that, Terraform plans `id = null` and rejects the real ID after apply with "Provider produced inconsistent result". On update the `id` and an `owner_id` chosen earlier keep their prior value, and a plan without changes is returned as it came, so a clean state produces no diff.

Unknown values are msgpack extensions, which fail to deserialize into `string` or `long?`. `ApplyResourceChange` turns them into null with `TerraformObject.ClearUnknown` before calling the handlers.

### Values Terraform Must Get Back

After apply, every attribute set in the configuration must keep the planned value, or Terraform rejects the result. The handlers therefore return planned values for configured attributes and use the API response only for computed ones. On read, an empty `Description` from the API keeps the null from the state, otherwise an unset description would show a permanent diff.

### Destroy and Replace

Terraform plans a null object when destroying, so handlers must check for it before anything else. File secrets have no update: every configurable attribute is in `FolderFileSecretData.ReplaceAttributes`, and a change replaces the secret.

### MessagePack Options

Every MessagePack call goes through `MessagePackOptions.Default`, built once on `MessagePackFormatterFactory.DefaultAot`, which has no runtime code generation. MessagePack 4 checks nullable annotations and `required` members on read by default. The provider turns both checks off: Terraform sends nil for any attribute (an unknown value cleared by `ClearUnknown`, an imported state, a partial configuration), and MessagePack 3 read those as null. The handlers validate what they need.

### Collections in the Schema Format

`OwnerInfoListFormatter`, `FolderCredentialMapFormatter` and `FolderCredentialMetadataMapFormatter` write the `list(object)` and `map(object)` the schema declares, with its snake_case attribute names, which the formatter of a record would not produce. They are generic over the MessagePack buffers and referenced as open generics (`typeof(OwnerInfoListFormatter<,>)`). The strings they write are the wire form itself, so they suppress `MsgPack104`.

Under MessagePack 3 these formatters also avoided the reflection-built formatter of `IList<T>`, which failed in Native AOT with a `MissingMethodException`. `MessagePackWireFormatTests` pins the bytes written by MessagePack 3.1.4, so a serializer upgrade that changes what Terraform receives fails there. Test collections on the published binary as well, not only in the test suite.

## Ephemeral Resources

Data sources store what they read in the state, in plain text. Ephemeral resources (Terraform 1.10+) hand the value over during the run and keep it out of the state and the plan.

### Protocol 5 Is Enough

Ephemeral resources do not need protocol 6. They need a newer minor version of protocol 5, so `tfplugin5.2.proto` became `tfplugin5.10.proto`, taken from a Terraform release tag. The handshake carries only the major version and stays `1|5|...`. Terraform learns about ephemeral resources from `ephemeral_resource_schemas` in the `GetSchema` response.

RPCs the provider does not use stay `Unimplemented`, inherited from `ProviderBase`.

### Same Names and Schemas as the Data Sources

`secretsafe_credential_data` and `secretsafe_download_file_data` exist both as data sources and as ephemeral resources. The two namespaces are separate, so migrating means changing `data` to `ephemeral`. Both kinds share the read logic in `BeyondTrustSessionExtensions` and the models, which already work under Native AOT.

The data sources stay. Ephemeral values are only accepted in some places, such as write-only arguments and `provider` blocks, so they do not replace every use.

### Open, Renew and Close

- **Open** does all the work. The API key session opens and closes inside it.
- **Renew** is never called: secrets are static values with no lease, so open returns no `renew_at`.
- **Close** has nothing to release, but it must exist because Terraform calls it.
- **Validate** does not deserialize the configuration. `secret_id` can be unknown there, and Terraform only calls open once the configuration is fully known.

### Not Covered: Write-Only Arguments

`secretsafe_folder_credential` and `secretsafe_folder_file` still store the secret they write in the state. Avoiding that needs write-only arguments (Terraform 1.11+), which can be added later without a breaking change.

## Error Handling

### SignAppin Failure = Cascading Failures

In all operations, if `SignAppin` fails, subsequent API calls will fail. Therefore:

1. **Fail fast on auth failure** - Don't attempt to recover
2. **Return diagnostic** - Include the SignAppin error in the response
3. **Clean up gracefully** - Don't call Signout if SignAppin failed

### Folder Deletion with Conflicts

Attempting to delete a folder with secrets returns HTTP 409 Conflict. This is expected behavior and must be handled:

```csharp
if (deleteResponse.StatusCode == System.Net.HttpStatusCode.Conflict)
{
    return new ApplyResourceChange.Types.Response
    {
        Diagnostics = { new Diagnostic { ... } }
    };
}
```

The 409 is not an error; it's a feature to prevent data loss.

## Summary

Key takeaways for maintaining and extending this provider:

1. **Handshake is critical** - The base64 padding issue is non-obvious and breaks silently
2. **AOT has limits** - No reflection means explicit wiring and source generation
3. **Testing needs real infrastructure** - Integration tests with Aspire + WireMock are worth the complexity
4. **Configuration as singleton** - Shared mutable state requires careful coordination
5. **Error handling is domain-specific** - Understand BeyondTrust API semantics (e.g., 409 = expected)

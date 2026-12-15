# Cryptography: Complete Reference

Packages: `Azure.Identity`, `Azure.Security.KeyVault.Keys`, `Azure.Security.KeyVault.Secrets`. Pin versions per `.csproj` (D-17). Everything else is `System.Security.Cryptography`.

---

## 1. Key inventory

| Name in Key Vault | Type | Purpose | Used by | Rotation |
|---|---|---|---|---|
| `crewvoice-hmac-participation` | Secret (32+ random bytes, base64) | `part_key` | Identity | Between rounds (participation is per round and deleted at close) |
| `crewvoice-hmac-owner` | Secret | `owner_key` | Identity | Rare; lazy re-key of the owner index (§7) |
| `crewvoice-envelope-seal` | Secret | HMAC seal over every envelope blob | BuildingBlocks crypto | With a dual-verify window |
| `crewvoice-responses-kek` | Key, RSA 3072 | Wraps DEKs for answers/results | Responses | Key Vault key versions; old versions kept for unwrap |
| `crewvoice-conversations-kek` | Key, RSA 3072 | Wraps DEKs for items/replies/owner index | Conversations | Same |

Rules:
- **One secret per purpose.** Participation, owner and seal secrets are never the same value, never derived from each other.
- One KEK per encrypting module, so a leak or bug in one module's path doesn't expose the other.
- No humans have `get` on the HMAC secrets or `unwrapKey` on the KEKs in production.
- Names are proposals until the Terraform for Key Vault exists.

---

## 2. Key Vault access

```csharp
// BuildingBlocks.Infrastructure/Cryptography/CryptographyRegistration.cs
public static IServiceCollection AddCrewVoiceCryptography(this IServiceCollection services, IConfiguration configuration)
{
    services.AddOptions<CryptoOptions>().Bind(configuration.GetSection("Crypto")).ValidateDataAnnotations().ValidateOnStart();

    services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());   // Managed Identity in Azure, dev login locally
    services.AddSingleton(sp => new SecretClient(sp.GetRequiredService<IOptions<CryptoOptions>>().Value.VaultUri,
        sp.GetRequiredService<TokenCredential>()));
    services.AddSingleton<IKeyWrapper, KeyVaultKeyWrapper>();     // wrap locally with cached public key, unwrap in Key Vault
    services.AddSingleton<ISecretRing, KeyVaultSecretRing>();     // HMAC + seal secrets, versioned, cached in memory
    services.AddSingleton<IEnvelopeCipher, EnvelopeCipher>();
    return services;
}
```

```json
"Crypto": {
  "VaultUri": "https://<vault-name>.vault.azure.net/",
  "Secrets": {
    "Participation": { "Name": "crewvoice-hmac-participation", "CurrentVersion": 1 },
    "Owner":         { "Name": "crewvoice-hmac-owner",         "CurrentVersion": 1 },
    "Seal":          { "Name": "crewvoice-envelope-seal",      "CurrentVersion": 1 }
  },
  "Keks": { "Responses": "crewvoice-responses-kek", "Conversations": "crewvoice-conversations-kek" }
}
```

- `KeyVersion` in the database is a small integer (1, 2, …). The secret ring maps it to a Key Vault secret version via tags or a config map. Never store Key Vault URLs/versions in anonymous rows beyond the key id inside the envelope header.
- RBAC for the app's identity: **Key Vault Secrets User** (secrets), **Key Vault Crypto User** (wrap/unwrap on the KEKs). Terraform change, raised separately.
- Cache secrets and the KEK public key in memory (e.g. 1 h) and refresh in the background. Never put secrets into `IConfiguration` (they would show up in configuration dumps) and never log them.

---

## 3. HMAC keys (Identity)

Formula (per `anonymity.md`): `key = HMAC(K_purpose, purpose ‖ subject_id ‖ scope_id)`.

```csharp
// Identity.Infrastructure/Keys/HmacParticipationKeyProvider.cs
internal sealed class HmacParticipationKeyProvider(ICurrentUserIdentity identity, ISecretRing secrets)
    : IParticipationKeyProvider
{
    public async Task<ParticipationKey> GetPartKeyAsync(Guid roundId, CancellationToken ct = default)
    {
        var oid = identity.RequireEmployeeOid();                       // internal to Identity; never leaves it
        var (version, secret) = await secrets.GetCurrentAsync(SecretPurpose.Participation, ct);
        var value = Hmac.Compute(secret, $"crewvoice:participation:v{version}", roundId.ToString("N"), oid.ToString("N"));
        return new ParticipationKey(value, version);
    }
}

// BuildingBlocks.Infrastructure/Cryptography/Hmac.cs
public static class Hmac   // used only by Identity's key providers (architecture test)
{
    public static byte[] Compute(ReadOnlySpan<byte> secret, params string[] parts)
    {
        // Length-prefix each part so ("ab","c") and ("a","bc") can never collide.
        using var buffer = new MemoryStream();
        foreach (var part in parts)
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            buffer.Write(BitConverter.GetBytes(bytes.Length));
            buffer.Write(bytes);
        }
        return HMACSHA256.HashData(secret, buffer.ToArray());   // 32 bytes → bytea
    }
}
```

| Key | Formula | Secret |
|---|---|---|
| Participation | `HMAC(K_part, "crewvoice:participation:v{n}" ‖ round_id ‖ oid)` | `crewvoice-hmac-participation` |
| Owner | `HMAC(K_owner, "crewvoice:owner:v{n}" ‖ oid)` | `crewvoice-hmac-owner` |

- The `oid` is the immutable Entra object id from the validated token (`oid` claim) plus a tenant check. Never use UPN or email (they change and are personal data).
- Comparisons happen in PostgreSQL on `bytea`; in memory use `CryptographicOperations.FixedTimeEquals`.

---

## 4. Key types that can't leak

```csharp
// Identity.Contracts/Keys/ParticipationKey.cs   (Contracts has no references: plain BCL only)
[JsonConverter(typeof(NeverSerializeConverter<ParticipationKey>))]
public sealed class ParticipationKey
{
    public ParticipationKey(byte[] value, int keyVersion) { Value = value; KeyVersion = keyVersion; }
    public byte[] Value { get; }
    public int KeyVersion { get; }
    public override string ToString() => "ParticipationKey([redacted])";
}

public sealed class NeverSerializeConverter<T> : JsonConverter<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException($"{typeof(T).Name} must never be deserialised.");
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        throw new NotSupportedException($"{typeof(T).Name} must never be serialised.");
}
```

`OwnerKey` is identical. Not `record`s: a record's generated `ToString()` would print the bytes. Architecture tests check that no type in an `*.Api` assembly or in a Hangfire job's arguments references these types.

---

## 5. Envelope encryption

### Interface (`BuildingBlocks.Application.Cryptography`)

```csharp
public interface IEnvelopeCipher
{
    Task<byte[]> EncryptAsync(ReadOnlyMemory<byte> plaintext, EnvelopePurpose purpose, Guid associatedData, CancellationToken ct = default);
    Task<byte[]> DecryptAsync(ReadOnlyMemory<byte> envelope, EnvelopePurpose purpose, Guid associatedData, CancellationToken ct = default);
    IEnvelopeSession BeginSession(EnvelopePurpose purpose);   // one DEK for many rows (close-round)
}

public enum EnvelopePurpose { SurveyAnswers, RoundResults, FeedbackItem, FeedbackReply, OwnerIndex }
```

### Blob format (self-describing, one `bytea` column)

```
[format version: 1 byte]
[purpose: 1 byte]
[KEK id length + KEK id incl. Key Vault key version]
[wrapped DEK length + wrapped DEK (RSA-OAEP-256)]
[nonce: 12 bytes]
[tag: 16 bytes]
[ciphertext]
[seal: 32 bytes = HMAC-SHA256(K_seal, everything above)]
```

- **AES-256-GCM** with a random 96-bit nonce per encryption (`RandomNumberGenerator`). Never reuse a nonce with the same DEK.
- **AAD** = format version ‖ purpose ‖ `associatedData` (round id for answers, item id for item/reply text, owner-index row id). A ciphertext copied into another round or item fails to decrypt.
- **Wrap locally** with the cached KEK public key (`RSA-OAEP-256`), so encrypting needs no Key Vault call. **Unwrap only in Key Vault** (`CryptographyClient.UnwrapKeyAsync`).
- **Seal**: the public KEK alone would let a DBA forge rows; the HMAC seal with an app-held secret prevents that. Verify the seal before decrypting (`FixedTimeEquals`).
- **Padding**: plaintext is padded to a bucket size (e.g. next multiple of 256 bytes, with a length prefix) before encryption, so ciphertext length doesn't reveal which option or how long an answer was.
- Unwrapped DEKs are cached in memory for a short time (minutes), keyed by the hash of the wrapped DEK, and zeroed on eviction (`CryptographicOperations.ZeroMemory`).

---

## 6. DEK strategy per data type

| Data | DEK | Why |
|---|---|---|
| `response_staging.encrypted_payload` | New DEK per row (wrapped locally, no Key Vault call at submit) | Submissions are independent; no shared state |
| `response.encrypted_payload` | One DEK per round, created at close (`BeginSession`) | Close decrypts all staging anyway; HR reading results then needs one unwrap per round |
| `round_result.aggregate_results` | Same round DEK, or plain JSON totals (they aren't per-person) | Team choice; never readable below the threshold either way |
| `item.encrypted_text`, `reply.encrypted_text` | DEK per item (shared by its reply) | Items are read one by one |
| `owner_index.encrypted_item_ids` | New DEK on each rewrite | Small; rewritten on every send |

This is the rules' "DEK per batch or thread", made concrete (C-9).

Close-round re-encryption, in the close transaction:

```csharp
await using var session = cipher.BeginSession(EnvelopePurpose.SurveyAnswers);      // one DEK, one wrap
foreach (var row in Shuffle(stagingRows, RandomNumberGenerator.GetInt32))
{
    var plaintext = await cipher.DecryptAsync(row.EncryptedPayload, EnvelopePurpose.SurveyAnswers, roundId, ct);
    aggregates.Add(AnswerSet.FromPaddedBytes(plaintext.Span));
    db.Responses.Add(Response.Create(ids.NewId(), roundId, session.Encrypt(plaintext, roundId)));
    CryptographicOperations.ZeroMemory(plaintext.Span);
}
```

---

## 7. Rotation

| What | How |
|---|---|
| KEK | Create a new Key Vault key version. New envelopes use it; old envelopes carry their KEK version and unwrap with it. Optional re-wrap job (not in the MVP, per the review). |
| Participation secret | New version in Key Vault, bump `CurrentVersion`. Safe between rounds; during an open round keep both versions and check both in the duplicate test (rows store `key_version`). |
| Owner secret | New version; `GetOwnerKeyCandidatesAsync()` returns current + previous; when an index is found under the previous version, re-key it in the same transaction as the next send/read. |
| Seal secret | Verify with current and previous during a window; new blobs use current. |

Never delete an old key/secret version while any row still references it.

---

## 8. Local development and tests

- Local dev: `DefaultAzureCredential` against a dev Key Vault, **or** a local provider (`Crypto:Mode = Local`) that generates RSA/HMAC material in memory at startup. The local provider must refuse to start outside `Development`/tests.
- Tests: in-memory key wrapper and secret ring with fixed test keys; never real Key Vault from CI unit tests.
- Test vectors: same input → same HMAC; different purpose → different HMAC; tampered ciphertext, tag, AAD, seal or header → decryption fails; ciphertext lengths equal within a padding bucket.

---

## 9. Don'ts

- Don't use `HMACSHA256`, `Aes`, `AesGcm` or `RSA` directly in module code: go through `IEnvelopeCipher` and Identity's key providers.
- Don't reuse a secret across purposes or derive one purpose's secret from another's.
- Don't hash identities without a secret (plain SHA-256 of an `oid` is reversible by enumeration).
- Don't log, return, serialise or put in job arguments: secrets, DEKs, keys, ciphertext, plaintext.
- Don't put secrets in `appsettings*.json`, user code, tests with real values, or `IConfiguration`.
- Don't use ECB/CBC without authentication, static nonces, or `Random` for anything security-related.

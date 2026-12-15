---
name: crewvoice-dotnet-cryptography
description: Use this skill when the user asks to "encrypt", "decrypt", "envelope encryption", "add a KEK", "data encryption key", "HMAC", "blind index", "participation key", "owner key", "hash an identifier", "Key Vault", "Managed Identity", "rotate a key", "key version", "AES-GCM", "store secrets", or asks how cryptography and key management work in the Crew Voice backend.
---

# Cryptography: HMAC, Envelope Encryption, Key Vault

Crew Voice uses two primitives, each with keys separated by purpose:

- **HMAC-SHA256** with app-held secrets from Key Vault, for pseudonymous keys: participation key (per round) and owner key. One-way; the same person + scope always gives the same key; different purposes can never be compared.
- **Envelope encryption** (AES-256-GCM data keys wrapped by an RSA key-encryption key in Key Vault) for answers, feedback text and replies.

Load `references/crypto-patterns.md` for:

1. **Key inventory**: every secret/key, purpose, owner module, rotation
2. **Key Vault access**: Managed Identity, `DefaultAzureCredential`, RBAC roles, caching
3. **HMAC keys**: derivation formula, domain separation, versions
4. **Key types**: `ParticipationKey`/`OwnerKey` that can't be logged or serialised
5. **Envelope encryption**: blob format, AAD, padding, seal, `IEnvelopeCipher`
6. **DEK strategy per data type**, including the close-round re-encryption
7. **Rotation**
8. **Local development and tests**
9. **Don'ts**

## How to use

1. Load `references/crypto-patterns.md`.
2. Use `IEnvelopeCipher` and the Identity key providers. **Never roll your own crypto** and never call `Aes`/`HMACSHA256` directly from module code.
3. New purpose? Add a new secret/key and a new purpose constant. Never reuse another purpose's key.
4. Add the `privacy-review` label; Key Vault resources and RBAC go to Terraform as a separate infra change.

---

Design source: diagrams A/B (Key Vault holds encryption keys and HMAC secrets, read by Managed Identity) and the draft architecture doc §3.2–3.3 (envelope format, length padding, HMAC over the blob, per-purpose keys), which `.claude/rules/anonymity.md` also requires (`EnvelopeCipher` in BuildingBlocks).

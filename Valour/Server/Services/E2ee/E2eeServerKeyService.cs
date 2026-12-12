using Microsoft.AspNetCore.DataProtection;
using Valour.Config.Configs;
using Valour.Sdk.E2ee;

namespace Valour.Server.Services;

/// <summary>
/// Manages the signing key this server uses to attest to messages it seals to
/// channel keys: webhook messages, system messages, and history written before
/// a channel was encrypted. Clients verify the attestation when they open such
/// a message, and the server verifies it again when the message is reported.
/// </summary>
public class E2eeServerKeyService
{
    private const string ProtectorPurpose = "Valour.E2ee.ServerAttestationKey";
    private const string HeldKeyPurpose = "Valour.E2ee.HeldChannelKey";

    /// <summary>
    /// How long the published key list is reused before it is read again, so
    /// every instance sharing the database publishes the same keys.
    /// </summary>
    private static readonly TimeSpan PublicKeyRefresh = TimeSpan.FromMinutes(1);

    private static readonly SemaphoreSlim CreateLock = new(1, 1);
    private sealed record SigningKey(string KeyId, byte[] Seed, byte[] PqSeed);
    private static volatile SigningKey _activeKey;
    private static volatile PublicKeyList _publicKeys;

    private sealed record PublicKeyList(Dictionary<string, byte[]> Keys, DateTime LoadedAt);

    private readonly ValourDb _db;
    private readonly IDataProtector _protector;
    private readonly IDataProtector _heldKeyProtector;

    public E2eeServerKeyService(ValourDb db, IDataProtectionProvider dataProtection)
    {
        _db = db;
        _protector = dataProtection.CreateProtector(ProtectorPurpose);
        _heldKeyProtector = dataProtection.CreateProtector(HeldKeyPurpose);
    }

    /// <summary>Protects a server-created channel key while no member holds it.</summary>
    public string ProtectHeldSecret(byte[] secret) => _heldKeyProtector.Protect(Convert.ToBase64String(secret));

    public byte[] UnprotectHeldSecret(string protectedSecret) =>
        Convert.FromBase64String(_heldKeyProtector.Unprotect(protectedSecret));

    /// <summary>
    /// Stores attestation public keys from the node a planet moved from, so
    /// messages it sealed still verify here.
    /// </summary>
    public async Task ImportPublicKeysAsync(IReadOnlyDictionary<string, byte[]> keys)
    {
        if (keys is null || keys.Count == 0)
            return;

        var ids = keys.Keys.ToList();
        var known = await _db.E2eeServerKeys.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => x.Id).ToListAsync();
        foreach (var (id, publicKey) in keys)
        {
            if (known.Contains(id) || string.IsNullOrEmpty(id) || id.Length > 64 ||
                !E2eeCrypto.IsValidServerPublicKey(publicKey))
                continue;

            _db.E2eeServerKeys.Add(new Valour.Database.E2eeServerKey
            {
                Id = id,
                PublicKey = publicKey,
                Active = false,
                CreatedAt = DateTime.UtcNow
            });
        }

        await _db.SaveChangesAsync();
        _publicKeys = null;
    }

    /// <summary>
    /// Signs data with the active key, creating one on first use.
    /// </summary>
    public async Task<(string KeyId, Func<byte[], byte[]> Sign)> GetSignerAsync()
    {
        var key = await GetActiveKeyAsync();
        return (key.KeyId, data => E2eeCrypto.Sign(key.Seed, key.PqSeed, data));
    }

    public async Task<Dictionary<string, byte[]>> GetPublicKeysAsync()
    {
        var cached = _publicKeys;
        if (cached is not null && DateTime.UtcNow - cached.LoadedAt < PublicKeyRefresh)
            return cached.Keys;

        var keys = await _db.E2eeServerKeys.AsNoTracking()
            .Select(x => new { x.Id, x.PublicKey })
            .ToDictionaryAsync(x => x.Id, x => x.PublicKey);
        _publicKeys = new PublicKeyList(keys, DateTime.UtcNow);
        return keys;
    }

    public async Task<byte[]> GetPublicKeyAsync(string keyId)
    {
        var keys = await GetPublicKeysAsync();
        if (keys.TryGetValue(keyId ?? string.Empty, out var key))
            return key;

        // Another node may have created a key since this node cached the list.
        // Unknown IDs reload the list at most every few seconds.
        if (_publicKeys is { } cached && DateTime.UtcNow - cached.LoadedAt < TimeSpan.FromSeconds(5))
            return null;
        _publicKeys = null;
        keys = await GetPublicKeysAsync();
        return keys.GetValueOrDefault(keyId ?? string.Empty);
    }

    private async Task<SigningKey> GetActiveKeyAsync()
    {
        var pqEnabled = E2eeConfig.Current?.PostQuantumEnabled ?? false;
        if (_activeKey is { } cached && (cached.PqSeed is not null) == pqEnabled)
            return cached;

        await CreateLock.WaitAsync();
        try
        {
            if (_activeKey is { } rechecked && (rechecked.PqSeed is not null) == pqEnabled)
                return rechecked;

            var activeKeys = await _db.E2eeServerKeys.AsNoTracking()
                .Where(x => x.Active && x.PrivateKeyProtected != null)
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            foreach (var existing in activeKeys)
            {
                var raw = Convert.FromBase64String(_protector.Unprotect(existing.PrivateKeyProtected));
                if (pqEnabled && raw.Length == E2eeCrypto.KeySize + E2eeCrypto.MlDsa65SeedSize)
                {
                    return _activeKey = new SigningKey(existing.Id, raw[..E2eeCrypto.KeySize], raw[E2eeCrypto.KeySize..]);
                }

                if (!pqEnabled && raw.Length == E2eeCrypto.KeySize)
                {
                    return _activeKey = new SigningKey(existing.Id, raw, null);
                }
            }

            // Two instances sharing a database that start signing at the same
            // moment can each create a key here. Their key IDs come from
            // different public keys, so both rows are stored and stay active.
            // That is harmless: every attestation names the key that signed
            // it, both public keys are published, and an instance that starts
            // later uses the newest one.
            var (newSeed, edPublicKey) = E2eeCrypto.GenerateEd25519();
            byte[] newPqSeed = null;
            byte[] publicKey;
            byte[] storedSeed;
            if (pqEnabled)
            {
                var (pqSeed, pqPublicKey) = E2eeCrypto.GenerateMlDsa65();
                newPqSeed = pqSeed;
                publicKey = E2eeCrypto.EncodeServerPublicKey(edPublicKey, pqPublicKey);
                storedSeed = E2eeCrypto.Concat(newSeed, pqSeed);
            }
            else
            {
                publicKey = edPublicKey;
                storedSeed = newSeed;
            }

            var keyId = "srv-" + Base64Url.Encode(E2eeCrypto.Sha256(publicKey).AsSpan(0, 12));
            _db.E2eeServerKeys.Add(new Valour.Database.E2eeServerKey
            {
                Id = keyId,
                PublicKey = publicKey,
                PrivateKeyProtected = _protector.Protect(Convert.ToBase64String(storedSeed)),
                Active = true,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();

            _publicKeys = null;
            return _activeKey = new SigningKey(keyId, newSeed, newPqSeed);
        }
        finally
        {
            CreateLock.Release();
        }
    }
}

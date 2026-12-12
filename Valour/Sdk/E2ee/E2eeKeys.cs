using System.Text;

namespace Valour.Sdk.E2ee;

/// <summary>
/// Public keys that identify one of a user's devices. The device ID is derived
/// from the signing key(s) so it cannot be reassigned to a different key.
/// Classical devices have null PQ keys; post-quantum hybrid devices carry both
/// ML-DSA-65 signing and ML-KEM-768 encryption public keys.
/// </summary>
public sealed record DevicePublicKeys(
    string DeviceId,
    byte[] SignPublicKey,
    byte[] EncryptPublicKey,
    byte[] PqSignPublicKey = null,
    byte[] PqEncryptPublicKey = null)
{
    public bool HasPostQuantum => PqSignPublicKey is { Length: > 0 } && PqEncryptPublicKey is { Length: > 0 };

    public static string DeriveDeviceId(byte[] signPublicKey, byte[] pqSignPublicKey = null) =>
        pqSignPublicKey is { Length: > 0 }
            ? Base64Url.Encode(E2eeCrypto.Sha256(E2eeCrypto.Utf8("valour-e2ee/device-id/v2"), signPublicKey,
                pqSignPublicKey).AsSpan(0, 16))
            : Base64Url.Encode(E2eeCrypto.Sha256(E2eeCrypto.Utf8("valour-e2ee/device-id/v1"), signPublicKey)
                .AsSpan(0, 16));

    /// <summary>
    /// A short fingerprint of the device's public keys, used in device-linking QR codes.
    /// </summary>
    public byte[] Fingerprint() => HasPostQuantum
        ? E2eeCrypto.Sha256(E2eeCrypto.Utf8("valour-e2ee/device-fingerprint/v2"), SignPublicKey, EncryptPublicKey,
            PqSignPublicKey, PqEncryptPublicKey).AsSpan(0, 16).ToArray()
        : E2eeCrypto.Sha256(E2eeCrypto.Utf8("valour-e2ee/device-fingerprint/v1"), SignPublicKey, EncryptPublicKey)
            .AsSpan(0, 16).ToArray();

    public void Validate()
    {
        if (SignPublicKey?.Length != E2eeCrypto.KeySize || EncryptPublicKey?.Length != E2eeCrypto.KeySize)
            throw new E2eeFormatException("Invalid device public keys.");

        var hasPqSign = PqSignPublicKey is { Length: > 0 };
        var hasPqEnc = PqEncryptPublicKey is { Length: > 0 };
        if (hasPqSign != hasPqEnc)
            throw new E2eeFormatException("Incomplete post-quantum device public keys.");
        if (hasPqSign && (PqSignPublicKey.Length != E2eeCrypto.MlDsa65PublicKeySize ||
                          PqEncryptPublicKey.Length != E2eeCrypto.MlKem768PublicKeySize))
            throw new E2eeFormatException("Invalid post-quantum device public keys.");

        var expectedId = DeriveDeviceId(SignPublicKey, hasPqSign ? PqSignPublicKey : null);
        if (DeviceId != expectedId)
            throw new E2eeVerificationException("Device ID does not match its signing key.");
    }
}

/// <summary>
/// The private keys of the device this client is running on. They never leave
/// the device.
/// </summary>
public sealed class DeviceKeyPair
{
    public string DeviceId { get; }
    public byte[] SignSeed { get; }
    public byte[] SignPublicKey { get; }
    public byte[] EncryptPrivateKey { get; }
    public byte[] EncryptPublicKey { get; }
    public byte[] PqSignSeed { get; }
    public byte[] PqSignPublicKey { get; }
    public byte[] PqEncryptSeed { get; }
    public byte[] PqEncryptPublicKey { get; }
    public bool HasPostQuantum => PqSignSeed is not null && PqEncryptSeed is not null;

    private DeviceKeyPair(byte[] signSeed, byte[] encryptPrivateKey, byte[] pqSignSeed = null,
        byte[] pqEncryptSeed = null)
    {
        SignSeed = signSeed;
        SignPublicKey = E2eeCrypto.Ed25519PublicKey(signSeed);
        EncryptPrivateKey = encryptPrivateKey;
        EncryptPublicKey = E2eeCrypto.X25519PublicKey(encryptPrivateKey);

        if (pqSignSeed is not null || pqEncryptSeed is not null)
        {
            if (pqSignSeed is null || pqEncryptSeed is null)
                throw new E2eeFormatException("Incomplete post-quantum device keys.");
            PqSignSeed = pqSignSeed;
            PqSignPublicKey = E2eeCrypto.MlDsa65PublicKey(pqSignSeed);
            PqEncryptSeed = pqEncryptSeed;
            PqEncryptPublicKey = E2eeCrypto.MlKem768PublicKey(pqEncryptSeed);
        }

        DeviceId = DevicePublicKeys.DeriveDeviceId(SignPublicKey, PqSignPublicKey);
    }

    /// <summary>Generates a hybrid post-quantum device key pair (Ed25519 + ML-DSA-65, X25519 + ML-KEM-768).</summary>
    public static DeviceKeyPair Generate() => new(
        E2eeCrypto.RandomBytes(E2eeCrypto.KeySize),
        E2eeCrypto.RandomBytes(E2eeCrypto.KeySize),
        E2eeCrypto.RandomBytes(E2eeCrypto.MlDsa65SeedSize),
        E2eeCrypto.RandomBytes(E2eeCrypto.MlKem768SeedSize));

    /// <summary>Generates a classical-only device key pair (for legacy compatibility tests).</summary>
    public static DeviceKeyPair GenerateClassical() =>
        new(E2eeCrypto.RandomBytes(E2eeCrypto.KeySize), E2eeCrypto.RandomBytes(E2eeCrypto.KeySize));

    public DevicePublicKeys PublicKeys =>
        new(DeviceId, SignPublicKey, EncryptPublicKey, PqSignPublicKey, PqEncryptPublicKey);

    public byte[] Sign(byte[] message) => E2eeCrypto.Sign(SignSeed, PqSignSeed, message);

    public byte[] Open(byte[] sealedData, string context) =>
        E2eeCrypto.Open(EncryptPrivateKey, PqEncryptSeed, sealedData, context);

    public byte[] Serialize()
    {
        if (!HasPostQuantum)
        {
            return new E2eeWriter()
                .WriteMagic("VDK1")
                .WriteFixed(SignSeed, E2eeCrypto.KeySize)
                .WriteFixed(EncryptPrivateKey, E2eeCrypto.KeySize)
                .ToArray();
        }

        return new E2eeWriter()
            .WriteMagic("VDK2")
            .WriteFixed(SignSeed, E2eeCrypto.KeySize)
            .WriteFixed(EncryptPrivateKey, E2eeCrypto.KeySize)
            .WriteFixed(PqSignSeed, E2eeCrypto.MlDsa65SeedSize)
            .WriteFixed(PqEncryptSeed, E2eeCrypto.MlKem768SeedSize)
            .ToArray();
    }

    public static DeviceKeyPair Deserialize(byte[] data)
    {
        var reader = new E2eeReader(data);
        var magic = reader.ReadMagicOf("VDK2", "VDK1");
        var signSeed = reader.ReadFixed(E2eeCrypto.KeySize);
        var encryptPrivate = reader.ReadFixed(E2eeCrypto.KeySize);
        byte[] pqSignSeed = null;
        byte[] pqEncryptSeed = null;
        if (magic == "VDK2")
        {
            pqSignSeed = reader.ReadFixed(E2eeCrypto.MlDsa65SeedSize);
            pqEncryptSeed = reader.ReadFixed(E2eeCrypto.MlKem768SeedSize);
        }

        reader.EnsureEnd();
        return new DeviceKeyPair(signSeed, encryptPrivate, pqSignSeed, pqEncryptSeed);
    }

    /// <summary>
    /// Proves that the holder of this device's signing key agreed to join the
    /// given account. Without it, someone could list another person's device
    /// key under their own account.
    /// </summary>
    public byte[] CreateJoinProof(long userId) => Sign(DeviceJoinProof.Message(userId, PublicKeys));
}

public static class DeviceJoinProof
{
    public static byte[] Message(long userId, DevicePublicKeys device)
    {
        if (!device.HasPostQuantum)
        {
            return new E2eeWriter()
                .WriteMagic("VDJ1")
                .WriteInt64(userId)
                .WriteString(device.DeviceId)
                .WriteFixed(device.SignPublicKey, E2eeCrypto.KeySize)
                .WriteFixed(device.EncryptPublicKey, E2eeCrypto.KeySize)
                .ToArray();
        }

        return new E2eeWriter()
            .WriteMagic("VDJ2")
            .WriteInt64(userId)
            .WriteString(device.DeviceId)
            .WriteFixed(device.SignPublicKey, E2eeCrypto.KeySize)
            .WriteFixed(device.EncryptPublicKey, E2eeCrypto.KeySize)
            .WriteFixed(device.PqSignPublicKey, E2eeCrypto.MlDsa65PublicKeySize)
            .WriteFixed(device.PqEncryptPublicKey, E2eeCrypto.MlKem768PublicKeySize)
            .ToArray();
    }

    public static bool Verify(long userId, DevicePublicKeys device, byte[] proof) =>
        E2eeCrypto.Verify(device.SignPublicKey, device.PqSignPublicKey, Message(userId, device), proof);
}

/// <summary>
/// Public half of a user key, the key every one of a user's devices shares.
/// Channel keys are sealed to this key rather than to each device, so adding a
/// device does not require resharing every channel.
/// </summary>
public sealed record UserPublicKey(
    int Generation,
    byte[] SignPublicKey,
    byte[] EncryptPublicKey,
    byte[] PqSignPublicKey = null,
    byte[] PqEncryptPublicKey = null)
{
    public bool HasPostQuantum => PqSignPublicKey is { Length: > 0 } && PqEncryptPublicKey is { Length: > 0 };
}

/// <summary>
/// The private user key. Each generation replaces the previous one when a
/// device is revoked or upgraded. <see cref="WrapPrevious"/> lets the holder
/// of a newer generation recover older ones, so history stays readable.
/// </summary>
public sealed class UserKeyPair
{
    public int Generation { get; }
    public byte[] SignSeed { get; }
    public byte[] SignPublicKey { get; }
    public byte[] EncryptPrivateKey { get; }
    public byte[] EncryptPublicKey { get; }
    public byte[] PqSignSeed { get; }
    public byte[] PqSignPublicKey { get; }
    public byte[] PqEncryptSeed { get; }
    public byte[] PqEncryptPublicKey { get; }
    public bool HasPostQuantum => PqSignSeed is not null && PqEncryptSeed is not null;

    private UserKeyPair(int generation, byte[] signSeed, byte[] encryptPrivateKey, byte[] pqSignSeed = null,
        byte[] pqEncryptSeed = null)
    {
        Generation = generation;
        SignSeed = signSeed;
        SignPublicKey = E2eeCrypto.Ed25519PublicKey(signSeed);
        EncryptPrivateKey = encryptPrivateKey;
        EncryptPublicKey = E2eeCrypto.X25519PublicKey(encryptPrivateKey);

        if (pqSignSeed is not null || pqEncryptSeed is not null)
        {
            if (pqSignSeed is null || pqEncryptSeed is null)
                throw new E2eeFormatException("Incomplete post-quantum user keys.");
            PqSignSeed = pqSignSeed;
            PqSignPublicKey = E2eeCrypto.MlDsa65PublicKey(pqSignSeed);
            PqEncryptSeed = pqEncryptSeed;
            PqEncryptPublicKey = E2eeCrypto.MlKem768PublicKey(pqEncryptSeed);
        }
    }

    /// <summary>Generates a hybrid post-quantum user key pair.</summary>
    public static UserKeyPair Generate(int generation) => new(
        generation,
        E2eeCrypto.RandomBytes(E2eeCrypto.KeySize),
        E2eeCrypto.RandomBytes(E2eeCrypto.KeySize),
        E2eeCrypto.RandomBytes(E2eeCrypto.MlDsa65SeedSize),
        E2eeCrypto.RandomBytes(E2eeCrypto.MlKem768SeedSize));

    /// <summary>Generates a classical-only user key pair (for legacy compatibility tests).</summary>
    public static UserKeyPair GenerateClassical(int generation) =>
        new(generation, E2eeCrypto.RandomBytes(E2eeCrypto.KeySize), E2eeCrypto.RandomBytes(E2eeCrypto.KeySize));

    public UserPublicKey PublicKey =>
        new(Generation, SignPublicKey, EncryptPublicKey, PqSignPublicKey, PqEncryptPublicKey);

    public byte[] Serialize()
    {
        if (!HasPostQuantum)
        {
            return new E2eeWriter()
                .WriteMagic("VUK1")
                .WriteInt32(Generation)
                .WriteFixed(SignSeed, E2eeCrypto.KeySize)
                .WriteFixed(EncryptPrivateKey, E2eeCrypto.KeySize)
                .ToArray();
        }

        return new E2eeWriter()
            .WriteMagic("VUK2")
            .WriteInt32(Generation)
            .WriteFixed(SignSeed, E2eeCrypto.KeySize)
            .WriteFixed(EncryptPrivateKey, E2eeCrypto.KeySize)
            .WriteFixed(PqSignSeed, E2eeCrypto.MlDsa65SeedSize)
            .WriteFixed(PqEncryptSeed, E2eeCrypto.MlKem768SeedSize)
            .ToArray();
    }

    // Magic, generation, classical key pair and optional post-quantum seeds.
    public static int SerializedSize(bool hybrid) =>
        4 + sizeof(int) + 2 * E2eeCrypto.KeySize +
        (hybrid ? E2eeCrypto.MlDsa65SeedSize + E2eeCrypto.MlKem768SeedSize : 0);

    public static UserKeyPair Deserialize(byte[] data)
    {
        var reader = new E2eeReader(data);
        var magic = reader.ReadMagicOf("VUK2", "VUK1");
        var generation = reader.ReadInt32();
        var signSeed = reader.ReadFixed(E2eeCrypto.KeySize);
        var encryptPrivate = reader.ReadFixed(E2eeCrypto.KeySize);
        byte[] pqSignSeed = null;
        byte[] pqEncryptSeed = null;
        if (magic == "VUK2")
        {
            pqSignSeed = reader.ReadFixed(E2eeCrypto.MlDsa65SeedSize);
            pqEncryptSeed = reader.ReadFixed(E2eeCrypto.MlKem768SeedSize);
        }

        reader.EnsureEnd();
        return new UserKeyPair(generation, signSeed, encryptPrivate, pqSignSeed, pqEncryptSeed);
    }

    public static string BoxContext(long userId, int generation, string recipientId) =>
        $"user-key|{userId}|{generation}|{recipientId}";

    /// <summary>
    /// Seals this key to a device or recovery key so that recipient can use it.
    /// Uses hybrid X25519 + ML-KEM-768 when the recipient advertises a PQ key.
    /// </summary>
    public byte[] SealTo(long userId, DevicePublicKeys recipient) =>
        E2eeCrypto.Seal(recipient.EncryptPublicKey, recipient.PqEncryptPublicKey, Serialize(),
            BoxContext(userId, Generation, recipient.DeviceId));

    /// <summary>
    /// Seals this key to a recipient's X25519 and optional ML-KEM-768 public keys.
    /// </summary>
    public byte[] SealTo(long userId, string recipientId, byte[] recipientEncryptPublicKey,
        byte[] recipientPqEncryptPublicKey = null) =>
        E2eeCrypto.Seal(recipientEncryptPublicKey, recipientPqEncryptPublicKey, Serialize(),
            BoxContext(userId, Generation, recipientId));

    public static UserKeyPair OpenBox(long userId, int generation, DeviceKeyPair recipient, byte[] box) =>
        OpenBox(userId, generation, recipient.DeviceId, recipient.EncryptPrivateKey, recipient.PqEncryptSeed, box);

    public static UserKeyPair OpenBox(long userId, int generation, RecoveryKey recipient, byte[] box) =>
        OpenBox(userId, generation, recipient.RecoveryId, recipient.EncryptPrivateKey, recipient.PqEncryptSeed, box);

    public static UserKeyPair OpenBox(long userId, int generation, string recipientId,
        byte[] recipientEncryptPrivateKey, byte[] box) =>
        OpenBox(userId, generation, recipientId, recipientEncryptPrivateKey, null, box);

    public static UserKeyPair OpenBox(long userId, int generation, string recipientId,
        byte[] recipientEncryptPrivateKey, byte[] recipientPqEncryptSeed, byte[] box)
    {
        var key = Deserialize(E2eeCrypto.Open(recipientEncryptPrivateKey, recipientPqEncryptSeed, box,
            BoxContext(userId, generation, recipientId)));
        if (key.Generation != generation)
            throw new E2eeVerificationException("User key box has the wrong generation.");
        return key;
    }

    /// <summary>
    /// Encrypts the previous generation under this one.
    /// </summary>
    public byte[] WrapPrevious(long userId, UserKeyPair previous) =>
        E2eeCrypto.Encrypt(PreviousWrapKey(), previous.Serialize(), PreviousAad(userId, Generation));

    public UserKeyPair UnwrapPrevious(long userId, byte[] wrapped)
    {
        var previous = Deserialize(E2eeCrypto.Decrypt(PreviousWrapKey(), wrapped, PreviousAad(userId, Generation)));
        if (previous.Generation != Generation - 1)
            throw new E2eeVerificationException("Wrapped user key has the wrong generation.");
        return previous;
    }

    private byte[] PreviousWrapKey() => HasPostQuantum
        ? E2eeCrypto.Hkdf(E2eeCrypto.Concat(SignSeed, EncryptPrivateKey, PqSignSeed, PqEncryptSeed), null,
            "valour-e2ee/user-key/previous/v2")
        : E2eeCrypto.Hkdf(E2eeCrypto.Concat(SignSeed, EncryptPrivateKey), null,
            "valour-e2ee/user-key/previous/v1");

    private static byte[] PreviousAad(long userId, int generation) =>
        new E2eeWriter().WriteMagic("VUP1").WriteInt64(userId).WriteInt32(generation).ToArray();
}

/// <summary>
/// A recovery key restores access when every device is lost. It is shown to
/// the user once as a code and never stored by Valour. Its signing and
/// encryption keys are derived from the code, so typing the code is enough to
/// act as a trusted device.
///
/// v1 codes are 20 bytes (32 Crockford base32 characters, 8 groups of 4) and
/// derive classical keys. v2 codes are 30 bytes (48 characters, 12 groups of 4,
/// 240 bits of entropy) and derive hybrid post-quantum keys.
/// </summary>
public sealed class RecoveryKey
{
    /// <summary>Length in bytes of a legacy v1 recovery secret (160 bits).</summary>
    public const int SecretLength = 20;

    /// <summary>Length in bytes of a post-quantum v2 recovery secret (240 bits).</summary>
    public const int SecretLengthV2 = 30;

    /// <summary>
    /// Starts the device ID of every recovery key. Device IDs with it are
    /// reserved, so a device cannot pose as a recovery key.
    /// </summary>
    public const string IdPrefix = "recovery-";

    // Crockford base32 omits I, L, O, and U so codes are easy to read aloud.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public byte[] Secret { get; }
    public string RecoveryId { get; }
    public byte[] SignSeed { get; }
    public byte[] SignPublicKey { get; }
    public byte[] EncryptPrivateKey { get; }
    public byte[] EncryptPublicKey { get; }
    public byte[] PqSignSeed { get; }
    public byte[] PqSignPublicKey { get; }
    public byte[] PqEncryptSeed { get; }
    public byte[] PqEncryptPublicKey { get; }
    public bool HasPostQuantum => PqSignSeed is not null && PqEncryptSeed is not null;

    private RecoveryKey(byte[] secret)
    {
        Secret = secret;
        if (secret.Length == SecretLengthV2)
        {
            SignSeed = E2eeCrypto.Hkdf(secret, null, "valour-e2ee/recovery/sign/v2");
            EncryptPrivateKey = E2eeCrypto.Hkdf(secret, null, "valour-e2ee/recovery/encrypt/v2");
            PqSignSeed = E2eeCrypto.Hkdf(secret, null, "valour-e2ee/recovery/pq-sign/v2",
                E2eeCrypto.MlDsa65SeedSize);
            PqEncryptSeed = E2eeCrypto.Hkdf(secret, null, "valour-e2ee/recovery/pq-encrypt/v2",
                E2eeCrypto.MlKem768SeedSize);
            SignPublicKey = E2eeCrypto.Ed25519PublicKey(SignSeed);
            EncryptPublicKey = E2eeCrypto.X25519PublicKey(EncryptPrivateKey);
            PqSignPublicKey = E2eeCrypto.MlDsa65PublicKey(PqSignSeed);
            PqEncryptPublicKey = E2eeCrypto.MlKem768PublicKey(PqEncryptSeed);
            RecoveryId = IdPrefix + DevicePublicKeys.DeriveDeviceId(SignPublicKey, PqSignPublicKey);
        }
        else if (secret.Length == SecretLength)
        {
            SignSeed = E2eeCrypto.Hkdf(secret, null, "valour-e2ee/recovery/sign/v1");
            EncryptPrivateKey = E2eeCrypto.Hkdf(secret, null, "valour-e2ee/recovery/encrypt/v1");
            SignPublicKey = E2eeCrypto.Ed25519PublicKey(SignSeed);
            EncryptPublicKey = E2eeCrypto.X25519PublicKey(EncryptPrivateKey);
            RecoveryId = IdPrefix + DevicePublicKeys.DeriveDeviceId(SignPublicKey);
        }
        else
        {
            throw new E2eeFormatException("Invalid recovery secret length.");
        }
    }

    /// <summary>Generates a post-quantum v2 recovery key.</summary>
    public static RecoveryKey Generate() => new(E2eeCrypto.RandomBytes(SecretLengthV2));

    /// <summary>Generates a legacy v1 recovery key (for compatibility tests).</summary>
    public static RecoveryKey GenerateClassical() => new(E2eeCrypto.RandomBytes(SecretLength));

    public DevicePublicKeys PublicKeys =>
        new(RecoveryId, SignPublicKey, EncryptPublicKey, PqSignPublicKey, PqEncryptPublicKey);

    public byte[] Sign(byte[] message) => E2eeCrypto.Sign(SignSeed, PqSignSeed, message);

    public byte[] Open(byte[] sealedData, string context) =>
        E2eeCrypto.Open(EncryptPrivateKey, PqEncryptSeed, sealedData, context);

    /// <summary>
    /// Formats the secret as groups of four Crockford base32 characters
    /// (8 groups for v1, 12 groups for v2).
    /// </summary>
    public string ToCode()
    {
        var chars = new StringBuilder();
        var buffer = 0;
        var bits = 0;
        foreach (var b in Secret)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                chars.Append(Alphabet[(buffer >> bits) & 31]);
            }
        }

        if (bits > 0)
            chars.Append(Alphabet[(buffer << (5 - bits)) & 31]);

        var code = chars.ToString();
        return string.Join('-', Enumerable.Range(0, code.Length / 4).Select(i => code.Substring(i * 4, 4)));
    }

    /// <summary>
    /// Parses a v1 or v2 recovery code typed by a person. Case, spaces, and
    /// dashes are ignored, and characters that are easy to confuse are mapped
    /// to the digits they resemble.
    /// </summary>
    public static bool TryParse(string code, out RecoveryKey key)
    {
        key = null;
        if (string.IsNullOrWhiteSpace(code))
            return false;

        var normalized = new StringBuilder();
        foreach (var raw in code.ToUpperInvariant())
        {
            var c = raw switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                _ => raw
            };

            if (c is '-' or ' ' or '\t' or '\n' or '\r')
                continue;
            if (Alphabet.IndexOf(c) < 0)
                return false;
            normalized.Append(c);
        }

        var secretLength = normalized.Length switch
        {
            SecretLength * 8 / 5 => SecretLength,
            SecretLengthV2 * 8 / 5 => SecretLengthV2,
            _ => 0
        };
        if (secretLength == 0)
            return false;

        var output = new byte[secretLength];
        var buffer = 0;
        var bits = 0;
        var index = 0;
        foreach (var c in normalized.ToString())
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                output[index++] = (byte)((buffer >> bits) & 0xFF);
            }
        }

        key = new RecoveryKey(output);
        return true;
    }
}

using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Kems;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace Valour.Sdk.E2ee;

/// <summary>
/// Cryptographic primitives for end-to-end encryption.
///
/// BouncyCastle is used instead of System.Security.Cryptography because the
/// browser WebAssembly runtime does not implement X25519, Ed25519, ML-KEM,
/// ML-DSA, or an AEAD cipher, and the SDK must produce identical results in
/// browsers, native apps, bots, and the server.
///
/// Classical primitives: X25519 key agreement, Ed25519 signatures, HKDF-SHA256,
/// HMAC-SHA256, SHA-256, and ChaCha20-Poly1305.
/// Post-quantum primitives: ML-KEM-768 (FIPS 203) and ML-DSA-65 (FIPS 204),
/// combined in hybrid constructions with X25519 and Ed25519 respectively so
/// security holds as long as either classical or post-quantum assumptions hold.
/// ChaCha20 is used rather than AES because it is fast and constant-time
/// without hardware support, which matters for interpreted WebAssembly.
/// </summary>
public static class E2eeCrypto
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int SignatureSize = 64;
    public const int HashSize = 32;

    // ML-KEM-768 (FIPS 203, NIST Level 3)
    public const int MlKem768SeedSize = 64;
    public const int MlKem768PublicKeySize = 1184;
    public const int MlKem768CiphertextSize = 1088;
    public const int MlKem768SharedSecretSize = 32;

    // ML-DSA-65 (FIPS 204, NIST Level 3)
    public const int MlDsa65SeedSize = 32;
    public const int MlDsa65PublicKeySize = 1952;
    public const int MlDsa65SignatureSize = 3309;

    // Hybrid envelopes
    public const int HybridSignatureSize = 4 + SignatureSize + MlDsa65SignatureSize;
    public const int HybridServerPublicKeySize = 4 + KeySize + MlDsa65PublicKeySize;
    private static readonly byte[] HybridSealedBoxMagic = "VSB2"u8.ToArray();
    private static readonly byte[] HybridSignatureMagic = "VSG2"u8.ToArray();
    private static readonly byte[] HybridServerPublicKeyMagic = "VSK2"u8.ToArray();
    private static readonly byte[] HybridSealSaltDomain = "valour-e2ee/seal/v2/salt"u8.ToArray();
    private const int HybridSealedBoxHeaderSize = 4 + KeySize + MlKem768CiphertextSize;

    public static int SealedBoxOverhead(bool hybridRecipient) =>
        (hybridRecipient ? HybridSealedBoxHeaderSize : KeySize) + NonceSize + TagSize;

    /// <summary>Checks the wire format and length before storing an opaque key box.</summary>
    public static bool IsKeyBox(byte[] box, bool hybridRecipient, int payloadSize)
    {
        return box?.Length == SealedBoxOverhead(hybridRecipient) + payloadSize &&
               (!hybridRecipient || IsHybridSealedBox(box));
    }

    public static byte[] RandomBytes(int length) => RandomNumberGenerator.GetBytes(length);

    // X25519

    public static byte[] X25519PublicKey(byte[] privateKey)
    {
        RequireLength(privateKey, KeySize, "X25519 private key");
        return new X25519PrivateKeyParameters(privateKey, 0).GeneratePublicKey().GetEncoded();
    }

    public static (byte[] PrivateKey, byte[] PublicKey) GenerateX25519()
    {
        var privateKey = RandomBytes(KeySize);
        return (privateKey, X25519PublicKey(privateKey));
    }

    public static byte[] X25519Agree(byte[] privateKey, byte[] publicKey)
    {
        RequireLength(privateKey, KeySize, "X25519 private key");
        RequireLength(publicKey, KeySize, "X25519 public key");

        var agreement = new X25519Agreement();
        agreement.Init(new X25519PrivateKeyParameters(privateKey, 0));
        var secret = new byte[agreement.AgreementSize];

        // A low-order public key produces an all-zero secret, which BouncyCastle
        // rejects. Refusing it prevents a sender from forcing a predictable key.
        try
        {
            agreement.CalculateAgreement(new X25519PublicKeyParameters(publicKey, 0), secret, 0);
        }
        catch (InvalidOperationException)
        {
            throw new E2eeVerificationException("Invalid X25519 public key.");
        }

        if (secret.All(b => b == 0))
            throw new E2eeVerificationException("Invalid X25519 public key.");

        return secret;
    }

    // Ed25519

    public static byte[] Ed25519PublicKey(byte[] seed)
    {
        RequireLength(seed, KeySize, "Ed25519 seed");
        return new Ed25519PrivateKeyParameters(seed, 0).GeneratePublicKey().GetEncoded();
    }

    public static (byte[] Seed, byte[] PublicKey) GenerateEd25519()
    {
        var seed = RandomBytes(KeySize);
        return (seed, Ed25519PublicKey(seed));
    }

    public static byte[] Sign(byte[] seed, byte[] message)
    {
        RequireLength(seed, KeySize, "Ed25519 seed");
        var signer = new Ed25519Signer();
        signer.Init(true, new Ed25519PrivateKeyParameters(seed, 0));
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    public static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
    {
        if (publicKey is null || publicKey.Length != KeySize ||
            signature is null || signature.Length != SignatureSize ||
            message is null)
            return false;

        try
        {
            var verifier = new Ed25519Signer();
            verifier.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
            verifier.BlockUpdate(message, 0, message.Length);
            return verifier.VerifySignature(signature);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // Hashing and key derivation

    public static byte[] Sha256(params byte[][] parts)
    {
        var digest = new Sha256Digest();
        foreach (var part in parts)
            digest.BlockUpdate(part, 0, part.Length);
        var output = new byte[HashSize];
        digest.DoFinal(output, 0);
        return output;
    }

    public static byte[] HmacSha256(byte[] key, params byte[][] parts)
    {
        var mac = new HMac(new Sha256Digest());
        mac.Init(new KeyParameter(key));
        foreach (var part in parts)
            mac.BlockUpdate(part, 0, part.Length);
        var output = new byte[mac.GetMacSize()];
        mac.DoFinal(output, 0);
        return output;
    }

    public static byte[] Hkdf(byte[] inputKey, byte[] salt, string info, int length = KeySize)
    {
        var generator = new HkdfBytesGenerator(new Sha256Digest());
        generator.Init(new HkdfParameters(inputKey, salt ?? [], Encoding.UTF8.GetBytes(info)));
        var output = new byte[length];
        generator.GenerateBytes(output, 0, length);
        return output;
    }

    // Authenticated encryption

    /// <summary>
    /// Encrypts with ChaCha20-Poly1305 and a random nonce.
    /// Output layout: nonce (12) || ciphertext || tag (16).
    /// </summary>
    public static byte[] Encrypt(byte[] key, byte[] plaintext, byte[] associatedData)
    {
        RequireLength(key, KeySize, "encryption key");
        var nonce = RandomBytes(NonceSize);
        var cipher = new Org.BouncyCastle.Crypto.Modes.ChaCha20Poly1305();
        cipher.Init(true, new AeadParameters(new KeyParameter(key), TagSize * 8, nonce, associatedData ?? []));

        var output = new byte[NonceSize + cipher.GetOutputSize(plaintext.Length)];
        Buffer.BlockCopy(nonce, 0, output, 0, NonceSize);
        var written = cipher.ProcessBytes(plaintext, 0, plaintext.Length, output, NonceSize);
        cipher.DoFinal(output, NonceSize + written);
        return output;
    }

    public static byte[] Decrypt(byte[] key, byte[] encrypted, byte[] associatedData)
    {
        RequireLength(key, KeySize, "encryption key");
        if (encrypted is null || encrypted.Length < NonceSize + TagSize)
            throw new E2eeFormatException("Encrypted data is too short.");

        var nonce = new byte[NonceSize];
        Buffer.BlockCopy(encrypted, 0, nonce, 0, NonceSize);
        var cipher = new Org.BouncyCastle.Crypto.Modes.ChaCha20Poly1305();
        cipher.Init(false, new AeadParameters(new KeyParameter(key), TagSize * 8, nonce, associatedData ?? []));

        var inputLength = encrypted.Length - NonceSize;
        var output = new byte[cipher.GetOutputSize(inputLength)];
        try
        {
            var written = cipher.ProcessBytes(encrypted, NonceSize, inputLength, output, 0);
            cipher.DoFinal(output, written);
        }
        catch (InvalidCipherTextException)
        {
            throw new E2eeVerificationException("Decryption failed.");
        }

        return output;
    }

    // Sealed boxes

    /// <summary>
    /// Encrypts to a recipient's X25519 public key with a fresh ephemeral key.
    /// Only the holder of the matching private key can open it. The context
    /// string binds the box to its purpose so a box cannot be replayed as
    /// another kind of data.
    /// Output layout: ephemeral public key (32) || encrypted payload.
    /// </summary>
    public static byte[] Seal(byte[] recipientPublicKey, byte[] plaintext, string context)
    {
        RequireLength(recipientPublicKey, KeySize, "recipient public key");
        var (ephemeralPrivate, ephemeralPublic) = GenerateX25519();
        var shared = X25519Agree(ephemeralPrivate, recipientPublicKey);
        var salt = Concat(ephemeralPublic, recipientPublicKey);
        var key = Hkdf(shared, salt, "valour-e2ee/seal/v1|" + context);
        var encrypted = Encrypt(key, plaintext, salt);
        return Concat(ephemeralPublic, encrypted);
    }

    public static byte[] Open(byte[] recipientPrivateKey, byte[] sealedData, string context)
    {
        RequireLength(recipientPrivateKey, KeySize, "recipient private key");
        if (sealedData is null || sealedData.Length < KeySize + NonceSize + TagSize)
            throw new E2eeFormatException("Sealed data is too short.");

        var ephemeralPublic = sealedData.AsSpan(0, KeySize).ToArray();
        var recipientPublic = X25519PublicKey(recipientPrivateKey);
        var shared = X25519Agree(recipientPrivateKey, ephemeralPublic);
        var salt = Concat(ephemeralPublic, recipientPublic);
        var key = Hkdf(shared, salt, "valour-e2ee/seal/v1|" + context);
        return Decrypt(key, sealedData.AsSpan(KeySize).ToArray(), salt);
    }

    // ML-KEM-768 (FIPS 203)

    public static byte[] MlKem768PublicKey(byte[] seed)
    {
        RequireLength(seed, MlKem768SeedSize, "ML-KEM-768 seed");
        var priv = MLKemPrivateKeyParameters.FromSeed(MLKemParameters.ml_kem_768, seed);
        return priv.GetPublicKeyEncoded();
    }

    public static (byte[] Seed, byte[] PublicKey) GenerateMlKem768()
    {
        var seed = RandomBytes(MlKem768SeedSize);
        return (seed, MlKem768PublicKey(seed));
    }

    public static (byte[] Ciphertext, byte[] SharedSecret) MlKem768Encapsulate(byte[] publicKey)
    {
        RequireLength(publicKey, MlKem768PublicKeySize, "ML-KEM-768 public key");
        MLKemPublicKeyParameters pub;
        try
        {
            pub = MLKemPublicKeyParameters.FromEncoding(MLKemParameters.ml_kem_768, publicKey);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            throw new E2eeVerificationException("Invalid ML-KEM-768 public key.");
        }

        var encapsulator = new MLKemEncapsulator(MLKemParameters.ml_kem_768);
        encapsulator.Init(new ParametersWithRandom(pub, new SecureRandom()));
        var ciphertext = new byte[encapsulator.EncapsulationLength];
        var secret = new byte[encapsulator.SecretLength];
        encapsulator.Encapsulate(ciphertext, 0, ciphertext.Length, secret, 0, secret.Length);
        return (ciphertext, secret);
    }

    public static byte[] MlKem768Decapsulate(byte[] seed, byte[] ciphertext)
    {
        RequireLength(seed, MlKem768SeedSize, "ML-KEM-768 seed");
        RequireLength(ciphertext, MlKem768CiphertextSize, "ML-KEM-768 ciphertext");
        var priv = MLKemPrivateKeyParameters.FromSeed(MLKemParameters.ml_kem_768, seed);
        var decapsulator = new MLKemDecapsulator(MLKemParameters.ml_kem_768);
        decapsulator.Init(priv);
        var secret = new byte[decapsulator.SecretLength];
        decapsulator.Decapsulate(ciphertext, 0, ciphertext.Length, secret, 0, secret.Length);
        return secret;
    }

    // ML-DSA-65 (FIPS 204)

    public static byte[] MlDsa65PublicKey(byte[] seed)
    {
        RequireLength(seed, MlDsa65SeedSize, "ML-DSA-65 seed");
        var priv = MLDsaPrivateKeyParameters.FromSeed(MLDsaParameters.ml_dsa_65, seed);
        return priv.GetPublicKeyEncoded();
    }

    public static (byte[] Seed, byte[] PublicKey) GenerateMlDsa65()
    {
        var seed = RandomBytes(MlDsa65SeedSize);
        return (seed, MlDsa65PublicKey(seed));
    }

    public static byte[] MlDsa65Sign(byte[] seed, byte[] message)
    {
        RequireLength(seed, MlDsa65SeedSize, "ML-DSA-65 seed");
        var priv = MLDsaPrivateKeyParameters.FromSeed(MLDsaParameters.ml_dsa_65, seed);
        var signer = new MLDsaSigner(MLDsaParameters.ml_dsa_65, deterministic: true);
        signer.Init(true, priv);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    public static bool MlDsa65Verify(byte[] publicKey, byte[] message, byte[] signature)
    {
        if (publicKey is null || publicKey.Length != MlDsa65PublicKeySize ||
            signature is null || signature.Length != MlDsa65SignatureSize ||
            message is null)
            return false;

        try
        {
            var pub = MLDsaPublicKeyParameters.FromEncoding(MLDsaParameters.ml_dsa_65, publicKey);
            var verifier = new MLDsaSigner(MLDsaParameters.ml_dsa_65, deterministic: true);
            verifier.Init(false, pub);
            verifier.BlockUpdate(message, 0, message.Length);
            return verifier.VerifySignature(signature);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // Hybrid signatures (Ed25519 + ML-DSA-65)

    /// <summary>
    /// Signs with both Ed25519 and ML-DSA-65.
    /// Output layout: "VSG2" (4) || Ed25519 signature (64) || ML-DSA-65 signature (3309).
    /// </summary>
    public static byte[] SignHybrid(byte[] ed25519Seed, byte[] mlDsaSeed, byte[] message)
    {
        var edSig = Sign(ed25519Seed, message);
        var pqSig = MlDsa65Sign(mlDsaSeed, message);
        return Concat(HybridSignatureMagic, edSig, pqSig);
    }

    /// <summary>
    /// Signs with Ed25519 + ML-DSA-65 when an ML-DSA seed is present, or with
    /// Ed25519 alone for legacy classical keys.
    /// </summary>
    public static byte[] Sign(byte[] ed25519Seed, byte[] mlDsaSeed, byte[] message) =>
        mlDsaSeed is { Length: > 0 } ? SignHybrid(ed25519Seed, mlDsaSeed, message) : Sign(ed25519Seed, message);

    /// <summary>
    /// Verifies a signature against classical and optional post-quantum public
    /// keys. When an ML-DSA public key is present, a classical-only signature is
    /// rejected to prevent downgrade attacks.
    /// </summary>
    public static bool Verify(byte[] ed25519PublicKey, byte[] mlDsaPublicKey, byte[] message, byte[] signature)
    {
        if (mlDsaPublicKey is null || mlDsaPublicKey.Length == 0)
            return Verify(ed25519PublicKey, message, signature);

        if (signature is null || signature.Length != HybridSignatureSize || message is null)
            return false;
        if (!signature.AsSpan(0, 4).SequenceEqual(HybridSignatureMagic))
            return false;

        var edSig = signature.AsSpan(4, SignatureSize).ToArray();
        var pqSig = signature.AsSpan(4 + SignatureSize, MlDsa65SignatureSize).ToArray();
        return Verify(ed25519PublicKey, message, edSig) && MlDsa65Verify(mlDsaPublicKey, message, pqSig);
    }

    // Server attestation public key encoding (legacy 32-byte Ed25519 or hybrid VSK2)

    public static byte[] EncodeServerPublicKey(byte[] ed25519PublicKey, byte[] mlDsaPublicKey)
    {
        RequireLength(ed25519PublicKey, KeySize, "Ed25519 public key");
        RequireLength(mlDsaPublicKey, MlDsa65PublicKeySize, "ML-DSA-65 public key");
        return Concat(HybridServerPublicKeyMagic, ed25519PublicKey, mlDsaPublicKey);
    }

    public static bool IsValidServerPublicKey(byte[] serverPublicKey)
    {
        if (serverPublicKey is null)
            return false;
        if (serverPublicKey.Length == KeySize)
            return true;
        return serverPublicKey.Length == HybridServerPublicKeySize &&
               serverPublicKey.AsSpan(0, 4).SequenceEqual(HybridServerPublicKeyMagic);
    }

    public static bool VerifyServerKey(byte[] serverPublicKey, byte[] message, byte[] signature)
    {
        if (serverPublicKey is null)
            return false;
        if (serverPublicKey.Length == KeySize)
            return Verify(serverPublicKey, message, signature);
        if (serverPublicKey.Length == HybridServerPublicKeySize &&
            serverPublicKey.AsSpan(0, 4).SequenceEqual(HybridServerPublicKeyMagic))
        {
            var edPub = serverPublicKey.AsSpan(4, KeySize).ToArray();
            var pqPub = serverPublicKey.AsSpan(4 + KeySize, MlDsa65PublicKeySize).ToArray();
            return Verify(edPub, pqPub, message, signature);
        }

        return false;
    }

    // Hybrid sealed boxes (X25519 + ML-KEM-768)

    public static bool IsHybridSealedBox(byte[] sealedData) =>
        sealedData is not null &&
        sealedData.Length >= HybridSealedBoxHeaderSize + NonceSize + TagSize &&
        sealedData.AsSpan(0, 4).SequenceEqual(HybridSealedBoxMagic);

    /// <summary>
    /// Encrypts to a recipient's X25519 and ML-KEM-768 public keys.
    /// Output layout: "VSB2" (4) || ephemeral X25519 public key (32) ||
    /// ML-KEM-768 ciphertext (1088) || ChaCha20-Poly1305 payload.
    /// </summary>
    public static byte[] SealHybrid(byte[] recipientX25519PublicKey, byte[] recipientMlKemPublicKey, byte[] plaintext,
        string context)
    {
        RequireLength(recipientX25519PublicKey, KeySize, "recipient X25519 public key");
        RequireLength(recipientMlKemPublicKey, MlKem768PublicKeySize, "recipient ML-KEM-768 public key");

        var (ephemeralPrivate, ephemeralPublic) = GenerateX25519();
        var x25519Shared = X25519Agree(ephemeralPrivate, recipientX25519PublicKey);
        var (mlKemCiphertext, mlKemShared) = MlKem768Encapsulate(recipientMlKemPublicKey);

        var ikm = Concat(x25519Shared, mlKemShared);
        var salt = Sha256(HybridSealSaltDomain, ephemeralPublic, recipientX25519PublicKey, mlKemCiphertext,
            recipientMlKemPublicKey);
        var key = Hkdf(ikm, salt, "valour-e2ee/seal/v2|" + context);
        var encrypted = Encrypt(key, plaintext, salt);
        return Concat(HybridSealedBoxMagic, ephemeralPublic, mlKemCiphertext, encrypted);
    }

    /// <summary>
    /// Seals using hybrid X25519 + ML-KEM-768 when the recipient advertises an
    /// ML-KEM public key, or falls back to classical X25519 for legacy keys.
    /// </summary>
    public static byte[] Seal(byte[] recipientX25519PublicKey, byte[] recipientMlKemPublicKey, byte[] plaintext,
        string context) =>
        recipientMlKemPublicKey is { Length: > 0 }
            ? SealHybrid(recipientX25519PublicKey, recipientMlKemPublicKey, plaintext, context)
            : Seal(recipientX25519PublicKey, plaintext, context);

    /// <summary>
    /// Opens either a hybrid VSB2 sealed box or a legacy X25519 sealed box.
    /// </summary>
    public static byte[] Open(byte[] recipientX25519PrivateKey, byte[] recipientMlKemSeed, byte[] sealedData,
        string context)
    {
        if (!IsHybridSealedBox(sealedData))
            return Open(recipientX25519PrivateKey, sealedData, context);

        if (recipientMlKemSeed is null || recipientMlKemSeed.Length == 0)
            throw new E2eeVerificationException("Hybrid sealed box requires a post-quantum key.");

        RequireLength(recipientX25519PrivateKey, KeySize, "recipient X25519 private key");
        RequireLength(recipientMlKemSeed, MlKem768SeedSize, "recipient ML-KEM-768 seed");

        var ephemeralPublic = sealedData.AsSpan(4, KeySize).ToArray();
        var mlKemCiphertext = sealedData.AsSpan(4 + KeySize, MlKem768CiphertextSize).ToArray();
        var recipientX25519Public = X25519PublicKey(recipientX25519PrivateKey);
        var recipientMlKemPublic = MlKem768PublicKey(recipientMlKemSeed);

        var x25519Shared = X25519Agree(recipientX25519PrivateKey, ephemeralPublic);
        var mlKemShared = MlKem768Decapsulate(recipientMlKemSeed, mlKemCiphertext);

        var ikm = Concat(x25519Shared, mlKemShared);
        var salt = Sha256(HybridSealSaltDomain, ephemeralPublic, recipientX25519Public, mlKemCiphertext,
            recipientMlKemPublic);
        var key = Hkdf(ikm, salt, "valour-e2ee/seal/v2|" + context);
        return Decrypt(key, sealedData.AsSpan(HybridSealedBoxHeaderSize).ToArray(), salt);
    }

    // Helpers

    public static bool FixedTimeEquals(byte[] a, byte[] b)
    {
        if (a is null || b is null)
            return false;
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static byte[] Concat(params byte[][] parts)
    {
        var length = parts.Sum(p => p.Length);
        var output = new byte[length];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, output, offset, part.Length);
            offset += part.Length;
        }
        return output;
    }

    public static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value ?? string.Empty);

    private static void RequireLength(byte[] value, int length, string name)
    {
        if (value is null || value.Length != length)
            throw new E2eeFormatException($"Invalid {name}.");
    }
}
